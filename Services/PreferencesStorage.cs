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
/// would otherwise produce a row with no rate.
/// </summary>
public class PreferencesStorage
{
    private const string HomeKey = "home_currency";
    private const string ListKey = "currency_list";
    private const string AmountKey = "home_amount";
    private const string RatesKey = "cached_rates";

    public const string DefaultHome = "EUR";
    public const string DefaultList = "USD,GBP,JPY,CHF,CAD";

    /// <summary>
    /// Bound on the stored amount, far above <see cref="Fmt.MaxAmount"/>: that one limits what can
    /// be typed into a row, and the same money in a weaker home currency is a much larger number.
    /// </summary>
    private const decimal MaxHomeAmount = 1e20m;

    private readonly IPreferences _prefs;

    public PreferencesStorage(IPreferences prefs) => _prefs = prefs;

    public string GetHome()
    {
        var code = _prefs.Get(HomeKey, DefaultHome);
        return CurrencyCatalog.All.ContainsKey(code) ? code : DefaultHome;
    }

    public void SetHome(string code) => _prefs.Set(HomeKey, code);

    /// <summary>
    /// The saved list, or the default one when nothing usable was saved. An empty list counts as
    /// usable: the user may have removed every currency on purpose.
    /// </summary>
    public List<string> GetList()
    {
        var raw = _prefs.Get(ListKey, DefaultList);
        var stored = SanitiseCodes(raw);
        return stored.Count > 0 || raw.Length == 0 ? stored : SanitiseCodes(DefaultList);
    }

    public void SetList(IEnumerable<string> codes) =>
        _prefs.Set(ListKey, string.Join(",", codes));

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
        var raw = _prefs.Get(AmountKey, "1");
        return decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
               && v >= 0m && v <= MaxHomeAmount
            ? v
            : 1m;
    }

    public void SetHomeAmount(decimal amount) =>
        _prefs.Set(AmountKey, amount.ToString(CultureInfo.InvariantCulture));

    // ---- offline rate cache ----------------------------------------------------------------

    /// <summary>
    /// The stored form of a <see cref="RateTable"/>. <c>Home</c> is always the table's base today;
    /// versions that stored rates against the user's own home currency wrote that code instead.
    /// </summary>
    private sealed record CachedRates(string Home, DateOnly Date, Dictionary<string, decimal> Rates);

    /// <summary>Stores the most recent successful fetch so a cold start with no network still works.</summary>
    public void SetCachedRates(RateTable table)
    {
        try
        {
            _prefs.Set(RatesKey, JsonSerializer.Serialize(
                new CachedRates(RateTable.Base, table.Date, new(table.Rates))));
        }
        catch (Exception)
        {
            // Caching is best-effort; never let it break a successful refresh.
        }
    }

    /// <summary>Returns the last stored rates, or null when there are none that can be used.</summary>
    public RateTable? GetCachedRates()
    {
        var raw = _prefs.Get(RatesKey, "");
        if (string.IsNullOrEmpty(raw)) return null;

        try
        {
            var cached = JsonSerializer.Deserialize<CachedRates>(raw);
            return cached is { Home: RateTable.Base, Rates.Count: > 0 }
                ? new RateTable(cached.Date, cached.Rates)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
