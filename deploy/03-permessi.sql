-- Eseguire il file intero su Litra con un account DBA, dopo aver creato il login SQL litra_api.
-- Un solo terminatore alla fine evita che il client invii i comandi separatamente.
IF @@TRANCOUNT <> 0 OR (@@OPTIONS & 2) = 2
BEGIN
    RAISERROR(N'Aprire una nuova sessione con commit automatico per installare i permessi.', 16, 1)
    RETURN
END

SET XACT_ABORT ON
BEGIN TRY
    IF DB_NAME() <> N'Litra'
        RAISERROR(N'Selezionare il database Litra.', 16, 1)
    IF NOT EXISTS (SELECT 1 FROM sys.sql_logins WHERE name = N'litra_api')
        RAISERROR(N'Login SQL litra_api assente o non visibile. Verificare con un amministratore del server.', 16, 1)
    IF EXISTS (SELECT 1 FROM sys.sql_logins WHERE name = N'litra_api' AND is_disabled = 1)
        RAISERROR(N'Il login SQL litra_api è disabilitato. Verificarlo con il DBA.', 16, 1)
    IF ISNULL(IS_SRVROLEMEMBER(N'sysadmin', N'litra_api'), 1) <> 0
        RAISERROR(N'Verificare che il login litra_api non sia sysadmin.', 16, 1)
    IF (SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'litra')
        AND name IN (N'Vehicles', N'Users', N'Sessions', N'Tanks', N'Movements', N'Audit')) <> 6
        RAISERROR(N'Schema incompleto. Eseguire prima Schema.sql nel database Litra.', 16, 1)
    IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'litra_api'
               AND (type <> 'S' OR sid IS NULL OR sid <> SUSER_SID(N'litra_api')))
        RAISERROR(N'Il nome litra_api è già associato a un altro utente del database.', 16, 1)
    IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'LitraRuntime' AND type <> 'R')
        RAISERROR(N'Il nome LitraRuntime è già in uso per un oggetto diverso da un ruolo.', 16, 1)

    BEGIN TRANSACTION
    IF USER_ID(N'litra_api') IS NULL
        CREATE USER [litra_api] FOR LOGIN [litra_api]
    IF DATABASE_PRINCIPAL_ID(N'LitraRuntime') IS NULL
        CREATE ROLE [LitraRuntime] AUTHORIZATION dbo
    IF ISNULL(IS_ROLEMEMBER(N'LitraRuntime', N'litra_api'), 0) <> 1
        ALTER ROLE [LitraRuntime] ADD MEMBER [litra_api]

    GRANT SELECT, INSERT, UPDATE ON OBJECT::litra.Users TO [LitraRuntime]
    GRANT SELECT, INSERT, DELETE ON OBJECT::litra.Sessions TO [LitraRuntime]
    GRANT SELECT, INSERT, UPDATE ON OBJECT::litra.Vehicles TO [LitraRuntime]
    GRANT SELECT, INSERT ON OBJECT::litra.Tanks TO [LitraRuntime]
    GRANT UPDATE (IsActive) ON OBJECT::litra.Tanks TO [LitraRuntime]
    GRANT SELECT, INSERT ON OBJECT::litra.Movements TO [LitraRuntime]
    GRANT INSERT ON OBJECT::litra.Audit TO [LitraRuntime]

    IF ISNULL(IS_ROLEMEMBER(N'LitraRuntime', N'litra_api'), 0) <> 1
        RAISERROR(N'Impossibile confermare il ruolo LitraRuntime.', 16, 1)
    COMMIT TRANSACTION
    SELECT IS_ROLEMEMBER(N'LitraRuntime', N'litra_api') AS RuoloAssegnato
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION
    DECLARE @messaggio nvarchar(2048) = ERROR_MESSAGE()
    RAISERROR(N'%s', 16, 1, @messaggio)
END CATCH;
