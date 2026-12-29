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
        var window = new Window();
        void Login(string message) => window.Page = new LoginPage(_api, Open, message);
        void Open(bool temporary)
        {
            Page root = temporary ? new PasswordPage(_api, true) : new MainPage(_api);
            window.Page = new NavigationPage(root);
        }
        _api.SignedOut += Login;
        window.Destroying += (_, _) => _api.SignedOut -= Login;
        window.Stopped += (_, _) =>
        {
            if (window.Page is LoginPage page)
                page.OnBackground();
            else if (SessionVault.HasSession)
            {
                _api.Lock();
                Login("");
            }
        };
        // Nessun ripristino automatico della sessione salvata.
        Login("");
        return window;
    }
}
