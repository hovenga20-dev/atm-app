using Atm.Domain;

namespace Atm.Application;

/// <summary>The ATM use cases. Orchestrates accounts; the money rules stay in <see cref="Account"/>.</summary>
public class AtmService(IAccountRepository repository)
{
    public Task<IReadOnlyList<Account>> GetAccountsAsync() => repository.GetAllAsync();

    /// <summary>Transactions of one account, newest first.</summary>
    public async Task<IReadOnlyList<Transaction>> GetHistoryAsync(Guid accountId)
    {
        // A read: uses GetAllAsync, not ExecuteAsync, so it never rewrites the data file.
        var accounts = await repository.GetAllAsync();
        return Find(accounts, accountId).Transactions.Reverse().ToList();
    }

    public Task<Account> DepositAsync(Guid accountId, decimal amount) =>
        repository.ExecuteAsync(accounts =>
        {
            var account = Find(accounts, accountId);
            account.Deposit(amount);
            return account;
        });

    public Task<Account> WithdrawAsync(Guid accountId, decimal amount) =>
        repository.ExecuteAsync(accounts =>
        {
            var account = Find(accounts, accountId);
            account.Withdraw(amount);
            return account;
        });

    public Task TransferAsync(Guid fromId, Guid toId, decimal amount) =>
        repository.ExecuteAsync(accounts =>
        {
            if (fromId == toId)
                throw new SameAccountTransferException();

            // Look up both accounts before touching either, so a bad id changes nothing.
            var from = Find(accounts, fromId);
            var to = Find(accounts, toId);

            var transferId = Guid.NewGuid();
            from.Withdraw(amount, transferId); // validates amount and funds
            to.Deposit(amount, transferId);    // cannot fail: same, already-validated amount
            return true;
        });

    private static Account Find(IEnumerable<Account> accounts, Guid id) =>
        accounts.FirstOrDefault(a => a.Id == id) ?? throw new AccountNotFoundException(id);
}
