using Atm.Domain;
using Atm.Infrastructure;

namespace Atm.Tests;

public sealed class JsonAccountRepositoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "atm-tests-" + Guid.NewGuid());
    private string FilePath => Path.Combine(_dir, "data.json");

    private JsonAccountRepository NewRepository() => new(FilePath);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task MissingFile_SeedsTwoAccounts_WithStableIds()
    {
        var repo = NewRepository();

        var first = await repo.GetAllAsync();
        var second = await NewRepository().GetAllAsync(); // fresh instance, reads the saved file

        Assert.Equal(["Checking", "Savings"], first.Select(a => a.Name));
        Assert.All(first, a => Assert.Equal(1000m, a.Balance));
        Assert.Equal(first.Select(a => a.Id), second.Select(a => a.Id));
    }

    [Fact]
    public async Task SaveThenReload_RoundTripsBalancesAndTransactions()
    {
        var repo = NewRepository();
        var id = (await repo.GetAllAsync())[0].Id;
        await repo.ExecuteAsync(accounts =>
        {
            accounts.Single(a => a.Id == id).Deposit(50.25m);
            return 0;
        });

        var reloaded = (await NewRepository().GetAllAsync()).Single(a => a.Id == id);

        Assert.Equal(1050.25m, reloaded.Balance);
        var tx = Assert.Single(reloaded.Transactions);
        Assert.Equal(TransactionType.Deposit, tx.Type);
        Assert.Equal(50.25m, tx.Amount);
        Assert.Equal(1050.25m, tx.BalanceAfter);
    }

    [Fact]
    public async Task Key_SurvivesSaveAndReload()
    {
        var repo = NewRepository();
        var id = (await repo.GetAllAsync())[0].Id;
        var key = Guid.NewGuid();
        await repo.ExecuteAsync(accounts =>
        {
            accounts.Single(a => a.Id == id).Deposit(5m, idempotencyKey: key);
            return 0;
        });

        var reloaded = (await NewRepository().GetAllAsync()).Single(a => a.Id == id);

        Assert.Equal(key, Assert.Single(reloaded.Transactions).IdempotencyKey);
    }

    [Fact]
    public async Task OldFileWithoutKeyField_StillLoads()
    {
        // A data file written before idempotency keys existed: no IdempotencyKey property at all.
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(FilePath, """
            [
              {"Id":"11111111-1111-1111-1111-111111111111","Name":"Checking","Balance":1050,
               "Transactions":[{"Id":"22222222-2222-2222-2222-222222222222","Type":"Deposit","Amount":50,
                                "TimestampUtc":"2026-12-01T10:00:00Z","BalanceAfter":1050,"TransferId":null}]},
              {"Id":"33333333-3333-3333-3333-333333333333","Name":"Savings","Balance":1000,"Transactions":[]}
            ]
            """);

        var checking = (await NewRepository().GetAllAsync()).Single(a => a.Name == "Checking");

        Assert.Equal(1050m, checking.Balance);
        Assert.Null(Assert.Single(checking.Transactions).IdempotencyKey);
    }

    [Fact]
    public async Task ThrowingOperation_DoesNotPersistChanges()
    {
        var repo = NewRepository();
        var id = (await repo.GetAllAsync())[0].Id;

        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.ExecuteAsync<int>(accounts =>
        {
            accounts.Single(a => a.Id == id).Deposit(500m); // mutate...
            throw new InvalidOperationException();          // ...then fail
        }));

        var reloaded = (await NewRepository().GetAllAsync()).Single(a => a.Id == id);
        Assert.Equal(1000m, reloaded.Balance);
        Assert.Empty(reloaded.Transactions);
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("[]")]                                                          // no accounts at all
    [InlineData("""[{"id":"11111111-1111-1111-1111-111111111111","name":"A","balance":1}]""")] // one account, no transactions property
    public async Task CorruptFile_Throws_ClearError_AndDoesNotOverwriteIt(string content)
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(FilePath, content);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => NewRepository().GetAllAsync());

        Assert.Contains(FilePath, ex.Message);
        Assert.Equal(content, await File.ReadAllTextAsync(FilePath)); // never silently replaced
    }

    [Fact]
    public async Task ConcurrentWithdrawals_ExceedingBalance_OnlyOneSucceeds()
    {
        var repo = NewRepository();
        var id = (await repo.GetAllAsync())[0].Id;

        async Task<bool> TryWithdraw600()
        {
            try
            {
                await repo.ExecuteAsync(accounts =>
                {
                    accounts.Single(a => a.Id == id).Withdraw(600m);
                    return 0;
                });
                return true;
            }
            catch (InsufficientFundsException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(TryWithdraw600)));

        Assert.Equal(1, results.Count(r => r));
        var reloaded = (await NewRepository().GetAllAsync()).Single(a => a.Id == id);
        Assert.Equal(400m, reloaded.Balance);
        Assert.Single(reloaded.Transactions);
    }
}
