using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;
using CurrencyConverter.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CurrencyConverter.Components.Pages;

public partial class Home : ComponentBase, IAsyncDisposable
{
    [Inject] private ExchangeRateService Api { get; set; } = null!;
    [Inject] private PreferencesStorage Storage { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;

    /// <summary>How long to wait after the last keystroke before writing the amount to Preferences.</summary>
    private static readonly TimeSpan SaveDebounce = TimeSpan.FromMilliseconds(400);

    private string homeCode = PreferencesStorage.DefaultHome;
    private decimal homeAmount = 1m;

    /// <summary>The home row is always <c>entries[0]</c>; everything after it is reorderable.</summary>
    private readonly List<CurrencyEntry> entries = new();

    private Dictionary<string, decimal> latestRates = new();
    private DateOnly ratesDate;
    private bool ratesFromCache;  // rows show the saved rate set, not one fetched this session

    private bool loading = true;
    private bool busy;            // a rate request is in flight — gates every control that starts one
    private bool editMode;
    private bool pickerOpen;
    private string? error;
    private string? notice;       // non-fatal, e.g. running on cached rates
    private string? chartCode;    // currency shown in the chart sheet; null = closed

    /// <summary>The row the keypad is open on, with its editor. Both null while it is closed.</summary>
    private CurrencyEntry? amountRow;
    private AmountEditor? amountEditor;
    private bool revealPending;   // scroll that row clear of the keypad after the next render

    private CancellationTokenSource? requestCts;
    private int generation;       // only the newest request may write page state
    private CancellationTokenSource? saveCts;

    // Drag-to-reorder interop
    private ElementReference listRef;
    private IJSObjectReference? module;
    private IJSObjectReference? reorderHandle;
    private DotNetObjectReference<Home>? selfRef;

    // Keeps the row being typed into clear of the keypad.
    private IJSObjectReference? keypadModule;

    private string StampText => ratesFromCache
        ? string.Format(AppStrings.SavedStamp, ratesDate.ToString("d MMM yyyy"))
        : string.Format(AppStrings.RatesStamp, ratesDate.ToString("d MMM yyyy"));

    /// <summary>
    /// The chart needs an ECB series for the row's currency *and* for the base it is quoted
    /// against, so it is only offered when both sides are ECB currencies.
    /// </summary>
    private bool ChartAvailableFor(CurrencyEntry e) =>
        !e.IsHome && HistoryService.SourceFor(homeCode, e.Code) != HistorySource.None;

    protected override async Task OnInitializedAsync() => await LoadAsync(initial: true);

    // ---- loading ---------------------------------------------------------------------------

    private async Task LoadAsync(bool initial)
    {
        var (ct, gen) = BeginRequest();
        busy = true;
        error = null;
        notice = null;

        homeCode = Storage.GetHome();
        homeAmount = Storage.GetHomeAmount();
        var selected = Storage.GetList();

        // On a cold start, put the last rates we saw on screen straight away, so the list is usable
        // at once and the fetch below only freshens it. This all runs before the first await, so
        // the first render already shows the rows. With no cache there is nothing to show yet.
        var showingCache = initial && ShowCachedRates(selected);
        if (initial) loading = !showingCache;

        try
        {
            var (rates, date) = await Api.GetLatestAsync(homeCode, ct);
            if (!IsCurrent(gen)) return;

            if (showingCache)
            {
                // In place: by now the user may be typing an amount or editing the list, and
                // rebuilding from `selected` would undo that.
                ApplyRates(rates, date);
            }
            else
            {
                latestRates = rates;
                ratesDate = date;
                ratesFromCache = false;
                RebuildEntries(homeCode, selected);
            }
            Storage.SetCachedRates(homeCode, date, rates);
        }
        catch (OperationCanceledException)
        {
            // superseded or torn down
        }
        catch (Exception ex)
        {
            if (!IsCurrent(gen)) return;

            // Fall back to the last rates we saw, so a cold start with no network is still usable.
            if (showingCache || ShowCachedRates(selected))
                notice = AppStrings.OfflineSavedRates;
            else
                error = Describe(ex);
        }
        finally
        {
            if (IsCurrent(gen)) { loading = false; busy = false; }
        }
    }

    /// <summary>
    /// Builds the rows from the saved rate set, if one was stored for the current home currency.
    /// </summary>
    private bool ShowCachedRates(IEnumerable<string> codes)
    {
        if (Storage.GetCachedRates(homeCode) is not { } cached) return false;

        latestRates = cached.Rates;
        ratesDate = cached.Date;
        ratesFromCache = true;
        RebuildEntries(homeCode, codes);
        return true;
    }

    private async Task HandleRefreshAsync()
    {
        if (busy) return;

        var (ct, gen) = BeginRequest();
        var requestedHome = homeCode;
        busy = true;
        error = null;
        notice = null;

        try
        {
            var (rates, date) = await Api.GetLatestAsync(requestedHome, ct);
            // Guard against applying rates fetched for a base the user has since moved away from.
            if (!IsCurrent(gen) || requestedHome != homeCode) return;

            ApplyRates(rates, date);
            Storage.SetCachedRates(requestedHome, date, rates);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (IsCurrent(gen)) error = Describe(ex);
        }
        finally
        {
            if (IsCurrent(gen)) busy = false;
        }
    }

    /// <summary>Promotes a row to home currency. Only reachable in edit mode.</summary>
    private async Task MakeHomeAsync(string newHome)
    {
        if (newHome == homeCode || !CurrencyCatalog.All.ContainsKey(newHome)) return;

        var (ct, gen) = BeginRequest();
        var oldHome = homeCode;
        var oldExchange = entries.Where(x => !x.IsHome).Select(x => x.Code).ToList();

        busy = true;
        error = null;
        notice = null;

        try
        {
            var (rates, date) = await Api.GetLatestAsync(newHome, ct);
            if (!IsCurrent(gen)) return;

            // Preserve the real value: the same money, expressed in the new home currency.
            if (rates.TryGetValue(oldHome, out var oldHomeRate) && oldHomeRate > 0m)
                homeAmount = homeAmount / oldHomeRate;

            homeCode = newHome;
            latestRates = rates;
            ratesDate = date;
            ratesFromCache = false;

            // The old home takes the new home's place in the list, keeping the user's order.
            var newCodes = oldExchange.Select(c => c == newHome ? oldHome : c).ToList();
            if (!newCodes.Contains(oldHome)) newCodes.Add(oldHome);

            RebuildEntries(newHome, newCodes);

            Storage.SetHome(homeCode);
            Storage.SetList(newCodes.Where(c => c != newHome));
            Storage.SetHomeAmount(homeAmount);
            Storage.SetCachedRates(homeCode, date, rates);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (IsCurrent(gen)) error = Describe(ex);
        }
        finally
        {
            if (IsCurrent(gen)) busy = false;
        }
    }

    /// <summary>Starts a new rate request, cancelling any previous one.</summary>
    private (CancellationToken Token, int Gen) BeginRequest()
    {
        requestCts?.Cancel();
        requestCts?.Dispose();
        requestCts = new CancellationTokenSource();
        return (requestCts.Token, ++generation);
    }

    private bool IsCurrent(int gen) => gen == generation;

    private static string Describe(Exception ex) =>
        ex is RatesException ? ex.Message : AppStrings.ErrGeneric;

    // ---- entries ---------------------------------------------------------------------------

    private void RebuildEntries(string home, IEnumerable<string> codes)
    {
        entries.Clear();
        entries.Add(new CurrencyEntry { Info = CurrencyCatalog.Get(home), Rate = 1m, IsHome = true });

        foreach (var code in codes.Distinct().Where(c => c != home))
        {
            var known = latestRates.TryGetValue(code, out var r) && r > 0m;
            entries.Add(new CurrencyEntry
            {
                Info = CurrencyCatalog.Get(code),
                Rate = known ? r : 0m,
                RateAvailable = known,
                IsHome = false,
            });
        }

        RecomputeAmounts();
    }

    /// <summary>
    /// Puts a freshly fetched rate set onto the rows already on screen, leaving the list, its
    /// order and any open keypad alone. A currency the feed did not quote keeps its previous rate.
    /// </summary>
    private void ApplyRates(Dictionary<string, decimal> rates, DateOnly date)
    {
        latestRates = rates;
        ratesDate = date;
        ratesFromCache = false;

        foreach (var e in entries.Where(e => !e.IsHome))
        {
            if (rates.TryGetValue(e.Code, out var r) && r > 0m)
            {
                e.Rate = r;
                e.RateAvailable = true;
            }
        }

        // Rates can land mid-entry — on a cold start they arrive just after the cached ones are
        // shown, when the user may already be typing. Hold the row being typed into at its last
        // good amount and re-equalise everything else around it, rather than closing the keypad
        // under their fingers. Otherwise keep homeAmount and re-equalise the others.
        if (amountRow is { } row)
            ApplyAmount(row, row.Amount);
        else
            RecomputeAmounts();
    }

    /// <summary>Recomputes every row's amount from <see cref="homeAmount"/> and each rate.</summary>
    private void RecomputeAmounts()
    {
        // This rewrites every row's text, the half-typed one included, so anything on the keypad
        // is over. Closing it here rather than at each caller keeps the two from ever disagreeing
        // about what a row says — a load and a change of home currency both land here. (Fresh
        // rates for rows already on screen go through ApplyRates, which keeps the keypad open.)
        EndAmountEntry();

        foreach (var e in entries)
        {
            if (!e.CanEdit) { e.Amount = 0m; e.AmountText = ""; continue; }

            e.Amount = e.IsHome ? homeAmount : homeAmount * e.Rate;
            e.AmountText = Fmt.Amount(e.Amount, e.Info.Decimals);
        }
    }

    // ---- amount entry ------------------------------------------------------------------------

    /// <summary>
    /// Opens the keypad on a row. The editor starts from exactly the text the row was showing, so
    /// a backspace edits that number instead of some rounder version of it.
    /// </summary>
    private void BeginAmountEntry(CurrencyEntry entry)
    {
        if (editMode || !entry.CanEdit || ReferenceEquals(entry, amountRow)) return;

        EndAmountEntry();
        amountRow = entry;
        amountEditor = new AmountEditor(
            Fmt.Editable(entry.Amount, entry.Info.Decimals), entry.Info.Decimals);
        revealPending = true;
    }

    private void HandleKey(KeypadKey key)
    {
        if (amountEditor is null || amountRow is null) return;

        if (key == KeypadKey.Accept)
        {
            EndAmountEntry();
            return;
        }

        amountEditor.Press(key);

        // An expression with no usable value — "100 ÷ 0", or a total past what can be converted —
        // leaves every row on its last good amount, and the keypad says why.
        if (!amountEditor.TryValue(out var val)) return;

        amountRow.AmountText = amountEditor.Display;
        ApplyAmount(amountRow, val);
    }

    /// <summary>Re-expresses one row's new amount in every other row.</summary>
    private void ApplyAmount(CurrencyEntry source, decimal val)
    {
        try
        {
            homeAmount = source.IsHome ? val : val / source.Rate;

            foreach (var e in entries)
            {
                if (ReferenceEquals(e, source)) { e.Amount = val; continue; }
                if (!e.CanEdit) continue;

                e.Amount = e.IsHome ? homeAmount : homeAmount * e.Rate;
                e.AmountText = Fmt.Amount(e.Amount, e.Info.Decimals);
            }
        }
        catch (OverflowException)
        {
            // Fmt.MaxAmount should make this unreachable; refuse the edit rather than tear down
            // the renderer if some future rate makes a product exceed decimal's range.
            error = AppStrings.ErrAmountTooLarge;
            return;
        }

        QueueSaveAmount();
    }

    /// <summary>
    /// Closes the keypad and puts the row back into its display form. An expression left
    /// unresolved never reached <see cref="ApplyAmount"/>, so the row reverts to the last amount
    /// that did.
    /// </summary>
    private void EndAmountEntry()
    {
        if (amountRow is { CanEdit: true } row)
            row.AmountText = Fmt.Amount(row.Amount, row.Info.Decimals);

        amountRow = null;
        amountEditor = null;
    }

    /// <summary>The running total, shown on the keypad only once an operator is pending.</summary>
    private string EntryResult =>
        amountRow is not null && amountEditor is { HasPending: true } ed && ed.TryValue(out var v)
            ? Fmt.Amount(v, amountRow.Info.Decimals)
            : "";

    private bool EntryInvalid => amountEditor is not null && !amountEditor.TryValue(out _);

    private void ToggleEdit()
    {
        EndAmountEntry();
        editMode = !editMode;
        if (!editMode) PersistList();
    }

    private void HandlePick(string code)
    {
        pickerOpen = false;
        if (string.IsNullOrEmpty(code) || entries.Any(e => e.Code == code)) return;

        var known = latestRates.TryGetValue(code, out var r) && r > 0m;
        var entry = new CurrencyEntry
        {
            Info = CurrencyCatalog.Get(code),
            Rate = known ? r : 0m,
            RateAvailable = known,
            IsHome = false,
        };
        if (known)
        {
            entry.Amount = homeAmount * entry.Rate;
            entry.AmountText = Fmt.Amount(entry.Amount, entry.Info.Decimals);
        }
        entries.Add(entry);
        PersistList();
    }

    private void HandleRemove(CurrencyEntry entry)
    {
        if (entry.IsHome) return;
        entries.Remove(entry);
        PersistList();
    }

    private void HandleShowChart(string code)
    {
        EndAmountEntry();   // the chart sheet covers the screen the keypad is fixed to
        chartCode = code;
    }

    private void PersistList() => Storage.SetList(entries.Where(e => !e.IsHome).Select(e => e.Code));

    // ---- drag reorder ----------------------------------------------------------------------

    /// <summary>
    /// Called from reorder.js on drop. Indices count only the draggable rows, so they are offset
    /// by one against <see cref="entries"/>, whose first element is the pinned home row.
    /// </summary>
    [JSInvokable]
    public void MoveRow(int from, int to)
    {
        var f = from + 1;
        var t = to + 1;
        if (f < 1 || f >= entries.Count || t < 1 || t >= entries.Count || f == t) return;

        var moved = entries[f];
        entries.RemoveAt(f);
        entries.Insert(t, moved);

        PersistList();
        StateHasChanged();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (revealPending)
        {
            revealPending = false;
            try
            {
                keypadModule ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/keypad.js");
                await keypadModule.InvokeVoidAsync("reveal");
            }
            catch (Exception)
            {
                // Only a scroll: the keypad works whether or not the row was brought into view.
            }
        }

        if (editMode && reorderHandle is null && !string.IsNullOrEmpty(listRef.Id))
        {
            try
            {
                module ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/reorder.js");
                selfRef ??= DotNetObjectReference.Create(this);
                reorderHandle = await module.InvokeAsync<IJSObjectReference>("attach", listRef, selfRef);
            }
            catch (Exception)
            {
                // Reordering is an enhancement; the rest of edit mode still works without it.
            }
        }
        else if (!editMode && reorderHandle is not null)
        {
            await DetachReorderAsync();
        }
    }

    private async Task DetachReorderAsync()
    {
        var handle = reorderHandle;
        reorderHandle = null;
        if (handle is null) return;

        try
        {
            await handle.InvokeVoidAsync("dispose");
            await handle.DisposeAsync();
        }
        catch (Exception)
        {
            // The WebView may already be gone during teardown.
        }
    }

    // ---- debounced persistence -------------------------------------------------------------

    /// <summary>
    /// Amount edits arrive per keystroke (<c>@oninput</c>). Writing SharedPreferences on every
    /// character also persisted every half-typed intermediate value, so the write is debounced
    /// and flushed on teardown.
    /// </summary>
    private async void QueueSaveAmount()
    {
        saveCts?.Cancel();
        saveCts?.Dispose();
        var local = saveCts = new CancellationTokenSource();

        try
        {
            await Task.Delay(SaveDebounce, local.Token);
            Storage.SetHomeAmount(homeAmount);
        }
        catch (Exception)
        {
            // Superseded by a newer keystroke, or the write failed — persistence is best-effort.
        }
    }

    public async ValueTask DisposeAsync()
    {
        requestCts?.Cancel();
        requestCts?.Dispose();
        requestCts = null;

        saveCts?.Cancel();
        saveCts?.Dispose();
        saveCts = null;

        try { Storage.SetHomeAmount(homeAmount); } catch (Exception) { /* best-effort flush */ }

        await DetachReorderAsync();
        if (module is not null)
        {
            try { await module.DisposeAsync(); } catch (Exception) { /* WebView gone */ }
            module = null;
        }
        if (keypadModule is not null)
        {
            try { await keypadModule.DisposeAsync(); } catch (Exception) { /* WebView gone */ }
            keypadModule = null;
        }
        selfRef?.Dispose();
        selfRef = null;
    }
}
