using System.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Common;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Messaging;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Sales;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Customers;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.Infrastructure.Notifications;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

/// <summary>Shared set-up of the 10h services: one database, captured emails and push, a customer with a confirmed email.</summary>
public abstract class MessagingTestBase : IDisposable
{
    protected const string ShopEmail = "shop@shop.test";

    internal SqliteTestDatabase Database { get; } = new(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero));
    internal StoreOptions Store { get; } = new() { Locales = "fa,en", DefaultLocale = "fa", Currency = "EUR", PublicUrl = "https://shop.test" };
    internal FakeAccountIdentity Accounts { get; } = new();
    internal CapturingEmailSender Emails { get; } = new();
    internal FakeWebPushSender Push { get; } = new();
    internal ISignedTokens Tokens { get; }
    internal IStoreSettings Settings => TestStoreSettings.For(Store, values: StoreSettingsValues.Defaults with { ContactEmail = ShopEmail });

    protected MessagingTestBase()
    {
        Tokens = new DataProtectionSignedTokens(new EphemeralDataProtectionProvider(), Database.Clock);
    }

    public void Dispose()
    {
        Database.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A customer row (for the foreign keys) and the account behind it.</summary>
    internal async Task<string> CustomerAsync(string email = "ali@example.com", bool confirmed = true, string locale = "en")
    {
        await using var db = Database.CreateContext();
        var user = TestData.User(email);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        Accounts.Users.Add(new FakeAccountIdentity.User(user.Id, email, null, "pw", locale) { EmailConfirmed = confirmed });
        return user.Id;
    }

    internal NewsletterService Newsletter(AppDbContext db) =>
        new(db, Emails, Tokens, Accounts, Settings, Options.Create(Store), Database.Clock, NullLogger<NewsletterService>.Instance);

    internal PushSubscriptionService PushService(AppDbContext db) =>
        new(db, Push, Options.Create(Store), NullLogger<PushSubscriptionService>.Instance);

    /// <summary>The query value of a link in an email body.</summary>
    internal static string TokenIn(string text, string path)
    {
        var start = text.IndexOf(path, StringComparison.Ordinal);
        Assert.True(start >= 0, $"No {path} link in the email.");
        var end = text.IndexOfAny([' ', '\n', '"', '<'], start);
        var url = new Uri(text[start..(end < 0 ? text.Length : end)], UriKind.RelativeOrAbsolute);
        var query = text[start..(end < 0 ? text.Length : end)];
        return HttpUtility.ParseQueryString(query[(query.IndexOf('?', StringComparison.Ordinal) + 1)..])["token"] ?? throw new InvalidOperationException(url.ToString());
    }
}

public sealed class NewsletterServiceTests : MessagingTestBase
{
    [Fact]
    public async Task Signing_up_sends_a_confirmation_link_and_only_its_use_adds_the_address()
    {
        await using var db = Database.CreateContext();
        var newsletter = Newsletter(db);

        Assert.True((await newsletter.SubscribeAsync(new NewsletterRequest(" Ali@Example.com ", "en", "footer"))).IsSuccess);
        var mail = Assert.Single(Emails.Sent);
        Assert.Equal("ali@example.com", mail.To);
        Assert.Contains("https://shop.test/en/newsletter/confirm?token=", mail.TextBody, StringComparison.Ordinal);
        var stored = await db.NewsletterSubscribers.AsNoTracking().SingleAsync();
        Assert.Equal((NewsletterStatus.Pending, "en", "footer"), (stored.Status, stored.Locale, stored.Source));

        // Asking again soon sends nothing more (a form cannot flood a mailbox), with the same answer.
        Assert.True((await newsletter.SubscribeAsync(new NewsletterRequest("ali@example.com", "en"))).IsSuccess);
        Assert.Single(Emails.Sent);

        var token = TokenIn(mail.TextBody, "https://shop.test/en/newsletter/confirm");
        Assert.Equal(NewsletterService.LinkInvalidCode, (await newsletter.ConfirmAsync("nonsense")).Error!.Code);
        Assert.True((await newsletter.ConfirmAsync(token)).IsSuccess);
        Assert.True((await newsletter.ConfirmAsync(token)).IsSuccess);
        var confirmed = await db.NewsletterSubscribers.AsNoTracking().SingleAsync();
        Assert.Equal((NewsletterStatus.Confirmed, Database.Clock.GetUtcNow().UtcDateTime), (confirmed.Status, confirmed.ConfirmedUtc));

        // A confirmed address gets no new email: the answer tells nobody who is on the list.
        Database.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await newsletter.SubscribeAsync(new NewsletterRequest("ali@example.com"))).IsSuccess);
        Assert.Single(Emails.Sent);
        Assert.Equal(NewsletterService.EmailInvalidCode, (await newsletter.SubscribeAsync(new NewsletterRequest("not an email"))).Error!.Code);
    }

    [Fact]
    public async Task A_confirmation_link_expires_after_seven_days()
    {
        await using var db = Database.CreateContext();
        var newsletter = Newsletter(db);
        await newsletter.SubscribeAsync(new NewsletterRequest("ali@example.com", "fa"));
        var token = TokenIn(Emails.Sent[0].TextBody, "https://shop.test/fa/newsletter/confirm");

        Database.Clock.Advance(NewsletterService.ConfirmationLifetime + TimeSpan.FromMinutes(1));

        Assert.Equal(NewsletterService.LinkInvalidCode, (await newsletter.ConfirmAsync(token)).Error!.Code);
        // Signing up again sends a fresh link.
        await newsletter.SubscribeAsync(new NewsletterRequest("ali@example.com", "fa"));
        Assert.Equal(2, Emails.Sent.Count);
        Assert.True((await newsletter.ConfirmAsync(TokenIn(Emails.Sent[1].TextBody, "https://shop.test/fa/newsletter/confirm"))).IsSuccess);
    }

    [Fact]
    public async Task The_export_carries_unsubscribe_links_that_work_without_signing_in()
    {
        await using var db = Database.CreateContext();
        db.NewsletterSubscribers.AddRange(
            new NewsletterSubscriber { Email = "ali@example.com", Locale = "fa", Status = NewsletterStatus.Confirmed, ConfirmedUtc = Database.Clock.GetUtcNow().UtcDateTime, Source = "footer" },
            new NewsletterSubscriber { Email = "=cmd@example.com", Locale = "en", Status = NewsletterStatus.Confirmed, ConfirmedUtc = Database.Clock.GetUtcNow().UtcDateTime, Source = "account" },
            new NewsletterSubscriber { Email = "wait@example.com", Locale = "en", Status = NewsletterStatus.Pending });
        await db.SaveChangesAsync();
        var newsletter = Newsletter(db);

        var csv = await newsletter.ExportCsvAsync();
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("email,locale,confirmed_utc,source,unsubscribe_url,list_unsubscribe_post_url", lines[0]);
        Assert.Equal(3, lines.Length);
        var ali = lines.Single(l => l.StartsWith("ali@", StringComparison.Ordinal));
        Assert.StartsWith("ali@example.com,fa,2026-12-16T09:00:00Z,footer,https://shop.test/fa/unsubscribe?list=newsletter&token=", ali, StringComparison.Ordinal);
        // A cell that a spreadsheet would run as a formula is defused.
        Assert.Contains(lines, l => l.StartsWith("'=cmd@example.com,", StringComparison.Ordinal));

        var oneClick = ali.Split(',')[5];
        Assert.StartsWith("https://shop.test/api/v1/newsletter/unsubscribe?token=", oneClick, StringComparison.Ordinal);
        Assert.True((await newsletter.UnsubscribeAsync(HttpUtility.ParseQueryString(new Uri(oneClick).Query)["token"])).IsSuccess);
        var left = await db.NewsletterSubscribers.AsNoTracking().SingleAsync(s => s.Email == "ali@example.com");
        Assert.Equal((NewsletterStatus.Unsubscribed, Database.Clock.GetUtcNow().UtcDateTime), (left.Status, left.UnsubscribedUtc));
        Assert.Equal(NewsletterService.LinkInvalidCode, (await newsletter.UnsubscribeAsync("forged")).Error!.Code);
        // A confirmation token is not an unsubscribe token.
        Assert.Equal(NewsletterService.LinkInvalidCode, (await newsletter.UnsubscribeAsync(Tokens.Create(NewsletterService.ConfirmPurpose, left.Id.ToString("N")))).Error!.Code);

        var page = await newsletter.ListAsync(null, "EXAMPLE", 1);
        Assert.Equal((3, new NewsletterCounts(1, 1, 1)), (page.Total, page.Counts));
        Assert.Equal(["wait@example.com"], (await newsletter.ListAsync(NewsletterStatus.Pending, null, 1)).Items.Select(i => i.Email));
        Assert.True((await newsletter.DeleteAsync(left.Id)).IsSuccess);
        Assert.Equal(NewsletterService.NotFoundCode, (await newsletter.DeleteAsync(left.Id)).Error!.Code);
        Assert.Equal(2, await db.NewsletterSubscribers.CountAsync());
    }

    [Fact]
    public async Task Customers_with_a_confirmed_email_join_from_their_account_without_a_link()
    {
        var confirmed = await CustomerAsync("ali@example.com");
        var unconfirmed = await CustomerAsync("sara@example.com", confirmed: false);
        await using var db = Database.CreateContext();
        var newsletter = Newsletter(db);

        Assert.Equal(new AccountNewsletterView("ali@example.com", true, null), await newsletter.AccountAsync(confirmed));
        var joined = (await newsletter.SetAccountAsync(confirmed, new AccountNewsletterRequest(true, "fa"))).Value;
        Assert.Equal(NewsletterStatus.Confirmed, joined.Status);
        Assert.Empty(Emails.Sent);
        Assert.Equal(("account", "fa"), await db.NewsletterSubscribers.Select(s => new ValueTuple<string, string>(s.Source, s.Locale)).SingleAsync());
        Assert.Equal(NewsletterStatus.Unsubscribed, (await newsletter.SetAccountAsync(confirmed, new AccountNewsletterRequest(false))).Value.Status);

        Assert.Equal(NewsletterService.EmailUnconfirmedCode, (await newsletter.SetAccountAsync(unconfirmed, new AccountNewsletterRequest(true))).Error!.Code);
        // Leaving always works (nothing to leave here).
        Assert.True((await newsletter.SetAccountAsync(unconfirmed, new AccountNewsletterRequest(false))).IsSuccess);
    }

    [Theory]
    [InlineData(" Ali@Example.COM ", "ali@example.com")]
    [InlineData("a.b+c@sub.example.ir", "a.b+c@sub.example.ir")]
    [InlineData("Ali <ali@example.com>", null)]
    [InlineData("ali@localhost", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Addresses_are_normalized_or_refused(string? input, string? expected) =>
        Assert.Equal(expected, NewsletterService.Normalize(input));
}

public sealed class WishlistAlertServiceTests : MessagingTestBase
{
    private WishlistAlertService Alerts(AppDbContext db) =>
        new(db, new ProductQueries(db), Accounts, Emails, PushService(db), Tokens, Settings, Options.Create(Store), Database.Clock, NullLogger<WishlistAlertService>.Instance);

    private async Task<(Guid Id, long Number)> ProductAsync(string sku, decimal price, int stock)
    {
        await using var db = Database.CreateContext();
        var product = await TestData.SaveProductAsync(db, sku);
        product.Price = price;
        product.Stock = stock;
        product.IsPublished = true;
        product.Slug = sku.ToLowerInvariant();
        await db.SaveChangesAsync();
        return (product.Id, product.PublicNumber);
    }

    private async Task SetAsync(Guid id, decimal price, int stock)
    {
        await using var db = Database.CreateContext();
        await db.Products.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Price, price).SetProperty(p => p.Stock, stock));
    }

    [Fact]
    public async Task Customers_hear_once_a_day_when_wishlist_products_come_back_or_get_cheaper()
    {
        var customer = await CustomerAsync();
        var phone = await ProductAsync("PHONE", 300, stock: 0);
        var case_ = await ProductAsync("CASE", 20, stock: 5);
        await using var db = Database.CreateContext();
        var wishlist = new WishlistService(db, new ProductQueries(db), Database.Clock);
        await wishlist.AddAsync(customer, phone.Number);
        await wishlist.AddAsync(customer, case_.Number);
        var alerts = Alerts(db);

        // Off: nothing is sent.
        await SetAsync(phone.Id, 300, stock: 3);
        Assert.Equal(0, await alerts.RunAsync());

        Assert.True((await alerts.SetAsync(customer, new WishlistAlertRequest(true, "en"))).Value.On);
        // Switching on takes the list as seen today: the phone is already back, which is no news.
        Assert.Equal(0, await alerts.RunAsync());

        await SetAsync(phone.Id, 300, stock: 0);
        Assert.Equal(0, await alerts.RunAsync());
        await SetAsync(phone.Id, 250, stock: 2);
        await SetAsync(case_.Id, 15, stock: 5);
        Assert.Equal(1, await alerts.RunAsync());

        var mail = Assert.Single(Emails.Sent);
        Assert.Equal("ali@example.com", mail.To);
        Assert.Contains("Back in stock · 250 EUR", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("Now 15 EUR (was 20 EUR)", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains($"https://shop.test/en/p/{case_.Number}/case", mail.TextBody, StringComparison.Ordinal);
        Assert.Equal("List-Unsubscribe=One-Click", mail.Headers!["List-Unsubscribe-Post"]);
        Assert.StartsWith("<https://shop.test/api/v1/alerts/unsubscribe?token=", mail.Headers["List-Unsubscribe"], StringComparison.Ordinal);

        // Cheaper again within the day: told the next day, in one message.
        await SetAsync(case_.Id, 12, stock: 5);
        Assert.Equal(0, await alerts.RunAsync());
        Database.Clock.Advance(WishlistAlertService.MinimumGap);
        Assert.Equal(1, await alerts.RunAsync());
        Assert.Contains("Now 12 EUR (was 15 EUR)", Emails.Sent[1].TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain($"/p/{phone.Number}/", Emails.Sent[1].TextBody, StringComparison.Ordinal);

        // A rise and a fall back to the told price are not news.
        Database.Clock.Advance(WishlistAlertService.MinimumGap);
        await SetAsync(case_.Id, 18, stock: 5);
        Assert.Equal(0, await alerts.RunAsync());
        await SetAsync(case_.Id, 12, stock: 5);
        Assert.Equal(0, await alerts.RunAsync());

        // The one-click link stops them without signing in.
        var token = HttpUtility.ParseQueryString(new Uri(mail.Headers["List-Unsubscribe"].Trim('<', '>')).Query)["token"];
        Assert.Equal(WishlistAlertService.LinkInvalidCode, (await alerts.UnsubscribeAsync("forged")).Error!.Code);
        Assert.True((await alerts.UnsubscribeAsync(token)).IsSuccess);
        Assert.False((await alerts.GetAsync(customer)).On);
    }

    [Fact]
    public async Task The_worker_sends_due_alerts_and_survives_failures()
    {
        var customer = await CustomerAsync();
        var phone = await ProductAsync("PHONE", 300, stock: 2);
        await using (var db = Database.CreateContext())
        {
            await new WishlistService(db, new ProductQueries(db), Database.Clock).AddAsync(customer, phone.Number);
            await Alerts(db).SetAsync(customer, new WishlistAlertRequest(true, "en"));
        }
        await SetAsync(phone.Id, 200, stock: 2);
        var services = new ServiceCollection();
        services.AddScoped(_ => Database.CreateContext());
        services.AddScoped(sp => Alerts(sp.GetRequiredService<AppDbContext>()));
        await using var provider = services.BuildServiceProvider();

        await new WishlistAlertWorker(provider.GetRequiredService<IServiceScopeFactory>(), Database.Clock, NullLogger<WishlistAlertWorker>.Instance).RunOnceAsync(CancellationToken.None);

        Assert.Contains("Now 200 EUR (was 300 EUR)", Assert.Single(Emails.Sent).TextBody, StringComparison.Ordinal);
        // Without the services the run logs and returns.
        await using var empty = new ServiceCollection().BuildServiceProvider();
        await new WishlistAlertWorker(empty.GetRequiredService<IServiceScopeFactory>(), Database.Clock, NullLogger<WishlistAlertWorker>.Instance).RunOnceAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Alerts_need_a_confirmed_email()
    {
        var customer = await CustomerAsync(confirmed: false);
        await using var db = Database.CreateContext();
        var alerts = Alerts(db);

        Assert.Equal(new WishlistAlertView(false, false), await alerts.GetAsync(customer));
        Assert.Equal(WishlistAlertService.EmailUnconfirmedCode, (await alerts.SetAsync(customer, new WishlistAlertRequest(true))).Error!.Code);
        Assert.False((await alerts.SetAsync(customer, new WishlistAlertRequest(false))).Value.On);
    }
}

public sealed class ContactServiceTests : MessagingTestBase
{
    private sealed class FailingEmailSender : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) => throw new InvalidOperationException("SMTP down");
    }

    private ContactService Contact(AppDbContext db, IEmailSender? email = null) =>
        new(db, email ?? Emails, Accounts, new FixedCurrentUser("staff-1"), Settings, Options.Create(Store), Database.Clock, NullLogger<ContactService>.Instance);

    private static ContactRequest Message(string body = "Do you ship to Yerevan?", string email = "ali@example.com", string? website = null) =>
        new("Ali", email, "0912 123 4567", "Shipping", body, "en", website);

    [Fact]
    public async Task Messages_are_kept_numbered_and_forwarded_to_the_shop()
    {
        await using var db = Database.CreateContext();
        var contact = Contact(db);

        Assert.True((await contact.SubmitAsync(Message(), null)).IsSuccess);
        Assert.True((await contact.SubmitAsync(Message("Second question"), null)).IsSuccess);

        Assert.Equal([1L, 2L], await db.ContactMessages.OrderBy(m => m.Number).Select(m => m.Number).ToListAsync());
        var forwarded = Emails.Sent[0];
        Assert.Equal((ShopEmail, "ali@example.com"), (forwarded.To, forwarded.ReplyTo));
        Assert.Contains("Ali <ali@example.com>, 0912 123 4567", forwarded.TextBody, StringComparison.Ordinal);
        Assert.Contains("https://shop.test/fa/admin/messages/", forwarded.TextBody, StringComparison.Ordinal);
        // The sender gets no automatic receipt: the form cannot mail arbitrary addresses.
        Assert.DoesNotContain(Emails.Sent, m => m.To == "ali@example.com");
    }

    [Fact]
    public async Task Bad_input_bots_and_floods_are_refused()
    {
        await using var db = Database.CreateContext();
        var contact = Contact(db);

        Assert.Equal(ContactService.NameRequiredCode, (await contact.SubmitAsync(Message() with { Name = " " }, null)).Error!.Code);
        Assert.Equal(ContactService.EmailInvalidCode, (await contact.SubmitAsync(Message(email: "nope"), null)).Error!.Code);
        Assert.Equal(ContactService.SubjectRequiredCode, (await contact.SubmitAsync(Message() with { Subject = "" }, null)).Error!.Code);
        Assert.Equal(ContactService.BodyRequiredCode, (await contact.SubmitAsync(Message(body: "x"), null)).Error!.Code);
        Assert.Equal(ContactService.BodyRequiredCode, (await contact.SubmitAsync(Message(body: new string('a', ContactMessage.BodyMaxLength + 1)), null)).Error!.Code);

        // The hidden field: the bot hears "sent", nothing is kept or sent.
        Assert.True((await contact.SubmitAsync(Message(website: "http://spam.example"), null)).IsSuccess);
        Assert.Empty(Emails.Sent);
        Assert.False(await db.ContactMessages.AnyAsync());

        for (var i = 0; i < ContactService.MaxPerHour; i++)
            Assert.True((await contact.SubmitAsync(Message($"Question {i}"), null)).IsSuccess);
        var flood = (await contact.SubmitAsync(Message("One more"), null)).Error!;
        Assert.Equal((ErrorKind.TooManyRequests, ContactService.TooManyCode), (flood.Kind, flood.Code));
        Database.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await contact.SubmitAsync(Message("Next hour"), null)).IsSuccess);
    }

    [Fact]
    public async Task Staff_answer_by_email_and_keep_the_answer_only_when_it_went_out()
    {
        var customer = await CustomerAsync();
        await using var db = Database.CreateContext();
        await Contact(db).SubmitAsync(Message() with { Locale = "fa" }, customer);
        var id = await db.ContactMessages.Select(m => m.Id).SingleAsync();
        Accounts.Users.Add(new FakeAccountIdentity.User("staff-1", "staff@shop.test", null, "pw", "fa"));

        Assert.Equal(ContactService.SendFailedCode, (await Contact(db, new FailingEmailSender()).ReplyAsync(id, new ContactReplyRequest("We do."))).Error!.Code);
        Assert.False(await db.ContactReplies.AnyAsync());
        Assert.Equal(ContactService.ReplyRequiredCode, (await Contact(db).ReplyAsync(id, new ContactReplyRequest(" "))).Error!.Code);
        Assert.Equal(ContactService.NotFoundCode, (await Contact(db).ReplyAsync(Guid.NewGuid(), new ContactReplyRequest("Hi"))).Error!.Code);

        var detail = (await Contact(db).ReplyAsync(id, new ContactReplyRequest("We do, in 3 days."))).Value;
        Assert.Equal((ContactStatus.Answered, true), (detail.Status, detail.FromCustomer));
        Assert.Equal("We do, in 3 days.", Assert.Single(detail.Replies).Body);
        var answer = Emails.Sent.Last();
        Assert.Equal("ali@example.com", answer.To);
        // In the message's language, with the question quoted.
        Assert.Contains("dir=\"rtl\"", answer.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Do you ship to Yerevan?", answer.TextBody, StringComparison.Ordinal);

        Assert.Equal(ContactStatus.Closed, (await Contact(db).SetStatusAsync(id, new ContactStatusRequest(ContactStatus.Closed))).Value.Status);
        var page = await Contact(db).ListAsync(null, "#1", 1);
        Assert.Equal((1, 0, 1), (page.Total, page.NewCount, page.Items[0].Replies));
        Assert.Empty((await Contact(db).ListAsync(ContactStatus.New, null, 1)).Items);
        Assert.Single((await Contact(db).ListAsync(null, "Shipping", 1)).Items);
        Assert.Single((await Contact(db).ListAsync(null, "ALI@example.com", 1)).Items);
        Assert.Empty((await Contact(db).ListAsync(null, "nobody", 1)).Items);
    }
}

public sealed class OrderMessageServiceTests : MessagingTestBase
{
    private SalesKit Kit => _kit ??= new SalesKit(Database, Store, Accounts);
    private SalesKit? _kit;

    private OrderMessageService Messages(AppDbContext db) =>
        new(db, Kit.Notifier(db), Emails, new FixedCurrentUser("staff-1"), Settings, Options.Create(Store), Database.Clock, NullLogger<OrderMessageService>.Instance);

    private async Task<Guid> OrderAsync(string customer)
    {
        await using var db = Database.CreateContext();
        var order = new Order
        {
            CustomerId = customer, Number = 1001, OrderedUtc = Database.Clock.GetUtcNow().UtcDateTime, Locale = "en", Currency = "EUR", Total = 40,
            Status = OrderStatus.Paid, Email = "ali@example.com", RecipientName = "Ali", PhoneNumber = "+37491000000", CountryCode = "AM",
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    }

    [Fact]
    public async Task The_customer_and_the_shop_write_on_the_order_and_each_side_hears_of_it()
    {
        var customer = await CustomerAsync();
        var orderId = await OrderAsync(customer);
        await using var db = Database.CreateContext();
        var messages = Messages(db);

        Assert.Equal(OrderErrors.MessageRequired, (await messages.PostByCustomerAsync(orderId, new OrderMessageRequest("  "))).Error!.Code);
        Assert.True((await messages.PostByCustomerAsync(orderId, new OrderMessageRequest("Can you gift-wrap it?"))).IsSuccess);
        var toShop = Assert.Single(Emails.Sent);
        Assert.Equal((ShopEmail, "ali@example.com"), (toShop.To, toShop.ReplyTo));
        Assert.Contains("https://shop.test/fa/admin/orders/1001", toShop.TextBody, StringComparison.Ordinal);

        Assert.Equal(OrderErrors.NotFound, (await messages.PostByStaffAsync(9999, new OrderMessageRequest("Hi"))).Error!.Code);
        Assert.True((await messages.PostByStaffAsync(1001, new OrderMessageRequest("Yes, for free."))).IsSuccess);
        // The customer's answer comes from the order emails (Kit captures them).
        var toCustomer = Assert.Single(Kit.Emails.Sent);
        Assert.Equal("ali@example.com", toCustomer.To);
        Assert.Contains("Yes, for free.", toCustomer.TextBody, StringComparison.Ordinal);
        Assert.Contains("https://shop.test/en/account/orders/1001", toCustomer.TextBody, StringComparison.Ordinal);

        var events = await db.OrderEvents.AsNoTracking().OrderBy(e => e.CreatedUtc).Select(e => new { e.Kind, e.Text, e.IsInternal, e.ActorUserId }).ToListAsync();
        Assert.Equal([(OrderEventKind.CustomerMessage, "Can you gift-wrap it?", false, (string?)null), (OrderEventKind.StaffMessage, "Yes, for free.", false, "staff-1")],
            events.Select(e => (e.Kind, e.Text, e.IsInternal, e.ActorUserId)));
    }

    [Fact]
    public async Task A_customer_writes_at_most_ten_messages_a_day_per_order()
    {
        var customer = await CustomerAsync();
        var orderId = await OrderAsync(customer);
        await using var db = Database.CreateContext();
        var messages = Messages(db);

        for (var i = 0; i < OrderMessageService.MaxPerDay; i++)
        {
            Assert.True((await messages.PostByCustomerAsync(orderId, new OrderMessageRequest($"Message {i}"))).IsSuccess);
            Database.Clock.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.Equal(OrderErrors.MessageLimit, (await messages.PostByCustomerAsync(orderId, new OrderMessageRequest("Too many"))).Error!.Code);
        Database.Clock.Advance(TimeSpan.FromDays(1));
        Assert.True((await messages.PostByCustomerAsync(orderId, new OrderMessageRequest("Next day"))).IsSuccess);
    }
}

public sealed class CustomerEmailsTests
{
    private static readonly Uri Link = new("https://shop.test/x?a=1&b=2");

    [Theory]
    [InlineData("fa", "rtl")]
    [InlineData("ar", "rtl")]
    [InlineData("en", "ltr")]
    [InlineData("hy", "ltr")]
    [InlineData("de", "ltr")]
    [InlineData("xx", "ltr")]
    public void Every_language_has_its_texts_and_direction(string locale, string dir)
    {
        var lines = new[] { new AlertLine("<Phone>", Link, "10 EUR", "12 EUR", false) };
        var alert = CustomerEmails.WishlistAlert(locale, "a@b.co", "Shop", lines, Link, Link, Link);
        Assert.Contains($"dir=\"{dir}\"", alert.HtmlBody, StringComparison.Ordinal);
        // Names are encoded in HTML, the link keeps its query.
        Assert.Contains("&lt;Phone&gt;", alert.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("x?a=1&amp;b=2", alert.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Shop", alert.Subject, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(CustomerEmails.WishlistAlertPush(locale, "Shop", lines).Body));

        Assert.Contains("#7", CustomerEmails.ContactToShop(locale, "s@b.co", "Shop", 7, "Ali", "a@b.co", null, "Hi", "Body", Link).Subject, StringComparison.Ordinal);
        Assert.Contains("1001", CustomerEmails.OrderMessageToShop(locale, "s@b.co", "Shop", 1001, "Text", Link, null).Subject, StringComparison.Ordinal);
        Assert.Contains("Hi", CustomerEmails.ContactReply(locale, "a@b.co", "Shop", "Hi", "Answer", "Question").Subject, StringComparison.Ordinal);
        Assert.Contains("Answer", OrderMessages.Email(OrderNotice.Message, locale, "a@b.co", "Shop", new OrderMessageData(1001, "1 EUR", null, null, Link, Note: "Answer")).TextBody, StringComparison.Ordinal);
    }
}

public sealed class SignedTokensTests
{
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero));
    private readonly DataProtectionSignedTokens _tokens;

    public SignedTokensTests() => _tokens = new DataProtectionSignedTokens(new EphemeralDataProtectionProvider(), _clock);

    [Fact]
    public void A_token_carries_its_value_for_its_purpose_until_it_expires()
    {
        var lasting = _tokens.Create("a", "value-1");
        var expiring = _tokens.Create("a", "value|2", _clock.GetUtcNow().UtcDateTime.AddHours(1));

        Assert.Equal("value-1", _tokens.Read("a", lasting));
        Assert.Equal("value|2", _tokens.Read("a", expiring));
        Assert.Null(_tokens.Read("b", lasting));
        Assert.Null(_tokens.Read("a", lasting[..^3] + "xyz"));
        Assert.Null(_tokens.Read("a", null));
        Assert.Null(_tokens.Read("a", new string('a', 2000)));

        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Null(_tokens.Read("a", expiring));
        Assert.Equal("value-1", _tokens.Read("a", lasting));
    }
}
