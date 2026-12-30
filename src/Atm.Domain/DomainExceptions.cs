namespace Atm.Domain;

/// <summary>Base for every business-rule violation; the API maps these to HTTP errors.</summary>
public abstract class DomainException(string message) : Exception(message);

public sealed class InvalidAmountException(decimal amount)
    : DomainException($"Amount {amount} is invalid: it must be greater than 0, at most 1,000,000.00, and have at most 2 decimal places.");

public sealed class InsufficientFundsException(decimal balance, decimal amount)
    : DomainException($"Insufficient funds: balance is {balance:0.00}, requested {amount:0.00}.");

public sealed class AccountNotFoundException(Guid id)
    : DomainException($"Account {id} was not found.");

public sealed class SameAccountTransferException()
    : DomainException("Source and destination accounts must be different.");

public sealed class IdempotencyKeyConflictException(Guid key)
    : DomainException($"The Idempotency-Key {key} was already used for a different request.");
