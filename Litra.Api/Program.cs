using System.Net;
using System.Threading.RateLimiting;
using Litra.Api;
using Litra.Contracts;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;

bool bootstrap = args is ["--bootstrap-admin"];
var builder = WebApplication.CreateBuilder(bootstrap ? Array.Empty<string>() : args);
var sql = builder.Configuration.GetConnectionString("Litra");
if (string.IsNullOrWhiteSpace(sql))
    throw new InvalidOperationException("Impostare ConnectionStrings__Litra per il database SQL Server di Litra.");
if (builder.Configuration["Database:PasswordFile"] is { Length: > 0 } file)
{
    var secret = (await File.ReadAllTextAsync(file)).TrimEnd('\r', '\n');
    if (string.IsNullOrWhiteSpace(secret) || secret.Contains('\n') || secret.Contains('\r'))
        throw new InvalidOperationException("Il file della password SQL deve contenere una sola riga.");
    var options = new SqlConnectionStringBuilder(sql) { Password = secret };
    if (builder.Configuration["Database:CertificateHostName"] is { Length: > 0 } hostname)
        options.HostNameInCertificate = hostname;
    sql = options.ConnectionString;
}

if (bootstrap)
{
    if (!Console.IsInputRedirected)
        throw new InvalidOperationException("Usa lo script di installazione per inserire le credenziali.");
    builder.Configuration["Bootstrap:Username"] = Console.ReadLine();
    builder.Configuration["Bootstrap:Password"] = Console.ReadLine();
    await using var db = new Store(sql);
    var created = await db.InitializeAsync(builder.Configuration);
    Console.WriteLine(created ? "Amministratore creato." : "Utenti già presenti. Nessuna modifica.");
    return;
}

var lan = new InternalNetwork(builder.Configuration);
builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Limits.MaxRequestBodySize = 32_768; });
builder.Services.AddScoped(_ => new Store(sql));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});
var app = builder.Build();
var proxy = builder.Configuration["TrustedProxy"];
if (!string.IsNullOrWhiteSpace(proxy))
{
    var options = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, ForwardLimit = 1
    };
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    options.KnownProxies.Add(IPAddress.Parse(proxy));
    app.UseForwardedHeaders(options);
}
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    var ip = ctx.Connection.RemoteIpAddress;
    var local = ip is not null && IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);
    var probe = local && HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path == "/health";
    if (lan.Enabled && !probe && !lan.Contains(ip))
    {
        await Results.Json(new { message = "Accesso consentito solo dalla rete aziendale." },
            statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(ctx);
        return;
    }
    if (!lan.Enabled && !probe && !ctx.Request.IsHttps && !(app.Environment.IsDevelopment() && local))
    {
        await Results.BadRequest(new { message = "Litra richiede HTTPS." }).ExecuteAsync(ctx);
        return;
    }
    try { await next(ctx); }
    catch (BadHttpRequestException e) when (!ctx.Response.HasStarted)
    {
        await Results.Json(new { message = "Richiesta non valida. Controlla i dati obbligatori." },
            statusCode: e.StatusCode).ExecuteAsync(ctx);
    }
    catch (ApiError e) { await Results.Json(new { message = e.Message }, statusCode: e.Status).ExecuteAsync(ctx); }
    catch (SqlException e) when (e.Number is 2601 or 2627 or 547 or 1205)
    {
        await Results.Conflict(new { message = "Dato già presente o modificato. Aggiorna e riprova." }).ExecuteAsync(ctx);
    }
    catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { }
    catch (Exception e) when (!ctx.Response.HasStarted)
    {
        app.Logger.LogError("Errore {Type} ({Code}) in {Route}, richiesta {Trace}",
            e.GetType().Name, (e as SqlException)?.Number, ctx.Request.Path, ctx.TraceIdentifier);
        await Results.Json(new { message = "Servizio temporaneamente non disponibile. Riprova." }, statusCode: 503).ExecuteAsync(ctx);
    }
});
app.UseRateLimiter();

await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<Store>().InitializeAsync(app.Configuration);

app.MapGet("/health", async (Store db) => { await db.CheckAsync(); return Results.Ok(new { status = "ok" }); });
app.MapPost("/api/login", async (Store db, LoginRequest input) => await db.SignInAsync(input))
    .RequireRateLimiting("login");

// Each private route opens a SQL transaction and checks the current account and its grants.
// No role or acting user id is ever accepted from the mobile client.
var api = app.MapGroup("/api");
api.AddEndpointFilter(async (args, next) =>
{
    var ctx = args.HttpContext;
    var db = ctx.RequestServices.GetRequiredService<Store>();
    await db.AuthenticateAsync(ctx);
    var result = await next(args);
    await db.CommitAsync();
    return result;
});
api.MapGet("/home", (Store db) => db.DashboardAsync());
api.MapPost("/logout", (Store db) => db.SignOutAsync());
api.MapPost("/password", (Store db, ChangePasswordRequest input) => db.ChangePasswordAsync(input));
api.MapGet("/users", (Store db) => db.UsersAsync());
api.MapPost("/users", (Store db, SaveUser input) => db.SaveUserAsync(null, input));
api.MapPut("/users/{id:int}", (Store db, int id, SaveUser input) => db.SaveUserAsync(id, input));
api.MapPost("/users/{id:int}/reset", (Store db, int id, ResetPasswordRequest input) => db.ResetAsync(id, input));
api.MapPost("/vehicles", (Store db, SaveVehicle input) => db.SaveVehicleAsync(null, input));
api.MapPut("/vehicles/{id:int}", (Store db, int id, SaveVehicle input) => db.SaveVehicleAsync(id, input));
api.MapPost("/tanks", (Store db, CreateTank input) => db.CreateTankAsync(input));
api.MapPut("/tanks/{id:int}/active", (Store db, int id, SetActive input) => db.SetActiveAsync(id, input));
api.MapGet("/tanks/{id:int}/movements", (Store db, int id, int? skip, int? throughId) =>
    db.HistoryAsync(id, skip ?? 0, throughId));
api.MapPost("/movements", (Store db, CreateMovement input) => db.RecordAsync(input));
api.MapPost("/movements/{id:int}/correction", (Store db, int id, CorrectMovement input) => db.CorrectAsync(id, input));
await app.RunAsync();
