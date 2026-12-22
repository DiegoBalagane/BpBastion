-- Run by init.sh as sa. sqlcmd fills $(DB_NAME), $(DB_MIGRATOR_PASSWORD) and $(DB_APP_PASSWORD) from the environment.
IF DB_ID(N'$(DB_NAME)') IS NULL
    CREATE DATABASE [$(DB_NAME)];
GO
-- Express creates databases with AUTO_CLOSE on.
ALTER DATABASE [$(DB_NAME)] SET AUTO_CLOSE OFF;
GO
-- EF Core turns this on when it creates a database itself; keep the same behaviour here.
IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = N'$(DB_NAME)') = 0
    ALTER DATABASE [$(DB_NAME)] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
GO
IF SUSER_ID(N'bp_migrator') IS NULL
    CREATE LOGIN bp_migrator WITH PASSWORD = N'$(DB_MIGRATOR_PASSWORD)';
ELSE
    ALTER LOGIN bp_migrator WITH PASSWORD = N'$(DB_MIGRATOR_PASSWORD)';
GO
IF SUSER_ID(N'bp_app') IS NULL
    CREATE LOGIN bp_app WITH PASSWORD = N'$(DB_APP_PASSWORD)';
ELSE
    ALTER LOGIN bp_app WITH PASSWORD = N'$(DB_APP_PASSWORD)';
GO
USE [$(DB_NAME)];
GO
IF USER_ID(N'bp_migrator') IS NULL
    CREATE USER bp_migrator FOR LOGIN bp_migrator;
IF USER_ID(N'bp_app') IS NULL
    CREATE USER bp_app FOR LOGIN bp_app;
GO
ALTER ROLE db_owner ADD MEMBER bp_migrator;
-- The application: read, write and run procedures and functions. No schema changes, no user management.
ALTER ROLE db_datareader ADD MEMBER bp_app;
ALTER ROLE db_datawriter ADD MEMBER bp_app;
GRANT EXECUTE TO bp_app;
GO
