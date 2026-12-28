using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Maui.Storage;

namespace CurrencyConverter.Tests;

/// <summary>Preferences held in memory. They survive a "restart", i.e. a second page on the same store.</summary>
internal sealed class MemoryPreferences : IPreferences
{
    private readonly Dictionary<string, object?> values = new();

    public bool ContainsKey(string key, string? sharedName = null) => values.ContainsKey(key);
    public void Remove(string key, string? sharedName = null) => values.Remove(key);
    public void Clear(string? sharedName = null) => values.Clear();
    public void Set<T>(string key, T value, string? sharedName = null) => values[key] = value;
    public T Get<T>(string key, T defaultValue, string? sharedName = null) =>
        values.TryGetValue(key, out var v) ? (T)v! : defaultValue;
}

/// <summary>Answers HTTP requests from a function, and records the URLs that were asked for.</summary>
internal sealed class FakeFeed(Func<Uri, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    public List<string> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request.RequestUri!.PathAndQuery);
        return answer(request.RequestUri);
    }

    public HttpClient Client() => new(this) { BaseAddress = new Uri("https://feed.test/") };

    public static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

internal static class Rates
{
    /// <summary>What open.er-api.com answered for the euro on 2026-12-28, cut down to a few currencies.</summary>
    public const string Json = """
        {"result":"success","base_code":"EUR","time_last_update_unix":1798416151,"rates":{
          "EUR":1,"USD":1.069827,"GBP":0.83665,"JPY":173.31,"CHF":0.93,"CAD":1.46,"SEK":11.2,
          "KWD":0.332937,"IRR":2183886.646682,"VND":27734.217125}}
        """;

    /// <summary>The same with every rate but the euro's doubled, to tell a second answer from the first.</summary>
    public const string DoubledJson = """
        {"result":"success","base_code":"EUR","time_last_update_unix":1798502551,"rates":{
          "EUR":1,"USD":2.139654,"GBP":1.6733,"JPY":346.62,"CHF":1.86,"CAD":2.92,"SEK":22.4,
          "KWD":0.665874,"IRR":4367773.293364,"VND":55468.43425}}
        """;
}

/// <summary>Runs a test under a device culture and UI language, and puts the old ones back.</summary>
internal sealed class Device : IDisposable
{
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo ui = CultureInfo.CurrentUICulture;

    public Device(string name) =>
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(name);

    public void Dispose()
    {
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = ui;
    }
}
