using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Identity.Api.Features.Invitations.Prepare;
using Identity.Api.Health;
using Identity.Api.Middleware;
using Identity.Application.Authorization;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Prepare;
using Identity.Application.Features.Invitations.Resend;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Application.Features.Memberships;
using Identity.Application.Features.Memberships.ChangeRole;
using Identity.Application.Features.Memberships.Remove;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Users.Current;
using Identity.Application.Features.Organizations;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Organizations.Sso;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Application.Features.Organizations.Update;
using Identity.Application.Features.Users.Verification;
using Identity.Application.Identity;
using Identity.Auth0;
using Identity.Infrastructure.Email;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace Identity.Api.Hosting;

/// <summary>Registers IAM authentication, persistence, feature services, and rate limiting.</summary>
internal static class IamHosting
{
    /// <summary>The rate-limit policy name used by IAM onboarding and related endpoints.</summary>
    public const string OnboardingRateLimit = "iam-onboarding";

    /// <summary>The rate-limit policy name used by tenant mutation endpoints.</summary>
    public const string TenantMutationRateLimit = "iam-tenant-mutations";

    /// <summary>Registers IAM services and authentication when IAM is enabled.</summary>
    /// <param name="builder">The application builder containing IAM configuration and services.</param>
    /// <returns><see langword="true"/> if IAM is enabled; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="InvalidOperationException">The enabled IAM configuration is invalid.</exception>
    public static bool AddIam(this WebApplicationBuilder builder)
    {
        if (!builder.Configuration.GetValue<bool>("Iam:Enabled"))
        {
            return false;
        }

        var issuer = Required(builder.Configuration, "Iam:Issuer");

        if (Encoding.UTF8.GetByteCount(issuer) > 512)
            throw new InvalidOperationException("Iam:Issuer must be at most 512 UTF-8 bytes.");

        var audience = Required(builder.Configuration, "Iam:Audience");
        var settings = new Auth0Settings(issuer, Required(builder.Configuration, "Iam:Auth0ClientId"),
            Required(builder.Configuration, "Iam:Auth0ClientSecret"), builder.Configuration["Iam:Auth0ManagementIssuer"],
            invitationConnection: builder.Configuration["Iam:Auth0InvitationConnection"]);
        var mfa = new Auth0StepUpEvidence(issuer, Required(builder.Configuration, "Iam:TenantMfaClaimNamespace"),
            builder.Configuration.GetSection("Iam:TenantMfaAllowedClients").Get<string[]>() ?? [], TimeProvider.System,
            TimeSpan.FromHours(12));
        var connectionString = builder.Configuration.GetConnectionString("Identity");

        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:Identity must be configured when IAM is enabled.");

        DatabaseConnectionSettings.Validate(connectionString, !builder.Environment.IsDevelopment());

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton(mfa);
        builder.Services.AddSingleton<IIdentityProvider, Auth0IdentityProvider>();
        if (builder.Configuration.GetValue<bool>("Iam:DisplayNameEnabled"))
        {
            var displayNameClientId = Required(builder.Configuration, "Iam:DisplayNameAuth0ClientId");
            if (string.Equals(displayNameClientId, Required(builder.Configuration, "Iam:Auth0ClientId"), StringComparison.Ordinal))
                throw new InvalidOperationException("Display-name management requires a separate Auth0 client.");
            var displayNameSettings = new Auth0Settings(issuer, displayNameClientId,
                Required(builder.Configuration, "Iam:DisplayNameAuth0ClientSecret"), builder.Configuration["Iam:Auth0ManagementIssuer"]);
            builder.Services.AddSingleton<IDisplayNameProvider>(_ => new Auth0IdentityProvider(displayNameSettings));
        }
        builder.Services.AddApiDatabase(connectionString);
        builder.Services.AddHealthChecks().AddCheck<DatabaseReadinessCheck>("database", timeout: TimeSpan.FromSeconds(4));
        builder.Services.AddScoped<OnboardingService>();
        builder.Services.AddScoped<AccountRegistrationService>();
        if (builder.Configuration.GetValue<bool>("Iam:EnterpriseSsoSetupEnabled") &&
            !builder.Configuration.GetValue<bool>("Iam:EnterpriseSsoEnabled"))
            throw new InvalidOperationException("Enterprise SSO setup requires enterprise SSO isolation.");
        if (builder.Configuration.GetValue<bool>("Iam:EnterpriseSsoEnabled"))
        {
            if (!builder.Configuration.GetValue<bool>("Iam:InvitationsEnabled"))
                throw new InvalidOperationException("Enterprise SSO requires invitation workflows.");
            builder.Services.AddSingleton(new OnboardingConnectionPolicy(Required(builder.Configuration, "Iam:Auth0InvitationConnection")));
        }
        builder.Services.AddScoped<OwnershipTransferService>();
        builder.Services.AddScoped<CreateOrganizationService>();
        builder.Services.AddScoped<UpdateOrganizationService>();
        builder.Services.AddScoped<ChangeMembershipRoleService>();
        builder.Services.AddScoped<RemoveMembershipService>();
        if (builder.Configuration.GetValue<bool>("Iam:InvitationsEnabled") ||
            builder.Configuration.GetValue<bool>("Iam:ManagedVerificationEnabled"))
            AddEncryptionKeys(builder);
        AddInvitationServices(builder);
        AddVerificationServices(builder, issuer);
        AddBearerAuthentication(builder, issuer, audience);
        AddIamRateLimiting(builder);
        return true;
    }

    private static void AddInvitationServices(WebApplicationBuilder builder)
    {
        if (builder.Configuration.GetValue<bool>("Iam:InvitationsEnabled"))
        {
            builder.Services.AddSingleton<IInvitationSecretProtector, InvitationSecretProtector>();
            builder.Services.AddInvitationDatabase();
            builder.Services.AddScoped<CreateInvitationService>();
            builder.Services.AddScoped<AcceptInvitationService>();
            if (builder.Configuration.GetValue<bool>("Iam:EnterpriseSsoEnabled"))
            {
                var databaseConnection = Required(builder.Configuration, "Iam:Auth0InvitationConnection");
                var ssoSettings = new Auth0Settings(Required(builder.Configuration, "Iam:Issuer"),
                    Required(builder.Configuration, "Iam:EnterpriseSsoClientId"),
                    Required(builder.Configuration, "Iam:EnterpriseSsoClientSecret"),
                    builder.Configuration["Iam:Auth0ManagementIssuer"]);
                builder.Services.AddSingleton<Auth0SelfServiceTickets>(_ => new Auth0SelfServiceTickets(ssoSettings));
                builder.Services.AddSingleton<IEnterpriseConnectionDomains>(provider => provider.GetRequiredService<Auth0SelfServiceTickets>());
                builder.Services.AddSingleton<ISsoSetupProvider>(provider => provider.GetRequiredService<Auth0SelfServiceTickets>());
                builder.Services.AddSingleton<ISsoTicketProtector, SsoTicketProtector>();
                builder.Services.AddScoped<SsoTicketRevocationService>();
                builder.Services.AddHostedService<SsoTicketRecoveryWorker>();
                if (builder.Configuration.GetValue<bool>("Iam:EnterpriseSsoSetupEnabled"))
                {
                    var clientId = Required(builder.Configuration, "Iam:EnterpriseSsoSpaClientId");
                    var allowedClients = builder.Configuration.GetSection("Iam:TenantMfaAllowedClients").Get<string[]>() ?? [];
                    if (!allowedClients.Contains(clientId, StringComparer.Ordinal))
                        throw new InvalidOperationException("The enterprise SSO SPA must be an allowed human client.");
                    builder.Services.AddSingleton(new SsoSetupSettings(Required(builder.Configuration, "Iam:EnterpriseSsoProfileId"), clientId));
                    builder.Services.AddScoped<SsoSetupService>();
                }
                builder.Services.AddScoped(provider => new InvitationConnectionPolicy(
                    provider.GetRequiredService<IInvitationConnectionLookup>(),
                    provider.GetRequiredService<IEnterpriseConnectionDomains>(), databaseConnection));
            }
            builder.Services.AddSingleton<Auth0IdentityProvider>();
            builder.Services.AddSingleton<IInvitationAccountLookup, InvitationAccountLookup>();
            builder.Services.AddScoped<PrepareInvitationService>();
            builder.Services.AddScoped<RevokeInvitationService>();
            builder.Services.AddScoped<ResendInvitationService>();
            builder.Services.AddExceptionHandler<InvitationKeyExceptionHandler>();
        }
    }

    private static void AddEncryptionKeys(WebApplicationBuilder builder)
    {
        if (!Uri.TryCreate(Required(builder.Configuration, "Iam:KeyVaultUri"), UriKind.Absolute, out var vaultUri))
            throw new InvalidOperationException("Iam:KeyVaultUri must be a valid HTTPS origin.");

        var secretName = Required(builder.Configuration, "Iam:KeyVaultInvitationKeySecretName");
        var keys = KeyVaultInvitationEncryptionKeyProvider.Create(vaultUri, secretName, TimeProvider.System,
            builder.Configuration.GetValue<bool>("Iam:KeyVaultUseAzureCliCredential"), builder.Environment.IsDevelopment(),
            builder.Configuration["Iam:KeyVaultManagedIdentityClientId"]);
        builder.Services.AddSingleton<IInvitationEncryptionKeyProvider>(keys);
    }

    private static void AddVerificationServices(WebApplicationBuilder builder, string issuer)
    {
        if (!builder.Configuration.GetValue<bool>("Iam:ManagedVerificationEnabled"))
            return;

        if (!Uri.TryCreate(Required(builder.Configuration, "Iam:VerificationSpaOrigin"), UriKind.Absolute, out var origin))
            throw new InvalidOperationException("Iam:VerificationSpaOrigin must be a valid HTTPS origin.");
        builder.Services.AddSingleton(new VerificationHandoffSettings(issuer, origin));
        var emailSettings = new SendGridSettings(Required(builder.Configuration, "Iam:VerificationSendGridApiKey"),
            Required(builder.Configuration, "Iam:VerificationSenderEmail"),
            Required(builder.Configuration, "Iam:VerificationTemplateId"));
        builder.Services.AddSingleton<IVerificationDeliveryProvider>(new SendGridVerificationDeliveryProvider(emailSettings));
        var ticketSettings = new Auth0Settings(issuer, Required(builder.Configuration, "Iam:VerificationAuth0ClientId"),
            Required(builder.Configuration, "Iam:VerificationAuth0ClientSecret"), builder.Configuration["Iam:Auth0ManagementIssuer"]);
        builder.Services.AddSingleton<IVerificationTicketProvider>(_ => new Auth0IdentityProvider(ticketSettings));
        builder.Services.AddSingleton<IVerificationHandoffProtector, VerificationHandoffProtector>();
        builder.Services.AddScoped<VerificationHandoffService>();
    }

    private static void AddBearerAuthentication(WebApplicationBuilder builder, string issuer, string audience)
    {
        var authentication = builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme);
        authentication.AddJwtBearer(options =>
        {
            options.Authority = issuer;
            options.Audience = audience;
            options.RequireHttpsMetadata = true;
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuer,
                IssuerValidator = (value, _, _) => string.Equals(value, issuer, StringComparison.Ordinal)
                    ? value : throw new SecurityTokenInvalidIssuerException(),
                ValidateAudience = true,
                ValidAudience = audience,
                IgnoreTrailingSlashWhenValidatingAudience = false,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ClockSkew = TimeSpan.FromMinutes(1)
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var subjects = context.Principal?.FindAll("sub").ToArray() ?? [];
                    var issuers = context.Principal?.FindAll("iss").ToArray() ?? [];

                    if (subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0].Value) ||
                        Encoding.UTF8.GetByteCount(subjects[0].Value) > 512 || subjects[0].Value is "." or ".." ||
                        subjects[0].Value.Any(c => c is '/' or '\\' || char.IsControl(c)) ||
                        issuers.Length != 1 || !string.Equals(issuers[0].Value, issuer, StringComparison.Ordinal))
                    {
                        context.Fail("The bearer token identity is invalid.");
                        return;
                    }

                    var accessStore = context.HttpContext.RequestServices.GetRequiredService<IIdentityAccessStore>();
                    if (await accessStore.IsBlockedAsync(issuer, subjects[0].Value, context.HttpContext.RequestAborted))
                        context.Fail("The bearer token identity is blocked.");
                }
            };
        });
    }

    private static void AddIamRateLimiting(WebApplicationBuilder builder)
    {
        var anonymousLimit = Limit(builder.Configuration, "Iam:AnonymousPermitLimit", 10);
        var authenticatedLimit = Limit(builder.Configuration, "Iam:AuthenticatedPermitLimit", 20);
        var mutationAnonymousLimit = Limit(builder.Configuration, "Iam:MutationAnonymousPermitLimit", 10);
        var mutationAuthenticatedLimit = Limit(builder.Configuration, "Iam:MutationAuthenticatedPermitLimit", 20);
        if (builder.Configuration.GetValue("Iam:SharedRateLimitingEnabled", false))
        {
            byte[] key;
            try
            {
                key = Convert.FromBase64String(Required(builder.Configuration, "Iam:SharedRateLimitHashKey"));
            }
            catch (FormatException)
            {
                throw new InvalidOperationException("Iam:SharedRateLimitHashKey must be a base64-encoded 32-byte key.");
            }
            if (key.Length != 32)
                throw new InvalidOperationException("Iam:SharedRateLimitHashKey must be a base64-encoded 32-byte key.");
            builder.Services.AddSingleton(new SharedRateLimitSettings(key, anonymousLimit, authenticatedLimit,
                mutationAnonymousLimit, mutationAuthenticatedLimit,
                Limit(builder.Configuration, "Iam:SharedGlobalPermitLimit", 1000)));
        }
        builder.Services.AddRateLimiter(options =>
        {
            options.AddPolicy(OnboardingRateLimit, context =>
                CreateRateLimitPartition(context, OnboardingRateLimit, anonymousLimit, authenticatedLimit));
            options.AddPolicy(TenantMutationRateLimit, context =>
                CreateRateLimitPartition(context, TenantMutationRateLimit, mutationAnonymousLimit, mutationAuthenticatedLimit));
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                    type: "urn:identity:errors:rate-limited", title: "Too many requests")
                    .ExecuteAsync(context.HttpContext);
            };
        });
    }

    private static RateLimitPartition<string> CreateRateLimitPartition(HttpContext context, string policy, int anonymousLimit, int authenticatedLimit)
    {
        var subject = context.User.Identity?.IsAuthenticated == true ? context.User.FindFirst("sub")?.Value : null;
        var source = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var principal = subject is null ? "anonymous" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject)));

        return RateLimitPartition.GetFixedWindowLimiter($"{policy}:{source}:{principal}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = subject is null ? anonymousLimit : authenticatedLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }

    private static string Required(ConfigurationManager configuration, string key)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.IsNullOrWhiteSpace(configuration[key]) ? configuration[key]! :
        throw new InvalidOperationException($"{key} must be configured when IAM is enabled.");
    }

    private static int Limit(IConfiguration configuration, string key, int fallback)
    {
        var value = configuration.GetValue(key, fallback);

        return value is >= 1 and <= 10000 ? value : throw new InvalidOperationException($"{key} must be between 1 and 10000.");
    }
}
