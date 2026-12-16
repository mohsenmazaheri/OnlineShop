using System.Globalization;
using System.Net;
using OnlineShop.Application.Notifications;

namespace OnlineShop.Application.Messaging;

/// <summary>A wishlist product an alert tells about: back in stock, or cheaper than the customer last saw it.</summary>
public sealed record AlertLine(string Name, Uri Link, string Price, string? WasPrice, bool BackInStock);

/// <summary>
/// The emails of 10h in every supported language: wishlist alerts to customers, a contact message and an order message
/// to the shop, and staff's answer to a contact message. Plain and short like the other emails.
/// </summary>
public static class CustomerEmails
{
    private sealed record AlertText(string Subject, string Intro, string BackInStock, string Cheaper, string Action, string Why, string Stop);

    private sealed record ShopText(string ContactSubject, string OrderSubject, string From, string OrderIntro, string Action);

    private sealed record ReplyText(string Subject, string Yours);

    private static readonly Dictionary<string, AlertText> Alerts = new(StringComparer.Ordinal)
    {
        ["fa"] = new("خبر خوب از علاقه‌مندی‌های شما در {0}", "این کالاها از فهرست علاقه‌مندی‌های شما حالا موجود یا ارزان‌تر شده‌اند:", "دوباره موجود شد", "حالا {0} (پیش‌تر {1})", "دیدن علاقه‌مندی‌ها", "این پیام را می‌گیرید چون اعلان علاقه‌مندی‌ها را روشن کرده‌اید.", "دیگر نفرست"),
        ["en"] = new("Good news from your wishlist at {0}", "These products on your wishlist are now available or cheaper:", "Back in stock", "Now {0} (was {1})", "View your wishlist", "You get this because you turned on wishlist alerts.", "Stop these emails"),
        ["hy"] = new("Լավ լուր ձեր ցանկալիների ցուցակից {0}-ում", "Ձեր ցանկալիների այս ապրանքներն այժմ հասանելի են կամ ավելի էժան՝", "Կրկին առկա է", "Այժմ {0} (նախկինում {1})", "Դիտել ցանկալիները", "Դուք ստանում եք սա, քանի որ միացրել եք ցանկալիների ծանուցումները։", "Այլևս չուղարկել"),
        ["de"] = new("Gute Nachrichten von Ihrer Wunschliste bei {0}", "Diese Produkte Ihrer Wunschliste sind jetzt verfügbar oder günstiger:", "Wieder verfügbar", "Jetzt {0} (vorher {1})", "Wunschliste ansehen", "Sie erhalten dies, weil Sie Benachrichtigungen zur Wunschliste eingeschaltet haben.", "Keine solchen E-Mails mehr"),
        ["ar"] = new("أخبار سارة من قائمة أمنياتك في {0}", "أصبحت هذه المنتجات من قائمة أمنياتك متوفرة أو أرخص الآن:", "عاد إلى المخزون", "الآن {0} (كان {1})", "عرض قائمة الأمنيات", "تصلك هذه الرسالة لأنك فعّلت تنبيهات قائمة الأمنيات.", "إيقاف هذه الرسائل"),
    };

    private static readonly Dictionary<string, ShopText> Shop = new(StringComparer.Ordinal)
    {
        ["fa"] = new("پیام #{0} از {1}: {2}", "پیام مشتری دربارهٔ سفارش {0}", "از: {0}", "مشتری دربارهٔ سفارش {0} نوشت:", "باز کردن در پنل"),
        ["en"] = new("Message #{0} from {1}: {2}", "Customer message about order {0}", "From: {0}", "The customer wrote about order {0}:", "Open in the back office"),
        ["hy"] = new("Հաղորդագրություն #{0} {1}-ից՝ {2}", "Հաճախորդի հաղորդագրություն {0} պատվերի մասին", "Ումից՝ {0}", "Հաճախորդը գրել է {0} պատվերի մասին՝", "Բացել վահանակում"),
        ["de"] = new("Nachricht #{0} von {1}: {2}", "Kundennachricht zu Bestellung {0}", "Von: {0}", "Der Kunde hat zu Bestellung {0} geschrieben:", "Im Verwaltungsbereich öffnen"),
        ["ar"] = new("رسالة #{0} من {1}: {2}", "رسالة عميل بشأن الطلب {0}", "من: {0}", "كتب العميل بشأن الطلب {0}:", "الفتح في لوحة الإدارة"),
    };

    private static readonly Dictionary<string, ReplyText> Replies = new(StringComparer.Ordinal)
    {
        ["fa"] = new("پاسخ {0}: {1}", "پیام شما:"),
        ["en"] = new("{0} replied: {1}", "Your message:"),
        ["hy"] = new("{0}-ի պատասխանը՝ {1}", "Ձեր հաղորդագրությունը՝"),
        ["de"] = new("Antwort von {0}: {1}", "Ihre Nachricht:"),
        ["ar"] = new("رد {0}: {1}", "رسالتك:"),
    };

    private static readonly HashSet<string> RtlLocales = new(["fa", "ar"], StringComparer.Ordinal);

    private const string ButtonStyle = "display:inline-block;padding:10px 18px;background:#0f766e;color:#ffffff;border-radius:8px;text-decoration:none";
    private const string QuoteStyle = "padding:10px;background:#f4f4f5;border-radius:8px;white-space:pre-wrap";

    /// <summary>
    /// The wishlist alert, with <c>List-Unsubscribe</c> + <c>List-Unsubscribe-Post</c> (RFC 8058) so mail clients
    /// offer a one-click stop that needs no sign-in.
    /// </summary>
    public static EmailMessage WishlistAlert(string locale, string to, string storeName, IReadOnlyList<AlertLine> lines, Uri wishlist, Uri stopPage, Uri oneClick)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(stopPage);
        ArgumentNullException.ThrowIfNull(oneClick);
        var (effective, text) = Pick(Alerts, locale);
        var subject = Fill(text.Subject, storeName);
        string state(AlertLine line) => line.BackInStock || line.WasPrice is null ? $"{text.BackInStock} · {line.Price}" : Fill(text.Cheaper, line.Price, line.WasPrice);

        var plain = new System.Text.StringBuilder().Append(text.Intro).Append("\n\n");
        foreach (var line in lines)
            plain.Append("• ").Append(line.Name).Append(" — ").Append(state(line)).Append('\n').Append(line.Link.AbsoluteUri).Append('\n');
        plain.Append('\n').Append(wishlist.AbsoluteUri).Append("\n\n— ").Append(storeName).Append("\n\n").Append(text.Why).Append(' ').Append(text.Stop).Append(": ").Append(stopPage.AbsoluteUri);

        var items = string.Concat(lines.Select(line =>
            $"<li style=\"margin-bottom:8px\"><a href=\"{E(line.Link.AbsoluteUri)}\">{E(line.Name)}</a><br><span style=\"color:#0f766e\">{E(state(line))}</span></li>"));
        var html = Html(effective,
            $"<p>{E(text.Intro)}</p><ul>{items}</ul>" +
            $"<p><a href=\"{E(wishlist.AbsoluteUri)}\" style=\"{ButtonStyle}\">{E(text.Action)}</a></p><p>— {E(storeName)}</p>" +
            $"<p style=\"color:#6b6b76;font-size:12px\">{E(text.Why)} <a href=\"{E(stopPage.AbsoluteUri)}\">{E(text.Stop)}</a></p>");
        var headers = new Dictionary<string, string>
        {
            ["List-Unsubscribe"] = $"<{oneClick.AbsoluteUri}>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        };
        return new EmailMessage(to, subject, plain.ToString(), html, headers);
    }

    /// <summary>The push notification of the same alert.</summary>
    public static (string Title, string Body) WishlistAlertPush(string locale, string storeName, IReadOnlyList<AlertLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var (_, text) = Pick(Alerts, locale);
        return (Fill(text.Subject, storeName), string.Join(RtlLocales.Contains(locale) ? "، " : ", ", lines.Select(l => l.Name)));
    }

    /// <summary>A contact form message to the shop's address (answering it in the mail client goes to the sender).</summary>
    public static EmailMessage ContactToShop(string locale, string to, string storeName, long number, string name, string senderEmail, string? phone, string subject, string body, Uri adminLink)
    {
        ArgumentNullException.ThrowIfNull(adminLink);
        var (effective, text) = Pick(Shop, locale);
        var from = Fill(text.From, string.IsNullOrWhiteSpace(phone) ? $"{name} <{senderEmail}>" : $"{name} <{senderEmail}>, {phone}");
        var plain = $"{from}\n\n{body}\n\n{adminLink.AbsoluteUri}\n\n— {storeName}";
        var html = Html(effective, $"<p>{E(from)}</p><p style=\"{QuoteStyle}\">{E(body)}</p><p><a href=\"{E(adminLink.AbsoluteUri)}\" style=\"{ButtonStyle}\">{E(text.Action)}</a></p>");
        return new EmailMessage(to, Fill(text.ContactSubject, number, name, subject), plain, html, ReplyTo: senderEmail);
    }

    /// <summary>A customer's message on an order, to the shop's address.</summary>
    public static EmailMessage OrderMessageToShop(string locale, string to, string storeName, long orderNumber, string message, Uri adminLink, string? customerEmail)
    {
        ArgumentNullException.ThrowIfNull(adminLink);
        var (effective, text) = Pick(Shop, locale);
        var intro = Fill(text.OrderIntro, orderNumber);
        var plain = $"{intro}\n\n{message}\n\n{adminLink.AbsoluteUri}\n\n— {storeName}";
        var html = Html(effective, $"<p>{E(intro)}</p><p style=\"{QuoteStyle}\">{E(message)}</p><p><a href=\"{E(adminLink.AbsoluteUri)}\" style=\"{ButtonStyle}\">{E(text.Action)}</a></p>");
        return new EmailMessage(to, Fill(text.OrderSubject, orderNumber), plain, html, ReplyTo: customerEmail);
    }

    /// <summary>Staff's answer to a contact message, with the customer's message quoted below.</summary>
    public static EmailMessage ContactReply(string locale, string to, string storeName, string subject, string reply, string original)
    {
        var (effective, text) = Pick(Replies, locale);
        var plain = $"{reply}\n\n— {storeName}\n\n{text.Yours}\n{original}";
        var html = Html(effective,
            $"<p style=\"white-space:pre-wrap\">{E(reply)}</p><p>— {E(storeName)}</p>" +
            $"<p style=\"color:#6b6b76;font-size:13px\">{E(text.Yours)}</p><p style=\"{QuoteStyle};color:#6b6b76;font-size:13px\">{E(original)}</p>");
        return new EmailMessage(to, Fill(text.Subject, storeName, subject), plain, html);
    }

    private static (string Locale, T Text) Pick<T>(Dictionary<string, T> texts, string locale) =>
        texts.TryGetValue(locale, out var text) ? (locale, text) : ("en", texts["en"]);

    private static string Fill(string template, params object?[] values) => string.Format(CultureInfo.InvariantCulture, template, values);

    private static string E(string value) => WebUtility.HtmlEncode(value);

    private static string Html(string locale, string body) =>
        $"<!doctype html><html lang=\"{locale}\" dir=\"{(RtlLocales.Contains(locale) ? "rtl" : "ltr")}\"><body style=\"font-family:Tahoma,Arial,sans-serif;line-height:1.7\">{body}</body></html>";
}
