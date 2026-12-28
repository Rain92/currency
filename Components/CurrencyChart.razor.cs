using System.Text;
using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;
using CurrencyConverter.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace CurrencyConverter.Components;

public partial class CurrencyChart : ComponentBase, IAsyncDisposable
{
    [Inject] private HistoryService Api { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private ILogger<CurrencyChart> Logger { get; set; } = null!;
    [Parameter] public string CurrencyCode { get; set; } = "";
    [Parameter] public string HomeCode { get; set; } = "";
    [Parameter] public EventCallback OnClose { get; set; }

    private record RangeDef(string Key, int Days, bool Fixed)
    {
        /// <summary>The key in the UI language: a year is "1Y" in English and "1J" in German.</summary>
        public string Label => Key switch
        {
            "MAX" => AppStrings.RangeMax,
            _ when Key.EndsWith('Y') => string.Format(AppStrings.RangeYears, Key[..^1]),
            _ => string.Format(AppStrings.RangeMonths, Key[..^1]),
        };
    }

    private static readonly RangeDef[] AllRanges =
    {
        new("1M", 30, false),
        new("3M", 90, false),
        new("6M", 180, false),
        new("1Y", 365, false),
        new("5Y", 1825, false),
        new("MAX", 0, true),
    };

    /// <summary>
    /// Ranges this pair can actually serve. fxratesapi only reaches a year back, so offering 5Y or
    /// MAX for a VND chart would just be a button that always errors.
    /// </summary>
    private RangeDef[] Ranges => source == HistorySource.Ecb
        ? AllRanges
        : AllRanges.Where(r => !r.Fixed && r.Days <= FxRatesService.MaxLookbackDays - 1).ToArray();

    private HistorySource source = HistorySource.None;

    /// <summary>First day the ECB published euro reference rates.</summary>
    private static readonly DateOnly EcbEpoch = new(1999, 1, 4);

    private const string DefaultRange = "1Y";

    private string selectedRange = DefaultRange;
    private DateOnly[] dates = Array.Empty<DateOnly>();
    private decimal[] values = Array.Empty<decimal>();
    private bool chartLoading = true;
    private string? chartError;

    /// <summary>Pre-rendered SVG. Built once per load rather than on every re-render.</summary>
    private string svg = "";

    private readonly Dictionary<string, (DateOnly[] Dates, decimal[] Values)> cache = new();
    private CancellationTokenSource? cts;
    private int loadSeq;

    // Chart geometry (viewBox units). All SVG coordinates are formatted with the
    // invariant culture so a non-"." system culture never breaks the markup.
    private const double W = 360, H = 220;
    private const double PadR = 12, PadT = 14, PadB = 28;
    private const double MinPadL = 46;   // the left margin grows with the Y labels, see BuildSvg
    private const double LabelGap = 6;
    private static double PlotH => H - PadT - PadB;

    /// <summary>
    /// Bound on plotted points, give or take the two ends. The plot is ~302 viewBox units wide, so a MAX range's
    /// ~7000 ECB business days would put ~23 samples on every single unit — a ~200 KB markup
    /// string that renders as a solid band.
    /// </summary>
    private const int MaxPlotPoints = 600;

    private CurrencyInfo Info => CurrencyCatalog.Get(CurrencyCode);

    /// <summary>The sheet element, focused on open so Escape reaches it and screen readers land inside.</summary>
    private ElementReference sheet;

    /// <summary>Wrapper around the readout and the chart, handed to the scrubber module.</summary>
    private ElementReference chartArea;

    private IJSObjectReference? chartModule;

    /// <summary>Identifies the rendered series, so the scrubber is re-attached only when it changes.</summary>
    private string attachedSvgKey = "";

    protected override async Task OnInitializedAsync()
    {
        source = HistoryService.SourceFor(HomeCode, CurrencyCode);
        await LoadAsync(DefaultRange);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try { await sheet.FocusAsync(); }
            catch (Exception) { /* focus is a nicety, never a failure */ }
        }

        // Re-arm the scrubber whenever a new series has been rendered: the module resets the
        // readout to the latest point and binds its pointer handlers once per wrapper.
        var key = $"{selectedRange}:{svg.Length}";
        if (svg.Length == 0 || key == attachedSvgKey) return;

        try
        {
            chartModule ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/chart.js");
            await chartModule.InvokeVoidAsync("attach", chartArea);
            attachedSvgKey = key;
        }
        catch (Exception)
        {
            // Scrubbing is an enhancement; the chart still renders without it.
        }
    }

    private Task HandleKeyDown(KeyboardEventArgs e) =>
        e.Key == "Escape" ? OnClose.InvokeAsync() : Task.CompletedTask;

    private Task SelectRange(string key) =>
        chartLoading && key == selectedRange ? Task.CompletedTask : LoadAsync(key);

    private async Task LoadAsync(string key)
    {
        selectedRange = key;

        if (cache.TryGetValue(key, out var hit))
        {
            Apply(hit.Dates, hit.Values);
            return;
        }

        cts?.Cancel();
        cts?.Dispose();
        cts = new CancellationTokenSource();
        var ct = cts.Token;
        var seq = ++loadSeq;

        chartLoading = true;
        chartError = null;

        (DateOnly[] Dates, decimal[] Values)? fetched = null;

        try
        {
            // UTC, as the feeds count: just after local midnight the local date is still tomorrow
            // there, and fxratesapi rejects a range that ends in the future.
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var def = Ranges.FirstOrDefault(r => r.Key == key) ?? Ranges[^1];
            var start = def.Fixed ? EcbEpoch : today.AddDays(-def.Days);

            // Never ask a provider for more than it will serve.
            if (HistoryService.EarliestFor(source, today) is { } earliest && start < earliest)
                start = earliest;

            var (d, v) = await Api.GetHistoryAsync(HomeCode, CurrencyCode, start, today, ct);

            // A slower earlier request must not overwrite the range the user is now looking at.
            if (seq != loadSeq) return;
            fetched = (d, v);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (seq != loadSeq) return;
            chartError = ex is RatesException ? ex.Message : AppStrings.ErrLoadHistory;
            // The message above is deliberately vague; the log is where the cause lives.
            Logger.LogWarning(ex, "History load failed: {Home}->{Symbol} {Range} via {Source}",
                              HomeCode, CurrencyCode, key, source);
            dates = Array.Empty<DateOnly>();
            values = Array.Empty<decimal>();
            svg = "";
        }
        finally
        {
            if (seq == loadSeq) chartLoading = false;
        }

        // Rendering happens outside the fetch guard: a bug in BuildSvg is not a load failure and
        // must not be reported as one.
        if (fetched is { } ok && seq == loadSeq)
        {
            cache[key] = ok;
            Apply(ok.Dates, ok.Values);
        }
    }

    private void Apply(DateOnly[] d, decimal[] v)
    {
        dates = d;
        values = v;
        chartError = null;
        chartLoading = false;
        svg = BuildSvg();
    }

    private string RangeClass(string key) =>
        key == selectedRange ? "range-btn active" : "range-btn";

    // ---- statistics (computed from the full-resolution series) -----------------------------

    private decimal ChangePct =>
        values.Length >= 2 && values[0] != 0
            ? Math.Round((values[^1] / values[0] - 1m) * 100m, 2)
            : 0m;

    private string ChangeClass => ChangePct >= 0 ? "up" : "down";
    private string ChangeText => Fmt.PercentChange(ChangePct);

    // ---- rendering --------------------------------------------------------------------------

    /// <summary>
    /// Reduces the series to about <see cref="MaxPlotPoints"/> points, keeping each bucket's low
    /// and high so spikes survive the decimation. The first and last samples are always kept: the
    /// chart opens on the last one, and that has to be the same value as the "latest" figure.
    /// </summary>
    internal static (DateOnly[] Dates, double[] Values) Downsample(DateOnly[] d, decimal[] v)
    {
        var n = v.Length;
        if (n <= MaxPlotPoints)
            return (d, Array.ConvertAll(v, x => (double)x));

        var buckets = MaxPlotPoints / 2;
        var outD = new List<DateOnly>(MaxPlotPoints);
        var outV = new List<double>(MaxPlotPoints);

        for (int b = 0; b < buckets; b++)
        {
            int lo = (int)((long)b * n / buckets);
            int hi = (int)((long)(b + 1) * n / buckets);
            if (hi <= lo) continue;

            int iMin = lo, iMax = lo;
            for (int i = lo + 1; i < hi; i++)
            {
                if (v[i] < v[iMin]) iMin = i;
                if (v[i] > v[iMax]) iMax = i;
            }

            // Emit in chronological order so the polyline never doubles back.
            var (first, second) = iMin <= iMax ? (iMin, iMax) : (iMax, iMin);
            outD.Add(d[first]);
            outV.Add((double)v[first]);
            if (second != first)
            {
                outD.Add(d[second]);
                outV.Add((double)v[second]);
            }
        }

        if (outD[0] != d[0])
        {
            outD.Insert(0, d[0]);
            outV.Insert(0, (double)v[0]);
        }
        if (outD[^1] != d[^1])
        {
            outD.Add(d[^1]);
            outV.Add((double)v[^1]);
        }

        return (outD.ToArray(), outV.ToArray());
    }

    private static string S(double d) => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Width of a Y label in viewBox units, on the generous side: at 11px a digit of the usual
    /// Android fonts is a little over 6 units wide and a separator about 3.
    /// </summary>
    private static double LabelWidth(string s) => s.Sum(c => char.IsDigit(c) ? 6.6 : 3.4);

    private static string Enc(string s) => System.Net.WebUtility.HtmlEncode(s);

    /// <summary>
    /// Builds the chart SVG as a raw string. Razor reserves the <c>&lt;text&gt;</c> tag as a
    /// directive (it disallows attributes), so the whole SVG is produced here and emitted via
    /// MarkupString. Coordinates are formatted with the invariant culture so a non-"." system
    /// locale never corrupts the markup.
    /// </summary>
    private string BuildSvg()
    {
        var (pd, pv) = Downsample(dates, values);
        if (pv.Length < 2) return "";

        // Extremes are computed once here; they used to be recomputed by every coordinate lookup.
        double min = pv[0], max = pv[0];
        foreach (var x in pv)
        {
            if (x < min) min = x;
            if (x > max) max = x;
        }

        var range = max - min;
        var flat = range <= Math.Abs(max) * 1e-9;

        // Grid lines and Y labels. A flat series gets one mid line instead of three identical ones.
        var gridValues = flat ? new[] { max } : new[] { max, (max + min) / 2, min };
        var gridLabels = Array.ConvertAll(gridValues, g => Fmt.Axis(g, range));

        // The labels are right-aligned against the plot, so the longest decides where it starts:
        // "0.006452" or "2,183,886" would lose its first digits at a fixed margin.
        var padL = Math.Max(MinPadL, gridLabels.Max(LabelWidth) + LabelGap + 2);
        var plotW = W - padL - PadR;

        // X is positioned by date, not by index: ISK has a nine-year gap in the ECB series
        // (2008-12 to 2018-02) that an index-based axis would draw as a single step.
        var t0 = pd[0].DayNumber;
        var tSpan = Math.Max(pd[^1].DayNumber - t0, 1);

        double XOf(int i) => padL + (pd[i].DayNumber - t0) / (double)tSpan * plotW;
        double YOf(double v) => flat
            ? PadT + PlotH / 2
            : PadT + (1 - (v - min) / range) * PlotH;

        // Everything the scrubber needs, carried on the element itself: the pointer handler then
        // runs entirely in JS with no interop per move, and the payload is rebuilt automatically
        // whenever a new range replaces the SVG.
        var points = new ChartPoints
        {
            X = new double[pv.Length],
            Y = new double[pv.Length],
            D = new string[pv.Length],
            V = new string[pv.Length],
        };
        for (int i = 0; i < pv.Length; i++)
        {
            points.X[i] = Math.Round(XOf(i), 2);
            points.Y[i] = Math.Round(YOf(pv[i]), 2);
            points.D[i] = Fmt.Date(pd[i]);
            points.V[i] = Fmt.Rate((decimal)pv[i]);
        }

        var sb = new StringBuilder(MaxPlotPoints * 16);
        sb.Append("<svg class=\"chart\" viewBox=\"0 0 ").Append(S(W)).Append(' ').Append(S(H))
          .Append("\" xmlns=\"http://www.w3.org/2000/svg\" role=\"img\" aria-label=\"")
          .Append(Enc(string.Format(AppStrings.ChartAriaLabel, CurrencyCode, HomeCode, AllRanges.First(r => r.Key == selectedRange).Label)))
          .Append("\" data-points=\"")
          .Append(Enc(System.Text.Json.JsonSerializer.Serialize(points)))
          .Append("\">");

        // Area gradient, so the fill fades out instead of ending on a hard edge.
        sb.Append("<defs><linearGradient id=\"chartFill\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\">")
          .Append("<stop offset=\"0\" stop-color=\"#34d399\" stop-opacity=\".28\"/>")
          .Append("<stop offset=\"1\" stop-color=\"#34d399\" stop-opacity=\"0\"/>")
          .Append("</linearGradient></defs>");

        for (int i = 0; i < gridValues.Length; i++)
        {
            var y = YOf(gridValues[i]);
            sb.Append("<line x1=\"").Append(S(padL)).Append("\" x2=\"").Append(S(W - PadR))
              .Append("\" y1=\"").Append(S(y)).Append("\" y2=\"").Append(S(y)).Append("\" class=\"grid\"/>");
            sb.Append("<text x=\"").Append(S(padL - LabelGap)).Append("\" y=\"").Append(S(y + 3))
              .Append("\" class=\"axis-y\" text-anchor=\"end\">")
              .Append(Enc(gridLabels[i])).Append("</text>");
        }

        var line = new StringBuilder(MaxPlotPoints * 14);
        for (int i = 0; i < pv.Length; i++)
        {
            if (i > 0) line.Append(' ');
            line.Append(S(XOf(i))).Append(',').Append(S(YOf(pv[i])));
        }

        var bottom = S(PadT + PlotH);
        sb.Append("<polyline points=\"").Append(line)
          .Append(' ').Append(S(XOf(pv.Length - 1))).Append(',').Append(bottom)
          .Append(' ').Append(S(XOf(0))).Append(',').Append(bottom)
          .Append("\" class=\"area\"/>");
        sb.Append("<polyline points=\"").Append(line).Append("\" class=\"line\"/>");

        // X labels, each anchored under the sample it actually names.
        var mid = pv.Length / 2;
        var xAxisY = S(H - 8);
        sb.Append("<text x=\"").Append(S(padL)).Append("\" y=\"").Append(xAxisY)
          .Append("\" class=\"axis-x\">").Append(Enc(XLabel(pd, 0))).Append("</text>");
        sb.Append("<text x=\"").Append(S(XOf(mid))).Append("\" y=\"").Append(xAxisY)
          .Append("\" class=\"axis-x\" text-anchor=\"middle\">").Append(Enc(XLabel(pd, mid))).Append("</text>");
        sb.Append("<text x=\"").Append(S(W - PadR)).Append("\" y=\"").Append(xAxisY)
          .Append("\" class=\"axis-x\" text-anchor=\"end\">").Append(Enc(XLabel(pd, pd.Length - 1))).Append("</text>");

        // Scrubber overlay, driven by chart.js. Rendered last so it sits above the series, and
        // hidden until the first touch.
        sb.Append("<g class=\"cursor\" opacity=\"0\" pointer-events=\"none\">")
          .Append("<line class=\"cursor-line\" x1=\"0\" x2=\"0\" y1=\"").Append(S(PadT))
          .Append("\" y2=\"").Append(S(PadT + PlotH)).Append("\"/>")
          .Append("<circle class=\"cursor-dot\" cx=\"0\" cy=\"0\" r=\"3.5\"/>")
          .Append("</g>");

        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>Per-point data handed to the scrubber: viewBox coordinates plus display strings.</summary>
    private sealed class ChartPoints
    {
        public double[] X { get; set; } = Array.Empty<double>();
        public double[] Y { get; set; } = Array.Empty<double>();
        public string[] D { get; set; } = Array.Empty<string>();
        public string[] V { get; set; } = Array.Empty<string>();
    }

    /// <summary>Axis date format matched to the range, so a 1M chart is not three identical months.</summary>
    private string XLabel(DateOnly[] d, int i)
    {
        if (i < 0 || i >= d.Length) return "";
        return selectedRange switch
        {
            "1M" or "3M" => Fmt.DayMonth(d[i]),
            "6M" or "1Y" => Fmt.MonthYear(d[i]),
            _ => d[i].Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    public async ValueTask DisposeAsync()
    {
        cts?.Cancel();
        cts?.Dispose();
        cts = null;

        if (chartModule is not null)
        {
            try { await chartModule.DisposeAsync(); } catch (Exception) { /* WebView gone */ }
            chartModule = null;
        }
    }
}
