using AngleSharp.Dom;
using Bunit;
using CurrencyConverter.Components.Pages;
using CurrencyConverter.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace CurrencyConverter.Tests;

/// <summary>The main page, rendered for real, against a rate service the test controls.</summary>
public sealed class HomeTests : IDisposable
{
    private readonly Device device = new("en-US");
    private readonly MemoryPreferences prefs = new();
    private readonly List<BunitContext> contexts = new();

    private BackNavigation back = null!;

    /// <summary>The next answers of the rate service; a null is a dead connection.</summary>
    private readonly Queue<Task<string?>> answers = new();

    private void Online(string json = Rates.Json) => answers.Enqueue(Task.FromResult<string?>(json));
    private void Offline() => answers.Enqueue(Task.FromResult<string?>(null));
    private TaskCompletionSource<string?> Slow()
    {
        var tcs = new TaskCompletionSource<string?>();
        answers.Enqueue(tcs.Task);
        return tcs;
    }

    /// <summary>Starts the app; a second call is a restart with the same stored data.</summary>
    private IRenderedComponent<Home> Launch(Action<BunitContext>? configure = null)
    {
        var ctx = new BunitContext();
        contexts.Add(ctx);
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var http = new FakeFeed(async uri =>
        {
            if (!uri.AbsolutePath.StartsWith("/latest")) throw new HttpRequestException("no history in this test");
            return await answers.Dequeue() is { } json ? FakeFeed.Json(json) : throw new HttpRequestException("offline");
        }).Client();

        back = new BackNavigation();
        ctx.Services.AddSingleton(back);
        ctx.Services.AddSingleton(new PreferencesStorage(prefs));
        ctx.Services.AddSingleton(new ExchangeRateService(http));
        ctx.Services.AddSingleton(new HistoryService(new FrankfurterService(http), new FxRatesService(http)));
        configure?.Invoke(ctx);
        return ctx.Render<Home>();
    }

    public void Dispose()
    {
        foreach (var c in contexts) c.Dispose();
        device.Dispose();
    }

    private static string[] Codes(IRenderedComponent<Home> page) =>
        page.FindAll(".row").Select(r => Row.CodeOf(r)).ToArray();

    private static class Row
    {
        public static string CodeOf(IElement row) =>
            row.GetAttribute("data-row") ?? row.QuerySelector(".sub")!.TextContent.Trim().Split(' ')[^1];
    }

    private static IElement Find(IRenderedComponent<Home> page, string code) =>
        page.FindAll(".row").Single(r => Row.CodeOf(r) == code);

    private static string Amount(IRenderedComponent<Home> page, string code) =>
        Find(page, code).QuerySelector(".amount")!.TextContent.Trim();

    private static void Edit(IRenderedComponent<Home> page) => page.Find(".btn-ghost").Click();
    private static void Refresh(IRenderedComponent<Home> page) => page.Find("header .icon-btn").Click();

    private static void Press(IRenderedComponent<Home> page, params string[] keys)
    {
        foreach (var k in keys)
            page.FindAll(".key").First(b => b.TextContent.Trim() == k || b.GetAttribute("aria-label") == k).Click();
    }

    [Fact]
    public void First_launch_shows_the_default_list_converted()
    {
        Online();
        var page = Launch();
        Assert.Equal(["EUR", "USD", "GBP", "JPY", "CHF", "CAD"], Codes(page));
        Assert.Equal("1.07", Amount(page, "USD"));
        Assert.Equal("rates 28 Dec 2026", page.Find(".rates-stamp").TextContent);
    }

    [Fact]
    public void Refresh_after_an_offline_first_launch_fills_the_list()
    {
        Offline(); Online();
        var page = Launch();
        Assert.Equal(6, page.FindAll(".row").Count);
        Assert.Contains("Rate not loaded yet", Find(page, "USD").TextContent);
        Assert.Single(page.FindAll(".banner-error"));

        Refresh(page);
        Assert.Empty(page.FindAll(".banner-error"));
        Assert.Equal("1.07", Amount(page, "USD"));
    }

    [Fact]
    public void Editing_while_offline_keeps_the_rest_of_the_list()
    {
        Offline();
        var page = Launch();
        Edit(page);
        page.Find(".btn-add").Click();
        page.FindAll(".picker-row").Single(r => r.TextContent.Contains("SEK")).Click();
        Edit(page);

        Online();
        Assert.Equal(["EUR", "USD", "GBP", "JPY", "CHF", "CAD", "SEK"], Codes(Launch()));
    }

    [Fact]
    public void Removing_every_currency_survives_a_restart()
    {
        Online();
        var page = Launch();
        Edit(page);
        while (page.FindAll(".icon-btn.danger") is { Count: > 0 } remove) remove[0].Click();

        Online();
        Assert.Equal(["EUR"], Codes(Launch()));
    }

    [Fact]
    public void Edits_made_while_rates_load_are_kept()
    {
        Online();
        var page = Launch();
        var slow = Slow();
        Refresh(page);

        Edit(page);
        Find(page, "USD").QuerySelector(".info-action")!.Click();
        Find(page, "JPY").QuerySelector(".danger")!.Click();
        slow.SetResult(Rates.DoubledJson);
        page.WaitForAssertion(() => Assert.False(page.Find("header svg").ClassList.Contains("spin")));
        Edit(page);

        Assert.Equal(["USD", "EUR", "GBP", "CHF", "CAD"], Codes(page));
        Assert.Equal("USD", new PreferencesStorage(prefs).GetHome());
        Assert.Equal(["EUR", "GBP", "CHF", "CAD"], new PreferencesStorage(prefs).GetList());
    }

    [Fact]
    public void Rates_arriving_mid_entry_leave_the_keypad_open()
    {
        Online();
        var page = Launch();
        var slow = Slow();
        Refresh(page);
        Find(page, "USD").QuerySelector(".amount")!.Click();
        Press(page, "2");
        slow.SetResult(Rates.DoubledJson);

        page.WaitForAssertion(() => Assert.Equal("0.93", Amount(page, "EUR")));
        Assert.Equal("2", Amount(page, "USD"));
        Assert.Single(page.FindAll(".keypad"));
    }

    [Fact]
    public void Making_a_weak_currency_home_keeps_the_value()
    {
        Online();
        var prefsStore = new PreferencesStorage(prefs);
        prefsStore.SetList(["USD", "IRR"]);
        prefsStore.SetHomeAmount(100m);
        var page = Launch();
        Edit(page);
        Find(page, "IRR").QuerySelector(".info-action")!.Click();
        Edit(page);

        Assert.Equal(["IRR", "USD", "EUR"], Codes(page));
        Assert.Equal("218,388,665", Amount(page, "IRR"));
        Assert.Equal("100.00", Amount(page, "EUR"));
        Assert.Equal("106.98", Amount(page, "USD"));
        Assert.Contains("1 IRR = 0.00000049 USD", Find(page, "USD").TextContent);
    }

    [Fact]
    public void A_large_home_amount_survives_a_restart()
    {
        var store = new PreferencesStorage(prefs);
        store.SetHome("VND");
        store.SetList(["USD"]);
        Online();
        var page = Launch();
        Find(page, "USD").QuerySelector(".amount")!.Click();
        Press(page, "4", "0", "0", "0", "0", "0", "0", "0");
        var shown = Amount(page, "VND");
        Assert.Equal(19, shown.Length + 2);   // 1,0xx,xxx,xxx,xxx
        contexts[^1].Dispose();               // flushes the debounced write

        Online();
        page = Launch();
        Assert.Equal(shown, Amount(page, "VND"));

        // Opening the keypad on it is not an error yet, although so much cannot be typed.
        Find(page, "VND").QuerySelector(".amount")!.Click();
        Assert.Empty(page.FindAll(".keypad-warn"));
    }

    [Fact]
    public void Operating_on_a_small_converted_amount_does_not_change_it()
    {
        var store = new PreferencesStorage(prefs);
        store.SetHome("JPY");
        store.SetList(["EUR"]);
        Online();
        var page = Launch();
        Assert.Equal("0.00577", Amount(page, "EUR"));
        Find(page, "EUR").QuerySelector(".amount")!.Click();
        Press(page, "×");
        Assert.Equal("1", Amount(page, "JPY"));
    }

    [Fact]
    public void Offline_with_saved_rates_is_a_notice_and_says_why()
    {
        Online();
        Launch();
        Offline();
        var page = Launch();
        Assert.Equal("1.07", Amount(page, "USD"));
        Assert.Contains("No connection to the rate service. Showing saved rates.", page.Find(".banner-notice").TextContent);
        Assert.Equal("saved 28 Dec 2026", page.Find(".rates-stamp").TextContent);
    }

    [Fact]
    public void Back_closes_one_layer_at_a_time_and_then_leaves()
    {
        Online();
        var page = Launch();
        Edit(page);
        page.Find(".btn-add").Click();
        Assert.True(back.TryGoBack());
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".sheet")));
        Assert.True(back.TryGoBack());
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".btn-add")));

        Find(page, "USD").QuerySelector(".amount")!.Click();
        Assert.True(back.TryGoBack());
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".keypad")));

        Find(page, "USD").QuerySelector(".chart-btn")!.Click();
        Assert.True(back.TryGoBack());
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".sheet")));

        Assert.False(back.TryGoBack());
    }

    [Fact]
    public void Renders_during_attach_do_not_attach_the_drag_handlers_twice()
    {
        Online();
        var js = new SlowModule();
        var page = Launch(ctx => ctx.Services.AddSingleton<IJSRuntime>(js));
        Edit(page);
        page.Render();
        page.Render();
        Assert.Equal(1, js.Attached);
    }

    /// <summary>A JavaScript side whose attach() is called but has not answered yet.</summary>
    private sealed class SlowModule : IJSRuntime, IJSObjectReference
    {
        public int Attached { get; private set; }

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            if (identifier == "import") return new((T)(object)this);
            if (identifier != "attach") return default;
            Attached++;
            return new(new TaskCompletionSource<T>().Task);
        }

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args) =>
            InvokeAsync<T>(identifier, args);

        public ValueTask DisposeAsync() => default;
    }

    [Fact]
    public void German_device_gets_german_text_names_and_dates()
    {
        using var _ = new Device("de-DE");
        Online();
        var page = Launch();
        Assert.Equal("Währungen", page.Find("h1").TextContent);
        Assert.Contains("US-Dollar", Find(page, "USD").TextContent);
        Assert.Equal("1,07", Amount(page, "USD"));
        Assert.Equal("Kurse 28. Dez. 2026", page.Find(".rates-stamp").TextContent);
    }
}
