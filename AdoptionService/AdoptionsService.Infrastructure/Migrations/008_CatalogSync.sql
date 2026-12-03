DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock
    @Resource = N'Adoptions.CatalogSyncSchema',
    @LockMode = 'Exclusive',
    @LockOwner = 'Transaction',
    @LockTimeout = 10000;

IF @LockResult < 0
    THROW 50008, 'Could not acquire the catalog sync schema migration lock.', 1;

IF COL_LENGTH(N'dbo.Dogs', N'WeightKg') IS NULL
    ALTER TABLE dbo.Dogs ADD WeightKg DECIMAL(6, 2) NULL;

IF COL_LENGTH(N'dbo.Dogs', N'CatalogVersion') IS NULL
    ALTER TABLE dbo.Dogs ADD CatalogVersion BIGINT NOT NULL
        CONSTRAINT DF_Dogs_CatalogVersion DEFAULT 0;

IF OBJECT_ID(N'dbo.ProcessedEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ProcessedEvents (
        EventId UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ProcessedEvents PRIMARY KEY,
        DogId UNIQUEIDENTIFIER NOT NULL,
        EventType NVARCHAR(100) NOT NULL,
        ProcessedAt DATETIME2 NOT NULL CONSTRAINT DF_ProcessedEvents_ProcessedAt DEFAULT SYSUTCDATETIME()
    );
END;
