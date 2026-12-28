namespace Decorex.Api.Domain.Entities;

// Persistent per-app UTC daily allowance; counts both finalized use and all unresolved attempts.
public sealed class CloudflareAiDailyBudget
{
    public DateOnly DayUtc { get; set; }
    public int ChargedNeurons { get; set; }
}

// No prompts, account identifiers, user IDs, provider token or response content enter this ledger.
public sealed class CloudflareAiBudgetReservation
{
    public Guid Id { get; set; }
    public DateOnly BudgetDayUtc { get; set; }
    public int ReservedNeurons { get; set; }
    public int? ActualNeurons { get; set; }
    public DateTimeOffset ReservedAtUtc { get; set; }
    public DateTimeOffset? SettledAtUtc { get; set; }
}
