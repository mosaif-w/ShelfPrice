namespace ShelfPrice.Web.Data;

/// <summary>Made-up brands and prices, loaded on first run and used by the tests.</summary>
public static class DemoData
{
    private const int Days = 90;

    // Sku, name, brand, category, pack, unit, typical price, cost as a share of the price before VAT
    private static readonly (string Sku, string Name, string Brand, string Category, decimal Pack, string Unit, decimal Base, decimal Cost)[] Catalogue =
    [
        ("DRY-001", "Full Fat Fresh Milk", "Morning Farm", "Dairy & eggs", 2000, "ml", 11.50m, 0.86m),
        ("DRY-002", "Low Fat Yoghurt", "Green Valley", "Dairy & eggs", 1000, "g", 7.25m, 0.82m),
        ("DRY-003", "Cheddar Cheese Slices", "Golden Dairy", "Dairy & eggs", 400, "g", 18.75m, 0.78m),
        ("DRY-004", "Large White Eggs", "Happy Hen", "Dairy & eggs", 30, "pc", 21.50m, 0.90m),
        ("DRY-005", "Unsalted Butter", "Morning Farm", "Dairy & eggs", 400, "g", 24.95m, 0.83m),
        ("PAN-001", "Basmati Rice", "Silver Grain", "Pantry", 5000, "g", 46.50m, 0.81m),
        ("PAN-002", "Sunflower Oil", "Sunny Field", "Pantry", 1500, "ml", 17.95m, 0.87m),
        ("PAN-003", "Extra Virgin Olive Oil", "Olive Hill", "Pantry", 1000, "ml", 49.00m, 0.76m),
        ("PAN-004", "Spaghetti", "Casa Pasta", "Pantry", 500, "g", 7.95m, 0.72m),
        ("PAN-005", "Tomato Ketchup", "Red Garden", "Pantry", 910, "g", 14.50m, 0.75m),
        ("PAN-006", "White Sugar", "Sweet Reef", "Pantry", 2000, "g", 9.25m, 0.91m),
        ("BEV-001", "Drinking Water 12-pack", "Clear Spring", "Drinks", 6000, "ml", 10.95m, 0.80m),
        ("BEV-002", "Cola 6-pack", "Fizz Up", "Drinks", 1980, "ml", 15.50m, 0.79m),
        ("BEV-003", "Black Tea, 100 bags", "Leaf & Co", "Drinks", 200, "g", 16.25m, 0.74m),
        ("BEV-004", "Instant Coffee", "Bean Street", "Drinks", 190, "g", 34.75m, 0.77m),
        ("BEV-005", "Orange Juice", "Orchard", "Drinks", 1000, "ml", 6.95m, 0.78m),
        ("SNK-001", "Salted Potato Chips", "Crunchy", "Snacks & breakfast", 155, "g", 8.50m, 0.73m),
        ("SNK-002", "Corn Flakes", "Sunrise", "Snacks & breakfast", 500, "g", 17.50m, 0.76m),
        ("SNK-003", "Hazelnut Spread", "Nutty", "Snacks & breakfast", 750, "g", 31.95m, 0.82m),
        ("SNK-004", "Milk Chocolate Bar", "Cocoa Bay", "Snacks & breakfast", 90, "g", 6.25m, 0.71m),
        ("HOM-001", "Laundry Detergent", "Fresh Home", "Household", 2500, "g", 42.95m, 0.79m),
        ("HOM-002", "Dishwashing Liquid", "Sparkle", "Household", 1000, "ml", 14.25m, 0.75m),
        ("HOM-003", "Facial Tissues, 5 boxes", "Soft Touch", "Household", 1000, "pc", 19.95m, 0.77m),
        ("HOM-004", "Antiseptic Liquid", "Clean Care", "Household", 1000, "ml", 37.50m, 0.80m),
    ];

    private static readonly Dictionary<string, double> Level = new()
    {
        ["shop-d"] = 1.02, ["shop-a"] = 1.00, ["shop-e"] = 0.97, ["shop-c"] = 1.04, ["my-shop"] = 0.98, ["shop-b"] = 1.06,
    };

    // Made-up codes in the range kept for shops' own use.
    private static string Barcode(int number)
    {
        var digits = "299990000" + number.ToString("000");
        var sum = digits.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum();
        return digits + (10 - sum % 10) % 10;
    }

    public static DataSet Create(DateOnly today)
    {
        var random = new Random(20);
        var data = new DataSet([],
            [
                new("Dairy & eggs", Strategy.MatchLowest, 0, 6, 8),
                new("Pantry", Strategy.FollowAverage, -2, 8, 10),
                new("Drinks", Strategy.BeatLowest, 1, 10, 10),
                new("Snacks & breakfast", Strategy.FollowAverage, 0, 12, 10),
                new("Household", Strategy.FollowAverage, 1, 10, 8),
            ], [], []);

        foreach (var c in Catalogue)
        {
            data.Products.Add(new(c.Sku, c.Name, c.Brand, c.Category, c.Pack, c.Unit, Math.Round(c.Base * c.Cost / 1.05m, 2), Barcode(data.Products.Count + 1)));

            foreach (var retailer in Retailers.All)
            {
                var normal = (double)c.Base * Level[retailer.Id];
                decimal Draw(double spread) =>
                    Math.Round((decimal)(normal * (1 + (random.NextDouble() * 2 - 1) * spread)) * 20) / 20;

                var points = new List<HistoryPoint> { new(c.Sku, retailer.Id, today.AddDays(-Days), Draw(0.06)) };
                var promoLeft = 0;
                for (var d = -Days + 1; d <= 0; d++)
                {
                    decimal? next = null;
                    if (promoLeft > 0) { if (--promoLeft == 0) next = Draw(0.06); }
                    else if (random.NextDouble() < 0.015) { promoLeft = 7; next = Math.Round((decimal)(normal * 0.86) * 20) / 20; }
                    else if (random.NextDouble() < 0.04) next = Draw(0.07);

                    if (next is { } price && price != points[^1].Price) points.Add(new(c.Sku, retailer.Id, today.AddDays(d), price));
                }

                data.History.AddRange(points);
                var inStock = retailer.Id == Retailers.OwnId || random.NextDouble() > 0.08;
                data.Offers.Add(new(c.Sku, retailer.Id, points[^1].Price, inStock, today));
            }
        }
        return data;
    }
}
