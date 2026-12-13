namespace Identity.Application.Operations;

/// <summary>Contains audit storage and append-only safeguard measurements.</summary>
/// <param name="AppendOnlyTriggerActive">Whether the expected append-only trigger is active.</param>
/// <param name="AppendOnlyFunctionIntact">Whether the expected trigger function is intact.</param>
/// <param name="TotalBytes">The audit table's total storage size, when available.</param>
public sealed record AuditHealth(bool AppendOnlyTriggerActive, bool AppendOnlyFunctionIntact, long? TotalBytes)
{
    /// <summary>Gets whether audit health requires operator attention.</summary>
    public bool RequiresAttention => !AppendOnlyTriggerActive || !AppendOnlyFunctionIntact || TotalBytes is null;
}
