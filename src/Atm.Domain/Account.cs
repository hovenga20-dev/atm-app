using System.Text.Json.Serialization;

namespace Atm.Domain;

/// <summary>
/// A bank account. It owns its balance and history and is the only place the money rules live.
/// </summary>
public class Account
{
    public const decimal MaxAmount = 1_000_000m;

    private readonly List<Transaction> _transactions;

    public Account(Guid id, string name, decimal balance)
        : this(id, name, balance, []) { }

    // Used by System.Text.Json to rebuild an account from the data file.
    [JsonConstructor]
    public Account(Guid id, string name, decimal balance, IReadOnlyList<Transaction> transactions)
    {
        Id = id;
        Name = name;
        Balance = balance;
        ArgumentNullException.ThrowIfNull(transactions); // a hand-edited file may omit the history
        _transactions = transactions.ToList();
    }

    public Guid Id { get; }
    public string Name { get; }
    public decimal Balance { get; private set; }
    public IReadOnlyList<Transaction> Transactions => _transactions;

    /// <param name="transferId">Set when this is one leg of a transfer; records it as TransferIn.</param>
    public void Deposit(decimal amount, Guid? transferId = null, Guid? idempotencyKey = null)
    {
        ValidateAmount(amount);
        Balance += amount;
        Record(transferId is null ? TransactionType.Deposit : TransactionType.TransferIn, amount, transferId, idempotencyKey);
    }

    /// <param name="transferId">Set when this is one leg of a transfer; records it as TransferOut.</param>
    public void Withdraw(decimal amount, Guid? transferId = null, Guid? idempotencyKey = null)
    {
        ValidateAmount(amount);
        if (amount > Balance)
            throw new InsufficientFundsException(Balance, amount);

        Balance -= amount;
        Record(transferId is null ? TransactionType.Withdrawal : TransactionType.TransferOut, amount, transferId, idempotencyKey);
    }

    private static void ValidateAmount(decimal amount)
    {
        if (amount <= 0 || amount > MaxAmount || decimal.Round(amount, 2) != amount)
            throw new InvalidAmountException(amount);
    }

    private void Record(TransactionType type, decimal amount, Guid? transferId, Guid? idempotencyKey) =>
        _transactions.Add(new Transaction(Guid.NewGuid(), type, amount, DateTime.UtcNow, Balance, transferId, idempotencyKey));
}
