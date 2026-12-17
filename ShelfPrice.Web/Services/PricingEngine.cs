using ShelfPrice.Web.Data;

namespace ShelfPrice.Web.Services;

public record Recommendation(decimal Price, string Reason);

/// <summary>How one product compares with the market. Anything that depends on an unknown price or cost is null.</summary>
public record Analysis(
    Product Product,
    Offer? Own,
    IReadOnlyList<Offer> Competitors,
    decimal? Lowest,
    string? LowestRetailerId,
    decimal? Average,
    Recommendation? Recommendation)
{
    public decimal? Index => Own is null ? null : PricingEngine.Index(Own.Price, Average);
    public decimal? Margin => Own is null ? null : PricingEngine.MarginPercent(Own.Price, Product.Cost);
    public int? Rank => Own is null ? null : PricingEngine.Rank(Own.Price, Competitors);
    public int Sellers => (Own is null ? 0 : 1) + Competitors.Count(o => o.InStock);
    public bool IsCheapest => Own is not null && Lowest is { } low && Own.Price <= low;
}

/// <summary>Pure pricing calculations. Shelf prices include VAT; costs do not.</summary>
public static class PricingEngine
{
    public const decimal VatPercent = 5m;
    private const decimal Step = 0.05m;

    public static decimal? MarginPercent(decimal shelfPrice, decimal? cost)
    {
        if (shelfPrice <= 0 || cost is null) return null;
        var net = shelfPrice / (1 + VatPercent / 100);
        return (net - cost) / net * 100;
    }

    /// <summary>Lowest shelf price that still earns the margin, rounded up to 0.05.</summary>
    public static decimal FloorPrice(decimal cost, decimal minMarginPercent)
    {
        var raw = cost / (1 - minMarginPercent / 100) * (1 + VatPercent / 100);
        return Math.Ceiling(raw / Step) * Step;
    }

    /// <summary>100 = same as the competitor average; above 100 = dearer.</summary>
    public static decimal? Index(decimal price, decimal? average) => average is > 0 ? price / average * 100 : null;

    public static int Rank(decimal price, IEnumerable<Offer> competitors) =>
        1 + competitors.Count(o => o.InStock && o.Price < price);

    public static Analysis Analyse(Product product, Offer? own, IReadOnlyList<Offer> competitors, PricingRule rule)
    {
        var live = competitors.Where(o => o.InStock).ToList();
        var lowest = live.MinBy(o => o.Price);
        decimal? average = live.Count > 0 ? live.Average(o => o.Price) : null;
        return new Analysis(product, own, competitors, lowest?.Price, lowest?.RetailerId, average,
            own is null ? null : Recommend(product, own.Price, lowest, average, rule));
    }

    /// <summary>Returns null when the current price should stay, or when the cost is unknown so the margin can't be protected.</summary>
    public static Recommendation? Recommend(Product product, decimal current, Offer? lowest, decimal? average, PricingRule rule)
    {
        if (rule.Strategy == Strategy.Hold || lowest is null || average is null || product.Cost is not { } cost) return null;

        var lowestName = Retailers.NameOf(lowest.RetailerId);
        var (target, reason) = rule.Strategy switch
        {
            Strategy.MatchLowest => (lowest.Price, $"Match the lowest price ({lowestName})"),
            Strategy.BeatLowest => (Math.Floor(lowest.Price * (1 - rule.OffsetPercent / 100) / Step) * Step,
                $"Go {rule.OffsetPercent:0.#}% under the lowest price ({lowestName})"),
            _ => (Math.Round(average.Value * (1 + rule.OffsetPercent / 100) / Step, MidpointRounding.AwayFromZero) * Step,
                rule.OffsetPercent == 0
                    ? "Move to the competitor average"
                    : $"Move to {Math.Abs(rule.OffsetPercent):0.#}% {(rule.OffsetPercent > 0 ? "above" : "below")} the competitor average"),
        };

        var limit = ""; // only the limit that decided the price is mentioned
        var min = Math.Ceiling(current * (1 - rule.MaxChangePercent / 100) * 100) / 100;
        var max = Math.Floor(current * (1 + rule.MaxChangePercent / 100) * 100) / 100;
        if (target < min || target > max)
        {
            target = Math.Clamp(target, min, max);
            limit = $", limited to a {rule.MaxChangePercent:0.#}% change";
        }

        // Margin protection is applied last, so it always wins.
        var floor = FloorPrice(cost, rule.MinMarginPercent);
        if (target < floor)
        {
            target = floor;
            limit = $", held at the {rule.MinMarginPercent:0.#}% minimum margin";
        }

        return Math.Abs(target - current) < Step ? null : new Recommendation(target, reason + limit);
    }
}
