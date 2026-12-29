using Atm.Domain;

namespace Atm.Application;

public interface IAccountRepository
{
    Task<IReadOnlyList<Account>> GetAllAsync();

    /// <summary>
    /// Runs <paramref name="operation"/> against the current accounts as one unit:
    /// no other operation runs meanwhile, and changes are saved only if it does not throw.
    /// </summary>
    Task<T> ExecuteAsync<T>(Func<IList<Account>, T> operation);
}
