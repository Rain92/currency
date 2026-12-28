using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;

namespace CurrencyConverter.Services;

/// <summary>
/// Latest rates from the key-less open.er-api.com feed (~166 currencies).
///
/// This is the single source for every conversion the app shows, so all displayed rates share one
/// base and one timestamp and stay mutually consistent. The other feeds are used only for history
/// charts.
/// </summary>
public class ExchangeRateService
{
    private readonly HttpClient _http;

    public ExchangeRateService(HttpClient http) => _http = http;

    public async Task<RateTable> GetLatestAsync(CancellationToken ct = default)
    {
        var data = await HttpJson.GetAsync<ErApiResponse>(_http, $"latest/{RateTable.Base}", ct);

        // `is not` rather than Count == 0: a `"rates": null` payload overwrites the initializer.
        if (!string.Equals(data.Result, "success", StringComparison.OrdinalIgnoreCase)
            || data.Rates is not { Count: > 0 })
            throw new RatesException(AppStrings.ErrNoRates);

        var date = DateOnly.FromDateTime(
            DateTimeOffset.FromUnixTimeSeconds(data.TimeLastUpdateUnix).UtcDateTime);

        return new RateTable(date, data.Rates);
    }
}
