using CurrencyConverter.Resources.Strings;
using CurrencyConverter.Services;

namespace CurrencyConverter;

public partial class App : Application
{
	private readonly BackNavigation _back;

	public App(BackNavigation back)
	{
		_back = back;
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new MainPage(_back)) { Title = AppStrings.AppTitle };
	}
}
