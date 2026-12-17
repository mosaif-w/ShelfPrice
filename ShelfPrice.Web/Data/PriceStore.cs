using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using ShelfPrice.Web.Services;

namespace ShelfPrice.Web.Data;

/// <summary>Reads and writes all pricing data in SQL Server.</summary>
public class PriceStore(string connectionString)
{
    static PriceStore() => SqlMapper.AddTypeHandler(new DateOnlyHandler());

    private const string ProductSql = """
        SELECT p.Sku, p.Name, p.Brand, c.Name AS Category, p.PackSize, p.Unit, p.Cost, p.Barcode
        FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId = p.CategoryId
        """;
    private const string OfferSql = "SELECT Sku, RetailerId, Price, InStock, SeenOn, SourceUrl, Note FROM dbo.Offers";
    private const string RuleSql = "SELECT Name AS Category, Strategy, OffsetPercent, MinMarginPercent, MaxChangePercent FROM dbo.Categories";

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private SqlConnection Open()
    {
        var cn = new SqlConnection(connectionString);
        cn.Open();
        return cn;
    }

    // ---------- Setup ----------

    /// <summary>Creates the database and empty tables if they don't exist yet. Existing data is left alone.</summary>
    /// <returns>True when the tables were created just now.</returns>
    public bool EnsureCreated()
    {
        var target = new SqlConnectionStringBuilder(connectionString);
        var name = target.InitialCatalog;
        target.InitialCatalog = "master";
        using (var master = new SqlConnection(target.ConnectionString))
        {
            master.Execute("""
                IF DB_ID(@name) IS NULL
                BEGIN
                    DECLARE @sql NVARCHAR(300) = N'CREATE DATABASE ' + QUOTENAME(@name);
                    EXEC (@sql);
                END
                """, new { name }, commandTimeout: 120);
        }

        using var cn = Open();
        if (cn.ExecuteScalar<int?>("SELECT OBJECT_ID('dbo.Products', 'U')") is not null)
        {
            Upgrade(cn);
            return false;
        }

        using var tx = cn.BeginTransaction();
        cn.Execute(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Database", "schema.sql")), transaction: tx);
        tx.Commit();
        Upgrade(cn);
        return true;
    }

    /// <summary>Brings databases made by earlier versions up to date. Separate steps, because SQL Server needs new columns to exist before using them.</summary>
    private static void Upgrade(SqlConnection cn)
    {
        cn.Execute("ALTER TABLE dbo.Products ALTER COLUMN Cost DECIMAL(9,2) NULL");
        cn.Execute("IF COL_LENGTH('dbo.Offers', 'SourceUrl') IS NULL ALTER TABLE dbo.Offers ADD SourceUrl NVARCHAR(500) NULL, Note NVARCHAR(200) NULL");
        cn.Execute("DROP TABLE IF EXISTS dbo.AppState");
        cn.Execute("""
            UPDATE dbo.Retailers SET Name = @Name, IsOwn = @IsOwn, SortOrder = @Sort WHERE RetailerId = @Id;
            IF @@ROWCOUNT = 0 INSERT dbo.Retailers (RetailerId, Name, IsOwn, SortOrder) VALUES (@Id, @Name, @IsOwn, @Sort);
            """, Retailers.All.Select((r, i) => new { r.Id, r.Name, IsOwn = r.Id == Retailers.OwnId, Sort = i }));
        cn.Execute("IF COL_LENGTH('dbo.Products', 'Barcode') IS NULL ALTER TABLE dbo.Products ADD Barcode VARCHAR(14) NULL");
        cn.Execute("""
            IF INDEXPROPERTY(OBJECT_ID('dbo.Products'), 'UX_Products_Barcode', 'IndexID') IS NULL
                CREATE UNIQUE INDEX UX_Products_Barcode ON dbo.Products (Barcode) WHERE Barcode IS NOT NULL
            """);
    }

    /// <summary>Deletes every product, price and rule, then loads the given data, if any.</summary>
    public void ReplaceAll(DataSet? data = null)
    {
        using var cn = Open();
        using var tx = cn.BeginTransaction();
        cn.Execute("DELETE dbo.Products; DELETE dbo.Categories", transaction: tx);
        if (data is not null) Load(cn, tx, data);
        tx.Commit();
    }

    private static void Load(SqlConnection cn, SqlTransaction tx, DataSet data)
    {
        foreach (var rule in data.Rules) InsertCategory(cn, tx, rule);
        foreach (var product in data.Products) InsertProduct(cn, tx, product);
        cn.Execute("INSERT dbo.Offers (Sku, RetailerId, Price, InStock, SeenOn, SourceUrl, Note) VALUES (@Sku, @RetailerId, @Price, @InStock, @SeenOn, @SourceUrl, @Note)",
            data.Offers, tx);
        cn.Execute("INSERT dbo.PriceHistory (Sku, RetailerId, PriceDate, Price) VALUES (@Sku, @RetailerId, @PriceDate, @Price)",
            data.History, tx);
    }

    // ---------- Reading ----------

    /// <summary>The most recent day any price was collected.</summary>
    public DateOnly AsOf
    {
        get { using var cn = Open(); return LastSeen(cn); }
    }

    private static DateOnly LastSeen(SqlConnection cn) =>
        cn.ExecuteScalar<DateTime?>("SELECT MAX(SeenOn) FROM dbo.Offers") is { } d ? DateOnly.FromDateTime(d) : Today;

    public List<Analysis> GetAnalyses()
    {
        using var cn = Open();
        var products = cn.Query<Product>(ProductSql + " ORDER BY c.CategoryId, p.Sku").ToList();
        var offers = cn.Query<Offer>(OfferSql).ToLookup(o => o.Sku);
        var rules = cn.Query<PricingRule>(RuleSql).ToDictionary(r => r.Category);
        return products.Select(p => Analyse(p, offers[p.Sku], rules[p.Category])).ToList();
    }

    public Analysis? GetAnalysis(string sku)
    {
        using var cn = Open();
        var product = cn.QuerySingleOrDefault<Product>(ProductSql + " WHERE p.Sku = @sku", new { sku });
        if (product is null) return null;
        return Analyse(product,
            cn.Query<Offer>(OfferSql + " WHERE Sku = @sku", new { sku }),
            cn.QuerySingle<PricingRule>(RuleSql + " WHERE Name = @Category", new { product.Category }));
    }

    public Analysis? FindByBarcode(string barcode)
    {
        using var cn = Open();
        var sku = cn.ExecuteScalar<string?>("SELECT Sku FROM dbo.Products WHERE Barcode = @barcode", new { barcode });
        return sku is null ? null : GetAnalysis(sku);
    }

    private static Analysis Analyse(Product product, IEnumerable<Offer> offers, PricingRule rule)
    {
        var all = offers.ToDictionary(o => o.RetailerId);
        var competitors = Retailers.Competitors.Where(r => all.ContainsKey(r.Id)).Select(r => all[r.Id]).ToList();
        return PricingEngine.Analyse(product, all.GetValueOrDefault(Retailers.OwnId), competitors, rule);
    }

    public List<PricingRule> GetRules()
    {
        using var cn = Open();
        return cn.Query<PricingRule>(RuleSql + " ORDER BY CategoryId").ToList();
    }

    public List<PriceChange> GetChanges(int limit = 50)
    {
        using var cn = Open();
        return cn.Query<PriceChange>("""
            SELECT TOP (@limit) h.ChangedAt AS At, h.Sku, p.Brand + N' ' + p.Name AS ProductName, h.OldPrice, h.NewPrice, h.Reason
            FROM dbo.PriceChanges h JOIN dbo.Products p ON p.Sku = h.Sku
            ORDER BY h.PriceChangeId DESC
            """, new { limit }).ToList();
    }

    public List<(Product, Offer)> GetOffers()
    {
        using var cn = Open();
        var products = cn.Query<Product>(ProductSql).ToDictionary(p => p.Sku);
        return cn.Query<Offer>(OfferSql + " ORDER BY Sku, RetailerId").Select(o => (products[o.Sku], o)).ToList();
    }

    /// <summary>One value per day for each retailer; null before its first known price.</summary>
    public Dictionary<string, List<(DateOnly Date, decimal? Price)>> GetHistory(string sku, int days)
    {
        using var cn = Open();
        var end = LastSeen(cn);
        var points = cn.Query<HistoryPoint>(
            "SELECT Sku, RetailerId, PriceDate, Price FROM dbo.PriceHistory WHERE Sku = @sku ORDER BY PriceDate", new { sku })
            .ToLookup(p => p.RetailerId);
        return Retailers.All.Where(r => points.Contains(r.Id)).ToDictionary(r => r.Id, r => Daily(points[r.Id].ToList(), end, days));
    }

    /// <summary>Average price index across products for each day.</summary>
    public List<(DateOnly Date, decimal? Index)> GetIndexHistory(int days)
    {
        using var cn = Open();
        var end = LastSeen(cn);
        var products = cn.Query<HistoryPoint>("SELECT Sku, RetailerId, PriceDate, Price FROM dbo.PriceHistory ORDER BY PriceDate")
            .GroupBy(p => p.Sku)
            .Select(g => g.GroupBy(p => p.RetailerId).ToDictionary(r => r.Key, r => Daily(r.ToList(), end, days)))
            .Where(p => p.ContainsKey(Retailers.OwnId)).ToList();

        return Enumerable.Range(0, days + 1).Select(i =>
        {
            var indexes = new List<decimal>();
            foreach (var product in products)
            {
                var others = product.Where(r => r.Key != Retailers.OwnId).Select(r => r.Value[i].Price).OfType<decimal>().ToList();
                if (product[Retailers.OwnId][i].Price is { } own && others.Count > 0) indexes.Add(own / others.Average() * 100);
            }
            return (end.AddDays(i - days), indexes.Count > 0 ? indexes.Average() : (decimal?)null);
        }).ToList();
    }

    private static List<(DateOnly Date, decimal? Price)> Daily(List<HistoryPoint> points, DateOnly end, int days)
    {
        var result = new List<(DateOnly, decimal?)>();
        var next = 0;
        decimal? price = null;
        for (var date = end.AddDays(-days); date <= end; date = date.AddDays(1))
        {
            while (next < points.Count && points[next].PriceDate <= date) price = points[next++].Price;
            result.Add((date, price));
        }
        return result;
    }

    // ---------- Writing ----------

    /// <summary>
    /// Records new own prices. Anything no longer matching the price the user was shown is skipped,
    /// so an import in another tab can't lead to accepting an outdated suggestion.
    /// </summary>
    public int AcceptPrices(IEnumerable<(string Sku, decimal ShownPrice, decimal NewPrice, string Reason)> prices)
    {
        using var cn = Open();
        using var tx = cn.BeginTransaction();
        var count = 0;
        foreach (var (sku, shown, price, reason) in prices)
        {
            var row = new { sku, own = Retailers.OwnId, shown, price, reason, today = Today, now = DateTime.Now };
            if (cn.Execute("UPDATE dbo.Offers SET Price = @price, SeenOn = @today, SourceUrl = NULL, Note = NULL WHERE Sku = @sku AND RetailerId = @own AND Price = @shown", row, tx) == 0)
                continue;
            SaveHistory(cn, tx, new(sku, Retailers.OwnId, price, true, Today));
            cn.Execute("INSERT dbo.PriceChanges (ChangedAt, Sku, OldPrice, NewPrice, Reason) VALUES (@now, @sku, @shown, @price, @reason)", row, tx);
            count++;
        }
        tx.Commit();
        return count;
    }

    public void SetCost(string sku, decimal? cost)
    {
        using var cn = Open();
        cn.Execute("UPDATE dbo.Products SET Cost = @cost WHERE Sku = @sku", new { sku, cost });
    }

    /// <summary>Links a barcode to a product, or removes it when null. Returns false if another product has it.</summary>
    public bool SetBarcode(string sku, string? barcode)
    {
        using var cn = Open();
        try
        {
            cn.Execute("UPDATE dbo.Products SET Barcode = @barcode WHERE Sku = @sku", new { sku, barcode });
            return true;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627) { return false; }
    }

    public void SaveRules(IEnumerable<PricingRule> rules)
    {
        using var cn = Open();
        using var tx = cn.BeginTransaction();
        cn.Execute("""
            UPDATE dbo.Categories SET Strategy = @Strategy, OffsetPercent = @OffsetPercent,
                MinMarginPercent = @MinMarginPercent, MaxChangePercent = @MaxChangePercent
            WHERE Name = @Category
            """, rules.Select(RuleRow), tx);
        tx.Commit();
    }

    public void Import(IEnumerable<Offer> offers)
    {
        using var cn = Open();
        using var tx = cn.BeginTransaction();
        foreach (var offer in offers) SaveOffer(cn, tx, offer);
        tx.Commit();
    }

    /// <summary>Returns false if the SKU or barcode is already used.</summary>
    public bool AddProduct(Product product, decimal? ownPrice)
    {
        using var cn = Open();
        using var tx = cn.BeginTransaction(IsolationLevel.Serializable);
        if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Products WHERE Sku = @Sku OR Barcode = @Barcode", product, tx) > 0) return false;
        if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Categories WHERE Name = @Category", product, tx) == 0)
            InsertCategory(cn, tx, PricingRule.Default(product.Category));
        InsertProduct(cn, tx, product);
        if (ownPrice is { } price) SaveOffer(cn, tx, new(product.Sku, Retailers.OwnId, price, true, Today));
        tx.Commit();
        return true;
    }

    private static object RuleRow(PricingRule r) =>
        new { r.Category, Strategy = r.Strategy.ToString(), r.OffsetPercent, r.MinMarginPercent, r.MaxChangePercent };

    private static void InsertCategory(SqlConnection cn, SqlTransaction tx, PricingRule rule) => cn.Execute("""
        INSERT dbo.Categories (Name, Strategy, OffsetPercent, MinMarginPercent, MaxChangePercent)
        VALUES (@Category, @Strategy, @OffsetPercent, @MinMarginPercent, @MaxChangePercent)
        """, RuleRow(rule), tx);

    private static void InsertProduct(SqlConnection cn, SqlTransaction tx, Product product) => cn.Execute("""
        INSERT dbo.Products (Sku, Name, Brand, CategoryId, PackSize, Unit, Cost, Barcode)
        SELECT @Sku, @Name, @Brand, CategoryId, @PackSize, @Unit, @Cost, @Barcode FROM dbo.Categories WHERE Name = @Category
        """, product, tx);

    private static void SaveOffer(SqlConnection cn, SqlTransaction tx, Offer offer)
    {
        // Rows older than the current price only fill in history.
        cn.Execute("""
            IF EXISTS (SELECT 1 FROM dbo.Offers WHERE Sku = @Sku AND RetailerId = @RetailerId)
                UPDATE dbo.Offers SET Price = @Price, InStock = @InStock, SeenOn = @SeenOn, SourceUrl = @SourceUrl, Note = @Note
                WHERE Sku = @Sku AND RetailerId = @RetailerId AND SeenOn <= @SeenOn
            ELSE
                INSERT dbo.Offers (Sku, RetailerId, Price, InStock, SeenOn, SourceUrl, Note) VALUES (@Sku, @RetailerId, @Price, @InStock, @SeenOn, @SourceUrl, @Note)
            """, offer, tx);
        SaveHistory(cn, tx, offer);
    }

    private static void SaveHistory(SqlConnection cn, SqlTransaction tx, Offer offer) => cn.Execute("""
        UPDATE dbo.PriceHistory SET Price = @Price WHERE Sku = @Sku AND RetailerId = @RetailerId AND PriceDate = @SeenOn;
        IF @@ROWCOUNT = 0
            INSERT dbo.PriceHistory (Sku, RetailerId, PriceDate, Price) VALUES (@Sku, @RetailerId, @SeenOn, @Price);
        """, offer, tx);

    private class DateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
    {
        public override DateOnly Parse(object value) => value is DateOnly d ? d : DateOnly.FromDateTime((DateTime)value);
        public override void SetValue(IDbDataParameter parameter, DateOnly value)
        {
            parameter.DbType = DbType.Date;
            parameter.Value = value.ToDateTime(TimeOnly.MinValue);
        }
    }
}
