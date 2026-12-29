using System.Security.Cryptography;
using System.Text;
using Dapper;
using Litra.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Litra.Api;

public sealed partial class Store
{
    private static readonly PasswordHasher<string> Passwords = new(
        Options.Create(new PasswordHasherOptions { IterationCount = 210_000 }));
    private static readonly string DummyHash = Passwords.HashPassword("", Guid.NewGuid().ToString());
    private sealed record Credentials(int Id, string PasswordHash, bool IsActive, DateTimeOffset? LockedUntil);
    private static string HashPassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 128)
            throw new ApiError("La password deve contenere da 12 a 128 caratteri.");
        return Passwords.HashPassword("", password);
    }

    private static byte[] TokenHash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public async Task<Session> SignInAsync(LoginRequest input)
    {
        var denied = new ApiError("Username o password errati, account sospeso o accesso temporaneamente bloccato.", 401);
        var identifier = input.Username ?? input.Email;
        if (string.IsNullOrWhiteSpace(identifier) || identifier.Length > 200 ||
            (!identifier.Contains('@') && !Usernames.IsValid(identifier)) ||
            string.IsNullOrEmpty(input.Password) || input.Password.Length > 128) throw denied;
        await BeginAsync();
        var login = await _sql.QuerySingleOrDefaultAsync<Credentials>(
            "SELECT Id, PasswordHash, IsActive, LockedUntil FROM litra.Users WHERE Email=@username",
            new { username = Usernames.Normalize(identifier) }, _tx);
        var now = DateTimeOffset.UtcNow;
        var verified = Passwords.VerifyHashedPassword("", login?.PasswordHash ?? DummyHash, input.Password);
        if (login is not { IsActive: true } || login.LockedUntil > now) throw denied;
        if (verified == PasswordVerificationResult.Failed)
        {
            await _sql.ExecuteAsync("""
                UPDATE litra.Users SET
                    LockedUntil=CASE WHEN FailedLogins>=5 THEN DATEADD(minute, 10, @now) ELSE NULL END,
                    FailedLogins=CASE WHEN FailedLogins>=5 THEN 0 ELSE FailedLogins+1 END
                WHERE Id=@id
                """, new { login.Id, now }, _tx);
            await CommitAsync();
            throw denied;
        }
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var expires = now.AddHours(12);
        await _sql.ExecuteAsync("""
            UPDATE litra.Users SET LockedUntil=NULL, FailedLogins=0 WHERE Id=@id;
            DELETE FROM litra.Sessions WHERE ExpiresAt<=@now;
            INSERT INTO litra.Sessions(TokenHash,UserId,ExpiresAt) VALUES(@hash,@id,@expires);
            """, new { hash = TokenHash(token), login.Id, now, expires }, _tx);
        var user = await _sql.QuerySingleAsync<UserDto>($"SELECT {UserFields} FROM litra.Users u WHERE Id=@id", new { login.Id }, _tx);
        await CommitAsync();
        return new Session(token, expires, user);
    }

    public async Task AuthenticateAsync(HttpContext ctx)
    {
        var denied = new ApiError("Sessione scaduta. Accedi nuovamente.", 401);
        var header = ctx.Request.Headers.Authorization.ToString();
        if (header.Length != 50 || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) throw denied;
        _session = TokenHash(header[7..]);
        await BeginAsync(HttpMethods.IsGet(ctx.Request.Method));
        _user = await _sql.QuerySingleOrDefaultAsync<UserDto>($"""
            SELECT {UserFields} FROM litra.Users u INNER JOIN litra.Sessions s ON s.UserId=u.Id
            WHERE s.TokenHash=@hash AND s.ExpiresAt>SYSDATETIMEOFFSET() AND u.IsActive=1
            """, new { hash = _session }, _tx) ?? throw denied;
        if (_user.MustChangePassword && !ctx.Request.Path.Equals("/api/password") && !ctx.Request.Path.Equals("/api/logout"))
            throw new ApiError("Cambia la password temporanea prima di proseguire.", 403);
    }

    public async Task<IResult> SignOutAsync()
    {
        await _sql.ExecuteAsync("DELETE FROM litra.Sessions WHERE TokenHash=@hash", new { hash = _session }, _tx);
        return Results.NoContent();
    }

    public async Task<IResult> ChangePasswordAsync(ChangePasswordRequest input)
    {
        var hash = await _sql.QuerySingleAsync<string>("SELECT PasswordHash FROM litra.Users WHERE Id=@id", new { _user.Id }, _tx);
        if (string.IsNullOrEmpty(input.CurrentPassword) || input.CurrentPassword.Length > 128 ||
            Passwords.VerifyHashedPassword("", hash, input.CurrentPassword) == PasswordVerificationResult.Failed)
            throw new ApiError("La password attuale è errata.");
        if (input.CurrentPassword == input.NewPassword) throw new ApiError("Scegli una password diversa dalla precedente.");
        return await ReplacePasswordAsync(_user.Id, input.NewPassword, false);
    }

    public Task<IResult> ResetAsync(int id, ResetPasswordRequest input)
    {
        Require();
        if (_user.Id == id) throw new ApiError("Per il tuo account usa Cambia password.");
        return ReplacePasswordAsync(id, input.Password, true);
    }

    private async Task<IResult> ReplacePasswordAsync(int id, string password, bool temporary)
    {
        Exists(await _sql.ExecuteAsync("""
            UPDATE litra.Users SET PasswordHash=@hash,MustChangePassword=@temporary,
                FailedLogins=0,LockedUntil=NULL WHERE Id=@id
            """, new { hash = HashPassword(password), temporary, id }, _tx) == 1);
        await RevokeAsync(id);
        await AuditAsync(temporary ? "reset-password" : "change-password", id);
        return Results.NoContent();
    }

    private Task RevokeAsync(int id) => _sql.ExecuteAsync("DELETE FROM litra.Sessions WHERE UserId=@id", new { id }, _tx);

    public async Task<UserDto[]> UsersAsync()
    {
        Require();
        return (await _sql.QueryAsync<UserDto>($"SELECT {UserFields} FROM litra.Users u ORDER BY Name, Id", transaction: _tx)).ToArray();
    }

    public async Task<IResult> SaveUserAsync(int? id, SaveUser input)
    {
        Require();
        if (id == _user.Id && (!input.IsAdmin || !input.IsActive))
            throw new ApiError("Non puoi disattivare il tuo account o rimuovere i tuoi diritti di amministratore.");
        if (input.VehicleId is int vehicleId && !await VehicleActiveAsync(vehicleId))
            throw new ApiError("Seleziona un veicolo attivo.");
        // La colonna univoca Email conserva gli identificativi della versione 1.1.
        var identifier = input.Username ?? input.Email;
        if (!Usernames.IsValid(identifier))
        {
            if (id is null || identifier is not { Length: <= 200 } || !identifier.Contains('@'))
                throw new ApiError(Usernames.Hint);
            var previous = await _sql.QuerySingleOrDefaultAsync<string>(
                "SELECT Email FROM litra.Users WHERE Id=@id", new { id }, _tx);
            if (!Usernames.IsUnchangedEmail(identifier, previous)) throw new ApiError(Usernames.Hint);
        }
        var username = Usernames.Normalize(identifier);
        var owner = await _sql.QuerySingleOrDefaultAsync<int?>(
            "SELECT Id FROM litra.Users WHERE Email=@username", new { username }, _tx);
        if (owner.HasValue && owner != id) throw new ApiError("Username già in uso.", 409);

        var values = new
        {
            id, Name = Text(input.Name,"Nome",100), Username = username, input.VehicleId,
            input.IsActive,input.IsAdmin,input.CanWithdraw,input.CanDeposit,input.CanCorrect,
            input.CanViewAll,input.CanViewStatistics
        };
        if (id is null)
        {
            var args = new DynamicParameters(values);
            args.Add("hash", HashPassword(input.Password));
            id = await _sql.ExecuteScalarAsync<int>("""
                INSERT INTO litra.Users(Name, Email, PasswordHash, IsActive, IsAdmin,
                  CanWithdraw, CanDeposit, CanCorrect, CanViewAll, CanViewStatistics, VehicleId, MustChangePassword)
                OUTPUT inserted.Id VALUES (@Name,@Username,@hash,@IsActive,@IsAdmin,
                  @CanWithdraw,@CanDeposit,@CanCorrect,@CanViewAll,@CanViewStatistics,@VehicleId,1)
                """, args, _tx);
            await AuditAsync("create-user", id.Value);
        }
        else
        {
            if (!string.IsNullOrEmpty(input.Password)) throw new ApiError("Usa il ripristino password dedicato.");
            Exists(await _sql.ExecuteAsync("""
                UPDATE litra.Users SET Name=@Name, Email=@Username, IsActive=@IsActive, IsAdmin=@IsAdmin,
                  CanWithdraw=@CanWithdraw, CanDeposit=@CanDeposit, CanCorrect=@CanCorrect,
                  CanViewAll=@CanViewAll, CanViewStatistics=@CanViewStatistics, VehicleId=@VehicleId
                WHERE Id=@id
                """, values, _tx) == 1);
            if (id != _user.Id) await RevokeAsync(id.Value);
            await AuditAsync("update-user", id.Value);
        }
        return Results.Ok(new { id });
    }
}
