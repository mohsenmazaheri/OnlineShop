using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Assistant;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Catalog.Compare;
using OnlineShop.Application.Common;
using OnlineShop.Application.Content;
using OnlineShop.Application.Features;
using OnlineShop.Application.Pricing;
using OnlineShop.Application.Sales;
using OnlineShop.Application.Seo;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Assistant;
using OnlineShop.Infrastructure.Assistant;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

/// <summary>A model that does what the test says, and remembers what it was told.</summary>
internal sealed class FakeAssistantAgent : IAssistantAgent
{
    public string Model => "fake-model";
    public AssistantHealth Health { get; set; } = AssistantHealth.Ready;
    public AssistantPrompt? Asked { get; private set; }

    /// <summary>Plays the model: may call tools, gives the whole answer.</summary>
    public Func<AssistantPrompt, CancellationToken, Task<string>> Play { get; set; } = (_, _) => Task.FromResult("Hello!");

    public async Task<AssistantRun> RunAsync(AssistantPrompt prompt, Func<string?, CancellationToken, Task> onText, CancellationToken cancellationToken = default)
    {
        Asked = prompt;
        var text = await Play(prompt, cancellationToken);
        foreach (var piece in text.Chunk(7))
            await onText(new string(piece), cancellationToken);
        return new AssistantRun(text, 100, 20);
    }

    public Task<AssistantHealth> CheckAsync(CancellationToken cancellationToken = default) => Task.FromResult(Health);
}

/// <summary>The assistant over the demo catalogue, its categories, orders and settings.</summary>
public abstract class AssistantTestBase : DemoCatalogTestBase
{
    protected const string Phone = "DEMO-PHN-001";

    internal FakeAssistantAgent Agent { get; } = new();
    internal FakeFeatures Features { get; } = new(Feature.Assistant);
    internal AssistantOptions Limits { get; } = new();

    internal SalesKit Kit => _kit ??= new SalesKit(Database, Store);

    private SalesKit? _kit;

    internal AssistantToolbox Toolbox(AppDbContext db)
    {
        var store = Options.Create(Store);
        var media = new InMemoryFileStorage().Media();
        var products = new ProductQueries(db);
        return new AssistantToolbox(new AssistantSources(
            TestSearch.Browse(db, Store, Database.Clock), products, new ProductComparisonService(db), new CategoryQueries(db),
            new ShippingMethodService(db, store), new SalesSettingsService(db), new ContentService(db, products, media, Database.Clock, store, new SlugRedirectService(db)),
            [Kit.Gateway], Kit.Queries(db), new CurrencyService(db, store, new NoExchangeRateSource(), Database.Clock),
            new StoreSettingsService(db, Kit.Settings, store, Options.Create(new OnlineShop.Application.Accounts.AuthOptions()), new FixedSmsCapability(false), new NoLogins(), []), Kit.Settings, store, Database.Clock));
    }

    internal AssistantService Service(AppDbContext db, IAssistantAgent? agent = null, IStoreFeatures? features = null) =>
        new(db, Toolbox(db), agent ?? Agent, new ProductQueries(db), features ?? Features, TestStoreSettings.Time(Database.Clock, Kit.Settings),
            Options.Create(Limits), Options.Create(Store), Database.Clock, NullLogger<AssistantService>.Instance);

    internal AssistantDeskService Desk(AppDbContext db) =>
        new(db, Agent, new ProductQueries(db), Features, TestStoreSettings.Time(Database.Clock, Kit.Settings), Options.Create(Store));

    private sealed class NoLogins : OnlineShop.Application.Accounts.IExternalLoginProviders
    {
        public IReadOnlyList<string> Enabled => [];
    }

    /// <summary>The demo catalogue, ready to be searched.</summary>
    protected async Task SeedShopAsync()
    {
        await SeedDemoAsync();
        await IndexSearchAsync();
    }

    /// <summary>Runs a tool as the model would.</summary>
    internal async Task<JsonElement> ToolAsync(string name, object arguments, string? userId = null, string locale = "en", string? currency = null)
    {
        await using var db = Database.CreateContext();
        var desk = await Toolbox(db).OpenAsync(new AssistantAsker(userId, locale, currency));
        return await CallAsync(desk.Tools, name, arguments);
    }

    internal static async Task<JsonElement> CallAsync(IReadOnlyList<AssistantTool> tools, string name, object arguments) =>
        JsonElement.Parse(await tools.Single(t => t.Name == name).RunAsync(JsonSerializer.SerializeToElement(arguments), CancellationToken.None));

    /// <summary>Asks and answers in one go; the visitor afterwards (a new guest has a token now), the answer, and what was shown on the way.</summary>
    internal async Task<(AssistantVisitor Visitor, Result<AssistantMessageView> Answer, string Shown)> AskAsync(string question, AssistantVisitor? visitor = null, string locale = "en", IAssistantAgent? agent = null)
    {
        await using var db = Database.CreateContext();
        var service = Service(db, agent);
        visitor ??= new AssistantVisitor(null, null);
        var ask = await service.AskAsync(visitor, new AskAssistantRequest(question, locale));
        Assert.True(ask.IsSuccess, ask.Error?.Code);
        var shown = "";
        var answer = await service.AnswerAsync(ask.Value, (text, _) =>
        {
            shown = text is null ? "" : shown + text;
            return Task.CompletedTask;
        });
        return (ask.Value.NewGuestToken is { } token ? new AssistantVisitor(null, token) : visitor, answer, shown);
    }

    internal async Task<AssistantView> ViewAsync(AssistantVisitor visitor)
    {
        await using var db = Database.CreateContext();
        return (await Service(db).GetAsync(visitor, "en")).Value;
    }

    internal async Task<string> CustomerAsync(string id = "customer-1")
    {
        await using var db = Database.CreateContext();
        db.Users.Add(new AppUser { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant(), Email = $"{id}@example.com" });
        await db.SaveChangesAsync();
        return id;
    }

    internal async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        await using var db = Database.CreateContext();
        return await work(db);
    }
}

public sealed class AssistantAmountsTests
{
    [Theory]
    [InlineData("۱۹٬۵۰۰٬۰۰۰ تومان", 19_500_000)]
    [InlineData("حدود ۱۹٫۵ میلیون", 19_500_000)]
    [InlineData("بیست نه، ۲۰ میلیون و ۵۰۰ هزار تومان", 20_500_000)]
    [InlineData("€1.299,00 heute", 1299)]
    [InlineData("costs 1,299.50 EUR", 1299.5)]
    [InlineData("up to 2 million dram", 2_000_000)]
    [InlineData("20k toman", 20_000)]
    [InlineData("٢٥٠ يورو", 250)]
    [InlineData("1 299 €", 1299)]
    [InlineData("450 000 դրամ", 450_000)]
    public void Reads_amounts_of_money(string text, double amount) => Assert.Equal((decimal)amount, Assert.Single(AssistantAmounts.Find(text)).Value);

    [Theory]
    [InlineData("128 GB and 6.5 inch")]
    [InlineData("سه عدد موجود، ۲ سال گارانتی")]
    [InlineData("19 kg")]
    [InlineData("order 1001, code RR123")]
    [InlineData("")]
    [InlineData(null)]
    public void Leaves_other_numbers_alone(string? text) => Assert.Empty(AssistantAmounts.Find(text));

    [Fact]
    public void Drops_only_the_sentences_with_amounts_nobody_gave()
    {
        const string answer = "The Orvia costs €499. It also comes for €299! Shall I look further?\n- Case: 20 EUR\n- Glass: 7 EUR";
        Assert.Equal("The Orvia costs €499. Shall I look further?\n- Case: 20 EUR\n", AssistantAmounts.KeepKnown(answer, [499m, 20m]));
        Assert.Equal(answer, AssistantAmounts.KeepKnown(answer, [499m, 299m, 20m, 7m]));
        // Rounded words for a known price are right.
        Assert.Equal("حدود ۱۹٫۵ میلیون تومان است.", AssistantAmounts.KeepKnown("حدود ۱۹٫۵ میلیون تومان است.", [19_480_000m]));
    }
}

public sealed class AssistantAnswerTests
{
    private static AssistantMoney Euros() => new(new PublicCurrency("EUR", "€", 2, 0.01m, 1m));

    [Fact]
    public void Sentences_go_out_when_they_are_complete_and_made_up_amounts_never_do()
    {
        var money = Euros();
        Assert.Equal("499 €", money.Price(499m));
        var answer = new AssistantAnswer(money);

        Assert.Equal("", answer.Push("It costs 4"));
        Assert.Equal("It costs 499 €.", answer.Push("99 €. And"));
        Assert.Equal("", answer.Push(" also 5 €."));
        Assert.Equal("", answer.Push(" "));
        answer.Restart();
        Assert.Equal("Yes!", answer.Push("Yes! "));
        Assert.Equal("It costs 499 €.", answer.Finish("It costs 499 €. And also 5 €.", 100));
    }

    [Fact]
    public void Links_thoughts_and_length_are_cut()
    {
        var answer = new AssistantAnswer(Euros());
        Assert.Equal("See the phone here:", answer.Finish("<think>secret</think>See [the phone](https://evil.test/x) here: https://evil.test/y", 100));
        Assert.Equal("abc", answer.Finish("abcdef", 3));
        Assert.Equal("", answer.Finish("<think>never finished", 100));
    }
}

public sealed class AssistantInstructionsTests
{
    [Fact]
    public void Say_what_the_shop_is_and_hold_no_visitor()
    {
        var text = AssistantInstructions.For(new AssistantShop("Sara Shop", "fa", "تومان", ["Digital (Phones)", "Home"], "We repair phones."));
        Assert.Contains("\"Sara Shop\"", text, StringComparison.Ordinal);
        Assert.Contains("Persian", text, StringComparison.Ordinal);
        Assert.Contains("تومان", text, StringComparison.Ordinal);
        Assert.Contains("Digital (Phones); Home", text, StringComparison.Ordinal);
        Assert.Contains("We repair phones.", text, StringComparison.Ordinal);
        Assert.Equal(text, AssistantInstructions.For(new AssistantShop("Sara Shop", "fa", "تومان", ["Digital (Phones)", "Home"], "We repair phones.")));
        Assert.DoesNotContain("owner, use", AssistantInstructions.For(new AssistantShop("S", "xx", "€", [], " ")), StringComparison.Ordinal);
    }
}

public sealed class AssistantToolTests : AssistantTestBase
{
    [Fact]
    public async Task Search_gives_real_prices_within_the_limits()
    {
        await SeedShopAsync();
        var all = await ToolAsync("search_products", new { query = "phone" });
        Assert.InRange(all.GetProperty("found").GetInt32(), 1, 50);
        var product = all.GetProperty("products")[0];
        var number = product.GetProperty("number").GetInt64();
        var price = await WithDbAsync(db => db.Products.Where(p => p.PublicNumber == number).Select(p => p.Price).SingleAsync());
        Assert.Equal(price, Assert.Single(AssistantAmounts.Find(product.GetProperty("price").GetString())).Value);
        Assert.NotEmpty(product.GetProperty("features").EnumerateArray());

        // Nothing that cheap: the model is told so, with what there is instead.
        var cheap = await ToolAsync("search_products", new { query = "phone", max_price = 1 });
        Assert.Contains("outside", cheap.GetProperty("note").GetString(), StringComparison.Ordinal);
        Assert.NotEmpty(cheap.GetProperty("products").EnumerateArray());

        // Nothing matches all the words: what the most telling one finds, and the model is told so.
        var some = await ToolAsync("search_products", new { query = "phone zzzz" });
        Assert.Contains("only \"phone\"", some.GetProperty("note").GetString(), StringComparison.Ordinal);
        Assert.NotEmpty(some.GetProperty("products").EnumerateArray());

        // A small model writes numbers as text now and then.
        var typed = await ToolAsync("search_products", new { max_price = "100", sort = "cheapest", in_stock = "true" });
        Assert.All(typed.GetProperty("products").EnumerateArray(), p => Assert.True(AssistantAmounts.Find(p.GetProperty("price").GetString())[0].Value <= 100m));
        Assert.Equal(0, (await ToolAsync("search_products", new { query = "zzzzqqq" })).GetProperty("found").GetInt32());

        // The words left out: a list of a few products must not read as "the shop has only these".
        foreach (var whole in new[] { await ToolAsync("search_products", new { max_price = 500 }), await ToolAsync("search_products", new { query = "all" }) })
        {
            Assert.True(whole.GetProperty("found").GetInt32() > whole.GetProperty("products").GetArrayLength());
            Assert.Contains("search again", whole.GetProperty("note").GetString(), StringComparison.Ordinal);
        }
        Assert.False(all.TryGetProperty("note", out _));
    }

    [Fact]
    public async Task A_product_and_a_comparison_come_from_the_catalogue()
    {
        await SeedShopAsync();
        var (first, second) = (await NumberOfAsync(Phone), await NumberOfAsync("DEMO-PHN-002"));
        var product = await ToolAsync("get_product", new { number = first });
        Assert.Equal(first, product.GetProperty("number").GetInt64());
        Assert.NotEmpty(product.GetProperty("features").EnumerateArray());
        Assert.True((await ToolAsync("get_product", new { number = 999_999 })).TryGetProperty("error", out _));
        Assert.True((await ToolAsync("get_product", new { })).TryGetProperty("error", out _));

        var table = await ToolAsync("compare_products", new { numbers = new[] { first, second } });
        Assert.Equal(2, table.GetProperty("products").GetArrayLength());
        Assert.All(table.GetProperty("differences").EnumerateObject(), row => Assert.Equal(2, row.Value.GetArrayLength()));
        Assert.True((await ToolAsync("compare_products", new { numbers = new[] { first } })).TryGetProperty("error", out _));
        Assert.True((await ToolAsync("compare_products", new { numbers = "x" })).TryGetProperty("error", out _));
    }

    [Fact]
    public async Task Shop_info_tells_delivery_returns_pages_and_only_public_pages_are_read()
    {
        await SeedShopAsync();
        await using (var db = Database.CreateContext())
        {
            await new ShippingMethodService(db, Options.Create(Store)).CreateAsync(
                new SaveShippingMethodRequest([new LocalizedText("fa", "پست", null, null), new LocalizedText("en", "Post", null, null)], false, 5, 0, 60, [], 2, 4, true, 0));
        }
        var info = await ToolAsync("get_shop_info", new { });
        var post = Assert.Single(info.GetProperty("delivery").EnumerateArray());
        Assert.Equal(("Post", "2-4"), (post.GetProperty("name").GetString(), post.GetProperty("days").GetString()));
        Assert.StartsWith("5 ", post.GetProperty("cost").GetString(), StringComparison.Ordinal);
        Assert.StartsWith("60 ", post.GetProperty("free_from_order_value").GetString(), StringComparison.Ordinal);
        Assert.Contains("14 days", info.GetProperty("returns").GetString(), StringComparison.Ordinal);
        Assert.Equal("Fake Pay", info.GetProperty("pay_with")[0].GetString());
        Assert.True((await ToolAsync("read_page", new { page = "nope" })).TryGetProperty("error", out _));
    }

    [Fact]
    public async Task Orders_are_only_those_of_the_signed_in_customer()
    {
        await SeedShopAsync();
        var (mine, other) = (await CustomerAsync("mine"), await CustomerAsync("other"));
        long number;
        await using (var db = Database.CreateContext())
        {
            var method = (await new ShippingMethodService(db, Options.Create(Store)).CreateAsync(
                new SaveShippingMethodRequest([new LocalizedText("fa", "حضوری", null, null)], true, 0, 0, null, [], null, null, true, 0))).Value.Id;
            var owner = new CartOwner(mine, null);
            await new CartService(db, Options.Create(Store)).AddAsync(owner, new AddToCartRequest(await NumberOfAsync(Phone), null, 1), "en");
            Kit.Identity.Users.Add(new FakeAccountIdentity.User(mine, "mine@example.com", null, "x", "en"));
            var total = (await Kit.Checkout(db).QuoteAsync(owner, new CheckoutQuoteRequest(null, method, null), "en")).Totals.Total;
            number = (await Kit.Checkout(db).PlaceAsync(owner, new PlaceOrderRequest(method, null, null, false, null, "Mina", "09121234567", null, null, total), "en")).Value.Number;
        }

        var order = await ToolAsync("get_my_orders", new { number }, mine);
        Assert.Equal((number, "Pending"), (order.GetProperty("number").GetInt64(), order.GetProperty("status").GetString()));
        Assert.Equal(1, (await ToolAsync("get_my_orders", new { }, mine)).GetProperty("count").GetInt32());

        // Whatever number the model tries: another account's order does not exist, and a guest is asked to sign in.
        Assert.True((await ToolAsync("get_my_orders", new { number }, other)).TryGetProperty("error", out _));
        Assert.Equal(0, (await ToolAsync("get_my_orders", new { }, other)).GetProperty("count").GetInt32());
        Assert.False((await ToolAsync("get_my_orders", new { number })).GetProperty("signed_in").GetBoolean());
    }

    [Fact]
    public async Task Prices_and_limits_are_in_the_visitors_currency()
    {
        await SeedShopAsync();
        await using (var db = Database.CreateContext())
        {
            db.Currencies.Add(new OnlineShop.Domain.Pricing.Currency { Code = "AMD", Rate = 400m, Decimals = 0, RoundingStep = 10, IsEnabled = true, Symbol = "֏" });
            await db.SaveChangesAsync();
        }
        var product = await ToolAsync("get_product", new { number = await NumberOfAsync(Phone) }, currency: "AMD");
        var euro = await WithDbAsync(db => db.Products.Where(p => p.SKU == Phone).Select(p => p.Price).SingleAsync());
        Assert.Contains("֏", product.GetProperty("price").GetString(), StringComparison.Ordinal);
        Assert.InRange(AssistantAmounts.Find(product.GetProperty("price").GetString())[0].Value, euro * 400m - 10, euro * 400m + 10);

        var limited = await ToolAsync("search_products", new { max_price = 40_000 }, currency: "AMD");
        Assert.All(limited.GetProperty("products").EnumerateArray(), p => Assert.True(AssistantAmounts.Find(p.GetProperty("price").GetString())[0].Value <= 40_010m));
    }
}

public sealed class AssistantServiceTests : AssistantTestBase
{
    [Fact]
    public async Task An_answer_is_kept_with_the_products_it_names_and_counted()
    {
        await SeedShopAsync();
        var number = await NumberOfAsync(Phone);
        Agent.Play = async (prompt, _) =>
        {
            var product = await CallAsync(prompt.Tools, "get_product", new { number });
            return $"**{product.GetProperty("name").GetString()}** costs {product.GetProperty("price").GetString()}. Next year it costs 3 €. Take a look!";
        };

        var (guest, answer, shown) = await AskAsync("How much is it?");

        Assert.DoesNotContain("3 €", answer.Value.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("3 €", shown, StringComparison.Ordinal);
        Assert.EndsWith("Take a look!", answer.Value.Body, StringComparison.Ordinal);
        Assert.Equal(number, Assert.Single(answer.Value.Products).Number);
        Assert.False(answer.Value.OfferHuman);

        var view = await ViewAsync(guest);
        Assert.Equal([(1, true), (2, false)], view.Messages.Select(m => (m.Number, m.FromCustomer)));
        Assert.False(view.Writing);
        Assert.Empty((await ViewAsync(new AssistantVisitor(null, "somebody-else"))).Messages);

        // The next question carries what was said before, and never the visitor's token.
        await AskAsync("And in blue?", guest);
        Assert.Equal(["How much is it?", answer.Value.Body, "And in blue?"], Agent.Asked!.Turns.Select(t => t.Text));

        await using var db = Database.CreateContext();
        var day = await db.AssistantDays.SingleAsync();
        Assert.Equal((2, 2, 0, 200L, 40L), (day.Questions, day.Answers, day.Failed, day.InputTokens, day.OutputTokens));
        Assert.Equal(64, (await db.AssistantConversations.SingleAsync()).GuestTokenHash!.Length);
    }

    [Fact]
    public async Task Finding_nothing_offers_a_person_and_shows_up_as_unanswered()
    {
        await SeedShopAsync();
        Agent.Play = async (prompt, _) =>
        {
            await CallAsync(prompt.Tools, "search_products", new { query = "zzzzqqq" });
            return "We do not have that.";
        };
        var (visitor, answer, _) = await AskAsync("Do you sell zzzzqqq?");
        Assert.True(answer.Value.OfferHuman);

        // Only a made-up price: nothing of it is left, and the page says "I do not know that".
        Agent.Play = (_, _) => Task.FromResult("It costs 12 €.");
        Assert.Equal(("", true), (await AskAsync("Price?", visitor)).Answer.Value is var empty ? (empty.Body, empty.OfferHuman) : default);

        Agent.Play = (_, _) => Task.FromResult("Hello!");
        await AskAsync("Hi", visitor);

        await using var db = Database.CreateContext();
        var desk = Desk(db);
        Assert.Equal(["Price?", "Do you sell zzzzqqq?"], (await desk.QuestionsAsync(AssistantFilter.Unanswered, 1)).Items.Select(q => q.Question));
        Assert.Equal(3, (await desk.QuestionsAsync(AssistantFilter.All, 0)).Total);
        Assert.Equal((3, 3, 2), await desk.OverviewAsync() is var numbers ? (numbers.Questions, numbers.Answers, numbers.Unanswered) : default);
    }

    [Fact]
    public async Task A_model_that_fails_or_takes_too_long_gives_the_place_free_again()
    {
        Agent.Play = (_, _) => throw new AssistantUnavailableException("down");
        var (visitor, answer, _) = await AskAsync("Hi");
        Assert.Equal(AssistantErrors.Failed, answer.Error!.Code);
        Assert.False((await ViewAsync(visitor)).Writing);

        Agent.Play = async (_, ct) =>
        {
            Database.Clock.Advance(TimeSpan.FromSeconds(Limits.TimeoutSeconds + 1));
            await Task.Delay(Timeout.Infinite, ct);
            return "";
        };
        Assert.Equal(AssistantErrors.Failed, (await AskAsync("Hi again", visitor)).Answer.Error!.Code);

        await using var db = Database.CreateContext();
        Assert.Equal(2, (await db.AssistantDays.SingleAsync()).Failed);
        // Nobody answered them: the owner sees both questions.
        Assert.Equal(2, (await Desk(db).QuestionsAsync(AssistantFilter.Unanswered, 1)).Total);
    }

    [Fact]
    public async Task One_question_at_a_time_within_the_daily_limits()
    {
        Limits.GuestQuestionsPerDay = 2;
        Limits.CustomerQuestionsPerDay = 3;
        await using var db = Database.CreateContext();
        var service = Service(db);
        var ask = (await service.AskAsync(new AssistantVisitor(null, null), new AskAssistantRequest("One"))).Value;
        var guest = new AssistantVisitor(null, ask.NewGuestToken);
        Assert.True((await service.GetAsync(guest, "en")).Value.Writing);
        Assert.Equal(AssistantErrors.Busy, (await service.AskAsync(guest, new AskAssistantRequest("Two"))).Error!.Code);
        await service.AnswerAsync(ask, (_, _) => Task.CompletedTask);

        await AskAsync("Two", guest);
        Assert.Equal(AssistantErrors.Limit, (await service.AskAsync(guest, new AskAssistantRequest("Three"))).Error!.Code);
        // Starting over does not reset the count; the next day does.
        await service.EndAsync(guest);
        Assert.Empty((await ViewAsync(guest)).Messages);
        Assert.Equal(AssistantErrors.Limit, (await service.AskAsync(guest, new AskAssistantRequest("Three"))).Error!.Code);
        Database.Clock.Advance(TimeSpan.FromHours(25));
        Assert.True((await AskAsync("Three", guest)).Answer.IsSuccess);

        Limits.ShopQuestionsPerDay = 1;
        Assert.Equal(AssistantErrors.Limit, (await service.AskAsync(new AssistantVisitor(null, null), new AskAssistantRequest("Hi"))).Error!.Code);
        Assert.Equal(AssistantErrors.QuestionRequired, (await service.AskAsync(guest, new AskAssistantRequest(" "))).Error!.Code);
        Assert.Equal(AssistantErrors.QuestionRequired, (await service.AskAsync(guest, new AskAssistantRequest(new string('a', 501)))).Error!.Code);

        service = Service(db, features: new FakeFeatures());
        Assert.Equal(AssistantErrors.Unavailable, (await service.AskAsync(guest, new AskAssistantRequest("Hi"))).Error!.Code);
        Assert.Equal(AssistantErrors.Unavailable, (await service.GetAsync(guest, "en")).Error!.Code);
    }

    [Fact]
    public async Task Rating_counts_once_and_only_for_the_visitors_own_answers()
    {
        var (guest, _, _) = await AskAsync("Hi");
        await using var db = Database.CreateContext();
        var service = Service(db);
        Assert.True((await service.RateAsync(guest, 2, new RateAssistantRequest(false))).IsSuccess);
        Assert.True((await service.RateAsync(guest, 2, new RateAssistantRequest(false))).IsSuccess);
        Assert.Equal(1, (await Desk(db).QuestionsAsync(AssistantFilter.NotHelpful, 1)).Total);
        Assert.True((await service.RateAsync(guest, 2, new RateAssistantRequest(true))).IsSuccess);
        Assert.Equal(AssistantErrors.NotFound, (await service.RateAsync(guest, 1, new RateAssistantRequest(true))).Error!.Code);
        Assert.Equal(AssistantErrors.NotFound, (await service.RateAsync(new AssistantVisitor(null, "x"), 2, new RateAssistantRequest(true))).Error!.Code);
        var day = await db.AssistantDays.AsNoTracking().SingleAsync();
        Assert.Equal((1, 0), (day.Helpful, day.NotHelpful));
    }

    [Fact]
    public async Task Signing_in_takes_the_conversation_along()
    {
        var userId = await CustomerAsync();
        var (guest, _, _) = await AskAsync("Hi");
        await using var db = Database.CreateContext();
        await Service(db).ClaimAsync(userId, guest.GuestToken!);
        Assert.Equal(2, (await ViewAsync(new AssistantVisitor(userId, null))).Messages.Count);
        Assert.True((await ViewAsync(new AssistantVisitor(userId, null))).SignedIn);
        Assert.Empty((await ViewAsync(guest)).Messages);
    }

    [Fact]
    public async Task The_owners_facts_reach_the_model_and_their_amounts_may_be_repeated()
    {
        await using (var db = Database.CreateContext())
        {
            var saved = await Desk(db).SaveTextsAsync(new SaveAssistantTextsRequest([new("en", " Welcome! ", "Gift wrapping costs 4 €."), new("xx", "no", "no")]));
            Assert.Equal(["fa", "en", "hy", "de", "ar"], saved.Value.Select(t => t.Locale));
            Assert.Equal("Welcome!", saved.Value[1].Greeting);
            Assert.Equal(AssistantErrors.TextTooLong, (await Desk(db).SaveTextsAsync(new SaveAssistantTextsRequest([new("en", new string('a', 301), "")]))).Error!.Code);
            Assert.True((await Desk(db).SaveTextsAsync(new SaveAssistantTextsRequest(null!))).IsSuccess);
        }
        Agent.Play = (_, _) => Task.FromResult("Gift wrapping costs 4 €.");
        var (guest, answer, _) = await AskAsync("Do you wrap gifts?");
        Assert.Equal("Gift wrapping costs 4 €.", answer.Value.Body);
        Assert.Contains("Gift wrapping", Agent.Asked!.Instructions, StringComparison.Ordinal);
        Assert.Equal("Welcome!", (await ViewAsync(guest)).Greeting);
    }

    [Fact]
    public async Task Conversations_are_deleted_after_thirty_days_and_the_counts_stay()
    {
        await AskAsync("Old");
        Database.Clock.Advance(TimeSpan.FromDays(20));
        await AskAsync("New");
        Database.Clock.Advance(TimeSpan.FromDays(11));
        await using var db = Database.CreateContext();
        Assert.Equal(1, await new AssistantMaintenanceService(db, Database.Clock).RunAsync());
        Assert.Equal(["New"], await db.AssistantMessages.Where(m => m.FromCustomer).Select(m => m.Body).ToListAsync());
        Assert.Equal(2, await db.AssistantDays.CountAsync());
        var kept = await db.AssistantConversations.SingleAsync();
        Assert.Equal(2, (await Desk(db).ConversationAsync(kept.Id, "en")).Value.Messages.Count);
        Assert.Equal(AssistantErrors.NotFound, (await Desk(db).ConversationAsync(Guid.NewGuid(), "en")).Error!.Code);
    }
}

/// <summary>The demo's script gives sensible answers from the real catalogue in every language.</summary>
public sealed class ScriptedAssistantAgentTests : AssistantTestBase
{
    private readonly ScriptedAssistantAgent _script = new();

    [Theory]
    [InlineData("fa", "گوشی تا ۱۰۰۰ یورو می‌خواهم")]
    [InlineData("en", "I need a phone under 1000 euro")]
    [InlineData("de", "Ich suche ein Smartphone bis 1000 Euro")]
    public async Task Finds_products_within_a_budget(string locale, string question)
    {
        await SeedShopAsync();
        var (_, answer, _) = await AskAsync(question, locale: locale, agent: _script);
        Assert.NotEmpty(answer.Value.Products);
        Assert.All(answer.Value.Products, p => Assert.True(p.Price <= 1000m));
        Assert.Contains("**", answer.Value.Body, StringComparison.Ordinal);
        if (locale == "fa")
            Assert.DoesNotMatch(@"\*\*: [0-9]", answer.Value.Body);
    }

    [Theory]
    [InlineData("fa", "سلام", "سلام")]
    [InlineData("en", "What is the return policy?", "14 days")]
    [InlineData("de", "Kann ich etwas zurückgeben?", "14 Tagen")]
    [InlineData("ar", "كيف يمكنني الدفع؟", "Fake Pay")]
    [InlineData("hy", "Որտե՞ղ է իմ պատվերը", "մուտք")]
    [InlineData("en", "Where is my order?", "sign in")]
    public async Task Answers_about_the_shop(string locale, string question, string expected)
    {
        var (_, answer, _) = await AskAsync(question, locale: locale, agent: _script);
        Assert.Contains(expected, answer.Value.Body, StringComparison.Ordinal);
    }

    /// <summary>The example questions of the window (dictionaries, assistant.starters): each gets a real answer in the demo.</summary>
    [Theory]
    [InlineData("fa", "چه گوشی‌هایی دارید؟", "ارسال چقدر طول می‌کشد؟", "می‌توانم کالا را پس بدهم؟")]
    [InlineData("en", "Which phones do you have?", "How long does delivery take?", "Can I return something?")]
    [InlineData("de", "Welche Smartphones haben Sie?", "Wie lange dauert die Lieferung?", "Kann ich etwas zurückgeben?")]
    [InlineData("hy", "Ի՞նչ հեռախոսներ ունեք", "Որքա՞ն է տևում առաքումը", "Կարո՞ղ եմ վերադարձնել ապրանքը")]
    [InlineData("ar", "ما الهواتف المتوفرة لديكم؟", "كم يستغرق التوصيل؟", "هل يمكنني إرجاع منتج؟")]
    public async Task Answers_every_example_question(string locale, string phones, string delivery, string returns)
    {
        await SeedShopAsync();
        await using (var db = Database.CreateContext())
        {
            await new ShippingMethodService(db, Options.Create(Store)).CreateAsync(
                new SaveShippingMethodRequest([new LocalizedText("fa", "پست", null, null)], false, 5, 0, 60, [], 2, 4, true, 0));
        }
        Assert.NotEmpty((await AskAsync(phones, locale: locale, agent: _script)).Answer.Value.Products);
        // Persian answers write numbers as Persian texts do.
        Assert.Contains(locale == "fa" ? "۲-۴" : "2-4", (await AskAsync(delivery, locale: locale, agent: _script)).Answer.Value.Body, StringComparison.Ordinal);
        Assert.Contains(locale == "fa" ? "۱۴" : "14", (await AskAsync(returns, locale: locale, agent: _script)).Answer.Value.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Offers_a_person_and_admits_what_it_does_not_know()
    {
        Assert.True((await AskAsync("I want to talk to a person", agent: _script)).Answer.Value.OfferHuman);
        var unknown = (await AskAsync("Do you have zzzzqqq?", agent: _script)).Answer.Value;
        Assert.Equal(("", true), (unknown.Body, unknown.OfferHuman));
        Assert.Equal(AssistantHealth.Demo, await _script.CheckAsync());
    }
}
