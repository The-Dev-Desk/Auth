using Identity.Api.Http;
using Identity.Application.Features.Invitations.Secrets;
using Microsoft.AspNetCore.Diagnostics;

namespace Identity.Api.Middleware;

/// <summary>Converts invitation encryption-key failures into a retryable service-unavailable response.</summary>
/// <param name="logger">The logger used to record the sanitized key-retrieval failure.</param>
internal sealed class InvitationKeyExceptionHandler(ILogger<InvitationKeyExceptionHandler> logger) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not InvitationEncryptionKeyUnavailableException)
            return false;

        logger.LogWarning("Invitation encryption key retrieval failed.");
        context.Response.Headers.RetryAfter = "30";
        await ApiProblems.Create(503, "invitation-key-unavailable", "Invitation security temporarily unavailable").ExecuteAsync(context);
        return true;
    }
}
