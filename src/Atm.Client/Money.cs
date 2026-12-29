using System.Globalization;

namespace Atm.Client;

public static class Money
{
    public static string Format(decimal amount) =>
        "$" + amount.ToString("N2", CultureInfo.InvariantCulture);
}
