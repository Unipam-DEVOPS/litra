-- Eseguire in un database dedicato. L'API può applicare questo schema al primo avvio.
SET XACT_ABORT ON;
IF SCHEMA_ID(N'litra') IS NULL EXEC(N'CREATE SCHEMA litra AUTHORIZATION dbo');

IF OBJECT_ID('litra.Vehicles', 'U') IS NULL
CREATE TABLE litra.Vehicles (
    Id int IDENTITY PRIMARY KEY,
    Plate nvarchar(20) NOT NULL UNIQUE,
    Model nvarchar(100) NOT NULL,
    IsActive bit NOT NULL
);
IF OBJECT_ID('litra.Users', 'U') IS NULL
CREATE TABLE litra.Users (
    Id int IDENTITY PRIMARY KEY,
    Name nvarchar(100) NOT NULL,
    Email nvarchar(200) NOT NULL UNIQUE,
    PasswordHash nvarchar(512) NOT NULL,
    IsActive bit NOT NULL,
    IsAdmin bit NOT NULL,
    CanWithdraw bit NOT NULL DEFAULT 0,
    CanDeposit bit NOT NULL DEFAULT 0,
    CanCorrect bit NOT NULL DEFAULT 0,
    CanViewAll bit NOT NULL DEFAULT 0,
    CanViewStatistics bit NOT NULL DEFAULT 0,
    VehicleId int NULL REFERENCES litra.Vehicles(Id),
    MustChangePassword bit NOT NULL DEFAULT 0,
    FailedLogins int NOT NULL DEFAULT 0,
    LockedUntil datetimeoffset NULL
);
IF OBJECT_ID('litra.Sessions', 'U') IS NULL
BEGIN
    CREATE TABLE litra.Sessions (
        TokenHash binary(32) PRIMARY KEY,
        UserId int NOT NULL REFERENCES litra.Users(Id),
        ExpiresAt datetimeoffset NOT NULL
    );
    CREATE INDEX IX_Sessions_User ON litra.Sessions(UserId);
END;
IF OBJECT_ID('litra.Tanks', 'U') IS NULL
CREATE TABLE litra.Tanks (
    Id int IDENTITY PRIMARY KEY,
    Name nvarchar(100) NOT NULL,
    Location nvarchar(120) NOT NULL,
    Capacity decimal(15,3) NOT NULL CHECK(Capacity > 0),
    InitialLevel decimal(15,3) NOT NULL,
    IsActive bit NOT NULL DEFAULT 1,
    CreatedBy int NOT NULL REFERENCES litra.Users(Id),
    CreatedAt datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME(),
    UNIQUE(Name, Location),
    CHECK(InitialLevel BETWEEN 0 AND Capacity)
);
IF OBJECT_ID('litra.Movements', 'U') IS NULL
BEGIN
    CREATE TABLE litra.Movements (
        Id int IDENTITY PRIMARY KEY,
        RequestId uniqueidentifier NOT NULL,
        RequestHash binary(32) NOT NULL,
        TankId int NOT NULL REFERENCES litra.Tanks(Id),
        UserId int NOT NULL REFERENCES litra.Users(Id),
        UserName nvarchar(100) NOT NULL,
        Kind int NOT NULL,
        Liters decimal(15,3) NOT NULL CHECK(Liters > 0),
        Delta decimal(15,3) NOT NULL,
        OccurredAt datetimeoffset NOT NULL,
        VehicleId int NULL REFERENCES litra.Vehicles(Id),
        Plate nvarchar(20) NULL,
        Kilometers int NULL CHECK(Kilometers >= 0),
        FullTank bit NOT NULL,
        Supplier nvarchar(150) NULL,
        PricePerLiter decimal(12,4) NULL CHECK(PricePerLiter > 0),
        Invoice nvarchar(80) NULL,
        Notes nvarchar(500) NULL,
        OriginalId int NULL REFERENCES litra.Movements(Id),
        CorrectedLiters decimal(15,3) NULL,
        UNIQUE(UserId, RequestId),
        CHECK ((Kind=1 AND Delta=-Liters AND VehicleId IS NOT NULL AND Kilometers IS NOT NULL AND
                  Supplier IS NULL AND PricePerLiter IS NULL AND Invoice IS NULL AND OriginalId IS NULL AND CorrectedLiters IS NULL)
            OR (Kind=2 AND Delta=Liters AND VehicleId IS NULL AND Kilometers IS NULL AND FullTank=0 AND
                  Supplier IS NOT NULL AND PricePerLiter IS NOT NULL AND Invoice IS NOT NULL AND OriginalId IS NULL AND CorrectedLiters IS NULL)
            OR (Kind=3 AND ABS(Delta)=Liters AND OriginalId IS NOT NULL AND CorrectedLiters IS NOT NULL AND
                  CorrectedLiters>=0 AND Notes IS NOT NULL AND VehicleId IS NULL AND Kilometers IS NULL AND FullTank=0))
    );
    CREATE UNIQUE INDEX IX_OneCorrection ON litra.Movements(OriginalId) WHERE OriginalId IS NOT NULL;
    CREATE INDEX IX_TankHistory ON litra.Movements(TankId, Id DESC) INCLUDE (Delta,UserId,Kind,OccurredAt);
    CREATE INDEX IX_VehicleHistory ON litra.Movements(VehicleId, Id) INCLUDE (Kilometers,FullTank,Liters) WHERE VehicleId IS NOT NULL;
END;
IF OBJECT_ID('litra.Audit', 'U') IS NULL
CREATE TABLE litra.Audit (
    Id bigint IDENTITY PRIMARY KEY,
    ActorId int NOT NULL REFERENCES litra.Users(Id),
    EventName varchar(40) NOT NULL,
    EntityId int NOT NULL,
    OccurredAt datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME()
);
