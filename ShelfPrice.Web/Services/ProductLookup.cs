using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace ShelfPrice.Web.Services;

/// <summary>Product details from the public database. Anything it doesn't know is null.</summary>
public record ProductDetails(string Barcode, string? Name, string? Brand, string? Quantity, decimal? PackSize, string? Unit, string? Categories, string? ImageUrl)
{
    public string SourceUrl => $"https://world.openfoodfacts.org/product/{Barcode}";
}

/// <summary>Looks up barcodes in Open Food Facts and its sister databases. Only the barcode is sent.</summary>
public class ProductLookup(HttpClient http)
{
    private const string Fields = "product_name,product_name_en,brands,quantity,product_quantity,product_quantity_unit,image_front_small_url,categories";
    private static readonly ConcurrentDictionary<string, ProductDetails> Found = new();

    /// <summary>Returns null when the barcode is not listed. Throws HttpRequestException when the service can't be used.</summary>
    public async Task<ProductDetails?> FindAsync(string barcode)
    {
        if (Found.TryGetValue(barcode, out var known)) return known;
        try
        {
            using var response = await http.GetAsync($"api/v2/product/{Uri.EscapeDataString(barcode)}?product_type=all&fields={Fields}");
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            var details = Parse(barcode, await response.Content.ReadAsStringAsync());
            if (details is not null) Found[barcode] = details;
            return details;
        }
        catch (Exception ex) when (ex is TaskCanceledException or JsonException)
        {
            throw new HttpRequestException("The product database did not answer properly.", ex);
        }
    }

    public static ProductDetails? Parse(string barcode, string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("product", out var p) || p.ValueKind != JsonValueKind.Object) return null;

        string? Text(string name)
        {
            if (!p.TryGetProperty(name, out var value)) return null;
            var text = value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), _ => null };
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }

        var unit = Text("product_quantity_unit")?.ToLowerInvariant();
        var hasSize = decimal.TryParse(Text("product_quantity"), NumberStyles.Float, CultureInfo.InvariantCulture, out var size)
            && size > 0 && unit is "g" or "ml";
        var image = Text("image_front_small_url");
        if (!Uri.TryCreate(image, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps) image = null;

        return new(barcode, Text("product_name_en") ?? Text("product_name"), Text("brands")?.Split(',')[0].Trim(), Text("quantity"),
            hasSize ? size : null, hasSize ? unit : null, Text("categories"), image);
    }
}
