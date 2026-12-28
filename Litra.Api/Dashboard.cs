using Dapper;
using Litra.Contracts;

namespace Litra.Api;

public sealed partial class Store
{
    private static readonly TimeZoneInfo Italy = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Rome");

    private sealed record Entry(int TankId, int Kind, DateTimeOffset OccurredAt, decimal Liters, decimal? PricePerLiter);
    private sealed record VehicleRow(int Id, string Plate, string Model, bool IsActive, int? LastKm);
    private sealed record Consumption(int VehicleId, int Km, decimal Liters);

    public async Task<Dashboard> DashboardAsync()
    {
        bool stats = _user.IsAdmin || _user.CanViewStatistics;
        var tanks = await _sql.QueryAsync<TankRow>(TanksSql + " ORDER BY t.IsActive DESC,t.Name,t.Id", transaction:_tx);
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,Italy).Date;
        var month = new DateTime(today.Year,today.Month,1);
        var week = today.AddDays(-6);
        var since = (DateTimeOffset)TimeZoneInfo.ConvertTimeToUtc(week < month ? week : month,Italy);
        var totals = new Dictionary<int, TankStats>();
        if (stats)
        {
            foreach(var tank in tanks) totals[tank.Id] = new(0,0,0,new decimal[7]);
            // Recompute the original period with the corrected volume. Corrections
            // don't create fictitious supplier costs or full-tank events.
            var entries = await _sql.QueryAsync<Entry>("""
                SELECT m.TankId,m.Kind,m.OccurredAt,COALESCE(c.CorrectedLiters,m.Liters) AS Liters,m.PricePerLiter
                FROM litra.Movements m LEFT JOIN litra.Movements c ON c.OriginalId=m.Id
                WHERE m.OccurredAt>=@since AND m.OriginalId IS NULL
                """,new {since},_tx);
            foreach (var entry in entries)
            {
                var day = TimeZoneInfo.ConvertTime(entry.OccurredAt,Italy).Date;
                var row = totals[entry.TankId];
                var prelievo = entry.Kind==(int)MovementKind.Withdraw;
                if (prelievo && day>=week && day<=today) row.LastSevenDays[(day-week).Days]+=entry.Liters;
                if (day>=month && day<=today)
                    totals[entry.TankId] = prelievo
                        ? row with { Withdrawn = row.Withdrawn + entry.Liters }
                        : row with { Deposited = row.Deposited + entry.Liters, Cost = row.Cost + entry.Liters * entry.PricePerLiter!.Value };
            }
        }

        var vehicles = await _sql.QueryAsync<VehicleRow>("""
            SELECT v.Id,v.Plate,v.Model,v.IsActive,
                (SELECT MAX(m.Kilometers) FROM litra.Movements m LEFT JOIN litra.Movements c ON c.OriginalId=m.Id
                 WHERE m.VehicleId=v.Id AND COALESCE(c.CorrectedLiters,m.Liters)>0) LastKm
            FROM litra.Vehicles v WHERE @admin=1 OR v.IsActive=1 ORDER BY v.Plate
            """,new {admin=_user.IsAdmin},_tx);
        // Full to full: ignore the fuel at the first fill, include the last fill
        // and all partial refuellings in between, even on a different tank.
        var mileage = new Dictionary<int,decimal>();
        if (stats)
        {
            var results = await _sql.QueryAsync<Consumption>("""
                WITH withdrawals AS (
                    SELECT m.Id, m.VehicleId, m.FullTank, m.Kilometers, COALESCE(c.CorrectedLiters,m.Liters) Volume
                    FROM litra.Movements m LEFT JOIN litra.Movements c ON c.OriginalId=m.Id
                    WHERE m.Kind=1 AND COALESCE(c.CorrectedLiters,m.Liters)>0
                ), boundaries AS (
                    SELECT VehicleId, MIN(Id) FirstFill, MAX(Id) LastFill, MAX(Kilometers)-MIN(Kilometers) Km
                    FROM withdrawals WHERE FullTank=1 GROUP BY VehicleId HAVING COUNT(*)>=2
                )
                SELECT b.VehicleId,b.Km,SUM(w.Volume) Liters FROM boundaries b
                JOIN withdrawals w ON b.VehicleId=w.VehicleId AND w.Id>b.FirstFill AND w.Id<=b.LastFill
                GROUP BY b.VehicleId,b.Km
                """,transaction:_tx);
            foreach (var row in results)
                if (row.Km>0 && row.Liters>0) mileage[row.VehicleId]=Math.Round(row.Km/row.Liters,2);
        }
        return new(_user,
            tanks.Select(t=>new TankDto(t.Id,t.Name,t.Location,t.Capacity,t.InitialLevel,t.Level,t.IsActive,totals.GetValueOrDefault(t.Id))).ToArray(),
            vehicles.Select(v=>new VehicleDto(v.Id,v.Plate,v.Model,v.IsActive,v.LastKm,mileage.TryGetValue(v.Id,out var avg)?avg:null)).ToArray());
    }
}
