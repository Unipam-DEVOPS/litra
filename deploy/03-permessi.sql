-- Creare prima il login SQL litra_api in SSMS, con password unica e nessun ruolo di amministrazione.
-- Selezionare esplicitamente Litra e applicare Litra.Api/Sql/Schema.sql prima di questo script.
SET XACT_ABORT ON;
IF DB_NAME() <> N'Litra' THROW 51000, 'Selezionare il database Litra.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.sql_logins WHERE name=N'litra_api' AND is_disabled=0)
    THROW 51001, 'Creare prima il login SQL dedicato litra_api.', 1;
IF IS_SRVROLEMEMBER('sysadmin', 'litra_api') = 1
    THROW 51002, 'Il login del servizio non deve essere sysadmin.', 1;
IF OBJECT_ID('litra.Audit','U') IS NULL THROW 51003, 'Applicare prima Schema.sql.', 1;
BEGIN TRANSACTION;
IF USER_ID(N'litra_api') IS NULL CREATE USER [litra_api] FOR LOGIN [litra_api];
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name=N'litra_api' AND sid=SUSER_SID(N'litra_api'))
    THROW 51004, 'Utente esistente associato a un altro login.', 1;
IF DATABASE_PRINCIPAL_ID('LitraRuntime') IS NULL CREATE ROLE [LitraRuntime] AUTHORIZATION dbo;
IF IS_ROLEMEMBER('LitraRuntime','litra_api') <> 1 ALTER ROLE [LitraRuntime] ADD MEMBER [litra_api];
GRANT SELECT, INSERT, UPDATE ON OBJECT::litra.Users TO [LitraRuntime];
GRANT SELECT, INSERT, DELETE ON OBJECT::litra.Sessions TO [LitraRuntime];
GRANT SELECT, INSERT, UPDATE ON OBJECT::litra.Vehicles TO [LitraRuntime];
GRANT SELECT, INSERT ON OBJECT::litra.Tanks TO [LitraRuntime];
GRANT UPDATE (IsActive) ON OBJECT::litra.Tanks TO [LitraRuntime];
GRANT SELECT, INSERT ON OBJECT::litra.Movements TO [LitraRuntime];
GRANT INSERT ON OBJECT::litra.Audit TO [LitraRuntime];
COMMIT;
SELECT IS_ROLEMEMBER('LitraRuntime','litra_api') AS RuoloAssegnato;
