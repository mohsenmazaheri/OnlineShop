using System.Text;
using System.Text.RegularExpressions;

namespace OnlineShop.Application.Assistant;

/// <summary>
/// An answer on its way to the customer: goes out sentence by sentence, and a sentence that names an amount of money
/// the shop never gave stays behind. Links are taken out (the shop shows its own product cards below).
/// </summary>
public sealed partial class AssistantAnswer(AssistantMoney money)
{
    private readonly StringBuilder _waiting = new();

    [GeneratedRegex(@"<think>.*?(</think>|$)", RegexOptions.Singleline)]
    private static partial Regex Thoughts();

    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Links();

    [GeneratedRegex(@"(https?://|www\.)\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Addresses();

    [GeneratedRegex(@"[.!?؟։。](?=\s)|\n")]
    private static partial Regex Ends();

    /// <summary>Takes the next piece and gives the sentences that are complete and may be shown (empty: none yet).</summary>
    public string Push(string piece)
    {
        _waiting.Append(piece);
        var text = _waiting.ToString();
        if (Ends().Matches(text) is not { Count: > 0 } ends)
            return "";
        var end = ends[^1].Index + 1;
        _waiting.Clear().Append(text.AsSpan(end));
        return Clean(text[..end], money.Known);
    }

    /// <summary>What was only a lead-in is forgotten.</summary>
    public void Restart() => _waiting.Clear();

    /// <summary>The whole answer as it is kept: at most <paramref name="length"/> characters.</summary>
    public string Finish(string text, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        var clean = Clean(text, money.Known).Trim();
        return clean.Length <= length ? clean : clean[..length].TrimEnd();
    }

    private static string Clean(string text, IReadOnlyCollection<decimal> known) =>
        AssistantAmounts.KeepKnown(Addresses().Replace(Links().Replace(Thoughts().Replace(text, ""), "$1"), ""), known);
}
