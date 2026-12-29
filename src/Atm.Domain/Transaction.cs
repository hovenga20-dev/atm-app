namespace Atm.Domain;

/// <summary>One immutable entry in an account's history.</summary>
public record Transaction(
    Guid Id,
    TransactionType Type,
    decimal Amount,
    DateTime TimestampUtc,
    decimal BalanceAfter,
    Guid? TransferId);
