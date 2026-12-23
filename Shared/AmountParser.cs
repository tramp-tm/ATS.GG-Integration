using System.Globalization;

namespace AtS.GGintegration;

internal static class AmountParser
{
    // Decimal.TryParse may silently round excess precision into a different price.
    public static decimal? Parse(string? text)
    {
        if (text == null || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var amount) || amount <= 0) return null;
        return amount.ToString(CultureInfo.InvariantCulture).TrimStart('0') == text.TrimStart('0') ? amount : null;
    }
}
