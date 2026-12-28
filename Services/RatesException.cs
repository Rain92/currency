using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CurrencyConverter.Resources.Strings;

namespace CurrencyConverter.Services;

/// <summary>
/// A rate-service failure that has already been turned into something worth showing a user.
/// Keeps raw text like "No address associated with hostname" off the screen.
/// </summary>
public sealed class RatesException : Exception
{
    public RatesException(string userMessage, Exception? inner = null) : base(userMessage, inner) { }
}

/// <summary>Shared GET + deserialise path, with every transport failure mapped to a readable message.</summary>
internal static class HttpJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static async Task<T> GetAsync<T>(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(url, ct);

            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new RatesException(AppStrings.ErrNoRatesForRange);
            if (!resp.IsSuccessStatusCode)
                throw new RatesException(string.Format(AppStrings.ErrUnavailable, (int)resp.StatusCode));

            return await resp.Content.ReadFromJsonAsync<T>(Options, ct)
                   ?? throw new RatesException(AppStrings.ErrEmpty);
        }
        catch (RatesException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;  // superseded or abandoned by the caller
        }
        catch (TaskCanceledException ex)
        {
            // Not our token: this is HttpClient.Timeout elapsing.
            throw new RatesException(AppStrings.ErrTooSlow, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new RatesException(AppStrings.ErrNoConnection, ex);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new RatesException(AppStrings.ErrBadPayload, ex);
        }
        catch (Exception ex)
        {
            // Everything else still has to become a RatesException, or the caller falls back to
            // an unexplained "could not load" message.
            //
            // This matters on Android specifically: HttpClient runs on AndroidMessageHandler,
            // which surfaces Java failures (Java.Net.SocketTimeoutException, Java.IO.IOException,
            // Javax.Net.Ssl.SSLException). None of those derive from HttpRequestException,
            // IOException or OperationCanceledException, so none of the catches above see them —
            // they only appear on a real device, never against a desktop SocketsHttpHandler.
            // Classify by type name, since the Java hierarchy shares no base with System.Net's.
            var name = ex.GetType().Name;
            var timedOut = name.Contains("Timeout", StringComparison.OrdinalIgnoreCase);
            throw new RatesException(timedOut ? AppStrings.ErrTooSlow : AppStrings.ErrNoConnection, ex);
        }
    }
}
