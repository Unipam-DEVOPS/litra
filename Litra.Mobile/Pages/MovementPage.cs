using System.Globalization;
using Litra.Contracts;

namespace Litra.Mobile.Pages;

public sealed class MovementPage : FormPage
{
    // Anche se la prima risposta va persa, i tentativi da questo modulo
    // identificano un solo movimento sul server.
    private readonly Guid requestId = Guid.NewGuid();
    private readonly TankDto tank;
    private readonly VehicleDto[] vehicles;
    private readonly bool withdrawal;
    private readonly Entry liters = Amount("Es. 45,5");
    private readonly Entry kilometers = Input("Lettura del contachilometri", 10, keyboard: Keyboard.Numeric);
    private readonly Entry supplier = Input("Ragione sociale", 150);
    private readonly Entry price = Amount("Es. 1,7090");
    private readonly Entry invoice = Input("Numero della fattura", 80);
    private readonly Entry notes = Input("Facoltative", 500);
    private readonly Picker vehicle;
    private readonly Label vehicleDetails = Caption("");
    private readonly Switch full = Toggle();
    private readonly Label preview = Text("", 16, Plum, true);

    public MovementPage(ApiClient api, Dashboard data, int tankId, MovementKind kind)
        : base(api, kind == MovementKind.Withdraw ? "Prelievo" : "Carico")
    {
        tank = data.Tanks.First(t => t.Id == tankId);
        withdrawal = kind == MovementKind.Withdraw;
        vehicles = data.Vehicles.Where(v => v.IsActive).OrderBy(v => v.Plate).ToArray();
        vehicle = Choice("Scegli un veicolo", vehicles.Select(VehicleLabel),
            Array.FindIndex(vehicles, v => v.Id == data.User.VehicleId));

        if (!tank.IsActive || kind is not (MovementKind.Withdraw or MovementKind.Deposit) ||
            !(data.User.IsAdmin || (withdrawal ? data.User.CanWithdraw : data.User.CanDeposit)))
        {
            Body.Add(Caption("Operazione non disponibile. Torna alla Home e aggiorna i dati."));
            return;
        }

        decimal available = withdrawal ? tank.Level : tank.Capacity - tank.Level;
        Body.Add(Panel(Stack(4, Text(tank.Name, 18, bold: true), Text($"{tank.Location} · Diesel", 14),
            Text($"{(withdrawal ? "Disponibili" : "Spazio libero")} {Liters(available)}", 17, bold: true)),
            withdrawal ? Rose : Mint));
        if (available == 0)
        {
            Body.Add(Caption(withdrawal ? "Il serbatoio è vuoto." : "Il serbatoio è già pieno."));
            return;
        }

        if (withdrawal)
        {
            if (vehicles.Length == 0)
            {
                Body.Add(Caption(data.User.IsAdmin
                    ? "Registra o attiva un veicolo in Profilo, poi torna qui per inserire il rifornimento."
                    : "Nessun veicolo attivo. Chiedi all’amministratore di abilitarne uno."));
                return;
            }
            Body.Add(Field("Veicolo rifornito", vehicle));
            vehicle.SelectedIndexChanged += (_, _) =>
            {
                kilometers.Text = "";
                RefreshVehicle();
            };
            Body.Add(vehicleDetails);
            RefreshVehicle();
            Body.Add(Field("Chilometri attuali (km)", kilometers));
        }

        Body.Add(Stack(4, Field(withdrawal ? "Litri prelevati" : "Litri consegnati", liters),
            Caption("Fino a 3 decimali, senza separatori delle migliaia.")));
        if (withdrawal)
        {
            Body.Add(Panel(Setting("Pieno completato", full, "Attiva solo se hai riempito il serbatoio del veicolo.")));
        }
        else
        {
            Body.Add(Field("Fornitore", supplier));
            Body.Add(Field("Prezzo al litro (€)", price));
            Body.Add(Field("Numero fattura", invoice));
            price.TextChanged += (_, _) => Preview();
        }
        Body.Add(Field("Note", notes));
        liters.TextChanged += (_, _) => Preview();
        preview.IsVisible = false;
        Body.Add(preview);
        Body.Add(ActionButton(withdrawal ? "Registra prelievo" : "Registra carico", SaveAsync));
    }

    private void RefreshVehicle()
    {
        var selected = vehicle.SelectedIndex >= 0 ? vehicles[vehicle.SelectedIndex] : null;
        vehicleDetails.IsVisible = selected is not null;
        if (selected is null) return;
        string previous = selected.LastKm is int km ? $"Ultima lettura {km.ToString("N0", Italian)} km" : "Prima lettura";
        vehicleDetails.Text = selected.KmPerLiter is decimal rate
            ? $"{previous} · {rate.ToString("N1", Italian)} km/L"
            : previous;
    }

    private void Preview()
    {
        if (!TryAmount(liters.Text, 3, out var amount) || amount <= 0)
        {
            preview.IsVisible = false;
            return;
        }
        preview.IsVisible = true;
        decimal next = tank.Level + (withdrawal ? -amount : amount);
        preview.TextColor = next < 0 || next > tank.Capacity ? Alert : Plum;
        if (next < 0 || next > tank.Capacity)
        {
            preview.Text = withdrawal ? "Il prelievo supera la giacenza." : "Il carico supera la capacità.";
            return;
        }
        string result = $"Giacenza prevista {Liters(next)}";
        if (!withdrawal && TryAmount(price.Text, 4, out var cost) && cost > 0)
            result += $"\nImporto {(amount * cost).ToString("C2", Italian)}";
        preview.Text = result;
    }

    private async Task SaveAsync()
    {
        decimal amount = ReadAmount(liters, "Litri");
        string? note = string.IsNullOrWhiteSpace(notes.Text) ? null : notes.Text.Trim();
        CreateMovement input;
        string summary;
        if (withdrawal)
        {
            if (vehicle.SelectedIndex < 0) throw new FormError("Scegli il veicolo che hai rifornito.");
            var selected = vehicles[vehicle.SelectedIndex];
            if (!int.TryParse(kilometers.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int km))
                throw new FormError("Inserisci i chilometri in cifre, senza punti o virgole.");
            if (selected.LastKm is int previous && km < previous)
                throw new FormError($"L’ultima lettura di {selected.Plate} è {previous.ToString("N0", Italian)} km. Controlla la targa e i chilometri.");
            if (amount > tank.Level) throw new FormError($"Puoi prelevare fino a {Liters(tank.Level)}.");

            input = new CreateMovement(requestId, tank.Id, MovementKind.Withdraw, amount,
                VehicleId: selected.Id, Kilometers: km, FullTank: full.IsToggled, Notes: note);
            summary = $"{selected.Plate} · {km.ToString("N0", Italian)} km\n{(full.IsToggled ? "Pieno completato" : "Rifornimento parziale")}";
        }
        else
        {
            if (amount > tank.Capacity - tank.Level)
                throw new FormError($"Lo spazio libero è {Liters(tank.Capacity - tank.Level)}.");
            decimal cost = ReadAmount(price, "Prezzo al litro", 4);
            input = new CreateMovement(requestId, tank.Id, MovementKind.Deposit, amount,
                Supplier: Required(supplier, "Fornitore"), PricePerLiter: cost, Invoice: Required(invoice, "Numero fattura"), Notes: note);
            summary = $"{input.Supplier} · Fattura {input.Invoice}\n{cost.ToString("F4", Italian)} €/L · {(amount * cost).ToString("C2", Italian)}";
        }
        string question = withdrawal ? "Confermi il prelievo?" : "Confermi il carico?";
        if (!await DisplayAlertAsync(question, $"{tank.Name} · {Liters(amount)}\n{summary}", "Registra", "Annulla")) return;
        await Api.RecordAsync(input);
        await Navigation.PopAsync();
    }
}
