using Atm.Contracts;
using Atm.Domain;

namespace Atm.Api;

public static class Mappings
{
    public static AccountDto ToDto(this Account a) => new(a.Id, a.Name, a.Balance);

    public static TransactionDto ToDto(this Transaction t) =>
        new(t.Id, t.Type.ToString(), t.Amount, t.TimestampUtc, t.BalanceAfter, t.TransferId);
}
