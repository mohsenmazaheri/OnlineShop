using System.Globalization;
using System.Text;
using System.Text.Json;
using OnlineShop.Application.Assistant;
using OnlineShop.Application.Seo;

namespace OnlineShop.Infrastructure.Assistant;

/// <summary>
/// The assistant of a demo shop that has no model: looks for a few words in the question, asks the same tools the model
/// would, and fills fixed sentences. It shows how the assistant looks and works, never how well a model answers; a
/// real shop never gets it. The tests use it as their model.
/// </summary>
public sealed class ScriptedAssistantAgent : IAssistantAgent
{
    private sealed record Script(
        string Found, string Order, string NoOrders, string SignIn, string Delivery, string Days, string Returns, string Pay, string Contact, string Hello, string Human);

    private static readonly Dictionary<string, Script> Scripts = new(StringComparer.Ordinal)
    {
        ["fa"] = new("این کالاها را پیدا کردم:", "سفارش {0}: وضعیت {1}، مبلغ {2}", "هنوز سفارشی در حساب شما نیست.", "برای دیدن سفارش‌هایتان اول وارد حساب شوید.",
            "روش‌های ارسال:", "{0} روز", "کالا را تا {0} روز پس از تحویل می‌توانید برگردانید.", "روش‌های پرداخت: {0}", "راه‌های تماس: {0}", "سلام! دنبال چه کالایی هستید؟", "از صفحهٔ تماس می‌توانید به همکاران فروشگاه پیام بدهید."),
        ["en"] = new("I found these products:", "Order {0}: {1}, {2}", "There are no orders in your account yet.", "Please sign in first, then I can look at your orders.",
            "Delivery methods:", "{0} days", "You can return a product within {0} days after delivery.", "Ways to pay: {0}", "How to reach us: {0}", "Hello! What are you looking for?", "You can write to a person of the shop on the contact page."),
        ["hy"] = new("Գտա այս ապրանքները՝", "Պատվեր {0}՝ {1}, {2}", "Ձեր հաշվում դեռ պատվերներ չկան։", "Նախ մուտք գործեք, որ տեսնեմ ձեր պատվերները։",
            "Առաքման եղանակները՝", "{0} օր", "Ապրանքը կարող եք վերադարձնել ստանալուց հետո {0} օրվա ընթացքում։", "Վճարման եղանակները՝ {0}", "Կապ մեզ հետ՝ {0}", "Բարև։ Ի՞նչ եք փնտրում։", "Կապի էջից կարող եք գրել խանութի աշխատակցին։"),
        ["de"] = new("Diese Produkte habe ich gefunden:", "Bestellung {0}: {1}, {2}", "In Ihrem Konto gibt es noch keine Bestellungen.", "Bitte melden Sie sich zuerst an, dann sehe ich Ihre Bestellungen.",
            "Versandarten:", "{0} Tage", "Sie können ein Produkt innerhalb von {0} Tagen nach der Lieferung zurückgeben.", "Zahlungsarten: {0}", "So erreichen Sie uns: {0}", "Hallo! Was suchen Sie?", "Über die Kontaktseite können Sie einem Menschen aus dem Shop schreiben."),
        ["ar"] = new("وجدت هذه المنتجات:", "الطلب {0}: {1}، {2}", "لا توجد طلبات في حسابك بعد.", "سجّل الدخول أولًا لأرى طلباتك.",
            "طرق التوصيل:", "{0} أيام", "يمكنك إرجاع المنتج خلال {0} يومًا من الاستلام.", "طرق الدفع: {0}", "للتواصل معنا: {0}", "مرحبًا! عمّ تبحث؟", "يمكنك مراسلة موظف من المتجر عبر صفحة الاتصال."),
    };

    // Word beginnings, normalized like the shop's search.
    private static readonly string[] OrderWords = ["سفارش", "مرسوله", "order", "parcel", "պատվեր", "bestellung", "paket", "طلب", "طلبی"];
    private static readonly string[] DeliveryWords = ["ارسال", "تحویل", "پست", "deliver", "shipping", "առաք", "versand", "liefer", "توصیل", "شحن"];
    private static readonly string[] ReturnWords = ["مرجوع", "برگردان", "بازگشت", "return", "refund", "վերադարձ", "rückgabe", "zurückgeb", "ارجاع", "إرجاع"];
    private static readonly string[] PayWords = ["پرداخت", "قسط", "pay", "installment", "վճար", "zahl", "bezahl", "دفع", "الدفع"];
    // No word for "phone": that is a product first.
    private static readonly string[] ContactWords = ["تماس", "آدرس", "نشانی", "ساعت", "contact", "address", "open", "կապ", "հասցե", "kontakt", "adresse", "عنوان", "اتصال"];
    private static readonly string[] HumanWords = ["پشتیبان", "انسان", "کارشناس", "human", "person", "agent", "մարդ", "աշխատակ", "mensch", "mitarbeiter", "موظف", "انسان"];
    private static readonly string[] HelloWords = ["سلام", "درود", "hello", "hi", "hey", "բարև", "hallo", "guten", "مرحبا", "اهلا"];
    private static readonly HashSet<string> FillWords = new(
        ("یک یه می خواهم میخواهم خوام میخوام خواهم دارید داری دارین چه چی را رو با برای تا زیر از و که هست است چند قیمت قیمتش ارزان ارزون خوب پیشنهاد لطفا بده کدام بهترین به من در کمتر حداکثر تومان تومن ریال میلیون هزار "
        + "a an the i me my want need looking for show do you have what which is are with under below less than to and or of good best cheap please price recommend find buy max million thousand euro eur dollar usd "
        + "ես եմ ուզում է մի որ կա ունե՞ք ունեք մինչև համար լավ էժան գին դրամ եվրո ich suche möchte brauche haben sie ein eine einen für mit bis unter und der die das gut günstig preis billig zeigen welche mir "
        + "ارید اريد هل لدیکم عندکم ما هی هو من الی في فی علی تحت اقل سعر رخیص جید افضل ابحث عن یورو دولار ملیون الف").Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    private static readonly string[] ArabicPrefixes = ["ال", "لل", "بال", "ل"];
    private static readonly string[] ContactKeys = ["phone", "email", "address"];

    public string Model => "demo";

    public async Task<AssistantRun> RunAsync(AssistantPrompt prompt, Func<string?, CancellationToken, Task> onText, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(onText);
        var script = Scripts.GetValueOrDefault(prompt.Locale, Scripts["en"]);
        var question = prompt.Turns[^1].Text;
        var words = SearchText.Words(SearchText.Normalize(question)).ToList();
        var answer = await AnswerAsync(prompt, script, question, words, cancellationToken);
        await onText(answer, cancellationToken);
        return new AssistantRun(answer, 0, 0);
    }

    public Task<AssistantHealth> CheckAsync(CancellationToken cancellationToken = default) => Task.FromResult(AssistantHealth.Demo);

    /// <summary>An Arabic word without what is written together with it ("the", "for the", "for").</summary>
    private static string WithoutArticle(string word) =>
        ArabicPrefixes.FirstOrDefault(p => word.Length > p.Length + 2 && word.StartsWith(p, StringComparison.Ordinal)) is { } prefix ? word[prefix.Length..] : word;

    private static async Task<string> AnswerAsync(AssistantPrompt prompt, Script script, string question, List<string> words, CancellationToken cancellationToken)
    {
        async Task<JsonElement> AskAsync(string tool, object arguments) =>
            JsonElement.Parse(await prompt.Tools.Single(t => t.Name == tool).RunAsync(JsonSerializer.SerializeToElement(arguments), cancellationToken));
        bool About(string[] some) => words.Any(w => some.Select(SearchText.Normalize).Any(s => w.StartsWith(s, StringComparison.Ordinal) || WithoutArticle(w).StartsWith(s, StringComparison.Ordinal)));

        string Local(string text) => prompt.Locale == "fa" ? PersianNumbers(text) : text;

        if (About(HumanWords))
        {
            await AskAsync("offer_human", new { });
            return script.Human;
        }
        if (About(OrderWords))
        {
            var number = words.Select(w => long.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).FirstOrDefault(n => n > 0);
            var orders = await AskAsync("get_my_orders", number > 0 ? new { number } : new { });
            if (orders.TryGetProperty("signed_in", out _))
                return script.SignIn;
            if (number > 0)
                return orders.TryGetProperty("status", out _) ? Local(Line(script, orders)) : "";
            return orders.GetProperty("orders").EnumerateArray().ToList() is { Count: > 0 } list ? string.Join('\n', list.Select(o => "- " + Local(Line(script, o)))) : script.NoOrders;
        }
        var givesBack = About(ReturnWords) || words.Contains("پس"); // "پس بدهم": two words
        if (givesBack || About(DeliveryWords) || About(PayWords) || About(ContactWords))
        {
            var shop = await AskAsync("get_shop_info", new { });
            if (givesBack)
                return new string(Text(shop, "returns").SkipWhile(c => !char.IsAsciiDigit(c)).TakeWhile(char.IsAsciiDigit).ToArray()) is { Length: > 0 } days ? Fill(script.Returns, Local(days)) : "";
            if (About(DeliveryWords))
                return shop.GetProperty("delivery").EnumerateArray().ToList() is { Count: > 0 } ways
                    ? script.Delivery + "\n\n" + string.Join('\n', ways.Select(w => $"- **{Text(w, "name")}**: {Local(Text(w, "cost"))}{(Text(w, "days") is { Length: > 0 } days ? $" ({Fill(script.Days, Local(days))})" : "")}")) : "";
            if (About(PayWords))
                return shop.GetProperty("pay_with").EnumerateArray().Select(p => p.GetString()).ToList() is { Count: > 0 } pay ? Fill(script.Pay, string.Join(", ", pay)) : "";
            var contact = shop.GetProperty("contact");
            return string.Join(", ", ContactKeys.Select(k => Text(contact, k)).Where(t => t.Length > 0)) is { Length: > 0 } ways2 ? Fill(script.Contact, ways2) : "";
        }

        var amounts = AssistantAmounts.Find(question);
        var plain = new StringBuilder(question);
        foreach (var amount in amounts.OrderByDescending(a => a.Start))
            plain.Remove(amount.Start, amount.End - amount.Start);
        var query = string.Join(' ', SearchText.Words(SearchText.Normalize(plain.ToString())).Where(w => !FillWords.Contains(w) && !HelloWords.Contains(w)).Take(4));
        if (query.Length == 0 && amounts.Count == 0 && About(HelloWords))
            return script.Hello;
        var found = await AskAsync("search_products", new { query, max_price = amounts.Count > 0 ? amounts.Max(a => a.Value) : (decimal?)null });
        if (!found.TryGetProperty("products", out var products) || found.TryGetProperty("note", out _) && amounts.Count > 0)
            return "";
        return script.Found + "\n\n" + string.Join('\n', products.EnumerateArray().Take(4).Select(p => $"- **{Text(p, "name")}**: {Local(Text(p, "price"))}"));
    }

    /// <summary>"159,000,000" as Persian texts write it, like the cards below the answer.</summary>
    private static string PersianNumbers(string text) => string.Concat(text.Select((c, i) =>
        char.IsAsciiDigit(c) ? (char)('۰' + (c - '0'))
        : i > 0 && i < text.Length - 1 && char.IsAsciiDigit(text[i - 1]) && char.IsAsciiDigit(text[i + 1]) ? c switch { ',' => '٬', '.' => '٫', _ => c }
        : c));

    private static string Line(Script script, JsonElement order) => Fill(script.Order, order.GetProperty("number").GetInt64(), Text(order, "status"), Text(order, "total"));

    private static string Fill(string template, params object[] values) => string.Format(CultureInfo.InvariantCulture, template, values);

    private static string Text(JsonElement from, string name) => from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
