-- Verifica di sola lettura. Eseguire su APPSQL nel database Litra.
SELECT
    DB_NAME() AS DatabaseAttivo,
    CASE CONVERT(int, SERVERPROPERTY('IsIntegratedSecurityOnly'))
        WHEN 1 THEN N'Solo Windows' WHEN 0 THEN N'Windows e SQL Server'
        ELSE N'Da verificare' END AS Autenticazione,
    CASE
        WHEN l.name IS NULL THEN N'Assente o non visibile'
        WHEN l.is_disabled = 1 THEN N'Disabilitato'
        WHEN IS_SRVROLEMEMBER(N'sysadmin', l.name) = 1 THEN N'Sysadmin - verificare con DBA'
        ELSE N'Attivo' END AS LoginSQL,
    CASE
        WHEN u.name IS NULL THEN N'Assente o non visibile'
        WHEN l.name IS NULL THEN N'Login da verificare'
        WHEN u.sid = l.sid THEN N'Associato'
        ELSE N'Associazione da verificare' END AS UtenteDatabase,
    IS_ROLEMEMBER(N'LitraRuntime', N'litra_api') AS RuoloAssegnato
FROM (SELECT N'litra_api' AS nome) AS atteso
LEFT JOIN sys.sql_logins AS l ON l.name = atteso.nome
LEFT JOIN sys.database_principals AS u ON u.name = atteso.nome;
