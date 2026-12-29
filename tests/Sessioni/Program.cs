using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Litra.Contracts;
using Litra.Mobile;

namespace Litra.Mobile;

// Test del client reale con trasporto e servizi del telefono simulati.
// Il progetto di test non fa richieste HTTP e non usa chiavi o dati reali.
internal static class Program
{
    internal static void Check(bool success, string name)
    {
        if (!success) throw new Exception($"Test fallito. {name}");
    }

    private static async Task Expect<T>(Func<Task> run) where T : Exception
    {
        try { await run(); }
        catch (T) { return; }
        throw new Exception("Era atteso un errore di tipo " + typeof(T).Name);
    }

    public static async Task Main()
    {
        var client = new ApiClient();
        Check(SecureStorage.Removed, "Eliminazione della sessione della versione precedente");
        await Expect<InvalidOperationException>(() => client.HomeAsync());
        var user = await client.SignInAsync("  user.test ", "password-fittizia");
        Check(user.Username == "user.test" && SessionVault.Json is null, "Nessun salvataggio automatico");
        await client.EnableBiometricsAsync();
        Check(SessionVault.Json is not null && !SessionVault.Json.Contains("password-fittizia"), "La password non entra nella sessione");
        client.Lock();
        await Expect<InvalidOperationException>(() => client.HomeAsync());
        SessionVault.Cancel = true;
        await Expect<OperationCanceledException>(() => client.UnlockAsync());
        Check(SessionVault.Json != null && HttpClientHandler.Checks == 0, "Annullamento senza contattare il server");
        SessionVault.Cancel = false;
        HttpClientHandler.HomeStatus = HttpStatusCode.Forbidden;
        await Expect<InvalidOperationException>(() => client.UnlockAsync());
        await Expect<InvalidOperationException>(() => client.HomeAsync());
        Check(SessionVault.Json != null, "La rete esclusa non cancella il salvataggio");
        HttpClientHandler.HomeStatus = HttpStatusCode.OK;
        Check((await client.UnlockAsync()).Name == "Nome aggiornato", "Profilo riletto dal server");
        client.Lock();
        HttpClientHandler.HomeStatus = HttpStatusCode.Unauthorized;
        await Expect<InvalidOperationException>(() => client.UnlockAsync());
        Check(SessionVault.Json is null, "Sessione revocata");
        await client.SignInAsync("user.test", "password-fittizia");
        await client.EnableBiometricsAsync();
        client.Lock();
        var expired = new SavedSession(ApiClient.CompanyServer, HttpClientHandler.Token, DateTimeOffset.UtcNow.AddMinutes(-2), 5);
        SessionVault.Json = JsonSerializer.Serialize(expired, Wire.Default.SavedSession);
        int before = HttpClientHandler.Checks;
        await Expect<InvalidOperationException>(() => client.UnlockAsync());
        Check(SessionVault.Json is null && before == HttpClientHandler.Checks, "Sessione scaduta");
        HttpClientHandler.Temporary = true;
        await client.SignInAsync("user.test", "password-fittizia");
        await Expect<InvalidOperationException>(() => client.EnableBiometricsAsync());
        Check(SessionVault.Json is null, "Password temporanea");
        HttpClientHandler.Temporary = false;
        await client.SignInAsync("user.test", "password-fittizia");
        await client.EnableBiometricsAsync();
        await client.LogoutAsync();
        Check(SessionVault.Json is null && HttpClientHandler.Revoked, "Logout");
        await Expect<InvalidOperationException>(() => client.HomeAsync());
        Console.WriteLine("OK  Username, consenso, blocco locale, annullamento, rete esclusa, verifica API, revoca, scadenza, password temporanea e logout.");
    }
}

internal sealed class HttpClientHandler : HttpMessageHandler
{
    public bool AllowAutoRedirect { get; set; }
    public bool UseCookies { get; set; }
    public bool UseProxy { get; set; }
    internal static readonly string Token = new('X', 43);
    internal static int Checks;
    internal static bool Temporary;
    internal static bool Revoked;
    internal static HttpStatusCode HomeStatus = HttpStatusCode.OK;
    private static readonly UserDto User = new(5, "Prova", "user.test", true, false,
        false, false, false, false, false, null, false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path == "/api/login")
        {
            using var body = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            Program.Check(body.RootElement.GetProperty("username").GetString() == User.Username &&
                          !body.RootElement.TryGetProperty("email", out _), "Formato login");
            var login = new Session(Token, DateTimeOffset.UtcNow.AddHours(12), User with { MustChangePassword = Temporary });
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(login) };
        }
        Program.Check(req.Headers.Authorization?.ToString() == "Bearer " + Token, "Autorizzazione");
        if (path == "/api/logout") { Revoked = true; return new(HttpStatusCode.NoContent); }
        Program.Check(path == "/api/home", "Percorso");
        Checks++;
        if (HomeStatus != HttpStatusCode.OK) return new(HomeStatus);
        return new(HttpStatusCode.OK) { Content = JsonContent.Create(new Dashboard(User with { Name = "Nome aggiornato" }, [], [])) };
    }
}

internal static class SessionVault
{
    internal static bool Cancel;
    internal static string? Json;
    internal static void Clear() => Json = null;
    internal static Task SaveAsync(string value) { Json = value; return Task.CompletedTask; }
    internal static Task<string> UnlockAsync() => Cancel
        ? throw new OperationCanceledException() : Task.FromResult(Json ?? throw new InvalidOperationException());
}
internal static class MainThread
{
    public static void BeginInvokeOnMainThread(Action action) => action();
}
internal sealed class SecureStorage
{
    internal static bool Removed;
    internal static readonly SecureStorage Default = new();
    public void Remove(string key) => Removed = key == "litra.session.v1";
}
