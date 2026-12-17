# ShelfPrice

A web app that compares grocery prices across shops.

[![Watch the demo](docs/shelfprice-demo.jpg)](docs/shelfprice-demo.mp4)

Select the picture to watch the demo (about one minute, no sound).

**All shops, products and prices in this project are made up.**

## What it does

- **Overview:** shows how your prices compare with other shops, by shop and by category.
- **Compare prices:** lists the same product and pack size at every shop.
- **Product page:** shows current offers, margin and price history, and lets you try a new price.
- **Scan a product:** looks up a barcode from a camera, a photo, a USB scanner or a typed number.
- **Price suggestions:** works out prices from your own rules. Accepting one changes the price in this app only.
- **Data:** adds products, and imports or exports prices as CSV.

Built with .NET 11, Blazor, SQL Server, Dapper and ZXing.Net, with help from Claude AI.

## Run it

You need Windows, the .NET 11 SDK and a local SQL Server that accepts your Windows sign-in.

```powershell
dotnet run --project ShelfPrice.Web --launch-profile http
```

Then open http://localhost:5030. The first run creates a `ShelfPriceDemo` database and fills it with demo data. To use a different server, change the connection string in `ShelfPrice.Web/appsettings.json`.

To try the scanner page, type the barcode `2999900000181`.

## Use your own shops

Change the shop names in `ShelfPrice.Web/Data/Models.cs`, then use the Data page to clear the demo data and add your own products and prices. Check each shop's terms before you collect its prices.

## Test it

```powershell
dotnet test ShelfPrice.Tests
```

The tests create temporary databases on the same SQL Server and delete them afterwards.

## Good to know

- There is no login. Run it only on a computer or network you trust.
- The camera works only on `localhost` or an `https` address. It hasn't been tested with a physical scanner.
- Barcode details come from [Open Food Facts](https://world.openfoodfacts.org/), which is written by volunteers.
