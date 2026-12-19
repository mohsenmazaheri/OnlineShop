using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Sales;

/// <summary>What the shop itself is told about.</summary>
public enum ShopAlert
{
    /// <summary>A customer placed an order (it may still wait for its payment).</summary>
    Placed,

    /// <summary>An online payment arrived: the order is ready to be sent.</summary>
    Paid,

    /// <summary>A customer asked to return items (the detail is the return's name, R-3).</summary>
    ReturnRequested,

    /// <summary>Something needs a person, e.g. money arrived for an order that could no longer be paid (the detail says what).</summary>
    NeedsAttention,
}

/// <summary>
/// Emails the shop's contact address (store settings) about new orders, online payments, return requests and payments
/// that need a person, in the shop's default language with a link into the back office. Off when the admin turned
/// order alerts off or set no contact address. A message that cannot be sent never undoes anything: it is logged.
/// </summary>
public sealed partial class ShopAlerts(
    IApplicationDbContext db,
    IEmailSender email,
    IOptions<StoreOptions> store,
    IStoreSettings settings,
    ILogger<ShopAlerts> logger)
{
    /// <summary>Emails the alert about the order; does nothing while alerts are off, and only logs a failure.</summary>
    public async Task SendAsync(long number, ShopAlert alert, string? detail = null, CancellationToken cancellationToken = default)
    {
        var values = settings.Values;
        if (!values.OrderAlerts || values.ContactEmail is not { Length: > 0 } shop)
            return;
        var order = await db.Orders.AsNoTracking().Where(o => o.Number == number)
            .Select(o => new { o.Number, o.Total, o.Currency, o.Email, o.PhoneNumber, o.RecipientName })
            .FirstOrDefaultAsync(cancellationToken);
        if (order is null)
            return;

        var locale = store.Value.DefaultLocale;
        var symbol = (await OrderQueries.SymbolsAsync(db, cancellationToken)).GetValueOrDefault(order.Currency);
        var link = new Uri($"{store.Value.PublicUrl.TrimEnd('/')}/{locale}/admin/orders/{order.Number}");
        var customer = string.Join(" · ", new[] { order.RecipientName, order.Email, order.PhoneNumber }.Where(v => !string.IsNullOrWhiteSpace(v)));
        var message = ShopAlertEmails.Create(alert, locale, shop, settings.Name, order.Number,
            OrderNotifier.FormatTotal(order.Total, order.Currency, locale, symbol), customer, detail, link, order.Email);
        try
        {
            await email.SendAsync(message, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(logger, number, alert, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The shop alert about order {Number} ({Alert}) could not be sent.")]
    private static partial void LogFailed(ILogger logger, long number, ShopAlert alert, Exception exception);
}

/// <summary>The shop alerts' texts per language (English for a language without its own).</summary>
public static class ShopAlertEmails
{
    private sealed record Texts(string Placed, string Paid, string ReturnRequested, string NeedsAttention, string Total, string Customer, string Action);

    private static readonly Dictionary<string, Texts> ByLocale = new(StringComparer.Ordinal)
    {
        ["fa"] = new("سفارش تازهٔ {0} (در انتظار پرداخت)", "سفارش {0} پرداخت شد و آمادهٔ ارسال است", "درخواست مرجوعی {1} برای سفارش {0}", "سفارش {0} به رسیدگی نیاز دارد", "مبلغ:", "مشتری:", "باز کردن سفارش در پنل"),
        ["en"] = new("New order {0} (awaiting payment)", "Order {0} is paid and ready to send", "Return {1} requested for order {0}", "Order {0} needs your attention", "Total:", "Customer:", "Open the order in the back office"),
        ["hy"] = new("Նոր պատվեր {0} (սպասում է վճարման)", "{0} պատվերը վճարված է և պատրաստ է առաքման", "Վերադարձի հայտ {1} {0} պատվերի համար", "{0} պատվերը ձեր ուշադրության կարիքն ունի", "Գումար՝", "Հաճախորդ՝", "Բացել պատվերը վահանակում"),
        ["de"] = new("Neue Bestellung {0} (Zahlung ausstehend)", "Bestellung {0} ist bezahlt und versandbereit", "Rücksendung {1} zu Bestellung {0} beantragt", "Bestellung {0} braucht Ihre Aufmerksamkeit", "Summe:", "Kunde:", "Bestellung im Verwaltungsbereich öffnen"),
        ["ar"] = new("طلب جديد {0} (بانتظار الدفع)", "تم دفع الطلب {0} وهو جاهز للشحن", "طلب إرجاع {1} للطلب {0}", "الطلب {0} يحتاج إلى متابعتك", "المبلغ:", "العميل:", "فتح الطلب في لوحة الإدارة"),
    };

    private static readonly HashSet<string> RtlLocales = new(["fa", "ar"], StringComparer.Ordinal);

    /// <param name="customer">Name, email and phone as one line (may be empty).</param>
    /// <param name="replyTo">The customer's email, so a reply from the shop's mailbox reaches them.</param>
    public static EmailMessage Create(
        ShopAlert alert, string locale, string to, string storeName, long number, string total, string customer, string? detail, Uri adminLink, string? replyTo)
    {
        ArgumentNullException.ThrowIfNull(adminLink);
        var (effective, text) = ByLocale.TryGetValue(locale, out var t) ? (locale, t) : ("en", ByLocale["en"]);
        var template = alert switch
        {
            ShopAlert.Placed => text.Placed,
            ShopAlert.Paid => text.Paid,
            ShopAlert.ReturnRequested => text.ReturnRequested,
            _ => text.NeedsAttention,
        };
        var subject = string.Format(CultureInfo.InvariantCulture, template, number, detail ?? "");
        var lines = new List<string> { $"{text.Total} {total}" };
        if (customer.Length > 0)
            lines.Add($"{text.Customer} {customer}");
        if (alert == ShopAlert.NeedsAttention && !string.IsNullOrWhiteSpace(detail))
            lines.Add(detail);

        var plain = $"{subject}\n\n{string.Join('\n', lines)}\n\n{adminLink.AbsoluteUri}\n\n— {storeName}";
        var dir = RtlLocales.Contains(effective) ? "rtl" : "ltr";
        var body = string.Concat(lines.Select(l => $"<p style=\"margin:4px 0\">{E(l)}</p>"));
        var html = $"<!doctype html><html lang=\"{effective}\" dir=\"{dir}\"><body style=\"font-family:Tahoma,Arial,sans-serif;line-height:1.7\">" +
                   $"<p><strong>{E(subject)}</strong></p>{body}" +
                   $"<p><a href=\"{E(adminLink.AbsoluteUri)}\" style=\"display:inline-block;padding:10px 18px;background:#0f766e;color:#ffffff;border-radius:8px;text-decoration:none\">{E(text.Action)}</a></p>" +
                   $"<p style=\"color:#6b6b76;font-size:13px\">— {E(storeName)}</p></body></html>";
        return new EmailMessage(to, $"{subject} · {storeName}", plain, html, ReplyTo: string.IsNullOrWhiteSpace(replyTo) ? null : replyTo);
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);
}
