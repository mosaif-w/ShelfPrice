using System.Globalization;
using System.Text;
using ShelfPrice.Web.Data;

namespace ShelfPrice.Web.Services;

public record CsvResult(List<Offer> Offers, List<string> Errors);

/// <summary>Reads and writes prices as CSV: sku, product, retailer, price, in_stock, date, source, note.</summary>
public static class PriceCsv
{
    private static readonly string[] Required = ["sku", "retailer", "price"];

    public static string Write(IEnumerable<(Product Product, Offer Offer)> rows)
    {
        var text = new StringBuilder("sku,product,retailer,price,in_stock,date,source,note\r\n");
        foreach (var (p, o) in rows)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"{Quote(p.Sku)},{Quote($"{p.Brand} {p.Name}")},{o.RetailerId},{o.Price:0.00},{(o.InStock ? "yes" : "no")},{o.SeenOn:yyyy-MM-dd},{Quote(o.SourceUrl ?? "")},{Quote(o.Note ?? "")}\r\n");
        }
        return text.ToString();
    }

    public static CsvResult Read(string text, IReadOnlySet<string> knownSkus, DateOnly today)
    {
        var offers = new List<Offer>();
        var errors = new List<string>();
        var lines = text.TrimStart('﻿').Split('\n');
        var header = SplitLine(lines[0]).Select(h => h.Trim().ToLowerInvariant()).ToList();

        var missing = Required.Where(r => !header.Contains(r)).ToList();
        if (missing.Count > 0)
        {
            errors.Add($"The first line must name the columns. Missing: {string.Join(", ", missing)}.");
            return new(offers, errors);
        }

        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cells = SplitLine(lines[i]);
            string Cell(string name)
            {
                var at = header.IndexOf(name);
                return at >= 0 && at < cells.Count ? cells[at].Trim() : "";
            }
            void Fail(string why) => errors.Add($"Line {i + 1}: {why}");

            var sku = knownSkus.FirstOrDefault(s => s.Equals(Cell("sku"), StringComparison.OrdinalIgnoreCase));
            if (sku is null) { Fail($"no product with SKU \"{Cell("sku")}\"."); continue; }

            var shop = Cell("retailer");
            var retailer = Retailers.All.FirstOrDefault(r =>
                r.Id.Equals(shop, StringComparison.OrdinalIgnoreCase) || r.Name.Equals(shop, StringComparison.OrdinalIgnoreCase));
            if (retailer is null) { Fail($"unknown retailer \"{shop}\"."); continue; }

            if (!decimal.TryParse(Cell("price"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var price) || price is <= 0 or > 100_000)
            { Fail($"\"{Cell("price")}\" is not a valid price."); continue; }

            bool inStock;
            switch (Cell("in_stock").ToLowerInvariant())
            {
                case "" or "yes" or "true" or "1": inStock = true; break;
                case "no" or "false" or "0": inStock = false; break;
                default: Fail("in_stock must be yes or no."); continue;
            }

            var date = today;
            if (Cell("date") is { Length: > 0 } d &&
                !DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            { Fail($"date \"{d}\" must look like 2026-01-31."); continue; }
            if (date > today) { Fail("the date is in the future."); continue; }

            var source = Cell("source");
            if (source.Length > 500 || source != "" && !(Uri.TryCreate(source, UriKind.Absolute, out var url) && (url.Scheme == "https" || url.Scheme == "http")))
            { Fail("source must be a web address."); continue; }
            var note = Cell("note");

            offers.Add(new(sku, retailer.Id, Math.Round(price, 2), inStock, date,
                source == "" ? null : source, note == "" ? null : note[..Math.Min(200, note.Length)]));
        }
        return new(offers, errors);
    }

    private static string Quote(string value) =>
        value.AsSpan().IndexOfAny(',', '"', '\n') >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;

    private static List<string> SplitLine(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        line = line.TrimEnd('\r');
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted && c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
            else if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { cells.Add(cell.ToString()); cell.Clear(); }
            else cell.Append(c);
        }
        cells.Add(cell.ToString());
        return cells;
    }
}
