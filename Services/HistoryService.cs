using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;

namespace CurrencyConverter.Services;

/// <summary>Which feed can chart a given pair, and therefore how far back the chart can go.</summary>
public enum HistorySource
{
    /// <summary>Neither provider carries the pair — no chart.</summary>
    None,

    /// <summary>ECB via Frankfurter: back to 1999, so every range including 5Y and MAX.</summary>
    Ecb,

    /// <summary>fxratesapi.com: ~185 currencies but only the last year.</summary>
    Fx,
}

/// <summary>
/// Picks the history provider for a currency pair and fetches from it.
///
/// The ECB feed is preferred wherever it covers both sides — it is the authoritative source and
/// the only one with deep history. Everything else falls back to fxratesapi, which trades depth
/// for breadth.
/// </summary>
public class HistoryService
{
    private readonly FrankfurterService _ecb;
    private readonly FxRatesService _fx;

    public HistoryService(FrankfurterService ecb, FxRatesService fx)
    {
        _ecb = ecb;
        _fx = fx;
    }

    /// <summary>Both sides of the pair must be carried by the same feed for the quote to be consistent.</summary>
    public static HistorySource SourceFor(string home, string symbol)
    {
        var h = CurrencyCatalog.Get(home);
        var s = CurrencyCatalog.Get(symbol);

        if (h.HasEcbHistory && s.HasEcbHistory) return HistorySource.Ecb;
        if (h.HasFxHistory && s.HasFxHistory) return HistorySource.Fx;
        return HistorySource.None;
    }

    /// <summary>Earliest date the given source can serve, or null when it has no practical limit.</summary>
    public static DateOnly? EarliestFor(HistorySource source, DateOnly today) => source switch
    {
        // A day of margin: the API measures the window in UTC and rejects the boundary.
        HistorySource.Fx => today.AddDays(-(FxRatesService.MaxLookbackDays - 1)),
        _ => null,
    };

    public Task<(DateOnly[] Dates, decimal[] Values)> GetHistoryAsync(
        string home, string symbol, DateOnly start, DateOnly end, CancellationToken ct = default)
        => SourceFor(home, symbol) switch
        {
            HistorySource.Ecb => _ecb.GetHistoryAsync(home, symbol, start, end, ct),
            HistorySource.Fx => _fx.GetHistoryAsync(home, symbol, start, end, ct),
            _ => throw new RatesException(AppStrings.ErrNoHistoryForPair),
        };
}
