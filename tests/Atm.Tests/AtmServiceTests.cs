using Atm.Application;
using Atm.Domain;

namespace Atm.Tests;

public class AtmServiceTests
{
    // In-memory stand-in for the JSON repository: same contract, no file.
    private sealed class FakeRepository(List<Account> accounts) : IAccountRepository
    {
        public int ExecuteCalls { get; private set; }

        public Task<T> ExecuteAsync<T>(Func<IList<Account>, T> operation)
        {
            ExecuteCalls++;
            return Task.FromResult(operation(accounts));
        }

        public Task<IReadOnlyList<Account>> GetAllAsync() =>
            Task.FromResult<IReadOnlyList<Account>>(accounts.ToList());
    }

    private readonly Account _checking = new(Guid.NewGuid(), "Checking", 100m);
    private readonly Account _savings = new(Guid.NewGuid(), "Savings", 50m);
    private readonly FakeRepository _repository;
    private readonly AtmService _service;

    public AtmServiceTests()
    {
        _repository = new FakeRepository([_checking, _savings]);
        _service = new AtmService(_repository);
    }

    [Fact]
    public async Task GetHistory_IsReadOnly_DoesNotUseTheWritePath()
    {
        await _service.GetHistoryAsync(_checking.Id);

        Assert.Equal(0, _repository.ExecuteCalls);
    }

    [Fact]
    public async Task Deposit_ReturnsAccountWithNewBalance()
    {
        var result = await _service.DepositAsync(_checking.Id, 25m, Guid.NewGuid());

        Assert.Equal(125m, result.Balance);
    }

    [Fact]
    public async Task Withdraw_ReturnsAccountWithNewBalance()
    {
        var result = await _service.WithdrawAsync(_checking.Id, 30m, Guid.NewGuid());

        Assert.Equal(70m, result.Balance);
    }

    [Fact]
    public async Task Transfer_MovesMoney_AndWritesTwoLinkedRecords()
    {
        await _service.TransferAsync(_checking.Id, _savings.Id, 40m, Guid.NewGuid());

        Assert.Equal(60m, _checking.Balance);
        Assert.Equal(90m, _savings.Balance);
        var out_ = Assert.Single(_checking.Transactions);
        var in_ = Assert.Single(_savings.Transactions);
        Assert.Equal(TransactionType.TransferOut, out_.Type);
        Assert.Equal(TransactionType.TransferIn, in_.Type);
        Assert.NotNull(out_.TransferId);
        Assert.Equal(out_.TransferId, in_.TransferId);
    }

    [Fact]
    public async Task Transfer_ToSameAccount_Throws_SameAccountTransfer()
    {
        await Assert.ThrowsAsync<SameAccountTransferException>(
            () => _service.TransferAsync(_checking.Id, _checking.Id, 10m, Guid.NewGuid()));
    }

    [Fact]
    public async Task Transfer_InsufficientFunds_ChangesNothing()
    {
        await Assert.ThrowsAsync<InsufficientFundsException>(
            () => _service.TransferAsync(_checking.Id, _savings.Id, 500m, Guid.NewGuid()));

        Assert.Equal(100m, _checking.Balance);
        Assert.Equal(50m, _savings.Balance);
        Assert.Empty(_checking.Transactions);
        Assert.Empty(_savings.Transactions);
    }

    [Fact]
    public async Task Transfer_UnknownDestination_Throws_AndLeavesSourceUntouched()
    {
        await Assert.ThrowsAsync<AccountNotFoundException>(
            () => _service.TransferAsync(_checking.Id, Guid.NewGuid(), 10m, Guid.NewGuid()));

        Assert.Equal(100m, _checking.Balance);
        Assert.Empty(_checking.Transactions);
    }

    [Fact]
    public async Task UnknownAccount_Throws_AccountNotFound()
    {
        var unknown = Guid.NewGuid();

        await Assert.ThrowsAsync<AccountNotFoundException>(() => _service.DepositAsync(unknown, 10m, Guid.NewGuid()));
        await Assert.ThrowsAsync<AccountNotFoundException>(() => _service.WithdrawAsync(unknown, 10m, Guid.NewGuid()));
        await Assert.ThrowsAsync<AccountNotFoundException>(() => _service.GetHistoryAsync(unknown));
    }

    // ---- Idempotency: the same key must not be applied twice ----

    [Fact]
    public async Task Deposit_SameKeyTwice_AppliesOnce_AndReturnsAccount()
    {
        var key = Guid.NewGuid();
        await _service.DepositAsync(_checking.Id, 25m, key);

        var replay = await _service.DepositAsync(_checking.Id, 25m, key);

        Assert.Equal(125m, replay.Balance);
        Assert.Single(_checking.Transactions);
    }

    [Fact]
    public async Task Deposit_DifferentKeys_AppliesTwice()
    {
        await _service.DepositAsync(_checking.Id, 25m, Guid.NewGuid());
        await _service.DepositAsync(_checking.Id, 25m, Guid.NewGuid());

        Assert.Equal(150m, _checking.Balance);
        Assert.Equal(2, _checking.Transactions.Count);
    }

    [Fact]
    public async Task Withdraw_SameKeyTwice_AppliesOnce()
    {
        var key = Guid.NewGuid();
        await _service.WithdrawAsync(_checking.Id, 30m, key);

        var replay = await _service.WithdrawAsync(_checking.Id, 30m, key);

        Assert.Equal(70m, replay.Balance);
        Assert.Single(_checking.Transactions);
    }

    [Fact]
    public async Task Transfer_SameKeyTwice_WritesOnePairOfRecords()
    {
        var key = Guid.NewGuid();
        await _service.TransferAsync(_checking.Id, _savings.Id, 40m, key);

        await _service.TransferAsync(_checking.Id, _savings.Id, 40m, key);

        Assert.Equal(60m, _checking.Balance);
        Assert.Equal(90m, _savings.Balance);
        Assert.Single(_checking.Transactions);
        Assert.Single(_savings.Transactions);
    }

    [Fact]
    public async Task SameKey_DifferentAmount_Throws_Conflict_AndChangesNothing()
    {
        var key = Guid.NewGuid();
        await _service.DepositAsync(_checking.Id, 25m, key);

        await Assert.ThrowsAsync<IdempotencyKeyConflictException>(
            () => _service.DepositAsync(_checking.Id, 30m, key));

        Assert.Equal(125m, _checking.Balance);
        Assert.Single(_checking.Transactions);
    }

    [Fact]
    public async Task SameKey_DifferentOperation_Throws_Conflict()
    {
        var key = Guid.NewGuid();
        await _service.DepositAsync(_checking.Id, 25m, key);

        await Assert.ThrowsAsync<IdempotencyKeyConflictException>(
            () => _service.WithdrawAsync(_checking.Id, 25m, key));

        Assert.Equal(125m, _checking.Balance);
    }

    [Fact]
    public async Task SameKey_DifferentAccount_Throws_Conflict()
    {
        var key = Guid.NewGuid();
        await _service.DepositAsync(_checking.Id, 25m, key);

        await Assert.ThrowsAsync<IdempotencyKeyConflictException>(
            () => _service.DepositAsync(_savings.Id, 25m, key));

        Assert.Equal(50m, _savings.Balance);
    }

    [Fact]
    public async Task Transfer_SameKeyDifferentAmount_Throws_Conflict()
    {
        var key = Guid.NewGuid();
        await _service.TransferAsync(_checking.Id, _savings.Id, 40m, key);

        await Assert.ThrowsAsync<IdempotencyKeyConflictException>(
            () => _service.TransferAsync(_checking.Id, _savings.Id, 41m, key));

        Assert.Equal(60m, _checking.Balance);
        Assert.Equal(90m, _savings.Balance);
    }

    [Fact]
    public async Task FailedFirstAttempt_DoesNotConsumeTheKey()
    {
        var key = Guid.NewGuid();
        await Assert.ThrowsAsync<InsufficientFundsException>(
            () => _service.WithdrawAsync(_checking.Id, 500m, key));
        await _service.DepositAsync(_checking.Id, 500m, Guid.NewGuid());

        var retry = await _service.WithdrawAsync(_checking.Id, 500m, key);

        Assert.Equal(100m, retry.Balance); // 100 + 500 - 500
    }

    [Fact]
    public async Task History_IsNewestFirst()
    {
        await _service.DepositAsync(_checking.Id, 10m, Guid.NewGuid());
        await _service.WithdrawAsync(_checking.Id, 5m, Guid.NewGuid());

        var history = await _service.GetHistoryAsync(_checking.Id);

        Assert.Equal([TransactionType.Withdrawal, TransactionType.Deposit], history.Select(t => t.Type));
    }
}
