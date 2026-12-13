namespace Identity.Application.Features.Organizations.TransferOwnership;

/// <summary>Defines validation for an ownership transfer reason.</summary>
public static class OwnershipTransferReasonRules
{
    /// <summary>Determines whether the requested transfer reason is valid.</summary>
    /// <param name="reason">The proposed transfer reason.</param>
    /// <returns>Whether the reason meets the validation rules.</returns>
    public static bool IsValid(string? reason) =>
        !string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= 1000 && !reason.Any(char.IsControl);
}
