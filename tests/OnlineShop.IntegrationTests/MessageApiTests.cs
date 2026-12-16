using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Web;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Messaging;
using OnlineShop.Domain.Customers;

namespace OnlineShop.IntegrationTests;

/// <summary>Newsletter, contact inbox and account email preferences (10h) on PostgreSQL.</summary>
public sealed class MessageApiTests(CatalogAdminApiTests.AdminFactory factory) : IClassFixture<CatalogAdminApiTests.AdminFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private async Task<HttpClient> AdminAsync()
    {
        var client = factory.CreateClient();
        (await client.PostAsJsonAsync("/api/v1/account/login",
            new LoginRequest(CatalogAdminApiTests.AdminFactory.AdminEmail, CatalogAdminApiTests.AdminFactory.AdminPassword, false))).EnsureSuccessStatusCode();
        return client;
    }

    private static string Token(string url) => HttpUtility.ParseQueryString(new Uri(url).Query)["token"]!;

    [Fact]
    public async Task A_visitor_joins_the_newsletter_by_link_and_leaves_with_one_click()
    {
        using var admin = await AdminAsync();
        using var visitor = factory.CreateClient();
        var email = $"news-{Guid.NewGuid():N}@example.com";

        Assert.Equal(HttpStatusCode.Accepted, (await visitor.PostAsJsonAsync("/api/v1/newsletter", new NewsletterRequest(email.ToUpperInvariant(), "en", "footer"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsJsonAsync("/api/v1/newsletter", new NewsletterRequest("nope"))).StatusCode);
        var mail = Assert.Single(factory.Emails.Sent, m => m.To == email);
        var confirmUrl = mail.TextBody.Split('\n').Select(l => l.Trim()).Single(l => l.Contains("/en/newsletter/confirm?token=", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsJsonAsync("/api/v1/newsletter/confirm", new NewsletterTokenRequest("forged"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await visitor.PostAsJsonAsync("/api/v1/newsletter/confirm", new NewsletterTokenRequest(Token(confirmUrl)))).StatusCode);

        var list = await ReadAsync<SubscriberPage>(await admin.GetAsync($"/api/v1/admin/newsletter?q={Uri.EscapeDataString(email)}"));
        Assert.Equal(NewsletterStatus.Confirmed, Assert.Single(list.Items).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/v1/admin/newsletter")).StatusCode);

        var csv = await admin.GetAsync("/api/v1/admin/newsletter/export.csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var row = (await csv.Content.ReadAsStringAsync()).Split("\r\n").Single(l => l.StartsWith(email, StringComparison.Ordinal));
        var oneClick = new Uri(row.Split(',')[5]);

        // What a mail client sends (RFC 8058): a form POST to the link, no Origin header, no cookie.
        using var mailClient = factory.CreateClient();
        var left = await mailClient.PostAsync(oneClick.PathAndQuery, new FormUrlEncodedContent([new("List-Unsubscribe", "One-Click")]));
        Assert.Equal(HttpStatusCode.NoContent, left.StatusCode);
        list = await ReadAsync<SubscriberPage>(await admin.GetAsync($"/api/v1/admin/newsletter?q={Uri.EscapeDataString(email)}"));
        Assert.Equal(NewsletterStatus.Unsubscribed, Assert.Single(list.Items).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/admin/newsletter/{list.Items[0].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/v1/admin/newsletter/{list.Items[0].Id}")).StatusCode);
    }

    [Fact]
    public async Task Contact_messages_reach_the_inbox_and_staff_answer_by_email()
    {
        using var admin = await AdminAsync();
        using var visitor = factory.CreateClient();
        var email = $"ask-{Guid.NewGuid():N}@example.com";

        Assert.Equal(HttpStatusCode.BadRequest,
            (await visitor.PostAsJsonAsync("/api/v1/contact", new ContactRequest("", email, null, "Hi", "Question body", "en"))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted,
            (await visitor.PostAsJsonAsync("/api/v1/contact", new ContactRequest("Sara", email, null, "Delivery time", "How long does delivery take?", "en"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/v1/admin/messages")).StatusCode);

        var inbox = await ReadAsync<ContactPage>(await admin.GetAsync($"/api/v1/admin/messages?q={Uri.EscapeDataString(email)}"));
        var summary = Assert.Single(inbox.Items);
        Assert.Equal((ContactStatus.New, "Delivery time"), (summary.Status, summary.Subject));

        var answered = await ReadAsync<ContactDetail>(await admin.PostAsJsonAsync($"/api/v1/admin/messages/{summary.Id}/reply", new ContactReplyRequest("Two to three days.")));
        Assert.Equal(ContactStatus.Answered, answered.Status);
        var reply = Assert.Single(factory.Emails.Sent, m => m.To == email);
        Assert.Contains("Two to three days.", reply.TextBody, StringComparison.Ordinal);

        var closed = await ReadAsync<ContactDetail>(await admin.PutAsJsonAsync($"/api/v1/admin/messages/{summary.Id}/status", new ContactStatusRequest(ContactStatus.Closed)));
        Assert.Equal(ContactStatus.Closed, closed.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/admin/messages/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Customers_choose_newsletter_and_wishlist_alerts_in_their_account()
    {
        using var admin = await AdminAsync();
        using var visitor = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/v1/account/newsletter")).StatusCode);

        var joined = await ReadAsync<AccountNewsletterView>(await admin.PutAsJsonAsync("/api/v1/account/newsletter", new AccountNewsletterRequest(true, "fa")));
        Assert.Equal((true, NewsletterStatus.Confirmed), (joined.EmailConfirmed, joined.Status));
        Assert.Equal(NewsletterStatus.Unsubscribed,
            (await ReadAsync<AccountNewsletterView>(await admin.PutAsJsonAsync("/api/v1/account/newsletter", new AccountNewsletterRequest(false)))).Status);

        Assert.True((await ReadAsync<WishlistAlertView>(await admin.PutAsJsonAsync("/api/v1/account/alerts", new WishlistAlertRequest(true, "fa")))).On);
        Assert.True((await ReadAsync<WishlistAlertView>(await admin.GetAsync("/api/v1/account/alerts"))).On);
        Assert.False((await ReadAsync<WishlistAlertView>(await admin.PutAsJsonAsync("/api/v1/account/alerts", new WishlistAlertRequest(false)))).On);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsJsonAsync("/api/v1/alerts/unsubscribe", new NewsletterTokenRequest("forged"))).StatusCode);
    }
}
