using System.Globalization;
using Litra.Contracts;
using Microsoft.Maui.Controls.Shapes;

namespace Litra.Mobile.Pages;

/// <summary>Struttura comune alle schermate aperte dalla Home e dal Profilo.</summary>
public abstract class FormPage : ContentPage
{
    protected static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
    protected static readonly Color Ink = Color.FromArgb("#281F25");
    protected static readonly Color Plum = Color.FromArgb("#845763");
    protected static readonly Color Muted = Color.FromArgb("#665A60");
    protected static readonly Color Pale = Color.FromArgb("#F1E8EB");
    protected static readonly Color Mint = Color.FromArgb("#D7F5E7");
    protected static readonly Color Rose = Color.FromArgb("#F9DDE4");
    protected static readonly Color Alert = Color.FromArgb("#8A2C44");
    protected static readonly Color Line = Color.FromArgb("#E5DBDD");

    protected readonly ApiClient Api;
    protected readonly VerticalStackLayout Body = new() { Spacing = 16, Padding = new Thickness(21, 12, 21, 36) };
    protected readonly ScrollView Scroller;
    private readonly ActivityIndicator loading = new() { Color = Plum, WidthRequest = 24, HeightRequest = 24 };
    private bool working;

    protected FormPage(ApiClient api, string title, bool back = true)
    {
        Api = api;
        Title = title;
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = Microsoft.Maui.SafeAreaEdges.All;
        BackgroundColor = Color.FromArgb("#FAF8F6");

        var heading = Text(title, 23, bold: true);
        heading.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        var header = new Grid
        {
            Padding = new Thickness(back ? 8 : 21, 8, 18, 8),
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            }
        };
        if (back)
        {
            var previous = ActionButton("‹", async () => { await Navigation.PopAsync(); });
            previous.FontSize = 34;
            previous.MinimumWidthRequest = 48;
            previous.Padding = 0;
            previous.TextColor = Plum;
            previous.BackgroundColor = Colors.Transparent;
            SemanticProperties.SetDescription(previous, "Indietro");
            header.Add(previous, 0, 0);
        }
        header.Add(heading, 1, 0);
        header.Add(loading, 2, 0);
        Scroller = new ScrollView { Content = Body };
        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Star }
            }
        };
        root.Add(header, 0, 0);
        root.Add(Scroller, 0, 1);
        Content = root;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RunAsync(ReloadAsync);
    }

    protected virtual Task ReloadAsync() => Task.CompletedTask;

    protected override bool OnBackButtonPressed() => working || base.OnBackButtonPressed();

    protected async Task RunAsync(Func<Task> action)
    {
        if (working) return;
        working = true;
        loading.IsRunning = true;
        Body.IsEnabled = false;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            if (Window is null) return;
            string message = ex switch
            {
                HttpRequestException { StatusCode: null } => "Impossibile raggiungere il server. Controlla la rete e riprova.",
                OperationCanceledException => "Il server non ha risposto in tempo. Riprova.",
                _ => ex.Message
            };
            await DisplayAlertAsync(ex is FormError ? "Controlla i dati" : "Operazione non completata", message, "OK");
        }
        finally
        {
            Body.IsEnabled = true;
            loading.IsRunning = false;
            working = false;
        }
    }

    protected static Label Text(string text, double size = 15, Color? color = null, bool bold = false) => new()
    {
        Text = text, TextColor = color ?? Ink, FontSize = size,
        FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
        LineBreakMode = LineBreakMode.WordWrap
    };

    protected static Label Caption(string text) => Text(text, 14, Muted);

    protected static Label Section(string text)
    {
        var label = Text(text, 18, bold: true);
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level2);
        return label;
    }

    protected static VerticalStackLayout Stack(double gap, params View[] children)
    {
        var stack = new VerticalStackLayout { Spacing = gap };
        foreach (var child in children) stack.Add(child);
        return stack;
    }

    protected static Grid Row(View left, View right)
    {
        var grid = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            }
        };
        left.VerticalOptions = right.VerticalOptions = LayoutOptions.Center;
        grid.Add(left, 0, 0);
        grid.Add(right, 1, 0);
        return grid;
    }

    protected static Border Panel(View content, Color? fill = null, Thickness? padding = null) => new()
    {
        BackgroundColor = fill ?? Colors.White,
        Stroke = new SolidColorBrush(fill ?? Line),
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(17) },
        StrokeThickness = 1,
        Content = content,
        Padding = padding ?? new Thickness(16)
    };

    protected static View Status(bool active) =>
        Panel(Text(active ? "Attivo" : "Disattivo", 13, Ink, true), active ? Mint : Pale, new Thickness(10, 5));

    protected Button ActionButton(string label, Func<Task> command, bool secondary = false)
    {
        var button = new Button
        {
            Text = label, TextColor = secondary ? Plum : Colors.White,
            BackgroundColor = secondary ? Pale : Plum,
            FontSize = 15, FontAttributes = FontAttributes.Bold, CornerRadius = 16,
            MinimumHeightRequest = 50, LineBreakMode = LineBreakMode.WordWrap,
            Padding = new Thickness(16, 11)
        };
        button.Clicked += async (_, _) => await RunAsync(command);
        return button;
    }

    protected static Entry Input(string hint, int limit, string? value = null, Keyboard? keyboard = null, bool password = false) =>
        new()
        {
            Placeholder = hint, Text = value, MaxLength = limit, IsPassword = password,
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false,
            PlaceholderColor = Color.FromArgb("#776C72"), TextColor = Ink, FontSize = 16,
            MinimumHeightRequest = 48, BackgroundColor = Colors.Transparent,
            Keyboard = keyboard ?? Keyboard.Plain
        };

    protected static Entry Amount(string hint, string? value = null) => Input(hint, 20, value, Keyboard.Numeric);

    protected static Picker Choice(string title, IEnumerable<string> values, int index = -1)
    {
        var picker = new Picker
        {
            Title = title, TitleColor = Muted, TextColor = Ink,
            MinimumHeightRequest = 48, BackgroundColor = Colors.Transparent, FontSize = 16
        };
        foreach (string value in values) picker.Items.Add(value);
        picker.SelectedIndex = index;
        return picker;
    }

    protected static View Field(string name, View input)
    {
        SemanticProperties.SetHint(input, name);
        var field = Panel(input, padding: new Thickness(13, 1));
        field.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) };
        input.Focused += (_, _) => field.Stroke = new SolidColorBrush(Plum);
        input.Unfocused += (_, _) => field.Stroke = new SolidColorBrush(Line);
        return Stack(5, Text(name, 14, bold: true), field);
    }

    protected static Switch Toggle(bool on = false) => new()
    {
        IsToggled = on, OnColor = Plum, MinimumHeightRequest = 46
    };

    protected static View Setting(string name, Switch toggle, string? hint = null)
    {
        SemanticProperties.SetDescription(toggle, name);
        var label = Text(name, 15, bold: true);
        return Row(hint is null ? label : Stack(3, label, Caption(hint)), toggle);
    }

    protected sealed class FormError(string message) : Exception(message) { }

    protected static string Required(Entry field, string name)
    {
        string value = field.Text?.Trim() ?? "";
        return value.Length > 0 ? value : throw new FormError($"Compila il campo «{name}».");
    }

    protected static string Password(Entry password, Entry confirm)
    {
        if (string.IsNullOrWhiteSpace(password.Text) || password.Text.Length is < 12 or > 128)
            throw new FormError("Scegli una password di almeno 12 caratteri e non più di 128.");
        if (password.Text != confirm.Text)
            throw new FormError("Le due password non coincidono.");
        return password.Text;
    }

    // Accettiamo punto o virgola decimale, mai separatori delle migliaia.
    protected static bool TryAmount(string? input, int digits, out decimal amount)
    {
        var value = input?.Trim().Replace(',', '.') ?? "";
        amount = 0;
        int point = value.IndexOf('.');
        if (point >= 0 && value.Length - point - 1 > digits) return false;
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)
            && amount < (digits == 4 ? 100_000_000m : 1_000_000_000_000m);
    }

    protected static decimal ReadAmount(Entry entry, string name, int digits = 3, bool allowZero = false)
    {
        if (!TryAmount(entry.Text, digits, out decimal value) || (value == 0 && !allowZero))
        {
            string range = allowZero ? "pari o superiore a zero" : "maggiore di zero";
            throw new FormError($"«{name}» richiede un valore {range}, con al massimo {digits} decimali e senza separatori delle migliaia.");
        }
        return value;
    }

    protected static string Liters(decimal quantity) => quantity.ToString("#,##0.###", Italian) + " L";
    protected static string Raw(decimal quantity) => quantity.ToString("0.###", Italian);
    protected static string VehicleLabel(VehicleDto vehicle) =>
        $"{vehicle.Plate} · {vehicle.Model}" + (vehicle.IsActive ? "" : " (disattivato)");
}
