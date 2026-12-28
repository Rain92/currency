using System.Globalization;
using System.Resources;
using System.Text.Json.Serialization;
using CurrencyConverter.Resources.Strings;

namespace CurrencyConverter.Models;

/// <summary>
/// A supported currency.
/// </summary>
/// <param name="Code">ISO 4217 code, e.g. "USD".</param>
/// <param name="Region">
/// ISO 3166-1 alpha-2 country code naming the flag asset in <c>wwwroot/flags</c>. Emoji flags are
/// not an option here: Android's system font carries no regional-indicator glyphs, so 🇺🇸 renders
/// as a bare "US" on device.
/// </param>
/// <param name="Decimals">
/// ISO 4217 minor units — 0 for VND/JPY/KRW, 3 for KWD/BHD, 2 for most. Drives how many decimal
/// places an amount is worth showing: ½ of a dong is not a meaningful quantity.
/// </param>
/// <param name="HasEcbHistory">
/// True when the ECB (Frankfurter) publishes a time series, which reaches back to 1999 and so
/// supports every chart range including 5Y and MAX.
/// </param>
/// <param name="HasFxHistory">
/// True when fxratesapi.com carries this currency. Its free tier only reaches 366 days back, so
/// these currencies chart up to 1Y.
/// </param>
public record CurrencyInfo(
    string Code, string Region, int Decimals, bool HasEcbHistory, bool HasFxHistory)
{
    /// <summary>Display name in the UI language.</summary>
    public string Name => CurrencyCatalog.NameOf(Code);

    /// <summary>Path to the flat SVG flag, relative to the Blazor base href.</summary>
    public string FlagSrc => $"flags/{Region}.svg";

    /// <summary>Whether a chart can be drawn at all, from either provider.</summary>
    public bool HasAnyHistory => HasEcbHistory || HasFxHistory;
}

/// <summary>One editable row in the converter list.</summary>
public class CurrencyEntry
{
    public CurrencyInfo Info { get; set; } = null!;
    /// <summary>Units of this currency per 1 home currency (rate = 1 for the home row).</summary>
    public decimal Rate { get; set; } = 1m;
    /// <summary>
    /// False when the feed did not quote this currency. Such a row is shown read-only rather than
    /// pretending the rate is 0 — a 0 rate would otherwise collapse every other row to zero.
    /// </summary>
    public bool RateAvailable { get; set; } = true;
    /// <summary>Current amount expressed in this currency.</summary>
    public decimal Amount { get; set; }
    /// <summary>
    /// The amount as the row shows it. Normally <see cref="Fmt.Amount"/> of <see cref="Amount"/>,
    /// but while the row is being typed into it is whatever <see cref="AmountEditor.Display"/>
    /// says — which may be a half-finished number ("1,") that <see cref="Amount"/> cannot express.
    /// </summary>
    public string AmountText { get; set; } = "";
    public bool IsHome { get; set; }

    public string Code => Info.Code;

    /// <summary>A row may drive the conversion only when it has a usable rate.</summary>
    public bool CanEdit => IsHome || (RateAvailable && Rate > 0m);
}

/// <summary>Payload of open.er-api.com <c>/v6/latest/{base}</c>.</summary>
public class ErApiResponse
{
    [JsonPropertyName("result")] public string Result { get; set; } = "";
    [JsonPropertyName("base_code")] public string BaseCode { get; set; } = "";
    [JsonPropertyName("time_last_update_unix")] public long TimeLastUpdateUnix { get; set; }
    [JsonPropertyName("rates")] public Dictionary<string, decimal> Rates { get; set; } = new();
}

/// <summary>Payload of fxratesapi.com <c>/timeseries</c>. Rate keys are ISO timestamps, not dates.</summary>
public class FxTimeSeriesResponse
{
    [JsonPropertyName("success")] public bool Success { get; set; }
    [JsonPropertyName("base")] public string Base { get; set; } = "";
    [JsonPropertyName("rates")] public Dictionary<string, Dictionary<string, decimal>> Rates { get; set; } = new();
}

public class HistoryResponse
{
    [JsonPropertyName("amount")] public decimal Amount { get; set; }
    [JsonPropertyName("base")] public string Base { get; set; } = "";
    [JsonPropertyName("start_date")] public DateOnly StartDate { get; set; }
    [JsonPropertyName("end_date")] public DateOnly EndDate { get; set; }
    [JsonPropertyName("rates")] public Dictionary<DateOnly, Dictionary<string, decimal>> Rates { get; set; } = new();
}

/// <summary>
/// Static catalog of every currency the app can convert. The entries live in
/// <c>CurrencyCatalog.Data.cs</c>; this part adds the names, the lookups and the search used by
/// the picker.
/// </summary>
public static partial class CurrencyCatalog
{
    public static readonly IReadOnlyDictionary<string, CurrencyInfo> All;

    private static readonly ResourceManager Names =
        new("CurrencyConverter.Resources.Strings.CurrencyNames", typeof(CurrencyCatalog).Assembly);

    private sealed record SortedList(string Culture, IReadOnlyList<CurrencyInfo> Items);
    private static SortedList? sorted;

    /// <summary>
    /// Alphabetical by display name — the order the picker presents. The names and their order
    /// both depend on the language, so the list is rebuilt when that changes.
    /// </summary>
    public static IReadOnlyList<CurrencyInfo> ByName
    {
        get
        {
            var culture = CultureInfo.CurrentUICulture;
            if (sorted is { } s && s.Culture == culture.Name) return s.Items;

            var list = All.Values.OrderBy(c => c.Name, StringComparer.Create(culture, ignoreCase: true)).ToArray();
            sorted = new SortedList(culture.Name, list);
            return list;
        }
    }

    /// <summary>
    /// Built in a static constructor, not in field initializers: <c>Seed</c> lives in the other
    /// half of this partial class, and static field initializers run in the order the compiler
    /// received the files. Initializing <c>All</c> inline therefore read a null <c>Seed</c>
    /// whenever CurrencyModels.cs happened to be compiled first. A static constructor body is
    /// guaranteed to run after every field initializer in every part.
    /// </summary>
    static CurrencyCatalog()
    {
        All = Seed.ToDictionary(c => c.Code, StringComparer.Ordinal);
    }

    /// <summary>The currency's name in the UI language, or its code when it has none.</summary>
    public static string NameOf(string code) => Names.GetString(code) ?? code;

    /// <summary>Returns the catalog entry for a code, or a neutral fallback for unknown codes.</summary>
    public static CurrencyInfo Get(string code) =>
        All.TryGetValue(code, out var info) ? info : new CurrencyInfo(code, "xx", 2, false, false);

    /// <summary>
    /// Filters the catalog for the add-currency search. Matches on code or name; an exact code
    /// match sorts first so typing "USD" puts the US Dollar at the top rather than "Australian…".
    /// Accents are ignored, so "agyptisch" finds "Ägyptisches Pfund".
    /// </summary>
    public static IEnumerable<CurrencyInfo> Search(string? query, ISet<string> exclude)
    {
        var pool = ByName.Where(c => !exclude.Contains(c.Code));
        if (string.IsNullOrWhiteSpace(query)) return pool;

        var q = query.Trim();
        var text = CultureInfo.CurrentUICulture.CompareInfo;
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

        // Sorting is stable, so within each group the names stay alphabetical.
        return pool
            .Where(c => c.Code.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || text.IndexOf(c.Name, q, loose) >= 0)
            .OrderByDescending(c => c.Code.Equals(q, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(c => c.Code.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(c => text.IsPrefix(c.Name, q, loose));
    }
}

/// <summary>
/// Number and date formatting.
///
/// Number display follows the device culture, so a German phone shows <c>1.234,56</c> and a US phone
/// <c>1,234.56</c>. Persistence stays invariant (see <c>PreferencesStorage</c>) so a stored value
/// never changes meaning when the device language does.
///
/// There is deliberately no parser here. Amounts are entered on the app's own keypad, which keeps
/// the digits and the separators apart from the start (see <see cref="AmountEditor"/>), so no
/// displayed number ever has to be read back — and "1.234" never has to be guessed at.
/// </summary>
public static class Fmt
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The culture used for display; reads the device setting on every call.</summary>
    private static CultureInfo Ui => CultureInfo.CurrentCulture;

    /// <summary>
    /// Largest amount accepted from an input field. Bounds every downstream multiplication
    /// (amount x rate) and division (amount / rate) well inside decimal's range, so a long
    /// press on a digit key cannot throw <see cref="OverflowException"/> out of an event handler.
    /// </summary>
    public const decimal MaxAmount = 1_000_000_000_000m;

    /// <summary>Significant digits kept for values too small to show at the currency's precision.</summary>
    private const int SmallValueSignificantDigits = 3;

    /// <summary>
    /// Significant digits kept in a quoted rate. Five keeps 1 EUR = 1.1535 USD intact; three
    /// would round it to 1.15 and lose precision a rate is expected to carry.
    /// </summary>
    private const int RateSignificantDigits = 5;

    // ---- dates -----------------------------------------------------------------------------

    /// <summary>
    /// The language the UI text is written in. Dates use it rather than the device culture: a
    /// language the app is not translated into falls back to English text, and a month name in
    /// another language — or a year from another calendar — would not fit into that.
    /// </summary>
    private static CultureInfo TextCulture => CultureInfo.GetCultureInfo(AppStrings.LanguageCode);

    /// <summary>A full date, e.g. "28 Dec 2026".</summary>
    public static string Date(DateOnly d) => d.ToString(AppStrings.DateFormat, TextCulture);

    /// <summary>Day and month, e.g. "28 Dec".</summary>
    public static string DayMonth(DateOnly d) => d.ToString(AppStrings.DayMonthFormat, TextCulture);

    /// <summary>Month and year, e.g. "Dec 2026".</summary>
    public static string MonthYear(DateOnly d) => d.ToString("MMM yyyy", TextCulture);

    // ---- numbers ---------------------------------------------------------------------------

    /// <summary>
    /// Formats an amount at the precision the currency actually has: VND, JPY and KRW get no
    /// decimals, KWD three, most two. A value that would keep fewer than two digits that way is
    /// shown with three significant ones instead: 0.00577 euro is not "0.01", and 1.5 yen not "2".
    /// </summary>
    /// <param name="grouped">Whether to insert the culture's thousands separators.</param>
    public static string Amount(decimal v, int currencyDecimals, bool grouped = true) =>
        Format(v, currencyDecimals, grouped, Ui);

    /// <summary>
    /// The same number <see cref="Amount"/> shows, in the keypad's raw form: ungrouped, with the
    /// invariant decimal point. <see cref="AmountEditor"/> starts from this, so tapping a row
    /// begins editing exactly the number the row was displaying.
    /// </summary>
    public static string Editable(decimal v, int currencyDecimals) =>
        Format(v, currencyDecimals, grouped: false, Inv);

    /// <summary>
    /// Formats one value inside the keypad's expression line. Grouped, trailing zeros trimmed,
    /// and six places kept: an intermediate division shown as "3,33" would not multiply back to
    /// the total beside it.
    /// </summary>
    public static string Term(decimal v) =>
        Math.Round(v, 6, MidpointRounding.AwayFromZero).ToString(TrimPattern(6), Ui);

    private static string Format(decimal v, int currencyDecimals, bool grouped, CultureInfo culture)
    {
        if (v == 0m) return 0m.ToString(Pattern(currencyDecimals, grouped), culture);

        // Ten times the currency's smallest unit is where its own precision starts to keep two
        // digits. Below that, switch to significant digits, and trim there — "0.4" is the useful
        // reading of 0.4 dong, "0.400" just pads noise.
        var twoDigits = 10m;
        for (var i = 0; i < currencyDecimals; i++) twoDigits /= 10m;

        if (Math.Abs(v) < twoDigits)
        {
            var small = SignificantDecimals(v, SmallValueSignificantDigits);
            var rounded = Math.Round(v, small, MidpointRounding.AwayFromZero);
            // 0.09999 rounds up to 0.1, which reads as "0.10" again.
            if (Math.Abs(rounded) < twoDigits)
                return rounded.ToString(TrimPattern(small, grouped), culture);
        }

        return Math.Round(v, currencyDecimals, MidpointRounding.AwayFromZero)
                   .ToString(Pattern(currencyDecimals, grouped), culture);
    }

    /// <summary>
    /// Formats a per-unit rate for the "1 HOME = x CUR" line. A rate is not an amount: 1 EUR
    /// buying 30068.79 VND still wants a couple of decimals, and 0.0000476 wants several.
    /// Trailing zeros are trimmed here — they carry no information in a quote.
    /// </summary>
    public static string Rate(decimal v)
    {
        if (v == 0m) return "0";
        // Up to 8 places: with a high-magnitude home currency the inverse rate is tiny
        // (1 VND = 0.00003303 EUR) and a 6-place cap flattened min/max/latest to one value.
        var decimals = SignificantDecimals(v, RateSignificantDigits, minimum: 2, maximum: 8);
        return Math.Round(v, decimals, MidpointRounding.AwayFromZero)
                   .ToString(TrimPattern(decimals), Ui);
    }

    /// <summary>
    /// Formats a chart axis label. The decimal count comes from the plotted <paramref name="span"/>
    /// rather than the value, so the min/mid/max labels stay distinct even when the whole series
    /// sits far below 1 (e.g. EUR priced in KRW).
    /// </summary>
    public static string Axis(double value, double span)
    {
        var basis = span > 0 ? span : Math.Abs(value);
        int decimals = basis <= 0 ? 2 : Math.Clamp(2 - (int)Math.Floor(Math.Log10(basis)), 0, 12);
        return Math.Round(value, decimals, MidpointRounding.AwayFromZero)
                   .ToString(TrimPattern(decimals), Ui);
    }

    /// <summary>
    /// Formats a percentage change for the chart stats, with the sign and the spacing the culture
    /// uses: "+1.23%" in English, "+1,23 %" in German.
    /// </summary>
    public static string PercentChange(decimal percent) =>
        (percent > 0m ? "+" : "") + (percent / 100m).ToString("P2", Ui);

    /// <summary>Decimal places needed to keep <paramref name="significantDigits"/> of a value.</summary>
    private static int SignificantDecimals(decimal v, int significantDigits, int minimum = 0, int maximum = 20)
    {
        var abs = Math.Abs((double)v);
        if (abs <= 0) return minimum;
        var exponent = (int)Math.Floor(Math.Log10(abs));
        return Math.Clamp(significantDigits - 1 - exponent, minimum, maximum);
    }

    /// <summary>Fixed-decimal pattern, e.g. "#,##0.00" — trailing zeros kept, as money reads.</summary>
    private static string Pattern(int decimals, bool grouped)
    {
        var head = grouped ? "#,##0" : "0";
        return decimals <= 0 ? head : head + "." + new string('0', decimals);
    }

    /// <summary>Variable-decimal pattern, e.g. "#,##0.##" — trailing zeros trimmed.</summary>
    private static string TrimPattern(int decimals, bool grouped = true)
    {
        var head = grouped ? "#,##0" : "0";
        return decimals <= 0 ? head : head + "." + new string('#', decimals);
    }
}
