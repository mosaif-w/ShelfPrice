using ShelfPrice.Web.Data;

namespace ShelfPrice.Web.Services;

public static class Fmt
{
    public const string Currency = "AED";

    public static string Money(decimal value) => $"{Currency} {value:#,0.00}";
    public static string Percent(decimal? value) => value is null ? "Unknown" : $"{value:0.0}%";
    public static string Signed(decimal value) => $"{(Math.Round(value, 1) > 0 ? "+" : Math.Round(value, 1) < 0 ? "−" : "")}{Math.Abs(value):0.0}%";
    public static string Date(DateOnly value) => value.ToString("d MMM yyyy");

    public static string Pack(Product p) => p.Unit switch
    {
        "g" when p.PackSize >= 1000 => $"{p.PackSize / 1000:0.##} kg",
        "ml" when p.PackSize >= 1000 => $"{p.PackSize / 1000:0.##} L",
        "pc" => $"{p.PackSize:0.##} pcs",
        _ => $"{p.PackSize:0.##} {p.Unit}",
    };

    public static string UnitPrice(Product p, decimal price) => p.Unit switch
    {
        "g" => $"{price / p.PackSize * 1000:0.00} per kg",
        "ml" => $"{price / p.PackSize * 1000:0.00} per L",
        _ => $"{price / p.PackSize:0.00} each",
    };

    public static string ProductUrl(string sku) => $"product/{Uri.EscapeDataString(sku)}";

    public static string StrategyName(Strategy s) => s switch
    {
        Strategy.BeatLowest => "Beat the lowest price",
        Strategy.MatchLowest => "Match the lowest price",
        Strategy.FollowAverage => "Follow the average",
        _ => "Hold current prices",
    };
}
