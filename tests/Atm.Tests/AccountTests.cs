using Atm.Domain;

namespace Atm.Tests;

public class AccountTests
{
    private static Account NewAccount(decimal balance = 100m) =>
        new(Guid.NewGuid(), "Checking", balance);

    public static TheoryData<decimal> InvalidAmounts => new() { 0m, -5m, 10.005m };

    [Fact]
    public void Deposit_IncreasesBalance_AndRecordsTransaction()
    {
        var account = NewAccount(100m);

        account.Deposit(25.50m);

        Assert.Equal(125.50m, account.Balance);
        var tx = Assert.Single(account.Transactions);
        Assert.Equal(TransactionType.Deposit, tx.Type);
        Assert.Equal(25.50m, tx.Amount);
        Assert.Equal(125.50m, tx.BalanceAfter);
        Assert.Null(tx.TransferId);
    }

    [Fact]
    public void Withdraw_DecreasesBalance_AndRecordsTransaction()
    {
        var account = NewAccount(100m);

        account.Withdraw(40m);

        Assert.Equal(60m, account.Balance);
        var tx = Assert.Single(account.Transactions);
        Assert.Equal(TransactionType.Withdrawal, tx.Type);
        Assert.Equal(60m, tx.BalanceAfter);
    }

    [Fact]
    public void Withdraw_ExactBalance_LeavesZero()
    {
        var account = NewAccount(100m);

        account.Withdraw(100m);

        Assert.Equal(0m, account.Balance);
    }

    [Fact]
    public void Withdraw_OneCentOverBalance_Throws_InsufficientFunds()
    {
        var account = NewAccount(100m);

        Assert.Throws<InsufficientFundsException>(() => account.Withdraw(100.01m));
    }

    [Theory]
    [MemberData(nameof(InvalidAmounts))]
    public void Deposit_InvalidAmount_Throws_InvalidAmount(decimal amount)
    {
        Assert.Throws<InvalidAmountException>(() => NewAccount().Deposit(amount));
    }

    [Theory]
    [MemberData(nameof(InvalidAmounts))]
    public void Withdraw_InvalidAmount_Throws_InvalidAmount(decimal amount)
    {
        Assert.Throws<InvalidAmountException>(() => NewAccount().Withdraw(amount));
    }

    [Fact]
    public void Deposit_WithKey_RecordsKeyOnTransaction()
    {
        var account = NewAccount(0m);
        var key = Guid.NewGuid();

        account.Deposit(10m, idempotencyKey: key);

        Assert.Equal(key, Assert.Single(account.Transactions).IdempotencyKey);
    }

    [Fact]
    public void Withdraw_WithKey_RecordsKeyOnTransaction()
    {
        var account = NewAccount(50m);
        var key = Guid.NewGuid();

        account.Withdraw(10m, idempotencyKey: key);

        Assert.Equal(key, Assert.Single(account.Transactions).IdempotencyKey);
    }

    [Fact]
    public void Deposit_WithoutKey_RecordsNoKey()
    {
        var account = NewAccount(0m);

        account.Deposit(10m);

        Assert.Null(Assert.Single(account.Transactions).IdempotencyKey);
    }

    [Fact]
    public void Deposit_AboveMaximum_Throws_InvalidAmount()
    {
        Assert.Throws<InvalidAmountException>(() => NewAccount().Deposit(Account.MaxAmount + 0.01m));
    }

    [Fact]
    public void Deposit_ExactlyMaximum_IsAllowed()
    {
        var account = NewAccount(0m);

        account.Deposit(Account.MaxAmount);

        Assert.Equal(1_000_000m, account.Balance);
    }

    [Fact]
    public void Withdraw_AboveMaximum_Throws_InvalidAmount()
    {
        Assert.Throws<InvalidAmountException>(() => NewAccount(5_000_000m).Withdraw(Account.MaxAmount + 0.01m));
    }

    [Fact]
    public void Withdraw_Failure_LeavesBalanceAndHistoryUnchanged()
    {
        var account = NewAccount(100m);

        Assert.Throws<InsufficientFundsException>(() => account.Withdraw(500m));

        Assert.Equal(100m, account.Balance);
        Assert.Empty(account.Transactions);
    }

    [Fact]
    public void Deposit_WithTransferId_RecordsTransferIn_WithThatId()
    {
        var account = NewAccount(0m);
        var transferId = Guid.NewGuid();

        account.Deposit(10m, transferId);

        var tx = Assert.Single(account.Transactions);
        Assert.Equal(TransactionType.TransferIn, tx.Type);
        Assert.Equal(transferId, tx.TransferId);
    }

    [Fact]
    public void Withdraw_WithTransferId_RecordsTransferOut_WithThatId()
    {
        var account = NewAccount(50m);
        var transferId = Guid.NewGuid();

        account.Withdraw(10m, transferId);

        var tx = Assert.Single(account.Transactions);
        Assert.Equal(TransactionType.TransferOut, tx.Type);
        Assert.Equal(transferId, tx.TransferId);
    }
}
