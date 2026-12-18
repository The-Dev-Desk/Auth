using System.Data.Common;
using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Api.Security;
using Identity.Application.Features.Users.Current;
using Identity.Application.Features.Users.Deletion;
using Identity.Auth0;
using Identity.Contracts.V1.Users;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Identity.Api.Features.Users;

/// <summary>Provides an opt-in mapping for guarded local-development account deletion.</summary>
public static class DevelopmentAccountDeletionEndpoints
{
    /// <summary>Maps the route only if the Development guard is active and the deletion queue is registered.</summary>
    /// <param name="app">The configured API host.</param>
    /// <returns>Whether the route was mapped; pass this value to the capabilities mapping.</returns>
    public static bool MapDevelopmentAccountDeletion(this WebApplication app)
    {
        var gate = app.Services.GetService<IDevelopmentAccountDeletionGate>();
        if (!app.Environment.IsDevelopment() || gate is null || !gate.IsGuardActive || gate.RevocationToken.IsCancellationRequested ||
            app.Services.GetService<IServiceProviderIsService>()?.IsService(typeof(IDevelopmentAccountDeletionQueue)) != true)
            return false;

        app.MapDelete("/v1/me", DeleteAsync)
            .WithSummary("Request deletion of the current account")
            .WithDescription("Queues local-development deletion after recent strong authentication; organization owners must transfer ownership first.")
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.TenantMutationRateLimit)
            .Produces<AccountDeletionPendingResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(409).ProducesProblem(429).ProducesProblem(503);
        return true;
    }

    /// <summary>Checks whether the development deletion guard and retry worker are active.</summary>
    /// <param name="gate">The configured deletion gate, if present.</param>
    /// <returns>Whether deletion requests are currently available.</returns>
    internal static bool Available(IDevelopmentAccountDeletionGate? gate) =>
        gate is not null && gate.IsGuardActive && gate.IsRetryWorkerActive && !gate.RevocationToken.IsCancellationRequested;

    private static async Task<IResult> DeleteAsync(HttpContext context, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var gate = context.RequestServices.GetService<IDevelopmentAccountDeletionGate>();
        if (!Available(gate))
            return Unavailable();
        if (!context.RequestServices.GetRequiredService<Auth0StepUpEvidence>().HasRecentStrongAuthentication(context.User))
            return TenantMfa.Required();

        var issuer = context.User.FindFirst("iss")!.Value;
        var subject = context.User.FindFirst("sub")!.Value;
        try
        {
            var user = await context.RequestServices.GetRequiredService<ICurrentUserStore>()
                .FindAsync(issuer, subject, cancellationToken);
            if (user is null)
                return Results.Problem(statusCode: 404, type: "urn:identity:errors:user-inaccessible", title: "User not found");
            var queue = context.RequestServices.GetRequiredService<IDevelopmentAccountDeletionQueue>();
            var result = await queue.EnqueueAsync(user.Id, issuer, subject, TenantHttp.Correlation(context), cancellationToken);
            if (!Available(gate))
                return Unavailable();
            return result switch
            {
                AccountDeletionPreparationStatus.Ready => Results.Json(new AccountDeletionPendingResponse("pending"),
                    statusCode: StatusCodes.Status202Accepted),
                AccountDeletionPreparationStatus.OwnershipTransferRequired => Results.Problem(statusCode: 409,
                    type: "urn:identity:errors:ownership-transfer-required", title: "Transfer organization ownership before deleting the account"),
                AccountDeletionPreparationStatus.Inaccessible => Results.Problem(statusCode: 404,
                    type: "urn:identity:errors:user-inaccessible", title: "User not found"),
                _ => throw new InvalidOperationException("Unknown account deletion preparation result.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbException)
        {
            return Failed(context);
        }
        catch (IOException)
        {
            return Failed(context);
        }
        catch (InvalidDataException)
        {
            return Failed(context);
        }
        catch (UnauthorizedAccessException)
        {
            return Failed(context);
        }
        catch (InvalidOperationException)
        {
            return Failed(context);
        }
        catch (OperationCanceledException)
        {
            return Failed(context);
        }
    }

    private static IResult Failed(HttpContext context)
    {
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Identity.Api.AccountDeletion")
            .LogError("Account deletion could not be completed; the request may require reconciliation.");
        return Unavailable();
    }

    private static IResult Unavailable() => Results.Problem(statusCode: 503,
        type: "urn:identity:errors:account-deletion-unavailable", title: "Account deletion is unavailable");
}
