using CurrencyConverter.Services;

namespace CurrencyConverter;

public partial class MainPage : ContentPage
{
	private readonly BackNavigation _back;

	public MainPage(BackNavigation back)
	{
		_back = back;
		InitializeComponent();
#if ANDROID
		blazorWebView.BlazorWebViewInitialized += (_, e) =>
			AndroidX.Core.View.ViewCompat.SetOnApplyWindowInsetsListener(e.WebView, new SystemBarInsets(e.WebView));
#endif
	}

	/// <summary>Back closes whatever is open in the app first, and only then leaves it.</summary>
	protected override bool OnBackButtonPressed() => _back.TryGoBack() || base.OnBackButtonPressed();
}
