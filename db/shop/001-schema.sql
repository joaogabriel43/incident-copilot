-- BrightCart fictional store schema (ShopDb)
-- Idempotent creation script executed by ShopDbInstaller under admin credentials.

IF OBJECT_ID('ops.SimulationClock', 'U') IS NULL
BEGIN
    IF SCHEMA_ID('ops') IS NULL EXEC('CREATE SCHEMA ops');

    CREATE TABLE ops.SimulationClock (
        ClockId TINYINT NOT NULL CONSTRAINT PK_SimulationClock PRIMARY KEY,
        UtcNow DATETIME2(3) NOT NULL,
        CONSTRAINT CK_SimulationClock_SingleRow CHECK (ClockId = 1)
    );

    INSERT INTO ops.SimulationClock (ClockId, UtcNow)
    VALUES (1, '2026-11-30T12:00:00.000');
END;

IF OBJECT_ID('dbo.Customers', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Customers (
        CustomerId INT NOT NULL CONSTRAINT PK_Customers PRIMARY KEY,
        Email NVARCHAR(200) NOT NULL,
        FullName NVARCHAR(150) NOT NULL,
        Tier VARCHAR(20) NOT NULL,
        CreatedAt DATETIME2(3) NOT NULL
    );
    CREATE INDEX IX_Customers_Email ON dbo.Customers (Email);
END;

IF OBJECT_ID('dbo.Products', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Products (
        ProductId INT NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
        Sku VARCHAR(40) NOT NULL CONSTRAINT UQ_Products_Sku UNIQUE,
        Name NVARCHAR(150) NOT NULL,
        Category VARCHAR(50) NOT NULL,
        Price DECIMAL(12, 2) NOT NULL,
        Active BIT NOT NULL
    );
END;

IF OBJECT_ID('dbo.Inventory', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Inventory (
        ProductId INT NOT NULL CONSTRAINT PK_Inventory PRIMARY KEY,
        QuantityOnHand INT NOT NULL,
        ReservedQuantity INT NOT NULL,
        UpdatedAt DATETIME2(3) NOT NULL,
        CONSTRAINT FK_Inventory_Products FOREIGN KEY (ProductId) REFERENCES dbo.Products (ProductId)
    );
END;

IF OBJECT_ID('dbo.Orders', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Orders (
        OrderId INT NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
        CustomerId INT NOT NULL,
        Status VARCHAR(20) NOT NULL,
        TotalAmount DECIMAL(12, 2) NOT NULL,
        CreatedAt DATETIME2(3) NOT NULL,
        Notes NVARCHAR(400) NULL,
        CONSTRAINT FK_Orders_Customers FOREIGN KEY (CustomerId) REFERENCES dbo.Customers (CustomerId)
    );
    CREATE INDEX IX_Orders_CustomerId ON dbo.Orders (CustomerId) INCLUDE (Status, TotalAmount, CreatedAt);
    CREATE INDEX IX_Orders_CreatedAt ON dbo.Orders (CreatedAt) INCLUDE (Status, TotalAmount);
END;

IF OBJECT_ID('dbo.OrderItems', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.OrderItems (
        OrderItemId BIGINT NOT NULL CONSTRAINT PK_OrderItems PRIMARY KEY,
        OrderId INT NOT NULL,
        ProductId INT NOT NULL,
        Quantity INT NOT NULL,
        UnitPrice DECIMAL(12, 2) NOT NULL,
        CONSTRAINT FK_OrderItems_Orders FOREIGN KEY (OrderId) REFERENCES dbo.Orders (OrderId),
        CONSTRAINT FK_OrderItems_Products FOREIGN KEY (ProductId) REFERENCES dbo.Products (ProductId)
    );
    CREATE INDEX IX_OrderItems_OrderId ON dbo.OrderItems (OrderId);
    CREATE INDEX IX_OrderItems_ProductId ON dbo.OrderItems (ProductId) INCLUDE (OrderId);
END;

IF OBJECT_ID('dbo.Payments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Payments (
        PaymentId INT NOT NULL CONSTRAINT PK_Payments PRIMARY KEY,
        OrderId INT NOT NULL,
        ProviderTransactionId VARCHAR(80) NOT NULL,
        Status VARCHAR(20) NOT NULL,
        Amount DECIMAL(12, 2) NOT NULL,
        PaidAt DATETIME2(3) NULL,
        CONSTRAINT FK_Payments_Orders FOREIGN KEY (OrderId) REFERENCES dbo.Orders (OrderId)
    );
    CREATE INDEX IX_Payments_OrderId ON dbo.Payments (OrderId) INCLUDE (Status);
    CREATE INDEX IX_Payments_ProviderTransactionId ON dbo.Payments (ProviderTransactionId);
END;

IF OBJECT_ID('dbo.InventoryMovements', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.InventoryMovements (
        MovementId BIGINT NOT NULL CONSTRAINT PK_InventoryMovements PRIMARY KEY,
        OrderId INT NULL,
        ProductId INT NOT NULL,
        DeltaQuantity INT NOT NULL,
        MovementType VARCHAR(30) NOT NULL,
        CreatedAt DATETIME2(3) NOT NULL,
        CONSTRAINT FK_InventoryMovements_Orders FOREIGN KEY (OrderId) REFERENCES dbo.Orders (OrderId),
        CONSTRAINT FK_InventoryMovements_Products FOREIGN KEY (ProductId) REFERENCES dbo.Products (ProductId)
    );
    CREATE INDEX IX_InventoryMovements_OrderId_Type ON dbo.InventoryMovements (OrderId, MovementType);
END;

IF OBJECT_ID('dbo.AuditEvents', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuditEvents (
        AuditEventId BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_AuditEvents PRIMARY KEY,
        EntityType VARCHAR(50) NOT NULL,
        EntityId VARCHAR(50) NOT NULL,
        Action VARCHAR(50) NOT NULL,
        Payload NVARCHAR(1000) NOT NULL,
        CreatedAt DATETIME2(3) NOT NULL
    );
END;

IF OBJECT_ID('ops.JobSchedules', 'U') IS NULL
BEGIN
    CREATE TABLE ops.JobSchedules (
        JobName VARCHAR(80) NOT NULL CONSTRAINT PK_JobSchedules PRIMARY KEY,
        IntervalMinutes INT NOT NULL,
        MaxAllowedDelayMinutes INT NOT NULL,
        IsEnabled BIT NOT NULL
    );
END;

IF OBJECT_ID('ops.JobRuns', 'U') IS NULL
BEGIN
    CREATE TABLE ops.JobRuns (
        JobRunId BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_JobRuns PRIMARY KEY,
        JobName VARCHAR(80) NOT NULL,
        StartedAt DATETIME2(3) NOT NULL,
        FinishedAt DATETIME2(3) NULL,
        Status VARCHAR(20) NOT NULL,
        ErrorMessage NVARCHAR(1000) NULL,
        CONSTRAINT FK_JobRuns_JobSchedules FOREIGN KEY (JobName) REFERENCES ops.JobSchedules (JobName)
    );
    CREATE INDEX IX_JobRuns_JobName_StartedAt ON ops.JobRuns (JobName, StartedAt DESC);
END;

IF OBJECT_ID('ops.ErrorLog', 'U') IS NULL
BEGIN
    CREATE TABLE ops.ErrorLog (
        ErrorLogId BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_ErrorLog PRIMARY KEY,
        Service VARCHAR(60) NOT NULL,
        Severity VARCHAR(20) NOT NULL,
        ErrorCode VARCHAR(40) NOT NULL,
        Message NVARCHAR(1000) NOT NULL,
        OccurredAt DATETIME2(3) NOT NULL
    );
    CREATE INDEX IX_ErrorLog_OccurredAt ON ops.ErrorLog (OccurredAt DESC);
END;

IF OBJECT_ID('ops.TableSizeSnapshots', 'U') IS NULL
BEGIN
    CREATE TABLE ops.TableSizeSnapshots (
        SnapshotId BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TableSizeSnapshots PRIMARY KEY,
        TableName VARCHAR(128) NOT NULL,
        RowCountEstimate BIGINT NOT NULL,
        ReservedMb DECIMAL(12, 2) NOT NULL,
        CapturedAt DATETIME2(3) NOT NULL
    );
    CREATE INDEX IX_TableSizeSnapshots_Table_Captured ON ops.TableSizeSnapshots (TableName, CapturedAt DESC);
END;

IF OBJECT_ID('ops.VolumeShiftBackup', 'U') IS NULL
BEGIN
    CREATE TABLE ops.VolumeShiftBackup (
        OrderId INT NOT NULL CONSTRAINT PK_VolumeShiftBackup PRIMARY KEY,
        OriginalCreatedAt DATETIME2(3) NOT NULL
    );
END;
