using System.Security.Cryptography;
using Identity.Application.Features.Invitations.Secrets;

namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Processes leased invitation delivery attempts.</summary>
public sealed class InvitationDeliveryProcessor
{
    private readonly IInvitationDeliveryStore store;
    private readonly IInvitationSecretProtector protector;
    private readonly IInvitationEmailProvider email;
    private readonly Uri acceptanceUri;
    private readonly int maxAttempts;

    /// <summary>Initializes an invitation delivery processor.</summary>
    /// <param name="store">The delivery work store.</param>
    /// <param name="protector">The invitation secret protector.</param>
    /// <param name="email">The invitation email provider.</param>
    /// <param name="acceptanceUri">The trusted HTTPS acceptance URL.</param>
    /// <param name="maxAttempts">The maximum number of delivery attempts.</param>
    public InvitationDeliveryProcessor(IInvitationDeliveryStore store, IInvitationSecretProtector protector,
        IInvitationEmailProvider email, Uri acceptanceUri, int maxAttempts)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(email);
        ValidateAcceptanceUri(acceptanceUri);

        if (maxAttempts is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        }

        this.store = store;
        this.protector = protector;
        this.email = email;
        this.acceptanceUri = acceptanceUri;
        this.maxAttempts = maxAttempts;
    }

    /// <summary>Validates an invitation acceptance URL.</summary>
    /// <param name="acceptanceUri">The URL to validate.</param>
    /// <exception cref="ArgumentException">The URL is not an allowed HTTPS acceptance URL.</exception>
    public static void ValidateAcceptanceUri(Uri acceptanceUri)
    {
        ArgumentNullException.ThrowIfNull(acceptanceUri);

        if (!acceptanceUri.IsAbsoluteUri || acceptanceUri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(acceptanceUri.UserInfo) || !string.IsNullOrEmpty(acceptanceUri.Query) ||
            !string.IsNullOrEmpty(acceptanceUri.Fragment) || acceptanceUri.AbsoluteUri.Length > 1900)
        {
            throw new ArgumentException("The invitation acceptance URL must be an HTTPS URL without user information, query, or fragment.", nameof(acceptanceUri));
        }
    }

    /// <summary>Processes an invitation delivery while the supplied lease remains valid.</summary>
    /// <param name="lease">The claimed delivery lease.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The delivery attempt outcome.</returns>
    public async Task<InvitationDeliveryOutcome> ProcessAsync(LeasedInvitationDelivery lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);

        var content = await store.ReadAsync(lease, cancellationToken);

        if (content is null)
        {
            return InvitationDeliveryOutcome.LeaseLost;
        }

        byte[]? token = null;

        try
        {
            token = await protector.UnprotectAsync(lease.OrganizationId, lease.InvitationId, lease.MessageId, content.Secret, cancellationToken);

            var currentContent = await store.ReadAsync(lease, cancellationToken);
            if (currentContent is null)
            {
                return InvitationDeliveryOutcome.LeaseLost;
            }

            var link = new UriBuilder(acceptanceUri) { Fragment = InvitationToken.Encode(lease.InvitationId, token) }.Uri;
            await email.SendAsync(currentContent.RecipientEmail, currentContent.OrganizationName, link, cancellationToken);

            return await store.CompleteAsync(lease, cancellationToken) ? InvitationDeliveryOutcome.Sent : InvitationDeliveryOutcome.LeaseLostAfterSend;
        }
        catch (InvitationEmailException exception)
        {
            return await RetryAsync(lease, !exception.Retryable, "email_failure", cancellationToken);
        }
        catch (InvitationEncryptionKeyUnavailableException)
        {
            return await RetryAsync(lease, false, "key_unavailable", cancellationToken);
        }
        catch (CryptographicException)
        {
            return await RetryAsync(lease, true, "secret_invalid", cancellationToken);
        }
        finally
        {
            if (token is not null)
            {
                CryptographicOperations.ZeroMemory(token);
            }
        }
    }

    private async Task<InvitationDeliveryOutcome> RetryAsync(LeasedInvitationDelivery lease, bool permanent, string code, CancellationToken cancellationToken)
    {
        var delay = DeliveryRetryBackoff.Calculate(lease.Attempts, Random.Shared.NextDouble());

        return await store.RetryAsync(lease, maxAttempts, delay, permanent, code, cancellationToken) switch
        {
            InvitationDeliveryRetryResult.Scheduled => InvitationDeliveryOutcome.RetryScheduled,
            InvitationDeliveryRetryResult.DeadLettered => InvitationDeliveryOutcome.DeadLettered,
            InvitationDeliveryRetryResult.LeaseLost => InvitationDeliveryOutcome.LeaseLost,
            _ => throw new InvalidOperationException("The delivery store returned an unexpected retry result.")
        };
    }
}
