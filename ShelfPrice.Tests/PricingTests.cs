using Microsoft.Data.SqlClient;
using ShelfPrice.Web.Data;
using ShelfPrice.Web.Services;

namespace ShelfPrice.Tests;

public class PricingTests
{
    private static readonly DateOnly Day = new(2026, 1, 10);
    private static readonly Product Milk = new("A1", "Milk", "Brand", "Dairy", 1000, "ml", 5m);

    private static Offer At(string retailer, decimal price, bool inStock = true) => new("A1", retailer, price, inStock, Day);

    private static Analysis Run(decimal own, PricingRule rule, params Offer[] others) =>
        PricingEngine.Analyse(Milk, At("my-shop", own), others, rule);

    private static PricingRule Rule(Strategy s, decimal offset = 0, decimal margin = 0, decimal cap = 50) => new("Dairy", s, offset, margin, cap);

    [Fact]
    public void Out_of_stock_competitors_are_ignored()
    {
        var a = Run(10, Rule(Strategy.MatchLowest), At("shop-e", 6, inStock: false), At("shop-c", 8), At("shop-a", 12));
        Assert.Equal(8, a.Lowest);
        Assert.Equal(10, a.Average);
        Assert.Equal(100, a.Index);
        Assert.Equal(2, a.Rank);
        Assert.Equal(3, a.Sellers);
    }

    [Fact]
    public void No_stock_anywhere_means_no_recommendation()
    {
        var a = Run(10, Rule(Strategy.MatchLowest), At("shop-e", 6, inStock: false));
        Assert.Null(a.Recommendation);
        Assert.Null(a.Index);
        Assert.False(a.IsCheapest);
    }

    [Fact]
    public void Margin_excludes_vat() => Assert.Equal(50m, PricingEngine.MarginPercent(10.50m, 5m));

    [Fact]
    public void Match_lowest_uses_exact_price() =>
        Assert.Equal(8.99m, Run(10, Rule(Strategy.MatchLowest), At("shop-e", 8.99m)).Recommendation!.Price);

    [Fact]
    public void Beat_lowest_is_below_the_lowest() =>
        Assert.Equal(9.90m, Run(12, Rule(Strategy.BeatLowest, 1), At("shop-e", 10m)).Recommendation!.Price);

    [Fact]
    public void Follow_average_can_raise_the_price() =>
        Assert.Equal(11m, Run(10, Rule(Strategy.FollowAverage, 10), At("shop-e", 9), At("shop-c", 11)).Recommendation!.Price);

    [Fact]
    public void Change_is_capped()
    {
        var r = Run(20, Rule(Strategy.MatchLowest, cap: 10), At("shop-e", 10)).Recommendation!;
        Assert.Equal(18m, r.Price);
        Assert.Contains("limited", r.Reason);
    }

    [Fact]
    public void Minimum_margin_beats_everything_else()
    {
        var r = Run(10, Rule(Strategy.MatchLowest, margin: 20), At("shop-e", 5)).Recommendation!;
        Assert.Equal(6.60m, r.Price); // 5 / 0.8 * 1.05 = 6.5625, rounded up
        Assert.True(PricingEngine.MarginPercent(r.Price, Milk.Cost) >= 20);
    }

    [Fact]
    public void Unknown_price_or_cost_gives_no_figures_instead_of_guesses()
    {
        var noOwn = PricingEngine.Analyse(Milk, null, [At("shop-e", 8)], Rule(Strategy.MatchLowest));
        Assert.True(noOwn is { Index: null, Margin: null, Rank: null, Recommendation: null, IsCheapest: false, Lowest: 8, Sellers: 1 });
        var noCost = PricingEngine.Analyse(Milk with { Cost = null }, At("my-shop", 10), [At("shop-e", 8)], Rule(Strategy.MatchLowest));
        Assert.True(noCost is { Margin: null, Recommendation: null, Index: 125 });
    }

    [Fact]
    public void Hold_never_recommends() => Assert.Null(Run(20, Rule(Strategy.Hold), At("shop-e", 5)).Recommendation);

    [Fact]
    public void Csv_round_trips_and_reports_bad_lines()
    {
        var product = Milk with { Name = "Milk, \"fresh\"" };
        var csv = PriceCsv.Write([(product, At("shop-e", 8.5m, inStock: false) with { SourceUrl = "https://shop.test/a,b", Note = "10:43" })])
            + "A1,x,shop-e,5,yes,,javascript:x\nNOPE,x,shop-e,5,yes,\nA1,x,corner shop,5,yes,\nA1,x,shop-c,-2,yes,\na1,x,Shop B,7,,\n";
        var result = PriceCsv.Read(csv, new HashSet<string> { "A1" }, Day);

        Assert.Equal([At("shop-e", 8.5m, false) with { SourceUrl = "https://shop.test/a,b", Note = "10:43" }, At("shop-b", 7)], result.Offers);
        Assert.Equal(4, result.Errors.Count);
    }

    [Fact]
    public void Csv_without_the_needed_columns_is_rejected()
    {
        var result = PriceCsv.Read("foo,bar\n1,2", new HashSet<string>(), Day);
        Assert.Empty(result.Offers);
        Assert.Single(result.Errors);
    }
}

public class BarcodeTests
{
    [Theory]
    [InlineData("3017620422003", "3017620422003")]
    [InlineData(" 3017620-422003 ", "3017620422003")]
    [InlineData("036000291452", "0036000291452")]
    [InlineData("96385074", "96385074")]
    [InlineData("3017620422004", null)]
    [InlineData("0000000000000", null)]
    [InlineData("12ab", null)]
    [InlineData(null, null)]
    public void Only_valid_barcodes_are_accepted(string? input, string? expected) => Assert.Equal(expected, Barcodes.Normalize(input));

    [Theory]
    [InlineData("3017620422003", ZXing.BarcodeFormat.EAN_13)]
    [InlineData("96385074", ZXing.BarcodeFormat.EAN_8)]
    public void Reads_a_drawn_barcode(string code, ZXing.BarcodeFormat format)
    {
        var bars = new ZXing.MultiFormatWriter().encode(code, format, 400, 160);
        var grey = new byte[bars.Width * bars.Height];
        for (var y = 0; y < bars.Height; y++)
            for (var x = 0; x < bars.Width; x++)
                grey[y * bars.Width + x] = bars[x, y] ? (byte)0 : (byte)255;

        Assert.Equal(code, Barcodes.Read(grey, bars.Width, bars.Height));
        Assert.Null(Barcodes.Read(new byte[10_000], 100, 100));
    }

    [Fact]
    public void Lookup_reads_details_and_leaves_unknowns_empty()
    {
        var full = ProductLookup.Parse("1", """{"product":{"product_name":"Nutella","brands":"Ferrero, Nutella","product_quantity":"400","product_quantity_unit":"g"}}""")!;
        Assert.Equal(("Nutella", "Ferrero", 400m, "g"), (full.Name, full.Brand, full.PackSize!.Value, full.Unit));
        var bare = ProductLookup.Parse("1", """{"product":{"product_name":"","image_front_small_url":"javascript:x"}}""")!;
        Assert.True(bare is { Name: null, PackSize: null, Unit: null, ImageUrl: null });
        Assert.Null(ProductLookup.Parse("1", """{"status":0}"""));
    }
}

/// <summary>Runs against a throwaway database on the local SQL Server, dropped afterwards.</summary>
public sealed class PriceStoreTests : IDisposable
{
    private readonly string _name = "ShelfPriceTest_" + Guid.NewGuid().ToString("N");
    private readonly PriceStore _store;

    public PriceStoreTests()
    {
        _store = new PriceStore(ConnectionTo(_name));
        _store.EnsureCreated();
        Assert.Empty(_store.GetAnalyses()); // a new database holds no invented prices
        _store.ReplaceAll(DemoData.Create(PriceStore.Today));
    }

    private static string ConnectionTo(string database) =>
        $"Server=localhost;Database={database};Integrated Security=true;Encrypt=true;TrustServerCertificate=true;Pooling=false";

    public void Dispose()
    {
        using var cn = new SqlConnection(ConnectionTo("master"));
        cn.Open();
        using var drop = new SqlCommand($"DROP DATABASE [{_name}]", cn);
        drop.ExecuteNonQuery();
    }

    [Fact]
    public void Demo_data_is_complete()
    {
        var all = _store.GetAnalyses();
        Assert.Equal(24, all.Count);
        Assert.All(all, a => Assert.Equal(Retailers.All.Count - 1, a.Competitors.Count));
        Assert.Equal(5, _store.GetRules().Count);
        Assert.All(_store.GetIndexHistory(90), d => Assert.NotNull(d.Index));
    }
    [Fact]
    public void Barcodes_belong_to_one_product_and_old_databases_are_upgraded()
    {
        using (var cn = new SqlConnection(ConnectionTo(_name)))
        {
            cn.Open();
            new SqlCommand("DROP INDEX UX_Products_Barcode ON dbo.Products; ALTER TABLE dbo.Products DROP COLUMN Barcode; ALTER TABLE dbo.Offers DROP COLUMN SourceUrl, Note", cn).ExecuteNonQuery();
        }
        _store.EnsureCreated();

        Assert.True(_store.SetBarcode("SNK-003", "3017620422003"));
        Assert.False(_store.SetBarcode("SNK-004", "3017620422003"));
        Assert.Equal("SNK-003", _store.FindByBarcode("3017620422003")!.Product.Sku);
        Assert.False(_store.AddProduct(new("NEW", "N", "B", "Pantry", 1, "g", 1, "3017620422003"), 5));
        Assert.True(_store.SetBarcode("SNK-003", null));
        Assert.Null(_store.FindByBarcode("3017620422003"));
    }

    [Fact]
    public void Accepted_prices_survive_a_restart()
    {
        var before = _store.GetAnalyses()[0];
        var accepted = _store.AcceptPrices([(before.Product.Sku, before.Own!.Price, 99m, "test")]);
        var reopened = new PriceStore(ConnectionTo(_name));
        reopened.EnsureCreated(); // must not reset existing data

        Assert.Equal(1, accepted);
        Assert.Equal(99m, reopened.GetAnalysis(before.Product.Sku)!.Own!.Price);
        Assert.Equal(before.Own!.Price, Assert.Single(reopened.GetChanges()).OldPrice);
    }

    [Fact]
    public void Outdated_suggestions_are_skipped()
    {
        var a = _store.GetAnalyses()[0];
        Assert.Equal(0, _store.AcceptPrices([(a.Product.Sku, a.Own!.Price + 1, 99m, "test")]));
        Assert.Equal(a.Own!.Price, _store.GetAnalysis(a.Product.Sku)!.Own!.Price);
    }

    [Fact]
    public void Older_imports_fill_history_without_changing_the_current_price()
    {
        _store.ReplaceAll();
        Assert.True(_store.AddProduct(new("N1", "Nuts", "B", "Snacks", 100, "g", 2), 5));
        Assert.False(_store.AddProduct(new("n1", "Nuts", "B", "Snacks", 100, "g", 2), 5));

        var today = PriceStore.Today;
        _store.Import([new("N1", "shop-e", 6, true, today), new("N1", "shop-e", 4, true, today.AddDays(-5))]);

        Assert.Equal(6, _store.GetAnalysis("N1")!.Lowest);
        var history = _store.GetHistory("N1", 7)["shop-e"];
        Assert.Null(history[0].Price);
        Assert.Equal(4, history[2].Price);
        Assert.Equal(6, history[^1].Price);
    }
}
