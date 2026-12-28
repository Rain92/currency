using System.Globalization;
using System.Text.Json;
using CurrencyConverter.Models;
using Microsoft.Maui.Storage;

namespace CurrencyConverter.Services;

/// <summary>
/// Persists the user's home currency, selected currencies and home amount via MAUI Preferences,
/// plus the last successful rate set so the app still works with no network.
///
/// Everything is validated on read: a stored value that is no longer a currency the app knows
/// would otherwise produce a 404 on every launch, or a row with no rate.
/// </summary>
public class PreferencesStorage
{
    private const string HomeKey = "home_currency";
    private const string ListKey = "currency_list";
    private const string AmountKey = "home_amount";
    private const string RatesKey = "cached_rates";

    public const string DefaultHome = "EUR";
    public const string DefaultList = "USD,GBP,JPY,CHF,CAD";

    public string GetHome()
    {
        var code = Preferences.Get(HomeKey, DefaultHome);
        return CurrencyCatalog.All.ContainsKey(code) ? code : DefaultHome;
    }

    public void SetHome(string code) => Preferences.Set(HomeKey, code);

    public List<string> GetList()
    {
        var stored = SanitiseCodes(Preferences.Get(ListKey, DefaultList));
        return stored.Count > 0 ? stored : SanitiseCodes(DefaultList);
    }

    public void SetList(IEnumerable<string> codes) =>
        Preferences.Set(ListKey, string.Join(",", codes));

    private static List<string> SanitiseCodes(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
           .Select(c => c.ToUpperInvariant())
           .Where(CurrencyCatalog.All.ContainsKey)
           .Distinct()
           .ToList();

    /// <summary>
    /// Reads the stored amount. Deliberately invariant rather than culture-aware: the stored text
    /// is what <see cref="SetHomeAmount"/> wrote, so "1000.123" must always mean one thousand —
    /// read on a German device, that "." would otherwise be a thousands separator and give
    /// 1000123.
    /// </summary>
    public decimal GetHomeAmount()
    {
        var raw = Preferences.Get(AmountKey, "1");
        return decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
               && v >= 0m && v <= Fmt.MaxAmount
            ? v
            : 1m;
    }

    public void SetHomeAmount(decimal amount) =>
        Preferences.Set(AmountKey, amount.ToString(CultureInfo.InvariantCulture));

    // ---- offline rate cache ----------------------------------------------------------------

    private sealed record CachedRates(string Home, DateOnly Date, Dictionary<string, decimal> Rates);

    /// <summary>Stores the most recent successful fetch so a cold start with no network still works.</summary>
    public void SetCachedRates(string home, DateOnly date, Dictionary<string, decimal> rates)
    {
        try
        {
            Preferences.Set(RatesKey, JsonSerializer.Serialize(new CachedRates(home, date, rates)));
        }
        catch (Exception)
        {
            // Caching is best-effort; never let it break a successful refresh.
        }
    }

    /// <summary>Returns the cached rates if they were stored for this same home currency.</summary>
    public (Dictionary<string, decimal> Rates, DateOnly Date)? GetCachedRates(string home)
    {
        var raw = Preferences.Get(RatesKey, "");
        if (string.IsNullOrEmpty(raw)) return null;

        try
        {
            var cached = JsonSerializer.Deserialize<CachedRates>(raw);
            if (cached is null || cached.Rates.Count == 0) return null;
            if (!string.Equals(cached.Home, home, StringComparison.Ordinal)) return null;
            return (cached.Rates, cached.Date);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
