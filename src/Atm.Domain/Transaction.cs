namespace Atm.Domain;

/// <summary>One immutable entry in an account's history.</summary>
/// <param name="IdempotencyKey">
/// The client's key for the request that created this entry, or null. Stored with the entry so that
/// the key and its effect are saved together. Optional and last, so older data files still load.
/// </param>
public record Transaction(
    Guid Id,
    TransactionType Type,
    decimal Amount,
    DateTime TimestampUtc,
    decimal BalanceAfter,
    Guid? TransferId,
    Guid? IdempotencyKey = null);
