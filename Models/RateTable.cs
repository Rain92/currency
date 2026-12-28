namespace CurrencyConverter.Models;

/// <summary>
/// One set of rates, all against <see cref="Base"/>. Rates for any other home currency are derived
/// from it.
///
/// Asking the feed for the home currency's own rates does not work for weak currencies: it rounds
/// to six decimals, which leaves one digit of the dollar in rial (0.000001 for 0.00000049) and
/// nothing at all of the euro. Against the euro every currency keeps at least five digits.
/// </summary>
/// <param name="Date">The day the feed published the rates.</param>
/// <param name="Rates">Units of each currency per 1 <see cref="Base"/>.</param>
public sealed record RateTable(DateOnly Date, IReadOnlyDictionary<string, decimal> Rates)
{
    public const string Base = "EUR";

    /// <summary>Units of <paramref name="code"/> per 1 <paramref name="home"/>, or null when either is not quoted.</summary>
    public decimal? Rate(string home, string code) =>
        Quote(home) is { } h && Quote(code) is { } c ? c / h : null;

    private decimal? Quote(string code) =>
        code == Base ? 1m
        : Rates.TryGetValue(code, out var r) && r > 0m ? r
        : null;
}
