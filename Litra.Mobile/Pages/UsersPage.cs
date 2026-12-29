using Litra.Contracts;

namespace Litra.Mobile.Pages;

public sealed class UsersPage : FormPage
{
    private readonly Dashboard data;
    private readonly Entry search = Input("Nome o username", 200);
    private readonly VerticalStackLayout rows = new() { Spacing = 12 };
    private UserDto[] users = [];

    public UsersPage(ApiClient api, Dashboard data) : base(api, "Utenti")
    {
        this.data = data;
        Body.Add(ActionButton("Nuovo utente", () => OpenAsync(null)));
        Body.Add(Field("Cerca fra gli utenti", search));
        Body.Add(rows);
        search.TextChanged += (_, _) => RenderUsers();
    }

    private Task OpenAsync(UserDto? user) => Navigation.PushAsync(new EditUserPage(Api, data, user));

    protected override async Task ReloadAsync()
    {
        rows.Clear();
        rows.Add(ActionButton("Ricarica utenti", ReloadAsync, secondary: true));
        users = await Api.UsersAsync();
        RenderUsers();
    }

    private void RenderUsers()
    {
        rows.Clear();
        var term = search.Text?.Trim() ?? "";
        var visible = users.Where(u => u.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || u.Username.Contains(term, StringComparison.OrdinalIgnoreCase));
        foreach (var user in visible.OrderByDescending(u => u.IsActive).ThenBy(u => u.Name))
        {
            var role = user.IsAdmin ? "Amministratore" : "Dipendente";
            var vehicle = data.Vehicles.FirstOrDefault(v => v.Id == user.VehicleId);
            var summary = Stack(7,
                Row(Text(user.Name, 18, bold: true), Status(user.IsActive)),
                Caption(user.Username), Text($"{role} · {vehicle?.Plate ?? "Nessun veicolo"}", 14));
            if (user.MustChangePassword)
                summary.Add(Text("Cambio password al prossimo accesso", 13, Plum, true));
            summary.Add(ActionButton("Gestisci utente", () => OpenAsync(user), secondary: true));
            rows.Add(Panel(summary));
        }
        if (rows.Count == 0) rows.Add(Caption("Nessuna corrispondenza."));
    }
}

internal sealed class EditUserPage : FormPage
{
    private readonly UserDto? user;
    private readonly bool isSelf;
    private readonly VehicleDto[] vehicles;
    private readonly Entry name;
    private readonly Entry username;
    private readonly Picker vehicle;
    private readonly Entry password = Input("Almeno 12 caratteri", 128, password: true);
    private readonly Entry confirm = Input("Ripeti la password", 128, password: true);
    private readonly Switch active, admin, withdraw, deposit, correct, viewAll, stats;

    public EditUserPage(ApiClient api, Dashboard data, UserDto? user)
        : base(api, user is null ? "Nuovo utente" : "Gestisci utente")
    {
        this.user = user;
        isSelf = user?.Id == data.User.Id;
        name = Input("Nome e cognome", 100, user?.Name);
        username = Input("mario.rossi", user?.Username.Contains('@') == true ? 200 : Usernames.MaxLength, user?.Username);
        active = Toggle(user?.IsActive ?? true);
        admin = Toggle(user?.IsAdmin ?? false);
        withdraw = Toggle(user?.CanWithdraw ?? false);
        deposit = Toggle(user?.CanDeposit ?? false);
        correct = Toggle(user?.CanCorrect ?? false);
        viewAll = Toggle(user?.CanViewAll ?? false);
        stats = Toggle(user?.CanViewStatistics ?? false);
        vehicles = data.Vehicles.Where(v => v.IsActive).OrderBy(v => v.Plate).ToArray();
        vehicle = Choice("Veicolo", vehicles.Select(VehicleLabel).Prepend("Nessun veicolo assegnato"),
            Array.FindIndex(vehicles, v => v.Id == user?.VehicleId) + 1);
        Body.Add(Field("Nome e cognome", name));
        Body.Add(Field("Username", username));
        Body.Add(Caption(user?.Username.Contains('@') == true
            ? "Puoi mantenere l’indirizzo attuale o sostituirlo con uno username. Dopo il cambio usa il nuovo nome per accedere."
            : Usernames.Hint));
        Body.Add(Field("Veicolo abituale", vehicle));
        if (user is null)
        {
            Body.Add(Field("Password temporanea", password));
            Body.Add(Field("Conferma password", confirm));
            Body.Add(Caption("Al primo accesso l’utente sceglierà la propria password."));
        }

        Body.Add(Section("Accesso e ruolo"));
        active.IsEnabled = admin.IsEnabled = !isSelf;
        Body.Add(Panel(Stack(7, Setting("Account attivo", active),
            Setting("Amministratore", admin, "Gestione completa di Litra e di tutti gli utenti."))));
        if (isSelf) Body.Add(Caption("Non puoi disattivare il tuo account o rimuovere il tuo ruolo."));

        var permissions = Stack(7,
            Section("Permessi"),
            Panel(Stack(8, Setting("Prelevare carburante", withdraw),
                Setting("Registrare carichi", deposit),
                Setting("Vedere tutti i movimenti", viewAll),
                Setting("Rettificare i movimenti", correct, "Consente anche di consultare lo storico di tutti gli utenti."),
                Setting("Vedere le statistiche", stats))));
        admin.Toggled += (_, _) => permissions.IsVisible = !admin.IsToggled;
        permissions.IsVisible = !admin.IsToggled;
        Body.Add(permissions);
        Body.Add(ActionButton(user is null ? "Crea utente" : "Salva modifiche", SaveAsync));
        if (user is not null && !isSelf)
        {
            Body.Add(ActionButton("Reimposta password",
                () => Navigation.PushAsync(new ResetPasswordPage(Api, user)), secondary: true));
        }
    }

    private async Task SaveAsync()
    {
        string fullName = Required(name, "Nome e cognome");
        string identifier = Required(username, "Username");
        if (!Usernames.IsValid(identifier) && !Usernames.IsUnchangedEmail(identifier, user?.Username))
            throw new FormError(Usernames.Hint);
        string login = Usernames.Normalize(identifier);

        var input = new SaveUser(fullName, login, isSelf || active.IsToggled, isSelf || admin.IsToggled,
            withdraw.IsToggled, deposit.IsToggled, correct.IsToggled, viewAll.IsToggled, stats.IsToggled,
            vehicle.SelectedIndex <= 0 ? null : vehicles[vehicle.SelectedIndex - 1].Id,
            user is null ? Password(password, confirm) : null);
        if (input.IsAdmin && user?.IsAdmin != true &&
            !await DisplayAlertAsync("Abilitare l’amministrazione?",
                $"{login} potrà gestire gli utenti, i serbatoi e tutti i movimenti.", "Abilita", "Annulla")) return;
        if (!input.IsActive && user?.IsActive == true &&
            !await DisplayAlertAsync("Disattivare l’account?", $"{fullName} perderà l’accesso a Litra.", "Disattiva", "Annulla")) return;
        await Api.SaveUserAsync(user?.Id, input);
        password.Text = confirm.Text = "";
        await Navigation.PopAsync();
    }
}

internal sealed class ResetPasswordPage : FormPage
{
    private readonly UserDto user;
    private readonly Entry password = Input("Almeno 12 caratteri", 128, password: true);
    private readonly Entry confirm = Input("Ripeti la password", 128, password: true);

    public ResetPasswordPage(ApiClient api, UserDto user) : base(api, "Reimposta password")
    {
        this.user = user;
        Body.Add(Panel(Stack(4, Section(user.Name), Caption(user.Username))));
        Body.Add(Caption("L’utente dovrà accedere con la password temporanea e sceglierne una nuova."));
        Body.Add(Field("Password temporanea", password));
        Body.Add(Field("Conferma password", confirm));
        Body.Add(ActionButton("Reimposta password", ResetAsync));
    }

    private async Task ResetAsync()
    {
        string next = Password(password, confirm);
        if (!await DisplayAlertAsync("Conferma reimpostazione",
            $"La password attuale di {user.Name} smetterà di funzionare.", "Conferma", "Annulla")) return;
        await Api.ResetPasswordAsync(user.Id, next);
        password.Text = confirm.Text = "";
        await DisplayAlertAsync("Password reimpostata", "Comunica la password temporanea direttamente all’utente.", "OK");
        await Navigation.PopAsync();
    }
}
