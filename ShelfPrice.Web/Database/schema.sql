-- ShelfPrice schema (SQL Server). Run once by the app when the database is empty.

CREATE TABLE dbo.Retailers (
    RetailerId VARCHAR(30)  NOT NULL PRIMARY KEY,
    Name       NVARCHAR(60) NOT NULL UNIQUE,
    IsOwn      BIT NOT NULL,
    SortOrder  TINYINT NOT NULL
);

-- Each category carries the pricing rule used for its products.
CREATE TABLE dbo.Categories (
    CategoryId       INT IDENTITY(1,1) PRIMARY KEY,
    Name             NVARCHAR(60) NOT NULL UNIQUE,
    Strategy         VARCHAR(20)  NOT NULL CHECK (Strategy IN ('BeatLowest', 'MatchLowest', 'FollowAverage', 'Hold')),
    OffsetPercent    DECIMAL(5,2) NOT NULL CHECK (OffsetPercent BETWEEN -50 AND 50),
    MinMarginPercent DECIMAL(5,2) NOT NULL CHECK (MinMarginPercent BETWEEN 0 AND 90),
    MaxChangePercent DECIMAL(5,2) NOT NULL CHECK (MaxChangePercent BETWEEN 0 AND 100)
);

CREATE TABLE dbo.Products (
    Sku        VARCHAR(40)   NOT NULL PRIMARY KEY,
    Name       NVARCHAR(120) NOT NULL,
    Brand      NVARCHAR(60)  NOT NULL,
    CategoryId INT NOT NULL REFERENCES dbo.Categories(CategoryId),
    PackSize   DECIMAL(9,2)  NOT NULL CHECK (PackSize > 0),
    Unit       VARCHAR(2)    NOT NULL CHECK (Unit IN ('g', 'ml', 'pc')),
    Cost       DECIMAL(9,2)  NULL CHECK (Cost >= 0),         -- per pack, excluding VAT; NULL = not known
    Barcode    VARCHAR(14)   NULL                            -- unique when set; index added by the app
);

-- Latest known shelf price (including VAT) at each retailer.
CREATE TABLE dbo.Offers (
    Sku        VARCHAR(40)  NOT NULL REFERENCES dbo.Products(Sku) ON DELETE CASCADE,
    RetailerId VARCHAR(30)  NOT NULL REFERENCES dbo.Retailers(RetailerId),
    Price      DECIMAL(9,2) NOT NULL CHECK (Price > 0),
    InStock    BIT  NOT NULL,
    SeenOn     DATE NOT NULL,
    SourceUrl  NVARCHAR(500) NULL,  -- page the price was read from
    Note       NVARCHAR(200) NULL,
    PRIMARY KEY (Sku, RetailerId)
);

-- A price holds from its date until the next row for the same product and retailer.
CREATE TABLE dbo.PriceHistory (
    Sku        VARCHAR(40)  NOT NULL REFERENCES dbo.Products(Sku) ON DELETE CASCADE,
    RetailerId VARCHAR(30)  NOT NULL REFERENCES dbo.Retailers(RetailerId),
    PriceDate  DATE NOT NULL,
    Price      DECIMAL(9,2) NOT NULL CHECK (Price > 0),
    PRIMARY KEY (Sku, RetailerId, PriceDate)
);

-- Suggested prices that were accepted.
CREATE TABLE dbo.PriceChanges (
    PriceChangeId INT IDENTITY(1,1) PRIMARY KEY,
    ChangedAt     DATETIME2(0)  NOT NULL,
    Sku           VARCHAR(40)   NOT NULL REFERENCES dbo.Products(Sku) ON DELETE CASCADE,
    OldPrice      DECIMAL(9,2)  NOT NULL,
    NewPrice      DECIMAL(9,2)  NOT NULL,
    Reason        NVARCHAR(300) NOT NULL
);
