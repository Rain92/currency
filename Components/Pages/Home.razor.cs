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
    [Inject] private BackNavigation Back { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;

    /// <summary>How long to wait after the last keystroke before writing the amount to Preferences.</summary>
    private static readonly TimeSpan SaveDebounce = TimeSpan.FromMilliseconds(400);

    private string homeCode = PreferencesStorage.DefaultHome;
    private decimal homeAmount = 1m;

    /// <summary>
    /// The home row is always <c>entries[0]</c>; everything after it is reorderable. Read from
    /// storage once and from then on only changed in place, whether or not there are rates: an
    /// answer from the network never decides what is in the list.
    /// </summary>
    private readonly List<CurrencyEntry> entries = new();

    private RateTable? rates;     // null until the first set arrives, from the cache or the feed
    private bool ratesFromCache;  // rows show the saved rate set, not one fetched this session

    private bool loading;         // first launch, nothing to show yet
    private bool busy;            // a rate request is in flight
    private bool editMode;
    private bool pickerOpen;
    private string? error;
    private string? notice;       // non-fatal, e.g. running on cached rates
    private string? chartCode;    // currency shown in the chart sheet; null = closed

    /// <summary>The row the keypad is open on, with its editor. Both null while it is closed.</summary>
    private CurrencyEntry? amountRow;
    private AmountEditor? amountEditor;
    private bool revealPending;   // scroll that row clear of the keypad after the next render

    private readonly CancellationTokenSource disposed = new();
    private CancellationTokenSource? saveCts;

    // Drag-to-reorder interop
    private ElementReference listRef;
    private IJSObjectReference? module;
    private IJSObjectReference? reorderHandle;
    private bool attachingReorder;
    private DotNetObjectReference<Home>? selfRef;

    // Keeps the row being typed into clear of the keypad.
    private IJSObjectReference? keypadModule;

    private string StampText => rates is null
        ? ""
        : string.Format(ratesFromCache ? AppStrings.SavedStamp : AppStrings.RatesStamp, Fmt.Date(rates.Date));

    /// <summary>Offered only when one of the history feeds carries both sides of the pair.</summary>
    private bool ChartAvailableFor(CurrencyEntry e) =>
        !e.IsHome && HistoryService.SourceFor(homeCode, e.Code) != HistorySource.None;

    protected override async Task OnInitializedAsync()
    {
        Back.Handler = HandleBack;

        homeCode = Storage.GetHome();
        homeAmount = Storage.GetHomeAmount();
        entries.Add(new CurrencyEntry { Info = CurrencyCatalog.Get(homeCode), IsHome = true });
        entries.AddRange(Storage.GetList()
            .Where(c => c != homeCode)
            .Select(c => new CurrencyEntry { Info = CurrencyCatalog.Get(c) }));

        // On a cold start, put the last rates we saw on screen straight away, so the list is usable
        // at once and the fetch below only freshens it. This all runs before the first await, so
        // the first render already shows the rows.
        if (Storage.GetCachedRates() is { } cached)
            ApplyRates(cached, fromCache: true);
        else
            UpdateRates();

        loading = rates is null;
        await RefreshAsync();
    }

    // ---- loading ---------------------------------------------------------------------------

    /// <summary>
    /// Fetches the latest rates and puts them onto the rows already on screen. By the time they
    /// arrive the user may be typing an amount or editing the list, and that has to survive.
    /// </summary>
    private async Task RefreshAsync()
    {
        if (busy) return;

        busy = true;
        error = null;
        notice = null;

        try
        {
            var table = await Api.GetLatestAsync(disposed.Token);
            ApplyRates(table, fromCache: false);
            Storage.SetCachedRates(table);
        }
        catch (OperationCanceledException)
        {
            // torn down
        }
        catch (Exception ex)
        {
            var reason = ex is RatesException ? ex.Message : AppStrings.ErrGeneric;

            // With rates on screen the app is still usable, so this is a notice and not an error.
            if (rates is null) error = reason;
            else notice = string.Format(AppStrings.ShowingSavedRates, reason);
        }
        finally
        {
            loading = false;
            busy = false;
        }
    }

    /// <summary>
    /// Puts a rate set onto the rows, leaving the list, its order and any open keypad alone.
    /// </summary>
    private void ApplyRates(RateTable table, bool fromCache)
    {
        rates = table;
        ratesFromCache = fromCache;
        UpdateRates();

        // Hold the row being typed into at its last good amount and re-equalise everything else
        // around it, rather than closing the keypad under the user's fingers. Otherwise keep
        // homeAmount and re-equalise the others.
        if (amountRow is { CanEdit: true } row)
            ApplyAmount(row, row.Amount);
        else
            RecomputeAmounts();
    }

    /// <summary>Sets every row's rate for the current home currency.</summary>
    private void UpdateRates()
    {
        foreach (var e in entries)
        {
            var rate = e.IsHome ? 1m : rates?.Rate(homeCode, e.Code);
            e.Rate = rate ?? 0m;
            e.RateAvailable = rate is not null;
        }
    }

    /// <summary>Recomputes every row's amount from <see cref="homeAmount"/> and each rate.</summary>
    private void RecomputeAmounts()
    {
        // This rewrites every row's text, the half-typed one included, so anything on the keypad
        // is over. Closing it here rather than at each caller keeps the two from ever disagreeing
        // about what a row says.
        EndAmountEntry();

        foreach (var e in entries)
        {
            if (!e.CanEdit) { e.Amount = 0m; e.AmountText = ""; continue; }

            e.Amount = homeAmount * e.Rate;
            e.AmountText = Fmt.Amount(e.Amount, e.Info.Decimals);
        }
    }

    // ---- editing the list ------------------------------------------------------------------

    private void ToggleEdit()
    {
        EndAmountEntry();
        editMode = !editMode;
    }

    /// <summary>
    /// Promotes a row to home currency. The two rows trade places, so the user's order is kept, and
    /// the home amount becomes what the row was showing: the same money in the new currency.
    /// </summary>
    private void MakeHome(CurrencyEntry entry)
    {
        var index = entries.IndexOf(entry);
        if (index < 1 || !entry.RateAvailable) return;

        var oldHome = entries[0];
        entries[0] = entry;
        entries[index] = oldHome;
        oldHome.IsHome = false;
        entry.IsHome = true;

        homeCode = entry.Code;
        homeAmount = entry.Amount;
        UpdateRates();
        RecomputeAmounts();

        Storage.SetHome(homeCode);
        Storage.SetHomeAmount(homeAmount);
        PersistList();
    }

    private void HandlePick(string code)
    {
        pickerOpen = false;
        if (string.IsNullOrEmpty(code) || entries.Any(e => e.Code == code)) return;

        entries.Add(new CurrencyEntry { Info = CurrencyCatalog.Get(code) });
        UpdateRates();
        RecomputeAmounts();
        PersistList();
    }

    private void HandleRemove(CurrencyEntry entry)
    {
        if (entry.IsHome) return;
        entries.Remove(entry);
        PersistList();
    }

    private void PersistList() => Storage.SetList(entries.Where(e => !e.IsHome).Select(e => e.Code));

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
                if (!e.CanEdit) { e.Amount = 0m; e.AmountText = ""; continue; }

                e.Amount = homeAmount * e.Rate;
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

    /// <summary>
    /// Not while the seeded amount is untouched: converted from another row it can be larger than
    /// what may be typed, and nothing the user did is wrong yet.
    /// </summary>
    private bool EntryInvalid => amountEditor is { IsFresh: false } ed && !ed.TryValue(out _);

    // ---- sheets and Back -------------------------------------------------------------------

    private void HandleShowChart(string code)
    {
        EndAmountEntry();   // the chart sheet covers the screen the keypad is fixed to
        chartCode = code;
    }

    /// <summary>Android's Back button or gesture: closes the topmost thing that is open.</summary>
    private bool HandleBack()
    {
        if (pickerOpen) pickerOpen = false;
        else if (chartCode is not null) chartCode = null;
        else if (amountEditor is not null) EndAmountEntry();
        else if (editMode) ToggleEdit();
        else return false;

        _ = InvokeAsync(StateHasChanged);
        return true;
    }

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

        if (editMode && reorderHandle is null && !attachingReorder && !string.IsNullOrEmpty(listRef.Id))
        {
            // Another render can come in during the awaits below, and must not attach a second time:
            // every drag would then move its row twice.
            attachingReorder = true;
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
            finally
            {
                attachingReorder = false;
            }
        }

        // Not an else: edit mode may have ended while the handlers were being attached.
        if (!editMode && reorderHandle is not null)
            await DetachReorderAsync();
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
    /// Amount edits arrive per key press. Writing SharedPreferences on every one of them would also
    /// persist every half-typed intermediate value, so the write is debounced and flushed on teardown.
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
        if (Back.Handler == HandleBack) Back.Handler = null;

        disposed.Cancel();
        disposed.Dispose();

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
