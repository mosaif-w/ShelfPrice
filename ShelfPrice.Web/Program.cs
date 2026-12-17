using System.Text;
using ShelfPrice.Web.Components;
using ShelfPrice.Web.Data;
using ShelfPrice.Web.Services;

// Consistent number/date formatting whatever the PC's regional settings are.
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = new("en-US");
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = new("en-US");

var builder = WebApplication.CreateBuilder(args);

var store = new PriceStore(builder.Configuration.GetConnectionString("ShelfPrice")
    ?? throw new InvalidOperationException("Connection string 'ShelfPrice' is missing from appsettings.json."));
builder.Services.AddSingleton(store);
builder.Services.AddHttpClient<ProductLookup>(http =>
{
    http.BaseAddress = new Uri("https://world.openfoodfacts.org/");
    http.Timeout = TimeSpan.FromSeconds(10);
    http.DefaultRequestHeaders.UserAgent.ParseAdd("ShelfPrice/1.0");
});
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Creates the database with made-up demo data on first run; leaves existing data alone after that.
if (store.EnsureCreated()) store.ReplaceAll(DemoData.Create(PriceStore.Today));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.MapStaticAssets();

// The export has the same columns as the import, so it doubles as a template.
app.MapGet("/export/prices.csv", (PriceStore store) =>
    Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(PriceCsv.Write(store.GetOffers()))).ToArray(),
        "text/csv", "prices.csv"));

// Reads the barcode in a greyscale picture (one byte per pixel) sent by scanner.js.
app.MapPost("/scan/decode", async (HttpRequest request, int width, int height) =>
{
    if (width is < 1 or > 1000 || height is < 1 or > 1000 || request.ContentLength != width * height) return Results.BadRequest();
    var grey = new byte[width * height];
    await request.Body.ReadExactlyAsync(grey);
    return Results.Text(Barcodes.Read(grey, width, height) ?? "");
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
