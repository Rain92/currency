using CurrencyConverter.Services;
using Microsoft.Extensions.Logging;

namespace CurrencyConverter;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
			});

		builder.Services.AddMauiBlazorWebView();

		// App services
		builder.Services.AddSingleton(new PreferencesStorage(Preferences.Default));
		builder.Services.AddSingleton<BackNavigation>();

		// A mobile-appropriate timeout: the 100 s default leaves the UI stuck on "Loading rates…"
		// for over a minute on a stalled connection (captive portal, dead cell) before it gives up.
		static HttpClient Client(string baseAddress, int seconds) => new()
		{
			BaseAddress = new Uri(baseAddress),
			Timeout = TimeSpan.FromSeconds(seconds),
		};

		// Conversion rates for every supported currency — a small payload, so keep it snappy.
		builder.Services.AddSingleton(new ExchangeRateService(Client("https://open.er-api.com/v6/", 15)));

		// History payloads are far larger (a MAX range is ~200 KB against ~2 KB for latest rates),
		// so they get longer to finish before the timeout fires.
		builder.Services.AddSingleton(new FrankfurterService(Client("https://api.frankfurter.dev/v1/", 40)));
		builder.Services.AddSingleton(new FxRatesService(Client("https://api.fxratesapi.com/", 40)));
		builder.Services.AddSingleton<HistoryService>();

#if DEBUG
		builder.Services.AddBlazorWebViewDeveloperTools();
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
