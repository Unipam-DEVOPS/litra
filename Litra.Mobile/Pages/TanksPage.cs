using Litra.Contracts;

namespace Litra.Mobile.Pages;

public sealed class TanksPage : FormPage
{
    private TankDto[]? tanks;

    public TanksPage(ApiClient api, Dashboard data) : base(api, "Serbatoi")
    {
        tanks = data.Tanks;
    }

    protected override async Task ReloadAsync()
    {
        Body.Clear();
        Body.Add(ActionButton("Ricarica serbatoi", ReloadAsync, secondary: true));
        var records = tanks ?? (await Api.HomeAsync()).Tanks;
        tanks = null;
        Body.Clear();
        if (records.Length == 0)
        {
            Body.Add(Panel(Stack(7, Section("Il primo serbatoio"),
                Text("Misura il gasolio presente nella cisterna prima di iniziare. Questo valore sarà il punto di partenza dello storico.")), Mint));
        }
        Body.Add(ActionButton("Nuovo serbatoio", () => Navigation.PushAsync(new NewTankPage(Api))));
        foreach (var tank in records.OrderByDescending(t => t.IsActive).ThenBy(t => t.Name))
        {
            var details = Stack(9,
                Row(Text(tank.Name, 18, bold: true), Status(tank.IsActive)),
                Caption($"{tank.Location} · Diesel"),
                Text($"{Liters(tank.Level)} su {Liters(tank.Capacity)}", 21, Plum, true),
                Caption($"Giacenza iniziale {Liters(tank.InitialLevel)}"),
                ActionButton(tank.IsActive ? "Disattiva" : "Riattiva", () => ChangeStatusAsync(tank), secondary: true));
            Body.Add(Panel(details));
        }
    }

    private async Task ChangeStatusAsync(TankDto tank)
    {
        string title = tank.IsActive ? "Disattivare il serbatoio?" : "Riattivare il serbatoio?";
        string message = tank.IsActive
            ? $"Non si potranno registrare nuovi carichi o prelievi per {tank.Name}. Lo storico resterà disponibile."
            : $"Sarà di nuovo possibile registrare movimenti per {tank.Name}.";
        if (!await DisplayAlertAsync(title, message, tank.IsActive ? "Disattiva" : "Riattiva", "Annulla")) return;
        await Api.SetTankActiveAsync(tank.Id, !tank.IsActive);
        await ReloadAsync();
    }
}

internal sealed class NewTankPage : FormPage
{
    private readonly Entry name = Input("Serbatoio principale", 100);
    private readonly Entry location = Input("Deposito, officina o sede", 120);
    private readonly Entry capacity = Amount("Es. 5000");
    private readonly Entry initial = Amount("Es. 3750,5");
    private readonly Label summary = Text("", 18, Plum, true);

    public NewTankPage(ApiClient api) : base(api, "Nuovo serbatoio")
    {
        Body.Add(Field("Nome del serbatoio", name));
        Body.Add(Field("Ubicazione", location));
        Body.Add(Section("Gasolio"));
        Body.Add(Field("Capacità massima (L)", capacity));
        Body.Add(Field("Giacenza iniziale (L)", initial));
        Body.Add(Caption("Usa la virgola per i decimali, senza separatori delle migliaia. Indica 0 se il serbatoio è vuoto."));
        summary.IsVisible = false;
        Body.Add(summary);
        capacity.TextChanged += (_, _) => Preview();
        initial.TextChanged += (_, _) => Preview();
        Body.Add(Panel(Caption("Verifica la misura prima di salvare. Solo un amministratore può impostare la giacenza iniziale, una sola volta alla creazione."), Pale));
        Body.Add(ActionButton("Crea serbatoio", SaveAsync));
    }

    private void Preview()
    {
        if (!TryAmount(capacity.Text, 3, out var max) || max <= 0 || !TryAmount(initial.Text, 3, out var start))
        {
            summary.IsVisible = false;
            return;
        }
        summary.Text = start > max
            ? "Giacenza oltre la capacità"
            : $"Livello iniziale {(start / max).ToString("P1", Italian)}";
        summary.TextColor = start > max ? Alert : Plum;
        summary.IsVisible = true;
    }

    private async Task SaveAsync()
    {
        var input = new CreateTank(Required(name, "Nome"), Required(location, "Ubicazione"),
            ReadAmount(capacity, "Capacità massima"), ReadAmount(initial, "Giacenza iniziale", allowZero: true));
        if (input.InitialLevel > input.Capacity)
            throw new FormError("La giacenza iniziale deve essere compresa fra zero e la capacità del serbatoio.");
        string description = $"{input.Name} · {input.Location}\nGiacenza iniziale {Liters(input.InitialLevel)} su {Liters(input.Capacity)}.\n\nDopo la creazione la giacenza varierà solo con i movimenti.";
        if (!await DisplayAlertAsync("Confermi la misura iniziale?", description, "Crea", "Annulla")) return;
        await Api.CreateTankAsync(input);
        await Navigation.PopAsync();
    }
}
