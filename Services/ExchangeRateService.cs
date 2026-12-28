using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;

namespace CurrencyConverter.Services;

/// <summary>
/// Latest rates from the key-less open.er-api.com feed (~166 currencies).
///
/// This is the single source for every conversion the app shows, so all displayed rates share one
/// base and one timestamp and stay mutually consistent. The ECB feed is used only for history
/// charts, where it is the one free source with a usable time series.
/// </summary>
public class ExchangeRateService
{
    private readonly HttpClient _http;

    public ExchangeRateService(HttpClient http) => _http = http;

    /// <summary>Fetches the latest rates for the given home currency.</summary>
    public async Task<(Dictionary<string, decimal> Rates, DateOnly Date)> GetLatestAsync(
        string home, CancellationToken ct = default)
    {
        var data = await HttpJson.GetAsync<ErApiResponse>(
            _http, $"latest/{Uri.EscapeDataString(home)}", ct);

        if (!string.Equals(data.Result, "success", StringComparison.OrdinalIgnoreCase))
            throw new RatesException(AppStrings.ErrCannotPrice);
        if (data.Rates.Count == 0)
            throw new RatesException(AppStrings.ErrNoRates);

        var date = DateOnly.FromDateTime(
            DateTimeOffset.FromUnixTimeSeconds(data.TimeLastUpdateUnix).UtcDateTime);

        return (data.Rates, date);
    }
}
