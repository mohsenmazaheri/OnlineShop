using System.Globalization;
using System.Text.RegularExpressions;

namespace OnlineShop.Application.Assistant;

/// <summary>An amount of money in a text, in the unit it was written in.</summary>
public sealed record AmountInText(decimal Value, int Start, int End);

/// <summary>
/// Finds amounts of money in answers and questions ("۱۹٬۵۰۰٬۰۰۰ تومان", "19.5 million", "€1.299,00"), and takes amounts
/// out of an answer that no tool gave: a small model sometimes invents one, and a price must come from the database.
/// </summary>
public static partial class AssistantAmounts
{
    /// <summary>"About 19.5 million" for 19,480,000 is right; more than this share away is another price.</summary>
    private const decimal Tolerance = 0.005m;

    private static readonly (string Word, decimal Factor)[] Scales =
    [
        ("میلیارد", 1_000_000_000m), ("مليار", 1_000_000_000m), ("milliarden", 1_000_000_000m), ("milliarde", 1_000_000_000m), ("billion", 1_000_000_000m), ("միլիարդ", 1_000_000_000m),
        ("میلیون", 1_000_000m), ("مليون", 1_000_000m), ("ملايين", 1_000_000m), ("millionen", 1_000_000m), ("million", 1_000_000m), ("mio", 1_000_000m), ("միլիոն", 1_000_000m),
        ("هزار", 1000m), ("ألف", 1000m), ("آلاف", 1000m), ("الف", 1000m), ("tausend", 1000m), ("thousand", 1000m), ("հազար", 1000m), ("k", 1000m),
    ];

    private static readonly string[] CurrencyWords =
    [
        "تومان", "تومن", "ریال", "ريال", "تومانی", "toman", "tomans", "rial", "rials", "irr", "irt", "€", "euro", "euros", "eur", "یورو", "يورو", "եվրո", "$", "dollar", "dollars", "usd",
        "دلار", "دولار", "դոլար", "£", "gbp", "pound", "pounds", "֏", "amd", "dram", "drams", "դրամ", "درام", "درهم", "aed",
    ];

    private static readonly string[] Joins = ["", "و", "and", "und", "և"];

    [GeneratedRegex(@"[0-9](?:[0-9]|[.,٬٫'’\u00A0\u202F](?=[0-9])|\ (?=[0-9]{3}(?![0-9])))*")]
    private static partial Regex Numbers();

    /// <summary>The sentences and lines of an answer, each with the space after it.</summary>
    [GeneratedRegex(@"[^\n]*?(?:[.!?؟։。](?=\s|$)[ \t]*|\n+|$)")]
    private static partial Regex Sentences();

    /// <summary>The amounts of money in a text: numbers with a currency beside them, or with a word like "million".</summary>
    public static IReadOnlyList<AmountInText> Find(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return [];
        var latin = LatinDigits(text);
        var found = new List<(decimal Value, int Start, int End, decimal Factor, bool Currency)>();
        foreach (Match match in Numbers().Matches(latin))
        {
            if (Number(match.Value) is not { } number)
                continue;
            var end = match.Index + match.Length;
            var factor = 1m;
            var at = SkipSpace(latin, end);
            foreach (var (word, by) in Scales)
            {
                if (!StartsWord(latin, at, word))
                    continue;
                factor = by;
                end = at + word.Length;
                at = SkipSpace(latin, end);
                break;
            }
            var start = match.Index;
            // "19 million and 500 thousand" is one amount.
            if (found.Count > 0 && found[^1] is { Factor: > 1, Currency: false } first && factor > 1 && factor < first.Factor
                && Joins.Contains(latin[first.End..start].Trim(), StringComparer.Ordinal))
            {
                number += first.Value / factor;
                start = first.Start;
                found.RemoveAt(found.Count - 1);
            }
            var currency = CurrencyWords.FirstOrDefault(w => StartsWord(latin, at, w));
            var before = latin[..start].TrimEnd(' ', '\u00A0');
            var symbol = before.Length > 0 && "€$£֏".Contains(before[^1], StringComparison.Ordinal);
            found.Add((number * factor, symbol ? before.Length - 1 : start, currency is null ? end : at + currency.Length, factor, currency is not null || symbol));
        }
        return found.Where(f => f.Currency || f.Factor > 1).Select(f => new AmountInText(f.Value, f.Start, f.End)).ToList();
    }

    /// <summary>The answer without the sentences that name an amount nobody gave; amounts in <paramref name="known"/> may stand.</summary>
    public static string KeepKnown(string answer, IReadOnlyCollection<decimal> known)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(known);
        if (Find(answer).All(a => IsKnown(a.Value, known)))
            return answer;
        var kept = Sentences().Matches(answer).Select(m => m.Value).Where(s => Find(s).All(a => IsKnown(a.Value, known)));
        return string.Concat(kept);
    }

    private static bool IsKnown(decimal amount, IReadOnlyCollection<decimal> known) => known.Any(k => Math.Abs(k - amount) <= Math.Abs(k) * Tolerance);

    /// <summary>Persian and Arabic digits as 0–9; every other character keeps its place.</summary>
    private static string LatinDigits(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            span[i] = source[i] switch
            {
                >= '۰' and <= '۹' => (char)('0' + (source[i] - '۰')),
                >= '٠' and <= '٩' => (char)('0' + (source[i] - '٠')),
                _ => source[i],
            };
        }
    });

    /// <summary>Reads a number in any of the shop's writings: the last separator is a decimal point unless three digits follow it.</summary>
    private static decimal? Number(string text)
    {
        var clean = text.Replace("٬", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal).Replace("’", "", StringComparison.Ordinal)
            .Replace("\u00A0", "", StringComparison.Ordinal).Replace("\u202F", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (clean.Contains('٫', StringComparison.Ordinal))
        {
            clean = clean.Replace(",", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal).Replace('٫', '.');
        }
        else if (clean.LastIndexOfAny(['.', ',']) is var last and >= 0)
        {
            var mark = clean[last];
            var other = mark == '.' ? ',' : '.';
            var grouping = !clean.Contains(other, StringComparison.Ordinal) && !clean.StartsWith($"0{mark}", StringComparison.Ordinal)
                && clean.Split(mark).Skip(1).All(part => part.Length == 3);
            clean = clean.Replace(other.ToString(), "", StringComparison.Ordinal);
            clean = grouping || clean.Count(c => c == mark) > 1 ? clean.Replace(mark.ToString(), "", StringComparison.Ordinal) : clean.Replace(mark, '.');
        }
        return clean.Length <= 24 && decimal.TryParse(clean, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static int SkipSpace(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\u00A0' or '\u202F' or '\u200C' or '-')
            at++;
        return at;
    }

    /// <summary>The word stands at this place and ends there ("k" in "19k", not in "19 kg").</summary>
    private static bool StartsWord(string text, int at, string word) =>
        at + word.Length <= text.Length && string.Compare(text, at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0
        && (at + word.Length == text.Length || !char.IsLetter(text[at + word.Length]) || !char.IsLetter(word[^1]));
}
