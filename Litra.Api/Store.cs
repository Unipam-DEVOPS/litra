using System.Net.Mail;
using Dapper;
using Litra.Contracts;
using Microsoft.Data.SqlClient;

namespace Litra.Api;

public sealed class ApiError(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed partial class Store(string connectionString) : IAsyncDisposable
{
    private readonly SqlConnection _sql = new(connectionString);
    private SqlTransaction? _tx;
    private UserDto _user = null!;
    private byte[] _session = [];
    private const string UserFields = """
        u.Id, u.Name, u.Email, u.IsActive, u.IsAdmin, u.CanWithdraw, u.CanDeposit,
        u.CanCorrect, u.CanViewAll, u.CanViewStatistics, u.VehicleId, u.MustChangePassword
        """;

    public async ValueTask DisposeAsync()
    {
        // Disposing without commit rolls back invalid requests, including their audit entries.
        if (_tx != null) await _tx.DisposeAsync();
        await _sql.DisposeAsync();
    }

    private async Task BeginAsync(bool readOnly = false)
    {
        await _sql.OpenAsync();
        _tx = (SqlTransaction)await _sql.BeginTransactionAsync();
        // One company per database. SQL locks coordinate all API instances, including
        // concurrent changes of grants, stock and odometers across different tanks.
        var rc = await _sql.ExecuteScalarAsync<int>("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'LitraLedger',
                 @LockMode = @mode, @LockOwner = 'Transaction', @LockTimeout = 10000;
            SELECT @result;
            """, new { mode = readOnly ? "Shared" : "Exclusive" }, _tx);
        if (rc < 0) throw new ApiError("Registro occupato. Riprova tra poco.", 503);
    }

    public Task CommitAsync() => _tx!.CommitAsync();

    public async Task CheckAsync()
    {
        await _sql.OpenAsync();
        await _sql.ExecuteScalarAsync<int>("SELECT TOP(1) Id FROM litra.Users");
    }

    public async Task<bool> InitializeAsync(IConfiguration config)
    {
        await BeginAsync();
        if (config.GetValue<bool>("Database:Initialize"))
        {
            using var stream = typeof(Store).Assembly.GetManifestResourceStream("Litra.Schema.sql")!;
            using var reader = new StreamReader(stream);
            await _sql.ExecuteAsync(await reader.ReadToEndAsync(), transaction: _tx);
        }
        bool firstUser = await _sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM litra.Users", transaction: _tx) == 0;
        if (firstUser)
        {
            var email = config["Bootstrap:Email"];
            var password = config["Bootstrap:Password"];
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
                throw new InvalidOperationException("Primo avvio. Esegui lo script di installazione per creare l’amministratore.");
            var id = await _sql.ExecuteScalarAsync<int>("""
                INSERT INTO litra.Users (Name, Email, PasswordHash, IsActive, IsAdmin)
                OUTPUT inserted.Id VALUES (@name, @email, @hash, 1, 1)
                """, new { name = Text(config["Bootstrap:Name"] ?? "Amministratore", "Nome", 100), email = Email(email), hash = HashPassword(password) }, _tx);
            await _sql.ExecuteAsync("INSERT INTO litra.Audit (ActorId,EventName,EntityId) VALUES (@id,'bootstrap',@id)", new { id }, _tx);
        }
        await CommitAsync();
        return firstUser;
    }

    private Task AuditAsync(string action, int id) => _sql.ExecuteAsync(
        "INSERT INTO litra.Audit (ActorId,EventName,EntityId) VALUES (@actor,@action,@id)",
        new { actor = _user.Id, action, id }, _tx);

    private void Require(bool allowed = false)
    {
        if (!_user.IsAdmin && !allowed)
            throw new ApiError("Non hai il permesso per questa operazione.", 403);
    }

    private static void Exists(bool found)
    {
        if (!found) throw new ApiError("Elemento non trovato.", 404);
    }

    private static string Text(string? text, string field, int length)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length > length)
            throw new ApiError($"{field} obbligatorio, massimo {length} caratteri.");
        return text.Trim();
    }

    private static string Email(string? value)
    {
        var email = Text(value, "Email", 200).ToLowerInvariant();
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
            throw new ApiError("Indirizzo email non valido.");
        return email;
    }

    private static void Quantity(decimal liters, bool allowZero = false)
    {
        if (liters < 0 || !allowZero && liters == 0 || liters >= 1_000_000_000_000m || decimal.Round(liters, 3) != liters)
            throw new ApiError("Quantità in litri non valida. Sono ammessi al massimo tre decimali.");
    }
}
