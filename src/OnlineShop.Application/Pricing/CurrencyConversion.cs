namespace OnlineShop.Application.Pricing;

/// <summary>
/// Converting base-currency amounts into another currency, exactly as the storefront shows them (web
/// <c>convertAmount</c>): times the rate, rounded half away from zero to a multiple of the currency's rounding step,
/// with the currency's decimals. Checkout charges what the shop showed, so both sides must use this one rule.
/// </summary>
public static class CurrencyConversion
{
    /// <summary>The base-currency <paramref name="amount"/> in <paramref name="currency"/>, rounded as shown in the storefront.</summary>
    public static decimal Convert(decimal amount, PublicCurrency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        var step = currency.RoundingStep > 0 ? currency.RoundingStep : 0.01m;
        var converted = Math.Round(amount * currency.Rate / step, 0, MidpointRounding.AwayFromZero) * step;
        return Math.Round(converted, Math.Max(currency.Decimals, Scale(step)), MidpointRounding.AwayFromZero);
    }

    /// <summary>Digits after the point of a step (0.05 → 2, 1000 → 0).</summary>
    private static int Scale(decimal step)
    {
        // Dividing by 1.000… drops trailing zeros (0.50 → 0.5), so the scale counts only the digits that matter.
        var normalized = step / 1.000000000000000000000000000000000m;
        return (decimal.GetBits(normalized)[3] >> 16) & 0xFF;
    }
}
