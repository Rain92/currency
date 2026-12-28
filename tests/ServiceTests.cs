using System.Globalization;
using CurrencyConverter.Components;
using CurrencyConverter.Models;
using CurrencyConverter.Services;
using Xunit;

namespace CurrencyConverter.Tests;

public sealed class ServiceTests
{
    private static readonly DateOnly Start = new(2026, 11, 28), End = new(2026, 12, 28);

    [Fact]
    public async Task Latest_rates_are_always_asked_for_against_the_euro()
    {
        var feed = new FakeFeed(_ => Task.FromResult(FakeFeed.Json(Rates.Json)));
        var table = await new ExchangeRateService(feed.Client()).GetLatestAsync(TestContext.Current.CancellationToken);
        Assert.Equal("/latest/EUR", Assert.Single(feed.Requests));
        Assert.Equal(new DateOnly(2026, 12, 28), table.Date);

        Assert.Equal(0.00000048987, (double)table.Rate("IRR", "USD")!.Value, 10);
        Assert.Equal(1m, table.Rate("IRR", "IRR"));
        Assert.Null(table.Rate("EUR", "XXX"));
        Assert.Null(table.Rate("XXX", "EUR"));
    }

    [Theory]
    [InlineData("""{"result":"error","error-type":"unsupported-code"}""")]
    [InlineData("""{"result":"success","rates":null}""")]
    [InlineData("""{"result":"success","rates":{}}""")]
    [InlineData("not json")]
    public async Task A_useless_answer_is_a_readable_error(string body)
    {
        var feed = new FakeFeed(_ => Task.FromResult(FakeFeed.Json(body)));
        await Assert.ThrowsAsync<RatesException>(() => new ExchangeRateService(feed.Client()).GetLatestAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("th-TH")]
    [InlineData("fa-IR")]
    public async Task History_is_asked_for_in_gregorian_dates(string culture)
    {
        using var _ = new Device(culture);
        var feed = new FakeFeed(_ => Task.FromResult(FakeFeed.Json("""{"success":true,"rates":{}}""")));
        await new FrankfurterService(feed.Client()).GetHistoryAsync("EUR", "USD", Start, End, TestContext.Current.CancellationToken);
        await new FxRatesService(feed.Client()).GetHistoryAsync("EUR", "VND", Start, End, TestContext.Current.CancellationToken);
        Assert.Equal(
            ["/2026-11-28..2026-12-28?base=EUR&symbols=USD",
             "/timeseries?start_date=2026-11-28&end_date=2026-12-28&base=EUR&currencies=VND"],
            feed.Requests);
    }

    [Fact]
    public void Rates_cached_by_an_older_version_for_another_home_are_not_mistaken_for_euro_rates()
    {
        var prefs = new MemoryPreferences();
        prefs.Set("cached_rates", """{"Home":"USD","Date":"2026-12-28","Rates":{"EUR":0.93,"USD":1}}""");
        Assert.Null(new PreferencesStorage(prefs).GetCachedRates());
        prefs.Set("cached_rates", """{"Home":"EUR","Date":"2026-12-28","Rates":{"EUR":1,"USD":1.07}}""");
        Assert.Equal(1.07m, new PreferencesStorage(prefs).GetCachedRates()!.Rate("EUR", "USD"));
        prefs.Set("cached_rates", "{broken");
        Assert.Null(new PreferencesStorage(prefs).GetCachedRates());
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("XXX,ZWL", PreferencesStorage.DefaultList)]
    [InlineData("usd, ZWL ,USD,SEK", "USD,SEK")]
    public void Saved_lists_are_cleaned_up(string stored, string expected)
    {
        var prefs = new MemoryPreferences();
        prefs.Set("currency_list", stored);
        Assert.Equal(expected, string.Join(",", new PreferencesStorage(prefs).GetList()));
    }

    [Fact]
    public void Contradicting_or_withdrawn_currencies_have_no_chart()
    {
        Assert.False(CurrencyCatalog.All.ContainsKey("ZWL"));
        Assert.Equal(HistorySource.None, HistoryService.SourceFor("EUR", "SDG"));
        Assert.Equal(HistorySource.Ecb, HistoryService.SourceFor("EUR", "USD"));
        Assert.Equal(HistorySource.Fx, HistoryService.SourceFor("EUR", "VND"));
    }

    [Fact]
    public void Thinning_out_a_long_series_keeps_its_ends_and_its_extremes()
    {
        var first = new DateOnly(1999, 1, 4);
        var dates = Enumerable.Range(0, 7000).Select(first.AddDays).ToArray();
        // Neither end is an extreme of its bucket, which is how the newest value used to get lost.
        var values = dates.Select((_, i) => 100m + (i % 23 == 11 ? 5m : i % 23 == 12 ? -5m : 0m) + i % 7 * 0.01m).ToArray();
        values[^1] = 100.005m;
        values[3456] = 500m;

        var (d, v) = CurrencyChart.Downsample(dates, values);
        Assert.InRange(d.Length, 2, 602);
        Assert.Equal((dates[0], (double)values[0]), (d[0], v[0]));
        Assert.Equal((dates[^1], (double)values[^1]), (d[^1], v[^1]));
        Assert.Contains(500d, v);
        Assert.Equal(d.Order().Distinct(), d);
    }
}
