using Litra.Contracts;

namespace Litra.Mobile.Pages;

public sealed class HistoryPage : FormPage
{
    private const int PageSize = 50;
    private readonly TankDto tank;
    private readonly bool canCorrect, all;
    private int skip;
    private int? newestId;

    public HistoryPage(ApiClient api, Dashboard data, int tankId) : base(api, "Movimenti")
    {
        tank = data.Tanks.First(t => t.Id == tankId);
        all = data.User.IsAdmin || data.User.CanCorrect || data.User.CanViewAll;
        canCorrect = tank.IsActive && (data.User.IsAdmin || data.User.CanCorrect);
    }

    protected override Task ReloadAsync() => ShowBatchAsync(skip);

    private async Task ShowBatchAsync(int offset)
    {
        if (Body.Count == 0) Body.Add(ActionButton("Ricarica movimenti", ReloadAsync, secondary: true));
        // Keep the first page's upper limit while paging through the immutable ledger.
        var records = await Api.HistoryAsync(tank.Id, offset, offset == 0 ? null : newestId);
        if (offset == 0) newestId = records.FirstOrDefault()?.Id;
        if (records.Length == 0 && offset > 0)
        {
            await DisplayAlertAsync("Fine dello storico", "Non ci sono movimenti precedenti.", "OK");
            return;
        }
        skip = offset;
        Body.Clear();
        Body.Add(Stack(4, Section(tank.Name), Caption(all ? "Tutti i movimenti" : "I tuoi movimenti")));
        if (offset > 0)
            Body.Add(ActionButton("Più recenti", () => ShowBatchAsync(offset - PageSize), secondary: true));
        if (records.Length == 0) Body.Add(Caption("Nessuna registrazione per questo serbatoio."));
        foreach (var m in records)
        {
            string label = m.Kind switch
            {
                MovementKind.Withdraw => "Prelievo",
                MovementKind.Deposit => "Carico",
                _ => "Rettifica"
            };
            string quantity = (m.Delta > 0 ? "+" : "") + Liters(m.Delta);
            var detail = Stack(7,
                Row(Text($"{label} #{m.Id}", 17, bold: true), Text(quantity, 17, Plum, true)),
                Caption($"{m.OccurredAt.ToLocalTime().ToString("dd MMM yyyy · HH:mm", Italian)} · {m.UserName}"));
            if (m.Kind == MovementKind.Withdraw)
            {
                detail.Add(Text($"{m.Plate} · {m.Kilometers?.ToString("N0", Italian)} km"));
                detail.Add(Caption(m.FullTank ? "Pieno completato" : "Rifornimento parziale"));
            }
            else if (m.Kind == MovementKind.Deposit)
            {
                detail.Add(Text($"{m.Supplier} · Fattura {m.Invoice}"));
                if (m.PricePerLiter is decimal price)
                {
                    var caption = m.CorrectedLiters.HasValue ? "Totale rettificato" : "Totale";
                    detail.Add(Caption($"{price.ToString("F4", Italian)} €/L · {caption} {((m.CorrectedLiters ?? m.Liters) * price).ToString("C2", Italian)}"));
                }
            }
            else
            {
                detail.Add(Text($"Riferita al movimento #{m.OriginalId}"));
            }
            if (m.CorrectedLiters is decimal actual)
                detail.Add(Text(actual == 0 ? "Operazione annullata" : $"Quantità corretta {Liters(actual)}", 14, Plum, true));

            if (!string.IsNullOrWhiteSpace(m.Notes)) detail.Add(Caption(m.Notes));
            if (canCorrect && m.Kind != MovementKind.Correction && m.CorrectedLiters is null)
                detail.Add(ActionButton("Rettifica quantità",
                    () => Navigation.PushAsync(new CorrectionPage(Api, tank, m)), secondary: true));
            Body.Add(Panel(detail, m.Kind == MovementKind.Correction ? Pale : null));
        }
        if (records.Length == PageSize)
            Body.Add(ActionButton("Movimenti precedenti", () => ShowBatchAsync(offset + PageSize), secondary: true));
        await Scroller.ScrollToAsync(0, 0, false);
    }
}

internal sealed class CorrectionPage : FormPage
{
    private readonly Guid requestId = Guid.NewGuid();
    private readonly MovementDto movement;
    private readonly Entry amount;
    private readonly Entry reason = Input("Spiega perché correggi la quantità", 500);
    private readonly Label delta = Text("", 16, Plum, true);

    public CorrectionPage(ApiClient api, TankDto tank, MovementDto movement) : base(api, "Rettifica quantità")
    {
        this.movement = movement;
        amount = Amount("0 per annullare", Raw(movement.Liters));
        string kind = movement.Kind == MovementKind.Withdraw ? "Prelievo" : "Carico";
        Body.Add(Panel(Stack(5, Caption($"{tank.Name} · Movimento #{movement.Id}"),
            Text($"{kind} di {Liters(movement.Liters)}", 20, bold: true),
            Caption(movement.UserName + " · " + (movement.Plate ?? movement.Supplier))), Pale));
        Body.Add(Caption("Inserisci i litri effettivi. Con 0 annulli l’operazione. Il movimento originale resterà visibile e si può rettificare una sola volta."));
        Body.Add(Field("Litri effettivi", amount));
        amount.TextChanged += (_, _) => Preview();
        delta.IsVisible = false;
        Body.Add(delta);
        Body.Add(Field("Motivo della rettifica", reason));
        Body.Add(ActionButton("Conferma rettifica", SaveAsync));
    }

    private void Preview()
    {
        delta.IsVisible = TryAmount(amount.Text, 3, out decimal actual) && actual != movement.Liters;
        if (!delta.IsVisible) return;
        decimal change = movement.Kind == MovementKind.Withdraw
            ? movement.Liters - actual
            : actual - movement.Liters;
        delta.Text = $"Variazione della giacenza {(change > 0 ? "+" : "")}{Liters(change)}";
    }

    private async Task SaveAsync()
    {
        decimal actual = ReadAmount(amount, "Litri effettivi", allowZero: true);
        if (actual == movement.Liters) throw new FormError("La quantità è già quella indicata.");
        var input = new CorrectMovement(requestId, actual, Required(reason, "Motivo della rettifica"));
        string question = actual == 0 ? "Annullare il movimento?" : "Rettificare il movimento?";
        string description = $"Movimento #{movement.Id}\nDa {Liters(movement.Liters)} a {Liters(actual)}.\n{delta.Text}\n\nLa rettifica è definitiva.";
        if (!await DisplayAlertAsync(question, description, "Conferma", "Indietro")) return;
        await Api.CorrectAsync(movement.Id, input);
        await Navigation.PopAsync();
    }
}
