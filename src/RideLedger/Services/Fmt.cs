using System.Globalization;

namespace RideLedger.Services;

public static class Fmt
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
    public static string Short(DateOnly d) => d.ToString("ddd d MMM", Inv);
    public static string Long(DateOnly d) => d.ToString("d MMM yyyy", Inv);
    public static string Money(decimal amount) => "₹" + amount.ToString("#,##0.##", Inv);
    public static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
    public static int Digits(string? s) => s?.Count(char.IsDigit) ?? 0;
}
