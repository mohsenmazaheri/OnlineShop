using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Search;
using OnlineShop.Domain.Search;

namespace OnlineShop.Infrastructure.Search;

/// <summary>
/// The request bodies the shop sends to OpenSearch or Elasticsearch (both accept them unchanged) and the reading of
/// their answers. Kept apart from the HTTP calls so every body is tested on its own.
/// </summary>
public static class SearchEngineRequests
{
    /// <summary>Fields and weights, as in the database engines: title over keywords over details/codes over description.</summary>
    public static readonly string[] Fields = ["title^4", "keywords^2", "details", "codes", "description^0.5"];

    /// <summary>The engine's built-in analyzer for a language (stemming, stop words), "standard" when it has none.</summary>
    public static string LanguageAnalyzer(string locale)
    {
        ArgumentNullException.ThrowIfNull(locale);
        return locale.Split('-')[0].ToLowerInvariant() switch
        {
            "fa" => "persian",
            "ar" => "arabic",
            "hy" => "armenian",
            "de" => "german",
            "en" => "english",
            "fr" => "french",
            "es" => "spanish",
            "it" => "italian",
            "ru" => "russian",
            "tr" => "turkish",
            _ => "standard",
        };
    }

    /// <summary>
    /// The version of the fields below, kept in the index's mapping (_meta): an index with another one is replaced by a
    /// full rebuild. 1 = the texts (6c), 2 = with the listing facts (11c).
    /// </summary>
    public const int MappingVersion = 2;

    /// <summary>Terms aggregations return at most this many values (brands, groups, options, sub-categories, specs).</summary>
    public const int MaxBuckets = 10_000;

    /// <summary>
    /// A language's index: one shard, the language analyzer on the texts, codes split on spaces only, and a "words"
    /// field (title and keywords as written) for "did you mean"; then the listing facts (ids as keywords, numbers as
    /// doubles, spec numbers as nested pairs). Unknown fields are refused.
    /// </summary>
    public static JsonObject IndexDefinition(string locale, int replicas)
    {
        var language = LanguageAnalyzer(locale);
        static JsonObject Text(string analyzer, bool words = false)
        {
            var field = new JsonObject { ["type"] = "text", ["analyzer"] = analyzer };
            if (words)
                field["copy_to"] = "words";
            return field;
        }
        return new JsonObject
        {
            ["settings"] = new JsonObject
            {
                ["number_of_shards"] = 1,
                ["number_of_replicas"] = replicas,
                ["analysis"] = new JsonObject
                {
                    ["analyzer"] = new JsonObject
                    {
                        ["plain"] = new JsonObject { ["type"] = "custom", ["tokenizer"] = "whitespace", ["filter"] = new JsonArray("lowercase") },
                    },
                },
            },
            ["mappings"] = new JsonObject
            {
                ["dynamic"] = "strict",
                ["_meta"] = new JsonObject { ["version"] = MappingVersion },
                ["properties"] = new JsonObject
                {
                    ["title"] = Text(language, words: true),
                    ["keywords"] = Text(language, words: true),
                    ["details"] = Text(language),
                    ["codes"] = Text("plain"),
                    ["description"] = Text(language),
                    ["words"] = Text("plain"),
                    ["updated"] = new JsonObject { ["type"] = "date" },
                    ["category"] = Keyword(),
                    ["sub"] = Keyword(),
                    ["group"] = Keyword(),
                    ["brand"] = Keyword(),
                    ["price"] = Typed("double"),
                    ["discount"] = Typed("double"),
                    ["on_sale"] = Typed("boolean"),
                    ["available"] = Typed("boolean"),
                    ["created"] = Typed("date"),
                    ["number"] = Typed("long"),
                    ["rating"] = Typed("double"),
                    ["ratings"] = Typed("integer"),
                    ["options"] = Keyword(),
                    ["yes"] = Keyword(),
                    ["specs"] = Keyword(),
                    ["numbers"] = new JsonObject
                    {
                        ["type"] = "nested",
                        ["properties"] = new JsonObject { ["spec"] = Keyword(), ["value"] = Typed("double") },
                    },
                },
            },
        };
    }

    /// <summary>
    /// Every word must match through one of its alternatives (synonyms), each as a prefix ("sams" finds "samsung") or
    /// with a typo or two (fuzziness AUTO). Only ids and scores come back.
    /// </summary>
    public static JsonObject Match(SearchTerms terms, int limit)
    {
        ArgumentNullException.ThrowIfNull(terms);
        var must = new JsonArray();
        foreach (var alternatives in terms.Words)
        {
            var should = new JsonArray();
            foreach (var phrase in alternatives)
            {
                should.Add(new JsonObject
                {
                    ["multi_match"] = new JsonObject { ["query"] = phrase, ["type"] = "bool_prefix", ["fields"] = FieldList(), ["operator"] = "and" },
                });
                should.Add(new JsonObject
                {
                    ["multi_match"] = new JsonObject { ["query"] = phrase, ["fields"] = FieldList(), ["fuzziness"] = "AUTO", ["prefix_length"] = 1, ["operator"] = "and" },
                });
            }
            must.Add(new JsonObject { ["bool"] = new JsonObject { ["should"] = should, ["minimum_should_match"] = 1 } });
        }
        return new JsonObject
        {
            ["size"] = limit,
            ["_source"] = false,
            ["track_total_hits"] = false,
            ["query"] = new JsonObject { ["bool"] = new JsonObject { ["must"] = must } },
        };
    }

    /// <summary>The closest word of the titles and keywords (one edit for short words, two from seven letters).</summary>
    public static JsonObject SimilarWord(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return new JsonObject
        {
            ["size"] = 0,
            ["suggest"] = new JsonObject
            {
                ["word"] = new JsonObject
                {
                    ["text"] = word,
                    ["term"] = new JsonObject
                    {
                        ["field"] = "words",
                        ["suggest_mode"] = "always",
                        ["min_word_length"] = 3,
                        ["max_edits"] = word.Length >= 7 ? 2 : 1,
                        ["sort"] = "score",
                    },
                },
            },
        };
    }

    /// <summary>
    /// A bulk body (NDJSON): every upsert as an index action with its document and its product's listing facts (when it
    /// has them), every delete by product id.
    /// </summary>
    public static string Bulk(string index, IEnumerable<SearchDocument> upserts, IReadOnlyDictionary<Guid, ListingFacts> facts, IEnumerable<Guid> deletes)
    {
        ArgumentNullException.ThrowIfNull(upserts);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(deletes);
        var body = new StringBuilder();
        foreach (var d in upserts)
        {
            body.Append(new JsonObject { ["index"] = new JsonObject { ["_index"] = index, ["_id"] = Id(d.ProductId) } }.ToJsonString()).Append('\n');
            var document = new JsonObject
            {
                ["title"] = d.Title,
                ["keywords"] = d.Keywords ?? "",
                ["details"] = d.Details ?? "",
                ["codes"] = d.Codes ?? "",
                ["description"] = d.Description ?? "",
                ["updated"] = d.UpdatedUtc.ToString("O", CultureInfo.InvariantCulture),
            };
            if (facts.TryGetValue(d.ProductId, out var f))
                AddFacts(document, f);
            body.Append(document.ToJsonString()).Append('\n');
        }
        foreach (var id in deletes)
            body.Append(new JsonObject { ["delete"] = new JsonObject { ["_index"] = index, ["_id"] = Id(id) } }.ToJsonString()).Append('\n');
        return body.ToString();
    }

    /// <summary>Moves the alias to the new index and removes the older ones, in one atomic step.</summary>
    public static JsonObject Publish(string alias, string index, IEnumerable<string> older)
    {
        ArgumentNullException.ThrowIfNull(older);
        var actions = new JsonArray { new JsonObject { ["add"] = new JsonObject { ["index"] = index, ["alias"] = alias } } };
        foreach (var old in older.Where(o => o != index))
            actions.Add(new JsonObject { ["remove_index"] = new JsonObject { ["index"] = old } });
        return new JsonObject { ["actions"] = actions };
    }

    /// <summary>Product ids and scores of a search answer.</summary>
    public static IReadOnlyDictionary<Guid, double> ReadHits(JsonNode? answer)
    {
        var hits = new Dictionary<Guid, double>();
        if (answer?["hits"]?["hits"] is not JsonArray list)
            throw new SearchEngineException("The search answer has no hits.");
        foreach (var hit in list)
        {
            if (Guid.TryParse(hit?["_id"]?.GetValue<string>(), out var id))
                hits[id] = hit?["_score"]?.GetValue<double>() ?? 0;
        }
        return hits;
    }

    /// <summary>The best suggestion that is not the word itself, or null.</summary>
    public static string? ReadSuggestion(JsonNode? answer, string word)
    {
        if (answer?["suggest"]?["word"] is not JsonArray entries)
            return null;
        return entries.OfType<JsonObject>()
            .SelectMany(e => e["options"] as JsonArray ?? [])
            .Select(o => o?["text"]?.GetValue<string>())
            .FirstOrDefault(t => !string.IsNullOrEmpty(t) && t != word);
    }

    /// <summary>Throws when a bulk write refused an item (a delete of a missing document is fine).</summary>
    public static void EnsureBulkSucceeded(JsonNode? answer)
    {
        if (answer?["errors"]?.GetValue<bool>() != true)
            return;
        foreach (var item in answer["items"] as JsonArray ?? [])
        {
            if (item is not JsonObject action || action.Count == 0)
                continue;
            var (kind, result) = action.First();
            var status = result?["status"]?.GetValue<int>() ?? 0;
            if (status < 300 || (kind == "delete" && status == 404))
                continue;
            var error = result?["error"];
            throw new SearchEngineException($"The search engine refused a {kind} ({status}): {error?["type"]} {error?["reason"]}".TrimEnd());
        }
    }

    /// <summary>The names in a "_cat/indices" answer that are physical indexes of this alias ({alias}-{17 digits}).</summary>
    public static IReadOnlyList<string> ReadIndexNames(JsonNode? answer, string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);
        return (answer as JsonArray ?? [])
            .Select(i => i?["index"]?.GetValue<string>())
            .OfType<string>()
            .Where(name => name.Length == alias.Length + 18 && name.StartsWith(alias + "-", StringComparison.Ordinal) && IsPhysicalIndex(name))
            .ToList();
    }

    /// <summary>Whether the name is a physical index ({alias}-{17-digit timestamp}) rather than an alias.</summary>
    public static bool IsPhysicalIndex(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Length > 18 && name[^18] == '-' && name[^17..].All(char.IsAsciiDigit);
    }

    /// <summary>The listing facts of a document's product (see <see cref="IndexDefinition"/>).</summary>
    private static void AddFacts(JsonObject document, ListingFacts f)
    {
        document["category"] = Id(f.CategoryId);
        document["sub"] = Id(f.SubCategoryId);
        document["group"] = Id(f.GroupId);
        document["brand"] = f.BrandId is { } brand ? Id(brand) : null;
        document["price"] = f.Price;
        document["discount"] = f.Discount;
        document["on_sale"] = f.OnSale;
        document["available"] = f.Available;
        document["created"] = f.CreatedUtc.ToString("O", CultureInfo.InvariantCulture);
        document["number"] = f.Number;
        document["rating"] = f.Rating;
        document["ratings"] = f.Ratings;
        document["options"] = Ids(f.Options);
        document["yes"] = Ids(f.Yes);
        document["specs"] = Ids(f.Specs);
        document["numbers"] = new JsonArray(f.Numbers.Select(n => (JsonNode?)new JsonObject { ["spec"] = Id(n.SpecId), ["value"] = n.Value }).ToArray());
    }

    /// <summary>
    /// A listing in one request. The query is the scope (category, sub-category or brand, the products a text search
    /// found); the filters go in post_filter, so the top-level aggregations see the whole scope (what its facets list)
    /// and the hits only what matches. "matching" counts every facet under all filters; "f{i}" counts filter i's own facet
    /// under every other filter (disjunctive counts), its document count being what dropping that filter would show.
    /// By score: every match comes back, available first, then newest; otherwise the requested page in the requested
    /// order (ties: newest, then the highest number).
    /// </summary>
    public static JsonObject Listing(ListingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = new JsonArray();
        if (request.CategoryId is { } category)
            scope.Add(Term("category", Id(category)));
        if (request.SubCategoryId is { } sub)
            scope.Add(Term("sub", Id(sub)));
        if (request.BrandId is { } brandId)
            scope.Add(Term("brand", Id(brandId)));
        if (request.Found is { } found)
            scope.Add(new JsonObject { ["ids"] = new JsonObject { ["values"] = Ids(found) } });

        var clauses = request.Filters.Select(Clause).ToList();
        JsonObject AllBut(int skipped) => new()
        {
            ["bool"] = new JsonObject { ["filter"] = new JsonArray(clauses.Where((_, i) => i != skipped).Select(c => (JsonNode?)c.DeepClone()).ToArray()) },
        };

        var aggregations = new JsonObject
        {
            ["present_groups"] = Terms("group"),
            ["present_brands"] = Terms("brand"),
            ["present_options"] = Terms("options"),
            ["present_specs"] = Terms("specs"),
            ["matching"] = new JsonObject
            {
                ["filter"] = AllBut(-1),
                ["aggs"] = new JsonObject
                {
                    ["subs"] = Terms("sub"),
                    ["groups"] = Terms("group"),
                    ["brands"] = Terms("brand"),
                    ["price"] = Stats("price"),
                    ["stock"] = new JsonObject { ["filter"] = Term("available", true) },
                    ["sale"] = new JsonObject { ["filter"] = Term("on_sale", true) },
                    ["options"] = Terms("options"),
                    ["yes"] = Terms("yes"),
                    ["numbers"] = new JsonObject
                    {
                        ["nested"] = new JsonObject { ["path"] = "numbers" },
                        ["aggs"] = new JsonObject
                        {
                            ["specs"] = new JsonObject
                            {
                                ["terms"] = new JsonObject { ["field"] = "numbers.spec", ["size"] = MaxBuckets },
                                ["aggs"] = new JsonObject { ["values"] = Stats("numbers.value") },
                            },
                        },
                    },
                },
            },
        };
        for (var i = 0; i < request.Filters.Count; i++)
        {
            var own = new JsonObject { ["filter"] = AllBut(i) };
            if (OwnFacet(request.Filters[i]) is { } facet)
                own["aggs"] = facet;
            aggregations[$"f{i}"] = own;
        }

        var body = new JsonObject
        {
            ["from"] = request.ByScore ? 0 : request.Skip,
            ["size"] = request.ByScore ? request.Found!.Count : request.Take,
            ["_source"] = false,
            ["track_total_hits"] = true,
            ["query"] = new JsonObject { ["bool"] = new JsonObject { ["filter"] = scope } },
            ["sort"] = Sort(request),
            ["aggs"] = aggregations,
        };
        if (clauses.Count > 0)
            body["post_filter"] = AllBut(-1);
        return body;
    }

    /// <summary>Reads a <see cref="Listing"/> answer.</summary>
    public static ListingCounts ReadListing(JsonNode? answer, ListingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (answer?["hits"] is not JsonObject hits || hits["hits"] is not JsonArray list || answer["aggregations"] is not JsonObject aggregations)
            throw new SearchEngineException("The listing answer has no hits or aggregations.");
        var page = list.Select(h => h?["_id"]?.GetValue<string>()).Select(id => Guid.TryParse(id, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        var total = hits["total"]?["value"]?.GetValue<int>() ?? page.Count;
        var matching = aggregations["matching"];

        var groups = Buckets(matching?["groups"]);
        var brands = Buckets(matching?["brands"]);
        var price = Span(matching?["price"]);
        var inStock = Count(matching?["stock"]);
        var discounted = Count(matching?["sale"]);
        var options = Buckets(matching?["options"]);
        var yes = Buckets(matching?["yes"]);
        var numbers = new Dictionary<Guid, ValueSpan>();
        foreach (var bucket in matching?["numbers"]?["specs"]?["buckets"] as JsonArray ?? [])
        {
            if (Guid.TryParse(bucket?["key"]?.GetValue<string>(), out var spec) && Span(bucket?["values"]) is { } span)
                numbers[spec] = span;
        }

        var withoutFilter = new List<KeyValuePair<string, int>>();
        for (var i = 0; i < request.Filters.Count; i++)
        {
            var own = aggregations[$"f{i}"];
            var filter = request.Filters[i];
            withoutFilter.Add(KeyValuePair.Create(filter.Key, Count(own)));
            switch (filter)
            {
                case BrandFilter:
                    brands = Buckets(own?["brands"]);
                    break;
                case GroupFilter:
                    groups = Buckets(own?["groups"]);
                    break;
                case PriceFilter:
                    price = Span(own?["price"]);
                    break;
                case StockFilter:
                    inStock = Count(own?["stock"]);
                    break;
                case SaleFilter:
                    discounted = Count(own?["sale"]);
                    break;
                case OptionFilter option:
                    var counted = Buckets(own?["options"]);
                    foreach (var id in option.All)
                        options[id] = counted.GetValueOrDefault(id);
                    break;
                case NumberFilter number:
                    if (Span(own?["numbers"]?["spec"]?["values"]) is { } span)
                        numbers[number.Spec] = span;
                    else
                        numbers.Remove(number.Spec);
                    break;
                case YesFilter flag:
                    yes[flag.Spec] = Count(own?["yes"]);
                    break;
            }
        }

        return new ListingCounts(
            total,
            page,
            new ListingPresence(
                Buckets(aggregations["present_groups"]).Keys.ToHashSet(),
                Buckets(aggregations["present_brands"]).Keys.ToHashSet(),
                Buckets(aggregations["present_options"]).Keys.ToHashSet(),
                Buckets(aggregations["present_specs"]).Keys.ToHashSet()),
            Buckets(matching?["subs"]),
            groups,
            brands,
            price,
            inStock,
            discounted,
            options,
            numbers,
            yes,
            withoutFilter);
    }

    /// <summary>The fields' version of the index an alias points at ("{index}": {"mappings": {"_meta": …}}); 0 without one.</summary>
    public static int ReadMappingVersion(JsonNode? answer)
    {
        if (answer is not JsonObject indexes || indexes.Count == 0)
            return 0;
        var version = indexes.First().Value?["mappings"]?["_meta"]?["version"];
        return version is JsonValue value && value.TryGetValue<int>(out var number) ? number : 0;
    }

    /// <summary>The filter's query clause.</summary>
    private static JsonObject Clause(ListingFilter filter) => filter switch
    {
        BrandFilter brands => AnyOf("brand", brands.Ids),
        GroupFilter groups => AnyOf("group", groups.Ids),
        PriceFilter price => Range("price", price.Min, price.Max),
        StockFilter => Term("available", true),
        SaleFilter => Term("on_sale", true),
        OptionFilter option => AnyOf("options", option.Chosen),
        NumberFilter number => new JsonObject
        {
            ["nested"] = new JsonObject
            {
                ["path"] = "numbers",
                ["query"] = new JsonObject
                {
                    ["bool"] = new JsonObject
                    {
                        ["filter"] = new JsonArray(Term("numbers.spec", Id(number.Spec)), Range("numbers.value", number.Range.Min, number.Range.Max)),
                    },
                },
            },
        },
        YesFilter flag => Term("yes", Id(flag.Spec)),
        _ => throw new ArgumentOutOfRangeException(nameof(filter), filter.Key, "Unknown listing filter."),
    };

    /// <summary>The aggregation of the filter's own facet (inside its "f{i}" filter).</summary>
    private static JsonObject? OwnFacet(ListingFilter filter) => filter switch
    {
        BrandFilter => new JsonObject { ["brands"] = Terms("brand") },
        GroupFilter => new JsonObject { ["groups"] = Terms("group") },
        PriceFilter => new JsonObject { ["price"] = Stats("price") },
        StockFilter => new JsonObject { ["stock"] = new JsonObject { ["filter"] = Term("available", true) } },
        SaleFilter => new JsonObject { ["sale"] = new JsonObject { ["filter"] = Term("on_sale", true) } },
        OptionFilter { All.Count: > 0 } option => new JsonObject
        {
            ["options"] = new JsonObject { ["terms"] = new JsonObject { ["field"] = "options", ["size"] = option.All.Count, ["include"] = Ids(option.All) } },
        },
        NumberFilter number => new JsonObject
        {
            ["numbers"] = new JsonObject
            {
                ["nested"] = new JsonObject { ["path"] = "numbers" },
                ["aggs"] = new JsonObject
                {
                    ["spec"] = new JsonObject
                    {
                        ["filter"] = Term("numbers.spec", Id(number.Spec)),
                        ["aggs"] = new JsonObject { ["values"] = Stats("numbers.value") },
                    },
                },
            },
        },
        YesFilter flag => new JsonObject { ["yes"] = new JsonObject { ["filter"] = Term("yes", Id(flag.Spec)) } },
        _ => null,
    };

    private static JsonArray Sort(ListingRequest request)
    {
        static JsonObject By(string field, string order) => new() { [field] = new JsonObject { ["order"] = order } };
        var sort = new JsonArray();
        if (request.ByScore)
        {
            sort.Add(By("available", "desc"));
        }
        else
        {
            switch (request.Sort)
            {
                case BrowseSort.PriceAsc:
                    sort.Add(By("price", "asc"));
                    break;
                case BrowseSort.PriceDesc:
                    sort.Add(By("price", "desc"));
                    break;
                case BrowseSort.Rating:
                    sort.Add(By("rating", "desc"));
                    sort.Add(By("ratings", "desc"));
                    break;
                case BrowseSort.Discount:
                    sort.Add(By("discount", "desc"));
                    break;
            }
        }
        sort.Add(By("created", "desc"));
        sort.Add(By("number", "desc"));
        return sort;
    }

    private static JsonObject Term(string field, JsonNode value) => new() { ["term"] = new JsonObject { [field] = value } };

    /// <summary>Any of the values; none matches nothing (an unknown brand or option in the address).</summary>
    private static JsonObject AnyOf(string field, IReadOnlyCollection<Guid> ids) =>
        ids.Count == 0 ? new JsonObject { ["match_none"] = new JsonObject() } : new JsonObject { ["terms"] = new JsonObject { [field] = Ids(ids) } };

    private static JsonObject Range(string field, decimal? min, decimal? max)
    {
        var range = new JsonObject();
        if (min is { } from)
            range["gte"] = from;
        if (max is { } to)
            range["lte"] = to;
        return new JsonObject { ["range"] = new JsonObject { [field] = range } };
    }

    private static JsonObject Terms(string field) => new() { ["terms"] = new JsonObject { ["field"] = field, ["size"] = MaxBuckets } };

    private static JsonObject Stats(string field) => new() { ["stats"] = new JsonObject { ["field"] = field } };

    private static Dictionary<Guid, int> Buckets(JsonNode? aggregation)
    {
        var counts = new Dictionary<Guid, int>();
        foreach (var bucket in aggregation?["buckets"] as JsonArray ?? [])
        {
            if (Guid.TryParse(bucket?["key"]?.GetValue<string>(), out var id))
                counts[id] = bucket!["doc_count"]?.GetValue<int>() ?? 0;
        }
        return counts;
    }

    private static int Count(JsonNode? aggregation) => aggregation?["doc_count"]?.GetValue<int>() ?? 0;

    /// <summary>
    /// A stats aggregation's smallest and largest value; null when it saw none. Prices and spec numbers are
    /// numeric(18,2) in the database: the doubles come back with that scale, as the database listing has them.
    /// </summary>
    private static ValueSpan? Span(JsonNode? stats)
    {
        if (stats?["count"]?.GetValue<long>() is not > 0 || stats["min"] is not JsonValue min || stats["max"] is not JsonValue max)
            return null;
        return new ValueSpan(Amount(min.GetValue<double>()), Amount(max.GetValue<double>()));
    }

    private static decimal Amount(double value) => Math.Round((decimal)value, 2, MidpointRounding.AwayFromZero) + 0.00m;

    private static JsonObject Keyword() => new() { ["type"] = "keyword" };

    private static JsonObject Typed(string type) => new() { ["type"] = type };

    private static JsonArray Ids(IEnumerable<Guid> ids) => new(ids.Select(id => (JsonNode?)JsonValue.Create(Id(id))).ToArray());

    private static string Id(Guid id) => id.ToString("D");

    private static JsonArray FieldList() => new(Fields.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray());
}
