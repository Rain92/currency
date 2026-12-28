using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace CurrencyConverter.Components;

public partial class CurrencyPicker : ComponentBase
{
    [Inject] private IJSRuntime JS { get; set; } = null!;

    [Parameter] public string Title { get; set; } = AppStrings.AddCurrency;

    /// <summary>Codes already in the list, hidden from the results.</summary>
    [Parameter] public IReadOnlyCollection<string> Exclude { get; set; } = Array.Empty<string>();

    [Parameter] public EventCallback<string> OnPick { get; set; }
    [Parameter] public EventCallback OnClose { get; set; }

    private string query = "";
    private ElementReference searchBox;

    private HashSet<string> ExcludeSet => Exclude as HashSet<string> ?? new HashSet<string>(Exclude, StringComparer.Ordinal);

    private IEnumerable<CurrencyInfo> Results => CurrencyCatalog.Search(query, ExcludeSet);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        try
        {
            // The WebView will not focus a freshly rendered input without a turn of the event loop.
            var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/reorder.js");
            await module.InvokeVoidAsync("focus", searchBox);
        }
        catch (Exception)
        {
            // Focus is a nicety; the picker works without it.
        }
    }

    private void HandleQuery(ChangeEventArgs e) => query = e.Value?.ToString() ?? "";

    private void ClearQuery() => query = "";

    private Task Choose(string code) => OnPick.InvokeAsync(code);

    private Task HandleKeyDown(KeyboardEventArgs e) =>
        e.Key == "Escape" ? OnClose.InvokeAsync() : Task.CompletedTask;
}
