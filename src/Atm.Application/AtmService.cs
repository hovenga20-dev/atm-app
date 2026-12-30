using Atm.Domain;

namespace Atm.Application;

/// <summary>The ATM use cases. Orchestrates accounts; the money rules stay in <see cref="Account"/>.</summary>
/// <remarks>
/// Every money operation takes an idempotency key. If a transaction with that key already exists, the
/// request is a repeat: nothing is applied again and the current state is returned. A repeat that does
/// not match the original (different operation, account or amount) is a client bug and is rejected.
/// The check runs inside the same atomic <c>ExecuteAsync</c> as the change, so concurrent repeats are safe.
/// </remarks>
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

    public Task<Account> DepositAsync(Guid accountId, decimal amount, Guid idempotencyKey) =>
        repository.ExecuteAsync(accounts =>
            ApplyOnce(accounts, accountId, amount, idempotencyKey, TransactionType.Deposit,
                account => account.Deposit(amount, idempotencyKey: idempotencyKey)));

    public Task<Account> WithdrawAsync(Guid accountId, decimal amount, Guid idempotencyKey) =>
        repository.ExecuteAsync(accounts =>
            ApplyOnce(accounts, accountId, amount, idempotencyKey, TransactionType.Withdrawal,
                account => account.Withdraw(amount, idempotencyKey: idempotencyKey)));

    public Task TransferAsync(Guid fromId, Guid toId, decimal amount, Guid idempotencyKey) =>
        repository.ExecuteAsync(accounts =>
        {
            if (fromId == toId)
                throw new SameAccountTransferException();

            // Look up both accounts before touching either, so a bad id changes nothing.
            var from = Find(accounts, fromId);
            var to = Find(accounts, toId);

            if (FindByKey(accounts, idempotencyKey) is { } match)
            {
                // The key is stored on the TransferOut record of the source account.
                var sameTransfer = match.Account.Id == fromId
                    && match.Transaction.Type == TransactionType.TransferOut
                    && match.Transaction.Amount == amount
                    && to.Transactions.Any(t => t.Type == TransactionType.TransferIn
                                                && t.TransferId == match.Transaction.TransferId);
                return sameTransfer ? true : throw new IdempotencyKeyConflictException(idempotencyKey);
            }

            var transferId = Guid.NewGuid();
            from.Withdraw(amount, transferId, idempotencyKey); // validates amount and funds
            to.Deposit(amount, transferId);                    // cannot fail: same, already-validated amount
            return true;
        });

    // Applies a single-account operation unless its key was already used; a repeat returns the account as is.
    private static Account ApplyOnce(
        IList<Account> accounts, Guid accountId, decimal amount, Guid key,
        TransactionType type, Action<Account> apply)
    {
        var account = Find(accounts, accountId);

        if (FindByKey(accounts, key) is { } match)
        {
            var sameRequest = match.Account.Id == accountId
                && match.Transaction.Type == type
                && match.Transaction.Amount == amount;
            return sameRequest ? account : throw new IdempotencyKeyConflictException(key);
        }

        apply(account);
        return account;
    }

    private sealed record KeyMatch(Account Account, Transaction Transaction);

    private static KeyMatch? FindByKey(IEnumerable<Account> accounts, Guid key) =>
        accounts
            .SelectMany(a => a.Transactions.Select(t => new KeyMatch(a, t)))
            .FirstOrDefault(m => m.Transaction.IdempotencyKey == key);

    private static Account Find(IEnumerable<Account> accounts, Guid id) =>
        accounts.FirstOrDefault(a => a.Id == id) ?? throw new AccountNotFoundException(id);
}
