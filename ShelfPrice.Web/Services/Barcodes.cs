using ZXing;
using ZXing.Common;

namespace ShelfPrice.Web.Services;

public static class Barcodes
{
    /// <summary>
    /// Checks the length and check digit, and returns one standard form (12-digit US codes become 13 digits).
    /// Returns null if the code is not a valid product barcode.
    /// </summary>
    public static string? Normalize(string? input)
    {
        var code = new string((input ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (code.Length is not (8 or 12 or 13 or 14) || !code.All(char.IsAsciiDigit) || code.All(c => c == '0')) return null;

        var sum = 0;
        for (var i = 0; i < code.Length - 1; i++)
            sum += (code[code.Length - 2 - i] - '0') * (i % 2 == 0 ? 3 : 1);
        if ((10 - sum % 10) % 10 != code[^1] - '0') return null;

        return code.Length switch
        {
            12 => "0" + code,
            14 when code[0] == '0' => code[1..],
            _ => code,
        };
    }

    /// <summary>Finds a product barcode in an 8-bit greyscale picture.</summary>
    public static string? Read(byte[] grey, int width, int height)
    {
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = [BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A],
            },
        };
        var result = reader.Decode(new RGBLuminanceSource(grey, width, height, RGBLuminanceSource.BitmapFormat.Gray8));
        return Normalize(result?.Text);
    }
}
