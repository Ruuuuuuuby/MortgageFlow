IF DB_ID(N'LoanDb') IS NULL
BEGIN
    CREATE DATABASE LoanDb;
END;
GO

IF DB_ID(N'IntegrationDb') IS NULL
BEGIN
    CREATE DATABASE IntegrationDb;
END;
GO

SELECT
    name AS DatabaseName,
    state_desc AS Status,
    create_date AS CreatedAt
FROM sys.databases
WHERE name IN ('LoanDb', 'IntegrationDb');
GO
