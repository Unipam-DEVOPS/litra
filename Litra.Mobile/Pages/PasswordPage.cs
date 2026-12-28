namespace Litra.Mobile.Pages;

public sealed class PasswordPage : FormPage
{
    private readonly Entry current = Input("Password di accesso", 128, password: true);
    private readonly Entry password = Input("Almeno 12 caratteri", 128, password: true);
    private readonly Entry confirm = Input("Ripeti la nuova password", 128, password: true);

    public PasswordPage(ApiClient api, bool required) : base(api, "Cambia password", back: !required)
    {
        Body.Add(Caption(required
            ? "Per continuare, sostituisci la password temporanea con una personale di almeno 12 caratteri."
            : "Scegli una nuova password personale di almeno 12 caratteri."));
        Body.Add(Field(required ? "Password temporanea" : "Password attuale", current));
        Body.Add(Field("Nuova password", password));
        Body.Add(Field("Conferma nuova password", confirm));
        Body.Add(Caption("Dopo il salvataggio accedi nuovamente con la nuova password."));
        Body.Add(ActionButton("Salva nuova password", ChangeAsync));
        if (required) Body.Add(ActionButton("Esci", Api.LogoutAsync, secondary: true));
    }

    private async Task ChangeAsync()
    {
        if (string.IsNullOrWhiteSpace(current.Text))
            throw new FormError("Inserisci la password con cui hai effettuato l’accesso.");
        string next = Password(password, confirm);
        if (next == current.Text) throw new FormError("La nuova password deve essere diversa da quella attuale.");
        await Api.ChangePasswordAsync(current.Text, next);
        current.Text = password.Text = confirm.Text = "";
    }
}
