using System.Globalization;
using Litra.Contracts;
using Litra.Mobile.Graphics;
using Litra.Mobile.Pages;

namespace Litra.Mobile;

public partial class MainPage : ContentPage
{
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
    private static readonly Color Ink = Color.FromArgb("#281F25");
    private static readonly Color Plum = Color.FromArgb("#845763");
    private static readonly Color Rose = Color.FromArgb("#E491A6");
    private readonly FuelTankDrawable _drawing = new();
    private readonly ApiClient _api;
    private Dashboard? _data;
    private TankDto? _tank;
    private bool _profile, _refreshing, _active, _navigating;
    private int? _lastAnimatedTank;

    public MainPage(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        NavigationPage.SetHasNavigationBar(this, false);
        FuelCanvas.Drawable = _drawing;
        SetTab(false);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _active = true;
        await LoadDashboardAsync();
    }

    protected override void OnDisappearing()
    {
        _active = false;
        HidePumpMenu();
        StopTankAnimation();
        base.OnDisappearing();
    }

    private async void OnRefresh(object? sender, EventArgs e) => await LoadDashboardAsync();

    private async Task LoadDashboardAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        HidePumpMenu();
        Reload.IsEnabled = false;
        PumpButton.IsEnabled = false;
        Loading.IsRunning = !Refresh.IsRefreshing;
        ErrorPanel.IsVisible = false;
        try
        {
            var data = await _api.HomeAsync();
            if (!_active) return;
            _data = data;
            _tank = data.Tanks.FirstOrDefault(t => t.Id == _tank?.Id)
                ?? data.Tanks.FirstOrDefault(t => t.IsActive) ?? data.Tanks.FirstOrDefault();

            ShowProfile(data);
            if (_tank is not null) ShowTank(_tank, data.User);
            ConfigureTank.IsVisible = data.User.IsAdmin;
            WelcomeText.Text = data.User.IsAdmin
                ? "Inserisci nome, capacità e giacenza iniziale per iniziare a registrare i rifornimenti."
                : "L’amministratore deve ancora configurare il serbatoio. Aggiorna la pagina dopo la configurazione.";
            SetTab(_profile);
        }
        catch (Exception ex)
        {
            if (!_active) return;
            _data = null;
            _tank = null;
            SetTab(false);
            ErrorText.Text = ex.Message;
            ErrorPanel.IsVisible = true;
        }
        finally
        {
            _refreshing = false;
            Loading.IsRunning = false;
            Refresh.IsRefreshing = false;
            Reload.IsEnabled = true;
            PumpButton.IsEnabled = true;
        }
    }

    private void ShowTank(TankDto tank, UserDto user)
    {
        TankTitle.Text = tank.Name;
        FuelInfo.Text = string.IsNullOrWhiteSpace(tank.Location) ? "Diesel" : $"Diesel · {tank.Location}";
        StatusDot.Color = tank.IsActive ? Color.FromArgb("#478C34") : Plum;
        StatusText.Text = tank.IsActive ? "Attivo" : "Inattivo";
        SelectTank.IsVisible = _data!.Tanks.Length > 1;
        History.Text = user.IsAdmin || user.CanViewAll || user.CanCorrect ? "Storico movimenti" : "I miei movimenti";
        ProfileHistory.Text = $"{History.Text} · {tank.Name}";
        WithdrawalButton.IsVisible = tank.IsActive && (user.IsAdmin || user.CanWithdraw);
        DepositButton.IsVisible = tank.IsActive && (user.IsAdmin || user.CanDeposit);
        Pump.IsVisible = WithdrawalButton.IsVisible || DepositButton.IsVisible;
        PumpNotice.IsVisible = !Pump.IsVisible;
        PumpNotice.Text = tank.IsActive
            ? "Il tuo profilo può consultare il serbatoio. Chiedi all’amministratore di abilitare i movimenti."
            : "Questo serbatoio è disattivato. Lo storico resta disponibile.";

        StatsSection.IsVisible = tank.Stats is not null && (user.IsAdmin || user.CanViewStatistics);
        if (StatsSection.IsVisible && tank.Stats is { } stats)
        {
            MonthlyWithdrawals.Text = Liters(stats.Withdrawn);
            MonthlyDeposits.Text = Liters(stats.Deposited);
            MonthlyCost.Text = $"Costo dei carichi · {stats.Cost.ToString("C2", Italian)}";
            DrawWeek(stats.LastSevenDays);
        }
    }

    private static string Liters(decimal quantity) => quantity.ToString("#,##0.###", Italian) + " L";

    private void DrawWeek(decimal[] values)
    {
        WeekGraph.Clear();
        var today = TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Rome", out var zone)
            ? TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date : DateTime.Today;
        var maximum = values.DefaultIfEmpty().Max();
        for (int i = 0; i < 7; i++)
        {
            var day = today.AddDays(i - 6);
            var value = values.ElementAtOrDefault(i);
            var column = new Grid { RowSpacing = 4 };
            column.RowDefinitions.Add(new RowDefinition { Height = 20 });
            column.RowDefinitions.Add(new RowDefinition { Height = 62 });
            column.RowDefinitions.Add(new RowDefinition { Height = 24 });
            var top = new Label
            {
                Text = value.ToString("0.#", Italian), FontSize = 11, TextColor = Ink,
                HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.TailTruncation
            };
            var bar = new BoxView
            {
                HeightRequest = value > 0 && maximum > 0 ? Math.Max(3, 62 * (double)(value / maximum)) : 1,
                VerticalOptions = LayoutOptions.End, Margin = new Thickness(3, 0), CornerRadius = 4,
                Color = value <= 0 ? Color.FromArgb("#CABDC1") : i == 6 ? Plum : Rose
            };
            var caption = new Label
            {
                Text = day.ToString("ddd", Italian).TrimEnd('.'), TextColor = Ink,
                HorizontalTextAlignment = TextAlignment.Center, FontSize = 12,
                FontAttributes = i == 6 ? FontAttributes.Bold : FontAttributes.None
            };
            SemanticProperties.SetDescription(top, $"{day.ToString("dddd d MMMM", Italian)}, {Liters(value)}");
            column.Add(top, 0, 0);
            column.Add(bar, 0, 1);
            column.Add(caption, 0, 2);
            WeekGraph.Add(column, i, 0);
        }
    }

    private void ShowProfile(Dashboard data)
    {
        var user = data.User;
        FullName.Text = user.Name;
        Initials.Text = string.Concat(user.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(2).Select(word => char.ToUpper(word[0], Italian)));
        Username.Text = user.Username;
        Role.Text = user.IsAdmin ? "Amministratore" : "Operatore";
        var vehicle = data.Vehicles.FirstOrDefault(v => v.Id == user.VehicleId);
        AssignedVehicle.Text = vehicle is null ? "Nessun veicolo assegnato"
            : $"{vehicle.Plate} · {vehicle.Model}" + (vehicle.IsActive ? "" : " (disattivato)");
        VehicleStats.IsVisible = vehicle is not null && (user.IsAdmin || user.CanViewStatistics);
        VehicleStats.Text = vehicle?.KmPerLiter is decimal efficiency
            ? $"Consumo medio · {efficiency.ToString("0.##", Italian)} km/L"
            : "Consumo medio non ancora disponibile";
        List<string> permissions = ["Consultazione"];
        if (user.CanWithdraw) permissions.Add("prelievi");
        if (user.CanDeposit) permissions.Add("carichi");
        if (user.CanCorrect) permissions.Add("rettifiche");
        if (user.CanViewAll || user.CanCorrect) permissions.Add("storico completo");
        if (user.CanViewStatistics) permissions.Add("statistiche");
        Permissions.Text = user.IsAdmin ? "Tutte le operazioni e la gestione aziendale" : string.Join(", ", permissions);
        ProfileHistory.IsVisible = _tank is not null;
        Administration.IsVisible = user.IsAdmin;
    }

    private void SetTab(bool profile)
    {
        _profile = profile;
        HomePanel.IsVisible = TankStatus.IsVisible = !profile && _tank is not null;
        ProfilePanel.IsVisible = profile && _data is not null;
        WelcomePanel.IsVisible = !profile && _data is not null && _tank is null;
        if (_tank is null) Pump.IsVisible = false;

        var active = new SolidColorBrush(Plum);
        var idle = new SolidColorBrush(Ink);
        var empty = new SolidColorBrush(Colors.Transparent);
        HomeLabel.TextColor = profile ? Ink : Plum;
        ProfileLabel.TextColor = profile ? Plum : Ink;
        HouseIcon.Stroke = profile ? idle : active;
        HouseIcon.Fill = profile ? empty : active;
        UserIcon.Stroke = profile ? active : idle;
        UserIcon.Fill = profile ? active : empty;
        if (HomePanel.IsVisible) AnimateTank(_tank!);
        else StopTankAnimation();
    }

    private void OnTankSizeChanged(object? sender, EventArgs e)
    {
        if (TankPanel.Width <= 0) return;
        double height = Math.Clamp(TankPanel.Width * .58, 158, 304);
        if (Math.Abs(TankPanel.HeightRequest - height) > 1) TankPanel.HeightRequest = height;
        FuelPercentage.FontSize = Math.Clamp(TankPanel.Width * .15, 36, 68);
        FuelQuantity.FontSize = Math.Clamp(TankPanel.Width * .044, 12, 19);
    }

    private void AnimateTank(TankDto tank)
    {
        StopTankAnimation();
        var target = tank.Capacity > 0 ? Math.Clamp((double)(tank.Level / tank.Capacity), 0, 1) : 0;
        var from = _lastAnimatedTank == tank.Id ? _drawing.Level : 0;
        _lastAnimatedTank = tank.Id;
        FuelQuantity.Text = $"{Liters(tank.Level)} su {Liters(tank.Capacity)}";
        void SetLevel(double value)
        {
            _drawing.Level = value;
            var percent = value is > 0 and < .01 ? "<1%" : value is > .99 and < 1 ? ">99%"
                : (value * 100).ToString("0", Italian) + "%";
            if (FuelPercentage.Text != percent) FuelPercentage.Text = percent;
            FuelCanvas.Invalidate();
        }
        if (Math.Abs(from - target) < .00001) SetLevel(target);
        else this.Animate("TankFill", SetLevel, from, target, length: 900, easing: Easing.CubicOut);
        if (target is > 0 and < 1)
        {
            this.Animate("TankWaves", phase =>
            {
                _drawing.Phase = phase;
                FuelCanvas.Invalidate();
            }, 0, Math.Tau, rate: 40, length: 5200, easing: Easing.Linear,
                repeat: () => _active && !_profile);
        }
    }

    private void StopTankAnimation()
    {
        this.AbortAnimation("TankFill");
        this.AbortAnimation("TankWaves");
    }

    private async void OnHome(object? sender, EventArgs e) => await SwitchTabAsync(false);
    private async void OnProfile(object? sender, EventArgs e) => await SwitchTabAsync(true);

    private async Task SwitchTabAsync(bool profile)
    {
        if (_data is null || _refreshing || _navigating) return;
        if (_profile != profile) SetTab(profile);
        await BodyScroll.ScrollToAsync(0, 0, false);
    }

    private async void OnSelectTank(object? sender, EventArgs e)
    {
        if (_data is not { } data || _refreshing || _navigating) return;
        var choices = data.Tanks.Select(t => $"{t.Name} · {t.Location} (#{t.Id})").ToArray();
        var selection = await DisplayActionSheetAsync("Serbatoio", "Annulla", null, choices);
        int index = Array.IndexOf(choices, selection);
        if (index < 0 || data != _data) return;
        _tank = data.Tanks[index];
        ShowTank(_tank, data.User);
        AnimateTank(_tank);
    }

    private async void OnPump(object? sender, EventArgs e)
    {
        if (PumpMenu.IsVisible) { HidePumpMenu(); return; }
        if (_refreshing || _navigating || _tank?.IsActive != true) return;
        bool both = WithdrawalButton.IsVisible && DepositButton.IsVisible;
        PumpMenu.Opacity = 0;
        PumpMenu.IsVisible = CloseIcon.IsVisible = true;
        PumpIcon.IsVisible = false;
        Refresh.IsEnabled = TabBar.IsEnabled = false;
        SemanticProperties.SetDescription(PumpButton, "Chiudi menu");
        await Task.WhenAll(PumpMenu.FadeToAsync(1, 150),
            FanOutAsync(WithdrawalButton, both ? 58 : 0), FanOutAsync(DepositButton, both ? -58 : 0));
    }

    private static async Task FanOutAsync(Button button, int offset)
    {
        if (!button.IsVisible) return;
        button.TranslationX = offset;
        button.TranslationY = 58;
        button.Scale = .65;
        await Task.WhenAll(button.TranslateToAsync(0, 0, 240, Easing.CubicOut),
            button.ScaleToAsync(1, 240, Easing.CubicOut));
    }

    private void HidePumpMenu()
    {
        if (!PumpMenu.IsVisible) return;
        PumpMenu.CancelAnimations();
        WithdrawalButton.CancelAnimations();
        DepositButton.CancelAnimations();
        PumpMenu.IsVisible = CloseIcon.IsVisible = false;
        Refresh.IsEnabled = TabBar.IsEnabled = PumpIcon.IsVisible = true;
        SemanticProperties.SetDescription(PumpButton, "Registra movimento");
    }

    protected override bool OnBackButtonPressed()
    {
        if (PumpMenu.IsVisible) { HidePumpMenu(); return true; }
        if (_profile) { OnHome(this, EventArgs.Empty); return true; }
        return base.OnBackButtonPressed();
    }

    private void OnCloseMenu(object? sender, EventArgs e) => HidePumpMenu();
    private async void OnUsers(object? sender, EventArgs e) => await OpenAsync(d => new UsersPage(_api, d), admin: true);
    private async void OnVehicles(object? sender, EventArgs e) => await OpenAsync(d => new VehiclesPage(_api, d), admin: true);
    private async void OnTanks(object? sender, EventArgs e) => await OpenAsync(d => new TanksPage(_api, d), admin: true);
    private async void OnPassword(object? sender, EventArgs e) => await OpenAsync(_ => new PasswordPage(_api, false));
    private async void OnHistory(object? sender, EventArgs e) =>
        await OpenAsync(d => _tank is null ? null : new HistoryPage(_api, d, _tank.Id));

    private async void OnWithdraw(object? sender, EventArgs e) => await OpenMovementAsync(MovementKind.Withdraw);
    private async void OnDeposit(object? sender, EventArgs e) => await OpenMovementAsync(MovementKind.Deposit);

    private async Task OpenMovementAsync(MovementKind kind)
    {
        HidePumpMenu();
        if (_tank is not { IsActive: true } tank || _data is not { } data) return;
        bool allowed = kind == MovementKind.Withdraw ? data.User.CanWithdraw : data.User.CanDeposit;
        if (!data.User.IsAdmin && !allowed) return;
        if (_profile) SetTab(false);
        await OpenAsync(d => new MovementPage(_api, d, tank.Id, kind));
    }

    private async Task OpenAsync(Func<Dashboard, Page?> create, bool admin = false)
    {
        if (_refreshing || _navigating || !_active || _data is not { } data || (admin && !data.User.IsAdmin)) return;
        _navigating = true;
        try
        {
            if (create(data) is { } next) await Navigation.PushAsync(next);
        }
        catch (Exception ex)
        {
            if (_active) await DisplayAlertAsync("Apertura non riuscita", ex.Message, "OK");
        }
        finally { _navigating = false; }
    }

    private async void OnLogout(object? sender, EventArgs e)
    {
        if (_navigating || _refreshing) return;
        _navigating = true;
        try { await _api.LogoutAsync(); }
        catch (Exception ex)
        {
            if (_active) await DisplayAlertAsync("Uscita non riuscita", ex.Message, "OK");
        }
        finally { _navigating = false; }
    }
}
