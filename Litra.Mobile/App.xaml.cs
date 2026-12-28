using Litra.Mobile.Pages;

namespace Litra.Mobile;

public partial class App : Application
{
    private readonly ApiClient _api = new();

    public App()
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Light;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var loading = new ContentPage
        {
            BackgroundColor = Color.FromArgb("#FAF8F6"),
            Content = new ActivityIndicator { Color = Color.FromArgb("#845763"), IsRunning = true,
                VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center }
        };
        var window = new Window(loading);
        void Login(string message) => window.Page = new LoginPage(_api, Open, message);
        void Open(bool temporary)
        {
            Page root = temporary ? new PasswordPage(_api, true) : new MainPage(_api);
            window.Page = new NavigationPage(root);
        }
        _api.SignedOut += Login;
        window.Destroying += (_, _) => _api.SignedOut -= Login;
        loading.Loaded += async (_, _) =>
        {
            var user = await _api.RestoreAsync();
            if (user is null) Login("");
            else Open(user.MustChangePassword);
        };
        return window;
    }
}
