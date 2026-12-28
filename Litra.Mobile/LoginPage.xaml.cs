namespace Litra.Mobile;

public partial class LoginPage : ContentPage
{
    private readonly ApiClient _api;
    private readonly Action<bool> _open;

    public LoginPage(ApiClient api, Action<bool> open, string message)
    {
        InitializeComponent();
        _api = api;
        _open = open;
        Message.Text = message;
        Message.IsVisible = message.Length > 0;
    }

    private void OnReveal(object? sender, EventArgs e)
    {
        Password.IsPassword = !Password.IsPassword;
        Reveal.Text = Password.IsPassword ? "Mostra" : "Nascondi";
    }

    private async void OnLogin(object? sender, EventArgs e)
    {
        if (Busy.IsRunning) return;
        try
        {
            if (string.IsNullOrWhiteSpace(Email.Text) || string.IsNullOrEmpty(Password.Text))
                throw new InvalidOperationException("Inserisci email e password.");
            Busy.IsRunning = true;
            Form.IsEnabled = false;
            Submit.Text = "";
            Message.IsVisible = false;
            var user = await _api.SignInAsync(Email.Text,Password.Text);
            Password.Text = "";
            _open(user.MustChangePassword);
        }
        catch (Exception ex)
        {
            Message.Text = ex.Message;
            Message.IsVisible = true;
            SemanticScreenReader.Default.Announce(ex.Message);
        }
        finally
        {
            Busy.IsRunning = false;
            Submit.Text = "Accedi";
            Form.IsEnabled = true;
        }
    }
}
