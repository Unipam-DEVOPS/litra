using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using Litra.Contracts;
using litra;
using litra.Core;

namespace Litra.Api;

public sealed partial class Store
{
    private sealed record TankRow(int Id, string Name, string Location, decimal Capacity,
        decimal InitialLevel, decimal Level, bool IsActive);
    private sealed record Replay(int Id, byte[] RequestHash);
    private sealed record Original(int TankId, int Kind, decimal Liters);
    private const string TanksSql = """
        SELECT t.Id,t.Name,t.Location,t.Capacity,t.InitialLevel,
            CAST(t.InitialLevel + ISNULL((SELECT CAST(SUM(m.Delta) AS decimal(19,3))
             FROM litra.Movements m WHERE m.TankId=t.Id),0) AS decimal(15,3)) AS [Level],t.IsActive
        FROM litra.Tanks t
        """;

    public async Task<IResult> CreateTankAsync(CreateTank input)
    {
        Require();
        Quantity(input.Capacity);
        Quantity(input.InitialLevel, allowZero:true);
        if (input.InitialLevel > input.Capacity) throw new ApiError("La giacenza iniziale supera la capacità.");
        var tank = new FuelTank(Text(input.Name,"Nome",100), Text(input.Location,"Luogo",120),
            input.Capacity, input.InitialLevel);
        var id = await _sql.ExecuteScalarAsync<int>("""
            INSERT INTO litra.Tanks(Name,Location,Capacity,InitialLevel,CreatedBy)
            OUTPUT inserted.Id VALUES(@Name,@Location,@Capacity,@InitialLevel,@actor)
            """, new { tank.Name, tank.Location, tank.Capacity, tank.InitialLevel, actor = _user.Id }, _tx);
        await AuditAsync("create-tank",id);
        return Results.Ok(new { id });
    }

    public async Task<IResult> SetActiveAsync(int id, SetActive input)
    {
        Require();
        var active = await _sql.QuerySingleOrDefaultAsync<bool?>("SELECT IsActive FROM litra.Tanks WHERE Id=@id", new { id }, _tx);
        Exists(active.HasValue);
        if (active == input.IsActive)
            throw new ApiError(input.IsActive ? "Il serbatoio è già attivo." : "Il serbatoio è già disattivo.",409);
        await _sql.ExecuteAsync("UPDATE litra.Tanks SET IsActive=@IsActive WHERE Id=@id", new { id,input.IsActive },_tx);
        await AuditAsync(input.IsActive ? "activate-tank" : "disable-tank",id);
        return Results.NoContent();
    }

    private async Task<bool> VehicleActiveAsync(int id) => await _sql.ExecuteScalarAsync<int>(
        "SELECT COUNT(*) FROM litra.Vehicles WHERE Id=@id AND IsActive=1", new { id }, _tx) > 0;

    public async Task<IResult> SaveVehicleAsync(int? id, SaveVehicle input)
    {
        Require();
        var plate = Text(input.Plate, "Numero di targa",20).ToUpperInvariant().Replace(" ", "");
        var values = new { id, plate, model = Text(input.Model,"Modello",100), input.IsActive };
        if (id == null)
        {
            id = await _sql.ExecuteScalarAsync<int>("""
                INSERT INTO litra.Vehicles (Plate,Model,IsActive) OUTPUT inserted.Id VALUES(@plate,@model,@IsActive)
                """, values, _tx);
            await AuditAsync("create-vehicle",id.Value);
        }
        else
        {
            Exists(await _sql.ExecuteAsync("""
                UPDATE litra.Vehicles SET Plate=@plate,Model=@model,IsActive=@IsActive WHERE Id=@id
                """, values, _tx) == 1);
            if (!input.IsActive)
                await _sql.ExecuteAsync("UPDATE litra.Users SET VehicleId=NULL WHERE VehicleId=@id", new { id }, _tx);
            await AuditAsync("update-vehicle",id.Value);
        }
        return Results.Ok(new { id });
    }

    private async Task CheckStockAsync(int tankId, decimal delta)
    {
        var tank = await _sql.QuerySingleOrDefaultAsync<TankRow>(TanksSql + " WHERE t.Id=@tankId", new { tankId }, _tx)
            ?? throw new ApiError("Serbatoio inesistente.",404);
        if (!tank.IsActive) throw new ApiError("Serbatoio disattivato.",409);
        if (tank.Level + delta < 0) throw new ApiError("Carburante insufficiente. Aggiorna il livello.",409);
        if (tank.Level + delta > tank.Capacity) throw new ApiError("La quantità supera la capacità residua.",409);
    }

    private static byte[] Fingerprint<T>(T request) => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request));
    private async Task<int?> FindReplayAsync(Guid requestId, byte[] hash)
    {
        if (requestId == Guid.Empty) throw new ApiError("Identificativo della richiesta mancante.");
        var replay = await _sql.QuerySingleOrDefaultAsync<Replay>("""
            SELECT Id,RequestHash FROM litra.Movements WHERE RequestId=@requestId AND UserId=@actor
            """, new { requestId, actor=_user.Id }, _tx);
        if (replay != null && !hash.SequenceEqual(replay.RequestHash))
            throw new ApiError("Richiesta già utilizzata con dati diversi.",409);
        return replay?.Id;
    }

    public async Task<IResult> RecordAsync(CreateMovement input)
    {
        if (input.Kind is not (MovementKind.Withdraw or MovementKind.Deposit)) throw new ApiError("Tipo di movimento non valido.");
        var withdraw = input.Kind == MovementKind.Withdraw;
        Require(withdraw ? _user.CanWithdraw : _user.CanDeposit);
        var hash = Fingerprint(input);
        if (await FindReplayAsync(input.RequestId,hash) is int prior) return Results.Ok(new { id = prior });
        Quantity(input.Liters);
        await CheckStockAsync(input.TankId, withdraw ? -input.Liters : input.Liters);

        string? plate = null, supplier = null, invoice = null;
        if (withdraw)
        {
            if (input.Supplier != null || input.PricePerLiter != null || input.Invoice != null)
                throw new ApiError("Dati di carico incompatibili con il prelievo.");
            if (input.VehicleId is not int vehicleId || input.Kilometers is not >= 0)
                throw new ApiError("Indica veicolo e chilometri attuali.");
            plate = await _sql.QuerySingleOrDefaultAsync<string>(
                "SELECT Plate FROM litra.Vehicles WHERE Id=@vehicleId AND IsActive=1",new { vehicleId },_tx)
                ?? throw new ApiError("Veicolo non disponibile.");
            var last = await _sql.ExecuteScalarAsync<int?>("""
                SELECT MAX(m.Kilometers) FROM litra.Movements m LEFT JOIN litra.Movements c ON c.OriginalId=m.Id
                WHERE m.VehicleId=@vehicleId AND COALESCE(c.CorrectedLiters,m.Liters)>0
                """,new { vehicleId },_tx);
            if (input.Kilometers < last) throw new ApiError($"I chilometri devono essere almeno {last}.",409);
        }
        else
        {
            if (input.VehicleId.HasValue || input.Kilometers.HasValue || input.FullTank)
                throw new ApiError("Dati del veicolo incompatibili con il carico.");
            supplier = Text(input.Supplier,"Fornitore",150);
            invoice = Text(input.Invoice,"Numero fattura",80);
            if (input.PricePerLiter is not decimal price || price <= 0 || price >= 100_000_000m || decimal.Round(price,4)!=price)
                throw new ApiError("Prezzo al litro non valido, massimo quattro decimali.");
        }
        var movement = new FuelMovement(input.TankId, _user.Id,
            withdraw ? OperationType.Withdraw : OperationType.Deposit, input.Liters, DateTimeOffset.UtcNow);
        var notes = string.IsNullOrWhiteSpace(input.Notes) ? null : Text(input.Notes,"Testo",500);
        var id = await _sql.ExecuteScalarAsync<int>("""
            INSERT INTO litra.Movements (RequestId, RequestHash,TankId,UserId,UserName,Kind,Liters,Delta,OccurredAt,
              VehicleId,Plate,Kilometers,FullTank,Supplier,PricePerLiter,Invoice,Notes)
            OUTPUT inserted.Id VALUES (@RequestId,@hash,@TankId,@UserId,@name,@kind,@Liters,@delta,@OccurredAt,
              @VehicleId,@plate,@Kilometers,@FullTank,@supplier,@PricePerLiter,@invoice,@notes)
            """, new { input.RequestId,hash,input.TankId,movement.UserId,name=_user.Name,kind=(int)input.Kind,
                movement.Liters,delta=withdraw ? -movement.Liters : movement.Liters, movement.OccurredAt,
                input.VehicleId,plate,input.Kilometers,input.FullTank,supplier,input.PricePerLiter,invoice,notes },_tx);
        return Results.Ok(new { id });
    }

    public async Task<IResult> CorrectAsync(int originalId, CorrectMovement input)
    {
        Require(_user.CanCorrect);
        var hash = Fingerprint(new { originalId, input });
        if (await FindReplayAsync(input.RequestId,hash) is int prior) return Results.Ok(new { id=prior });
        Quantity(input.NewLiters,allowZero:true);
        var reason = Text(input.Reason,"Motivo",500);
        var original = await _sql.QuerySingleOrDefaultAsync<Original>("""
            SELECT TankId,Kind,Liters FROM litra.Movements WHERE Id=@originalId AND OriginalId IS NULL
            """, new { originalId }, _tx) ?? throw new ApiError("Movimento originale non trovato.",404);
        if (await _sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM litra.Movements WHERE OriginalId=@originalId",
            new { originalId },_tx) != 0) throw new ApiError("Il movimento è già stato rettificato.",409);
        var delta = (input.NewLiters-original.Liters)*(original.Kind==(int)MovementKind.Withdraw ? -1 : 1);
        if (delta==0) throw new ApiError("La quantità coincide con quella originale.");
        await CheckStockAsync(original.TankId,delta);
        var id = await _sql.ExecuteScalarAsync<int>("""
            INSERT INTO litra.Movements (RequestId,RequestHash,TankId,UserId,UserName,Kind,Liters,Delta,OccurredAt,
                FullTank,Notes,OriginalId,CorrectedLiters)
            OUTPUT inserted.Id VALUES (@RequestId,@hash,@TankId,@userId,@name,3,ABS(@delta),@delta,@now,
                0,@reason,@originalId,@NewLiters)
            """, new { input.RequestId,hash,original.TankId,userId=_user.Id,name=_user.Name,delta,
                now=DateTimeOffset.UtcNow,reason,originalId,input.NewLiters },_tx);
        return Results.Ok(new { id });
    }

    public async Task<MovementDto[]> HistoryAsync(int tankId,int skip,int? throughId)
    {
        if (skip < 0) throw new ApiError("Pagina non valida.");
        var all = _user.IsAdmin || _user.CanViewAll || _user.CanCorrect;
        return (await _sql.QueryAsync<MovementDto>("""
            SELECT m.Id, m.TankId, m.UserId, m.UserName, m.Kind, m.Liters, m.Delta, m.OccurredAt, m.VehicleId, m.Plate,
                m.Kilometers, m.FullTank, m.Supplier, m.PricePerLiter, m.Invoice, m.Notes, m.OriginalId,
                COALESCE(m.CorrectedLiters,c.CorrectedLiters) CorrectedLiters
            FROM litra.Movements m
            LEFT JOIN litra.Movements c ON c.OriginalId=m.Id
            LEFT JOIN litra.Movements o ON o.Id=m.OriginalId
            WHERE m.TankId=@tankId AND (@throughId IS NULL OR m.Id<=@throughId)
                AND (@all=1 OR m.UserId=@actor OR o.UserId=@actor)
            ORDER BY m.Id DESC OFFSET @skip ROWS FETCH NEXT 50 ROWS ONLY
            """, new { tankId,all, actor=_user.Id,skip,throughId },_tx)).ToArray();
    }
}
