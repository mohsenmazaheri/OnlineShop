using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OnlineShop.Application;
using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Search;
using OnlineShop.Domain.Search;
using OnlineShop.Infrastructure;
using OnlineShop.Infrastructure.Search;

namespace OnlineShop.UnitTests.Infrastructure;

public sealed class SearchEngineRequestsTests
{
    private static readonly Guid Id = Guid.Parse("0190a3c2-0000-7000-8000-000000000001");

    [Fact]
    public void Each_language_gets_its_analyzer_and_a_strict_mapping()
    {
        Assert.Equal("persian", SearchEngineRequests.LanguageAnalyzer("fa"));
        Assert.Equal("armenian", SearchEngineRequests.LanguageAnalyzer("hy"));
        Assert.Equal("german", SearchEngineRequests.LanguageAnalyzer("de-AT"));
        Assert.Equal("standard", SearchEngineRequests.LanguageAnalyzer("xx"));

        var definition = SearchEngineRequests.IndexDefinition("ar", 1);
        Assert.Equal(1, definition["settings"]!["number_of_replicas"]!.GetValue<int>());
        var properties = definition["mappings"]!["properties"]!;
        Assert.Equal("strict", definition["mappings"]!["dynamic"]!.GetValue<string>());
        Assert.Equal("arabic", properties["title"]!["analyzer"]!.GetValue<string>());
        Assert.Equal("words", properties["keywords"]!["copy_to"]!.GetValue<string>());
        Assert.Equal("plain", properties["codes"]!["analyzer"]!.GetValue<string>());
        // The listing facts (11c), with the fields' version kept in the mapping.
        Assert.Equal(SearchEngineRequests.MappingVersion, definition["mappings"]!["_meta"]!["version"]!.GetValue<int>());
        Assert.Equal("keyword", properties["options"]!["type"]!.GetValue<string>());
        Assert.Equal("double", properties["price"]!["type"]!.GetValue<string>());
        Assert.Equal("nested", properties["numbers"]!["type"]!.GetValue<string>());
        Assert.Equal("double", properties["numbers"]!["properties"]!["value"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Every_word_must_match_through_one_alternative_as_a_prefix_or_with_typos()
    {
        var body = SearchEngineRequests.Match(SearchTerms.From("phone red", ["phone", "red"], [["phone", "mobile"]]), 50);

        Assert.Equal(50, body["size"]!.GetValue<int>());
        Assert.False(body["_source"]!.GetValue<bool>());
        var must = body["query"]!["bool"]!["must"]!.AsArray();
        Assert.Equal(2, must.Count);
        var first = must[0]!["bool"]!["should"]!.AsArray();
        // Two alternatives, each as prefix and as fuzzy match.
        Assert.Equal(4, first.Count);
        Assert.Equal("bool_prefix", first[0]!["multi_match"]!["type"]!.GetValue<string>());
        Assert.Equal("AUTO", first[1]!["multi_match"]!["fuzziness"]!.GetValue<string>());
        Assert.Equal("mobile", first[2]!["multi_match"]!["query"]!.GetValue<string>());
        Assert.Equal("title^4", first[0]!["multi_match"]!["fields"]![0]!.GetValue<string>());
    }

    [Fact]
    public void Bulk_bodies_are_one_json_line_per_action_and_document()
    {
        var document = new SearchDocument { ProductId = Id, Locale = "en", Title = "lamp", Codes = "l-1", UpdatedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        var lines = SearchEngineRequests.Bulk("shop-en", [document], new Dictionary<Guid, ListingFacts>(), [Guid.Empty]).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.Equal(Id.ToString(), JsonNode.Parse(lines[0])!["index"]!["_id"]!.GetValue<string>());
        Assert.Equal("lamp", JsonNode.Parse(lines[1])!["title"]!.GetValue<string>());
        Assert.Equal("", JsonNode.Parse(lines[1])!["keywords"]!.GetValue<string>());
        Assert.Equal("shop-en", JsonNode.Parse(lines[2])!["delete"]!["_index"]!.GetValue<string>());
    }

    [Fact]
    public void Publishing_moves_the_alias_and_drops_older_indexes_of_that_language_only()
    {
        var cat = JsonNode.Parse("""[{"index":"shop-en-20260101000000000"},{"index":"shop-en-20260102000000000"},{"index":"shop-en-gb-20260101000000000"},{"index":"shop-en"}]""");
        var older = SearchEngineRequests.ReadIndexNames(cat, "shop-en");
        Assert.Equal(["shop-en-20260101000000000", "shop-en-20260102000000000"], older);

        var actions = SearchEngineRequests.Publish("shop-en", "shop-en-20260102000000000", older)["actions"]!.AsArray();
        Assert.Equal(2, actions.Count);
        Assert.Equal("shop-en", actions[0]!["add"]!["alias"]!.GetValue<string>());
        Assert.Equal("shop-en-20260101000000000", actions[1]!["remove_index"]!["index"]!.GetValue<string>());
        Assert.True(SearchEngineRequests.IsPhysicalIndex("shop-en-20260102000000000"));
        Assert.False(SearchEngineRequests.IsPhysicalIndex("shop-en"));
    }

    [Fact]
    public void Answers_are_read_and_refused_items_throw()
    {
        var hits = SearchEngineRequests.ReadHits(JsonNode.Parse($$$"""{"hits":{"hits":[{"_id":"{{{Id}}}","_score":2.5},{"_id":"not-a-guid","_score":1}]}}"""));
        Assert.Equal(2.5, hits[Id]);
        Assert.Single(hits);
        Assert.Throws<SearchEngineException>(() => SearchEngineRequests.ReadHits(JsonNode.Parse("{}")));

        var suggest = JsonNode.Parse("""{"suggest":{"word":[{"text":"hodie","options":[{"text":"hoodie","score":0.8}]}]}}""");
        Assert.Equal("hoodie", SearchEngineRequests.ReadSuggestion(suggest, "hodie"));
        Assert.Null(SearchEngineRequests.ReadSuggestion(JsonNode.Parse("""{"suggest":{"word":[{"options":[]}]}}"""), "x"));
        Assert.Equal(2, SearchEngineRequests.SimilarWord("plasticity")["suggest"]!["word"]!["term"]!["max_edits"]!.GetValue<int>());

        SearchEngineRequests.EnsureBulkSucceeded(JsonNode.Parse("""{"errors":false,"items":[]}"""));
        SearchEngineRequests.EnsureBulkSucceeded(JsonNode.Parse("""{"errors":true,"items":[{"delete":{"status":404}}]}"""));
        var refused = Assert.Throws<SearchEngineException>(() => SearchEngineRequests.EnsureBulkSucceeded(
            JsonNode.Parse("""{"errors":true,"items":[{"index":{"status":201}},{"index":{"status":400,"error":{"type":"strict_dynamic_mapping_exception","reason":"no"}}}]}""")));
        Assert.Contains("strict_dynamic_mapping_exception", refused.Message, StringComparison.Ordinal);
    }

    private static readonly Guid Brand = Guid.Parse("0190a3c2-0000-7000-8000-00000000000b");
    private static readonly Guid Spec = Guid.Parse("0190a3c2-0000-7000-8000-00000000000c");
    private static readonly Guid Red = Guid.Parse("0190a3c2-0000-7000-8000-0000000000e1");
    private static readonly Guid Blue = Guid.Parse("0190a3c2-0000-7000-8000-0000000000e2");

    private static ListingFacts Facts(Guid id) => new(
        id, 1001, Guid.Parse("0190a3c2-0000-7000-8000-0000000000c1"), Guid.Parse("0190a3c2-0000-7000-8000-0000000000c2"), Guid.Parse("0190a3c2-0000-7000-8000-0000000000c3"), Brand,
        8m, 10m, true, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), 4.5m, 2, [Red], [new SpecNumber(Spec, 6.5m)], [], [Spec]);

    [Fact]
    public void Bulk_documents_carry_their_products_listing_facts()
    {
        var document = new SearchDocument { ProductId = Id, Locale = "en", Title = "lamp" };
        var other = new SearchDocument { ProductId = Guid.NewGuid(), Locale = "en", Title = "stand" };
        var lines = SearchEngineRequests.Bulk("shop-en", [document, other], new Dictionary<Guid, ListingFacts> { [Id] = Facts(Id) }, [])
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        var written = JsonNode.Parse(lines[1])!;
        Assert.Equal(Brand.ToString(), written["brand"]!.GetValue<string>());
        Assert.Equal(8m, written["price"]!.GetValue<decimal>());
        Assert.Equal(0.2m, written["discount"]!.GetValue<decimal>());
        Assert.True(written["on_sale"]!.GetValue<bool>());
        Assert.Equal(1001, written["number"]!.GetValue<long>());
        Assert.Equal(Red.ToString(), written["options"]![0]!.GetValue<string>());
        Assert.Equal(6.5m, written["numbers"]![0]!["value"]!.GetValue<decimal>());
        Assert.Equal("2026-01-02T03:04:05.0000000Z", written["created"]!.GetValue<string>());
        // A product without facts (unpublished meanwhile) is written with its texts only.
        Assert.Null(JsonNode.Parse(lines[3])!["price"]);
    }

    [Fact]
    public void A_listing_filters_after_the_scope_and_counts_each_selected_facet_without_its_own_filter()
    {
        var request = new ListingRequest(Guid.Parse("0190a3c2-0000-7000-8000-0000000000c1"), null, null, null,
            [new BrandFilter([]), new OptionFilter(Spec, [Red], [Red, Blue]), new NumberFilter(Spec, new NumberRange(5, null)), new StockFilter()],
            BrowseSort.PriceAsc, 24, 24);

        var body = SearchEngineRequests.Listing(request);

        Assert.Equal((24, 24, true), (body["from"]!.GetValue<int>(), body["size"]!.GetValue<int>(), body["track_total_hits"]!.GetValue<bool>()));
        Assert.Equal("0190a3c2-0000-7000-8000-0000000000c1", body["query"]!["bool"]!["filter"]![0]!["term"]!["category"]!.GetValue<string>());
        var all = body["post_filter"]!["bool"]!["filter"]!.AsArray();
        Assert.Equal(4, all.Count);
        // An unknown brand matches nothing; a number range is a nested query on that spec.
        Assert.NotNull(all[0]!["match_none"]);
        Assert.Equal(Red.ToString(), all[1]!["terms"]!["options"]![0]!.GetValue<string>());
        Assert.Equal(5m, all[2]!["nested"]!["query"]!["bool"]!["filter"]![1]!["range"]!["numbers.value"]!["gte"]!.GetValue<decimal>());
        Assert.Null(all[2]!["nested"]!["query"]!["bool"]!["filter"]![1]!["range"]!["numbers.value"]!["lte"]);

        var aggregations = body["aggs"]!;
        Assert.Equal(4, aggregations["matching"]!["filter"]!["bool"]!["filter"]!.AsArray().Count);
        // The option facet leaves its own filter out and counts only its spec's options.
        var own = aggregations["f1"]!;
        Assert.DoesNotContain(own["filter"]!["bool"]!["filter"]!.AsArray(), c => c!["terms"]?["options"] is not null);
        Assert.Equal(3, own["filter"]!["bool"]!["filter"]!.AsArray().Count);
        Assert.Equal([Red.ToString(), Blue.ToString()], own["aggs"]!["options"]!["terms"]!["include"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.Equal("numbers", aggregations["f2"]!["aggs"]!["numbers"]!["nested"]!["path"]!.GetValue<string>());
        Assert.NotNull(aggregations["f3"]!["aggs"]!["stock"]);
        Assert.Equal(["price", "created", "number"], body["sort"]!.AsArray().Select(s => s!.AsObject().First().Key));
        Assert.Equal("asc", body["sort"]![0]!["price"]!["order"]!.GetValue<string>());

        // By score: every match, available first; no filters, no post_filter.
        var found = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var byScore = SearchEngineRequests.Listing(new ListingRequest(null, null, null, found, [], BrowseSort.Relevance, 24, 24));
        Assert.Equal((0, 3), (byScore["from"]!.GetValue<int>(), byScore["size"]!.GetValue<int>()));
        Assert.Equal(3, byScore["query"]!["bool"]!["filter"]![0]!["ids"]!["values"]!.AsArray().Count);
        Assert.Null(byScore["post_filter"]);
        Assert.Equal(["available", "created", "number"], byScore["sort"]!.AsArray().Select(s => s!.AsObject().First().Key));
        Assert.Equal(["rating", "ratings", "created", "number"], SearchEngineRequests.Listing(new ListingRequest(null, null, null, null, [], BrowseSort.Rating, 0, 24))["sort"]!.AsArray().Select(s => s!.AsObject().First().Key));
        Assert.Equal("discount", SearchEngineRequests.Listing(new ListingRequest(null, null, null, null, [], BrowseSort.Discount, 0, 24))["sort"]![0]!.AsObject().First().Key);
    }

    [Fact]
    public void A_listing_answer_gives_the_page_presence_and_counts_with_each_filter_s_own_facet()
    {
        var group = Guid.Parse("0190a3c2-0000-7000-8000-0000000000c3");
        var request = new ListingRequest(null, null, null, null,
            [new BrandFilter([Brand]), new OptionFilter(Spec, [Red], [Red, Blue]), new NumberFilter(Spec, new NumberRange(5, 9)), new PriceFilter(1, null)],
            BrowseSort.Newest, 0, 24);
        string Buckets(params (Guid Key, int Count)[] buckets) =>
            $$"""{"buckets":[{{string.Join(',', buckets.Select(b => $$"""{"key":"{{b.Key}}","doc_count":{{b.Count}}}"""))}}]}""";
        var answer = JsonNode.Parse($$"""
            {
              "hits": { "total": { "value": 2, "relation": "eq" }, "hits": [ { "_id": "{{Id}}" }, { "_id": "not-a-guid" } ] },
              "aggregations": {
                "present_groups": {{Buckets((group, 5))}},
                "present_brands": {{Buckets((Brand, 4))}},
                "present_options": {{Buckets((Red, 2), (Blue, 2))}},
                "present_specs": {{Buckets((Spec, 4))}},
                "matching": {
                  "doc_count": 2,
                  "subs": {{Buckets((group, 2))}},
                  "groups": {{Buckets((group, 2))}},
                  "brands": {{Buckets((Brand, 2))}},
                  "price": { "count": 2, "min": 1.5, "max": 7.25 },
                  "stock": { "doc_count": 1 },
                  "sale": { "doc_count": 0 },
                  "options": {{Buckets((Red, 2))}},
                  "yes": {{Buckets()}},
                  "numbers": { "doc_count": 2, "specs": { "buckets": [ { "key": "{{Spec}}", "doc_count": 2, "values": { "count": 2, "min": 6, "max": 8 } } ] } }
                },
                "f0": { "doc_count": 3, "brands": {{Buckets((Brand, 2), (group, 1))}} },
                "f1": { "doc_count": 4, "options": {{Buckets((Red, 2), (Blue, 2))}} },
                "f2": { "doc_count": 0, "numbers": { "doc_count": 0, "spec": { "doc_count": 0, "values": { "count": 0, "min": null, "max": null } } } },
                "f3": { "doc_count": 2, "price": { "count": 2, "min": 1.5, "max": 7.25 } }
              }
            }
            """);

        var counts = SearchEngineRequests.ReadListing(answer, request);

        Assert.Equal((2, 1), (counts.Total, counts.Page.Count));
        Assert.Equal(Id, counts.Page[0]);
        Assert.Equal(new[] { Red, Blue }.ToHashSet(), counts.Present.Options.ToHashSet());
        Assert.Equal(2, counts.Brands.Count);
        Assert.Equal((2, 2), (counts.Options[Red], counts.Options[Blue]));
        // The number facet's own count saw no values: no span (rather than the matching one).
        Assert.False(counts.Numbers.ContainsKey(Spec));
        Assert.Equal(new ValueSpan(1.50m, 7.25m), counts.Price);
        Assert.Equal("1.50", counts.Price!.Min.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((1, 0), (counts.InStock, counts.Discounted));
        Assert.Equal([("brand", 3), ($"o:{Spec}", 4), ($"n:{Spec}", 0), ("price", 2)], counts.WithoutFilter.Select(f => (f.Key, f.Value)));
        Assert.Throws<SearchEngineException>(() => SearchEngineRequests.ReadListing(JsonNode.Parse("""{"hits":{"hits":[]}}"""), request));
    }

    [Fact]
    public void The_mapping_version_is_read_from_the_index_behind_the_alias()
    {
        Assert.Equal(2, SearchEngineRequests.ReadMappingVersion(JsonNode.Parse("""{"shop-en-1":{"mappings":{"_meta":{"version":2}}}}""")));
        Assert.Equal(0, SearchEngineRequests.ReadMappingVersion(JsonNode.Parse("""{"shop-en-1":{"mappings":{}}}""")));
        Assert.Equal(0, SearchEngineRequests.ReadMappingVersion(JsonNode.Parse("""{"shop-en-1":{"mappings":{"_meta":{"version":"x"}}}}""")));
        Assert.Equal(0, SearchEngineRequests.ReadMappingVersion(null));
    }
}

public sealed class HttpSearchEngineTests
{
    /// <summary>Answers each request from a queue of canned responses and records what was sent.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Status, string Body)> Answers { get; } = new();

        public List<(HttpMethod Method, string Path, string? Body, string? Auth)> Requests { get; } = [];

        public TimeSpan Delay { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.PathAndQuery, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken),
                request.Headers.Authorization?.ToString()));
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, cancellationToken);
            var (status, body) = Answers.Count > 0 ? Answers.Dequeue() : (HttpStatusCode.OK, "{}");
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static readonly Dictionary<Guid, ListingFacts> NoFacts = [];

    private readonly FakeHandler _handler = new();

    private HttpSearchEngine Engine(Action<SearchEngineOptions>? change = null)
    {
        var options = new SearchOptions { Provider = SearchProvider.OpenSearch, Engine = { Url = "http://search:9200/base", IndexPrefix = "shop", Username = "shop", Password = "test-only", QueryTimeoutSeconds = 1 } };
        change?.Invoke(options.Engine);
        var client = new HttpClient(_handler);
        HttpSearchEngine.Configure(client, options.Engine);
        return new HttpSearchEngine(client, Options.Create(options), new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 5, 6, 7, 8, TimeSpan.Zero)));
    }

    [Fact]
    public async Task Searches_go_to_the_language_alias_with_basic_credentials()
    {
        var id = Guid.NewGuid();
        _handler.Answers.Enqueue((HttpStatusCode.OK, $$$"""{"hits":{"hits":[{"_id":"{{{id}}}","_score":1.5}]}}"""));

        var hits = await Engine().MatchAsync(SearchTerms.From("lamp", ["lamp"], []), "EN", 10);

        Assert.Equal(1.5, hits[id]);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/base/shop-en/_search", request.Path);
        Assert.StartsWith("Basic ", request.Auth, StringComparison.Ordinal);
        Assert.Empty(await Engine().MatchAsync(SearchTerms.From("", [], []), "en", 10));
        Assert.Null(await Engine().SimilarWordAsync("ab", "en"));
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task Listings_are_counted_with_one_search_on_the_language_alias()
    {
        var id = Guid.NewGuid();
        _handler.Answers.Enqueue((HttpStatusCode.OK, $$$"""{"hits":{"total":{"value":1},"hits":[{"_id":"{{{id}}}"}]},"aggregations":{"matching":{"doc_count":1} } }"""));

        var counts = await Engine().CountAsync(new ListingRequest(null, null, null, null, [new SaleFilter()], BrowseSort.Newest, 0, 24), "de");

        Assert.Equal([id], counts.Page);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal("/base/shop-de/_search", request.Path);
        Assert.Contains("post_filter", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Indexes_are_created_filled_and_published_by_name()
    {
        _handler.Answers.Enqueue((HttpStatusCode.NotFound, "{}"));
        Assert.False(await Engine().IndexCurrentAsync("fa"));
        Assert.Equal("/base/shop-fa/_mapping", _handler.Requests[^1].Path);
        // An index made before the listing facts (no version) is not current; one with them is.
        _handler.Answers.Enqueue((HttpStatusCode.OK, """{"shop-fa-20260101000000000":{"mappings":{"dynamic":"strict"}}}"""));
        Assert.False(await Engine().IndexCurrentAsync("fa"));
        var current = new JsonObject { ["shop-fa-20260101000000000"] = new JsonObject { ["mappings"] = new JsonObject { ["_meta"] = new JsonObject { ["version"] = SearchEngineRequests.MappingVersion } } } };
        _handler.Answers.Enqueue((HttpStatusCode.OK, current.ToJsonString()));
        Assert.True(await Engine().IndexCurrentAsync("fa"));

        var name = await Engine().CreateIndexAsync("fa");
        Assert.Equal("shop-fa-20260304050607008", name);
        Assert.Equal(HttpMethod.Put, _handler.Requests[^1].Method);
        Assert.Contains("persian", _handler.Requests[^1].Body, StringComparison.Ordinal);

        _handler.Answers.Enqueue((HttpStatusCode.OK, """{"errors":false,"items":[]}"""));
        await Engine().WriteAsync(name, [new SearchDocument { ProductId = Guid.NewGuid(), Locale = "fa", Title = "چراغ" }], NoFacts, []);
        Assert.Equal($"/base/{name}/_bulk?refresh=wait_for", _handler.Requests[^1].Path);
        _handler.Answers.Enqueue((HttpStatusCode.OK, """{"errors":false,"items":[]}"""));
        await Engine().WriteAsync("shop-fa", [], NoFacts, [Guid.NewGuid()]);
        Assert.EndsWith("require_alias=true", _handler.Requests[^1].Path, StringComparison.Ordinal);
        var requests = _handler.Requests.Count;
        await Engine().WriteAsync("shop-fa", [], NoFacts, []);
        Assert.Equal(requests, _handler.Requests.Count);

        _handler.Answers.Enqueue((HttpStatusCode.OK, """[{"index":"shop-fa-20260101000000000"}]"""));
        await Engine().PublishAsync("fa", name);
        Assert.Equal("/base/_aliases", _handler.Requests[^1].Path);
        Assert.Contains("shop-fa-20260101000000000", _handler.Requests[^1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Error_answers_timeouts_and_a_missing_address_become_engine_exceptions()
    {
        _handler.Answers.Enqueue((HttpStatusCode.InternalServerError, "broken"));
        var error = await Assert.ThrowsAsync<SearchEngineException>(() => Engine().IndexCurrentAsync("en"));
        Assert.Contains("500", error.Message, StringComparison.Ordinal);

        _handler.Answers.Enqueue((HttpStatusCode.OK, "not json"));
        await Assert.ThrowsAsync<SearchEngineException>(() => Engine().IndexCurrentAsync("en"));

        _handler.Delay = TimeSpan.FromSeconds(5);
        var slow = await Assert.ThrowsAsync<SearchEngineException>(() => Engine().SimilarWordAsync("lamp", "en"));
        Assert.Contains("longer than 1 s", slow.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<SearchEngineException>(() => Engine(e => e.Url = null).IndexCurrentAsync("en"));
    }

    [Fact]
    public void An_api_key_replaces_the_user_name()
    {
        using var client = new HttpClient();
        HttpSearchEngine.Configure(client, new SearchEngineOptions { Url = "https://es.example:9243", Username = "x", ApiKey = "test-key" });
        Assert.Equal("ApiKey", client.DefaultRequestHeaders.Authorization!.Scheme);
        Assert.Equal(new Uri("https://es.example:9243/"), client.BaseAddress);
        Assert.Equal(Timeout.InfiniteTimeSpan, client.Timeout);
    }
}

public sealed class SearchRegistrationTests
{
    private static ServiceProvider Build(params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = "PostgreSql",
            ["ConnectionStrings:Default"] = "Host=localhost;Database=never_opened;Username=test",
        };
        foreach (var (key, value) in settings)
            values[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddApplication(configuration);
        services.AddInfrastructure(configuration, persistDataProtectionKeys: false);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void PostgreSQL_searches_by_default_and_a_configured_engine_answers_with_the_database_behind_it()
    {
        using (var services = Build())
        {
            using var scope = services.CreateScope();
            Assert.IsType<PostgresProductSearch>(scope.ServiceProvider.GetRequiredService<IProductSearch>());
        }

        using var engine = Build(("Search:Provider", "OpenSearch"), ("Search:Engine:Url", "http://search:9200"));
        using var engineScope = engine.CreateScope();
        Assert.IsType<EngineProductSearch>(engineScope.ServiceProvider.GetRequiredService<IProductSearch>());
        Assert.IsType<PostgresProductSearch>(engineScope.ServiceProvider.GetRequiredService<IDatabaseProductSearch>());
        Assert.Equal("onlineshop-fa", engineScope.ServiceProvider.GetRequiredService<ISearchEngine>().AliasFor("fa"));
        Assert.Same(engine.GetRequiredService<SearchEngineHealth>(), engineScope.ServiceProvider.GetRequiredService<SearchEngineHealth>());
    }
}
