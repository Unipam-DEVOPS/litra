using System.Text.Json.Serialization;

namespace Litra.Contracts;

public sealed record LoginRequest(string? Username, string Password)
{
    // Compatibilità con l'APK 1.1. Le richieste nuove inviano solo username.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Email { get; init; }
}
public sealed record Session(string Token, DateTimeOffset ExpiresAt, UserDto User);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record ResetPasswordRequest(string Password);
public sealed record UserDto(int Id, string Name, string Username, bool IsActive, bool IsAdmin,
    bool CanWithdraw, bool CanDeposit, bool CanCorrect, bool CanViewAll, bool CanViewStatistics,
    int? VehicleId, bool MustChangePassword)
{
    // L'APK 1.1 legge ancora la proprietà JSON "email".
    public string Email => Username;
}
public sealed record SaveUser(string Name, string? Username, [property: JsonRequired] bool IsActive, bool IsAdmin,
    bool CanWithdraw, bool CanDeposit, bool CanCorrect, bool CanViewAll, bool CanViewStatistics,
    int? VehicleId, string? Password)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Email { get; init; }
}

public sealed record VehicleDto(int Id, string Plate, string Model, bool IsActive,
    int? LastKm, decimal? KmPerLiter);
public sealed record SaveVehicle(string Plate, string Model, [property: JsonRequired] bool IsActive);
public sealed record TankDto(int Id, string Name, string Location, decimal Capacity,
    decimal InitialLevel, decimal Level, bool IsActive, TankStats? Stats);
public sealed record TankStats(decimal Withdrawn, decimal Deposited, decimal Cost, decimal[] LastSevenDays);
public sealed record CreateTank(string Name, string Location, decimal Capacity,
    [property: JsonRequired] decimal InitialLevel);
public sealed record SetActive([property: JsonRequired] bool IsActive);
public sealed record Dashboard(UserDto User, TankDto[] Tanks, VehicleDto[] Vehicles);

public enum MovementKind { Withdraw = 1, Deposit = 2, Correction = 3 }
public sealed record CreateMovement(Guid RequestId, int TankId, MovementKind Kind, decimal Liters,
    int? VehicleId = null, int? Kilometers = null, bool FullTank = false, string? Supplier = null,
    decimal? PricePerLiter = null, string? Invoice = null, string? Notes = null);
public sealed record CorrectMovement(Guid RequestId, [property: JsonRequired] decimal NewLiters, string Reason);
public sealed record MovementDto(int Id, int TankId, int UserId, string UserName, MovementKind Kind,
    decimal Liters, decimal Delta, DateTimeOffset OccurredAt, int? VehicleId, string? Plate, int? Kilometers,
    bool FullTank, string? Supplier, decimal? PricePerLiter, string? Invoice, string? Notes,
    int? OriginalId, decimal? CorrectedLiters);
