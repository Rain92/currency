using System.Globalization;
using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;

namespace CurrencyConverter.Services;

/// <summary>
/// History from the key-less fxratesapi.com time-series endpoint, which covers ~185 currencies —
/// including VND, AED and the rest of the long tail the ECB never publishes.
///
/// Its free tier only reaches <see cref="MaxLookbackDays"/> days into the past, so it serves the
/// short ranges; anything longer needs <see cref="FrankfurterService"/>, which is ECB-only but
/// goes back to 1999.
/// </summary>
public class FxRatesService
{
    /// <summary>The API rejects an older start_date with "start_date_too_old".</summary>
    public const int MaxLookbackDays = 366;

    private readonly HttpClient _http;

    public FxRatesService(HttpClient http) => _http = http;

    public async Task<(DateOnly[] Dates, decimal[] Values)> GetHistoryAsync(
        string home, string symbol, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        var data = await HttpJson.GetAsync<FxTimeSeriesResponse>(
            _http,
            // Invariant: a Thai or Persian device would otherwise write the year as 2569 or 1405.
            string.Create(CultureInfo.InvariantCulture,
                $"timeseries?start_date={start:yyyy-MM-dd}&end_date={end:yyyy-MM-dd}&base={Uri.EscapeDataString(home)}&currencies={Uri.EscapeDataString(symbol)}"),
            ct);

        if (!data.Success)
            throw new RatesException(AppStrings.ErrNoHistoryForCurrency);

        // Keys are full ISO timestamps ("2026-07-09T23:59:00.000Z"), not plain dates.
        // `?? new()` because a `"rates": null` payload overwrites the property initializer.
        var rates = data.Rates ?? new();
        var points = new List<(DateOnly Date, decimal Value)>(rates.Count);
        foreach (var (key, quotes) in rates)
        {
            if (quotes is null || !quotes.TryGetValue(symbol, out var value)) continue;
            if (!DateTimeOffset.TryParse(key, CultureInfo.InvariantCulture,
                                         DateTimeStyles.AdjustToUniversal, out var stamp)) continue;
            points.Add((DateOnly.FromDateTime(stamp.UtcDateTime), value));
        }

        points.Sort((a, b) => a.Date.CompareTo(b.Date));
        return (points.Select(p => p.Date).ToArray(), points.Select(p => p.Value).ToArray());
    }
}
