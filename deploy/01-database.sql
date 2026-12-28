-- In SSMS collegarsi a 10.0.1.217 con un account DBA.
-- Verificare che un eventuale database esistente con questo nome sia quello di Litra.
USE [master];
SET NOCOUNT ON;
IF DB_ID(N'Litra') IS NULL
    EXEC(N'CREATE DATABASE [Litra]');
SELECT @@SERVERNAME AS ServerSQL, name AS DatabaseLitra, state_desc
FROM sys.databases WHERE name = N'Litra';
