using Litra.Contracts;

namespace Litra.Mobile.Pages;

public sealed class VehiclesPage : FormPage
{
    private VehicleDto[]? vehicles;

    public VehiclesPage(ApiClient api, Dashboard data) : base(api, "Veicoli")
    {
        vehicles = data.Vehicles;
    }

    protected override async Task ReloadAsync()
    {
        Body.Clear();
        Body.Add(ActionButton("Ricarica veicoli", ReloadAsync, secondary: true));
        var records = vehicles ?? (await Api.HomeAsync()).Vehicles;
        vehicles = null;
        Body.Clear();
        Body.Add(ActionButton("Nuovo veicolo", () => Navigation.PushAsync(new EditVehiclePage(Api, null))));
        if (records.Length == 0)
            Body.Add(Caption("Registra un veicolo per permettere il primo rifornimento. In Utenti puoi assegnarlo a un dipendente."));
        foreach (var vehicle in records.OrderByDescending(v => v.IsActive).ThenBy(v => v.Plate))
        {
            var details = Stack(8, Row(Text(vehicle.Plate, 19, bold: true), Status(vehicle.IsActive)),
                Text(vehicle.Model));
            if (vehicle.LastKm is int km)
                details.Add(Caption($"Ultima lettura {km.ToString("N0", Italian)} km"));
            if (vehicle.KmPerLiter is decimal rate)
                details.Add(Text($"{rate.ToString("N1", Italian)} km/L", 17, Plum, true));
            details.Add(ActionButton("Modifica veicolo", () => Navigation.PushAsync(new EditVehiclePage(Api, vehicle)), secondary: true));
            Body.Add(Panel(details));
        }
    }
}

internal sealed class EditVehiclePage : FormPage
{
    private readonly VehicleDto? vehicle;
    private readonly Entry plate, model;
    private readonly Switch active;

    public EditVehiclePage(ApiClient api, VehicleDto? vehicle)
        : base(api, vehicle is null ? "Nuovo veicolo" : "Modifica veicolo")
    {
        this.vehicle = vehicle;
        plate = Input("Es. AB123CD", 20, vehicle?.Plate);
        model = Input("Es. Fiat Doblò", 100, vehicle?.Model);
        active = Toggle(vehicle?.IsActive ?? true);
        Body.Add(Field("Targa", plate));
        Body.Add(Field("Marca e modello", model));
        Body.Add(Panel(Setting("Veicolo attivo", active, "È disponibile per i rifornimenti di gasolio.")));
        Body.Add(Caption("Per assegnare un veicolo abituale, apri la scheda del dipendente in Utenti."));
        Body.Add(ActionButton(vehicle is null ? "Crea veicolo" : "Salva modifiche", SaveAsync));
    }

    private async Task SaveAsync()
    {
        var input = new SaveVehicle(Required(plate, "Targa").ToUpperInvariant(), Required(model, "Marca e modello"), active.IsToggled);
        if (vehicle?.IsActive == true && !input.IsActive &&
            !await DisplayAlertAsync("Disattivare il veicolo?", $"{input.Plate} non sarà più disponibile per i rifornimenti e le assegnazioni ai dipendenti saranno rimosse.",
                "Disattiva", "Annulla")) return;
        await Api.SaveVehicleAsync(vehicle?.Id, input);
        await Navigation.PopAsync();
    }
}
