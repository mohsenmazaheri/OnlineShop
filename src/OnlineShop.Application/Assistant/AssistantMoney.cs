using System.Globalization;
using OnlineShop.Application.Pricing;

namespace OnlineShop.Application.Assistant;

/// <summary>
/// Prices as the model gets them: converted like the storefront converts them, written once in plain digits with the
/// currency's name ("19,500,000 تومان"), and remembered, so an answer may only name amounts the shop gave.
/// </summary>
public sealed class AssistantMoney(PublicCurrency currency)
{
    private readonly HashSet<decimal> _known = [];

    public IReadOnlyCollection<decimal> Known => _known;

    /// <summary>The currency's name in texts for the model.</summary>
    public string Unit { get; } = Name(currency.Code, currency.Symbol);

    /// <summary>A price of the shop (base currency) in the visitor's currency.</summary>
    public string Price(decimal amount) => Write(CurrencyConversion.Convert(amount, currency), Unit, currency.Decimals);

    /// <summary>An amount that is already in its own currency (an order keeps the one it was placed in).</summary>
    public string Of(decimal amount, string code, string? symbol) => Write(amount, Name(code, symbol), 2);

    /// <summary>A limit the customer named, in the base currency; at the edge nothing is lost to rounding.</summary>
    public decimal? ToBase(decimal? amount) => amount is > 0 and < 1_000_000_000_000_000m && currency.Rate > 0 ? Math.Round(amount.Value / currency.Rate, 2) : null;

    /// <summary>Amounts written elsewhere that answers may repeat (the customer's budget, the shop's own texts, earlier answers).</summary>
    public void Allow(string? text)
    {
        foreach (var amount in AssistantAmounts.Find(text))
            _known.Add(amount.Value);
    }

    private string Write(decimal amount, string unit, int decimals)
    {
        _known.Add(amount);
        var whole = decimal.Truncate(amount) == amount;
        return $"{amount.ToString(whole ? "N0" : $"N{Math.Clamp(decimals, 2, 4)}", CultureInfo.InvariantCulture)} {unit}";
    }

    private static string Name(string code, string? symbol) => !string.IsNullOrWhiteSpace(symbol) ? symbol.Trim() : code switch
    {
        "EUR" => "€",
        "USD" => "$",
        "GBP" => "£",
        "AMD" => "֏",
        "IRT" => "تومان",
        "IRR" => "ریال",
        _ => code,
    };
}
