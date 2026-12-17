namespace ShelfPrice.Web.Data;

/// <summary>A shop whose prices we track. Exactly one is our own.</summary>
public record Retailer(string Id, string Name, string Color);

public static class Retailers
{
    public const string OwnId = "my-shop";

    // Colours are fixed per retailer so a shop looks the same on every chart.
    public static readonly IReadOnlyList<Retailer> All =
    [
        new(OwnId, "My Shop", "var(--series-1)"),
        new("shop-a", "Shop A", "var(--series-2)"),
        new("shop-b", "Shop B", "var(--series-3)"),
        new("shop-c", "Shop C", "var(--series-4)"),
        new("shop-d", "Shop D", "var(--series-5)"),
        new("shop-e", "Shop E", "var(--series-6)"),
    ];

    public static Retailer Own => All[0];
    public static IEnumerable<Retailer> Competitors => All.Skip(1);
    public static string NameOf(string id) => All.FirstOrDefault(r => r.Id == id)?.Name ?? id;
}

/// <param name="Unit">g, ml or pc</param>
/// <param name="Cost">What we pay for one pack, excluding VAT. Null when not known.</param>
public record Product(string Sku, string Name, string Brand, string Category, decimal PackSize, string Unit, decimal? Cost, string? Barcode = null);

/// <summary>The latest known shelf price (including VAT) of a product at a retailer.</summary>
/// <param name="SourceUrl">The shop page the price was read from.</param>
/// <param name="Note">Anything needed to check it, such as the time and delivery area.</param>
public record Offer(string Sku, string RetailerId, decimal Price, bool InStock, DateOnly SeenOn, string? SourceUrl = null, string? Note = null);

/// <summary>A price that started on a date and holds until the next point.</summary>
public record HistoryPoint(string Sku, string RetailerId, DateOnly PriceDate, decimal Price);

public enum Strategy { BeatLowest, MatchLowest, FollowAverage, Hold }

/// <param name="OffsetPercent">BeatLowest: how far under the lowest. FollowAverage: above (+) or below (-) the average.</param>
public record PricingRule(string Category, Strategy Strategy, decimal OffsetPercent, decimal MinMarginPercent, decimal MaxChangePercent)
{
    public static PricingRule Default(string category) => new(category, Strategy.FollowAverage, 0, 8, 10);
}

public record PriceChange(DateTime At, string Sku, string ProductName, decimal OldPrice, decimal NewPrice, string Reason);

/// <summary>A complete set of data to load at once.</summary>
public record DataSet(List<Product> Products, List<PricingRule> Rules, List<Offer> Offers, List<HistoryPoint> History);
