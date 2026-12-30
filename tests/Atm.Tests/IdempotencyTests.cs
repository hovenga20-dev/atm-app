using Atm.Application;
using Atm.Infrastructure;

namespace Atm.Tests;

/// <summary>Idempotency against the real JSON repository: real lock, real file, real restarts.</summary>
public sealed class IdempotencyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "atm-idem-tests-" + Guid.NewGuid());
    private string FilePath => Path.Combine(_dir, "data.json");

    // A fresh repository and service over the same file, like a restarted server.
    private AtmService NewService() => new(new JsonAccountRepository(FilePath));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task SameKey_InParallel_HasExactlyOneEffect()
    {
        var service = NewService();
        var id = (await service.GetAccountsAsync())[0].Id;
        var key = Guid.NewGuid();

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => service.DepositAsync(id, 25m, key))));

        Assert.All(results, r => Assert.Equal(1025m, r.Balance));
        var saved = (await NewService().GetAccountsAsync()).Single(a => a.Id == id);
        Assert.Equal(1025m, saved.Balance);
        Assert.Single(saved.Transactions);
    }

    [Fact]
    public async Task SameTransferKey_InParallel_MovesMoneyOnce()
    {
        var service = NewService();
        var accounts = await service.GetAccountsAsync();
        var (from, to) = (accounts[0].Id, accounts[1].Id);
        var key = Guid.NewGuid();

        await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => service.TransferAsync(from, to, 300m, key))));

        var saved = await NewService().GetAccountsAsync();
        Assert.Equal(700m, saved.Single(a => a.Id == from).Balance);
        Assert.Equal(1300m, saved.Single(a => a.Id == to).Balance);
        Assert.Single(saved.Single(a => a.Id == from).Transactions);
        Assert.Single(saved.Single(a => a.Id == to).Transactions);
    }

    [Fact]
    public async Task SameKey_AfterRestart_StillReplays()
    {
        var id = (await NewService().GetAccountsAsync())[0].Id;
        var key = Guid.NewGuid();
        await NewService().DepositAsync(id, 25m, key);

        var afterRestart = await NewService().DepositAsync(id, 25m, key); // a new service, as after a restart

        Assert.Equal(1025m, afterRestart.Balance);
        var saved = (await NewService().GetAccountsAsync()).Single(a => a.Id == id);
        Assert.Single(saved.Transactions);
    }
}
