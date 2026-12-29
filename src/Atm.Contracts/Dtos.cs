namespace Atm.Contracts;

// The shapes that cross the HTTP boundary, shared by the API and the Blazor client.

public record AccountDto(Guid Id, string Name, decimal Balance);

public record TransactionDto(
    Guid Id,
    string Type,
    decimal Amount,
    DateTime TimestampUtc,
    decimal BalanceAfter,
    Guid? TransferId);

public record AmountRequest(decimal Amount);

public record TransferRequest(Guid FromAccountId, Guid ToAccountId, decimal Amount);
