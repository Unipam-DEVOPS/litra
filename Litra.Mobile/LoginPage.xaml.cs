namespace Litra.Mobile;

public partial class LoginPage : ContentPage
{
    private readonly ApiClient _api;
    private readonly Action<bool> _open;
    private bool _interrupted;

    public LoginPage(ApiClient api, Action<bool> open, string message)
    {
        InitializeComponent();
        _api = api;
        _open = open;
        ShowMessage(message);
        RefreshOptions();
    }

    private void RefreshOptions()
    {
        Offer.IsVisible = SessionVault.IsAvailable;
        Unlock.IsVisible = Offer.IsVisible && SessionVault.HasSession;
    }

    private void ShowMessage(string text)
    {
        Message.Text = text;
        Message.IsVisible = text.Length > 0;
    }

    private void OnReveal(object? sender, EventArgs e)
    {
        Password.IsPassword = !Password.IsPassword;
        Reveal.Text = Password.IsPassword ? "Mostra" : "Nascondi";
    }

    internal void OnBackground()
    {
        _interrupted = true;
        Password.Text = "";
        Password.IsPassword = true;
        Reveal.Text = "Mostra";
    }

    private async void OnLogin(object? sender, EventArgs e) => await AccessAsync(false);
    private async void OnUnlock(object? sender, EventArgs e) => await AccessAsync(true);

    private async Task AccessAsync(bool biometric)
    {
        if (Busy.IsRunning) return;
        _interrupted = false;
        Busy.IsRunning = true;
        Form.IsEnabled = false;
        Submit.Text = "";
        ShowMessage("");
        try
        {
            if (biometric)
            {
                Password.Text = "";
                await _api.UnlockAsync();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(Username.Text) || string.IsNullOrEmpty(Password.Text))
                    throw new InvalidOperationException("Inserisci username e password.");
                var user = await _api.SignInAsync(Username.Text, Password.Text);
                Password.Text = "";
                if (!_interrupted && !user.MustChangePassword && Offer.IsVisible && Remember.IsToggled)
                {
                    try { await _api.EnableBiometricsAsync(); }
                    catch (Exception)
                    {
                        // La password è già stata verificata. Il consenso è facoltativo.
                        SessionVault.Clear();
                        if (!_interrupted)
                            await DisplayAlertAsync("Biometria non attivata",
                                "Hai effettuato l’accesso con la password. Potrai riprovare al prossimo accesso.", "OK");
                    }
                }
                if (!_interrupted && user.MustChangePassword) { _open(true); return; }
            }
            if (_interrupted)
            {
                _api.Lock();
                ShowMessage("Accesso interrotto. Riprova.");
                return;
            }
            _open(false);
        }
        catch (OperationCanceledException)
        {
            ShowMessage("Sblocco interrotto. Riprova o usa la password.");
        }
        catch (Exception ex)
        {
            ShowMessage(ex is InvalidOperationException ? ex.Message : "Accesso non riuscito. Riprova con la password.");
            SemanticScreenReader.Default.Announce(Message.Text);
        }
        finally
        {
            Password.Text = "";
            Submit.Text = "Accedi";
            Busy.IsRunning = false;
            Form.IsEnabled = true;
            RefreshOptions();
        }
    }
}
