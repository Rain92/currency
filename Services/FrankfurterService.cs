using System.Globalization;
using CurrencyConverter.Models;

namespace CurrencyConverter.Services;

/// <summary>
/// ECB reference-rate history from the free, key-less Frankfurter API.
///
/// Used only for the chart: it is the one free source that returns a whole time series in a single
/// request. Live conversion rates come from <see cref="ExchangeRateService"/>, which covers far
/// more currencies. <see cref="HistoryService"/> decides which feed serves a given pair.
/// </summary>
public class FrankfurterService
{
    private readonly HttpClient _http;

    public FrankfurterService(HttpClient http) => _http = http;

    /// <summary>Fetches a daily time series of one currency's rate vs. the home currency.</summary>
    public async Task<(DateOnly[] Dates, decimal[] Values)> GetHistoryAsync(
        string home, string symbol, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        var data = await HttpJson.GetAsync<HistoryResponse>(
            _http,
            // Invariant: a Thai or Persian device would otherwise write the year as 2569 or 1405.
            string.Create(CultureInfo.InvariantCulture,
                $"{start:yyyy-MM-dd}..{end:yyyy-MM-dd}?base={Uri.EscapeDataString(home)}&symbols={Uri.EscapeDataString(symbol)}"),
            ct);

        // Drop days the feed did not quote rather than substituting 0 — a fabricated zero would
        // drag the chart's minimum to the axis and flatten the real variation into a thin band.
        // `?? new()` because a `"rates": null` payload overwrites the property initializer, and a
        // NullReferenceException here would escape as an unexplained failure.
        var ordered = (data.Rates ?? new())
            .Where(kv => kv.Value is not null && kv.Value.ContainsKey(symbol))
            .OrderBy(kv => kv.Key)
            .ToList();

        var dates = ordered.Select(kv => kv.Key).ToArray();
        var values = ordered.Select(kv => kv.Value[symbol]).ToArray();
        return (dates, values);
    }
}
