using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OnlineShop.Application.Search;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Search;

/// <summary>
/// PostgreSQL full-text search over the search documents. Each word becomes a prefix term of the 'simple' configuration
/// (no stemming: PostgreSQL has none for Persian, Arabic or Armenian; the texts are already in one spelling), its
/// synonyms OR-ed in, phrases kept in order; the weighted vector ranks title over keywords over details over
/// description. pg_trgm's word similarity of the title adds typo tolerance ("samsnug" still finds "samsung") and
/// powers "did you mean". The vector column and both GIN indexes are created by the PostgreSQL migration.
/// Both lookups use their index: the words first (ranked), then, only when they found fewer than asked for, titles similar
/// to the text (pg_trgm's <c>&lt;%</c> operator). A condition like <c>word_similarity(…) &gt; x</c> cannot use an index and
/// reads every document of the language (most of a second with 20,000 products).
/// </summary>
public sealed class PostgresProductSearch(AppDbContext db) : IDatabaseProductSearch
{
    /// <summary>A word similarity this high counts as a match on its own (pg_trgm's word_similarity).</summary>
    public const double TypoThreshold = 0.45;

    /// <summary>How similar (pg_trgm's similarity) a known word must be to be offered as "did you mean".</summary>
    public const double DidYouMeanThreshold = 0.3;

    public async Task<IReadOnlyDictionary<Guid, double>> MatchAsync(SearchTerms terms, string locale, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(terms);
        var query = TsQuery(terms);
        var hits = new Dictionary<Guid, double>();
        if (query.Length == 0)
            return hits;
        // ts_rank weights are {D, C, B, A}: description, details/codes, keywords, title.
        const string words = """
            SELECT d.product_id,
                   (ts_rank('{0.05, 0.2, 0.4, 1.0}', d.search_vector, q.query) * 2 + word_similarity(@text, d.title))::float8 AS score
            FROM search_documents d, (SELECT to_tsquery('simple', @query) AS query) q
            WHERE d.locale = @locale AND d.search_vector @@ q.query
            ORDER BY score DESC
            LIMIT @limit
            """;
        await ReadScoresAsync(words, hits, cancellationToken, ("text", terms.Text), ("query", query), ("locale", locale), ("limit", limit));
        if (hits.Count >= limit)
            return hits;

        // Typos: titles similar to the text. Only when the words alone did not fill the page.
        await SetWordSimilarityThresholdAsync(TypoThreshold, cancellationToken);
        const string typos = """
            SELECT d.product_id, word_similarity(@text, d.title)::float8 AS score
            FROM search_documents d
            WHERE d.locale = @locale AND @text <% d.title
            ORDER BY score DESC
            LIMIT @limit
            """;
        var similar = new Dictionary<Guid, double>();
        await ReadScoresAsync(typos, similar, cancellationToken, ("text", terms.Text), ("locale", locale), ("limit", limit));
        foreach (var (id, score) in similar.OrderByDescending(s => s.Value))
        {
            if (hits.Count >= limit)
                break;
            hits.TryAdd(id, score);
        }
        return hits;
    }

    private async Task ReadScoresAsync(string sql, Dictionary<Guid, double> scores, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = await CommandAsync(sql, cancellationToken, parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            scores[reader.GetGuid(0)] = reader.GetDouble(1);
    }

    public async Task<string?> SimilarWordAsync(string word, string locale, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Length < 3)
            return null;
        // A word of a document is at least as similar as word_similarity says for the whole text, so the trigram indexes
        // (<% on title and keywords) find every document that can hold the closest word; only their words are compared.
        // Words end at spaces and punctuation (an explicit list: what [:alnum:] means depends on the database's locale).
        await SetWordSimilarityThresholdAsync(DidYouMeanThreshold, cancellationToken);
        const string sql = """
            SELECT w
            FROM (SELECT DISTINCT regexp_split_to_table(d.title || ' ' || coalesce(d.keywords, ''), '[][\s,.;:!?(){}"«»،؛؟/|+*&#%=<>~^@_-]+') AS w
                  FROM (SELECT title, keywords FROM search_documents
                        WHERE locale = @locale AND (@word <% title OR @word <% keywords)
                        LIMIT 500) d) words
            WHERE length(w) > 2 AND w <> @word AND similarity(w, @word) > @threshold
            ORDER BY similarity(w, @word) DESC, w
            LIMIT 1
            """;
        await using var command = await CommandAsync(sql, cancellationToken, ("word", word), ("locale", locale), ("threshold", DidYouMeanThreshold));
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    /// <summary>
    /// pg_trgm's <c>&lt;%</c> operator compares with a setting of the session (it cannot take a parameter); Npgsql resets
    /// the session when the connection goes back to the pool.
    /// </summary>
    private async Task SetWordSimilarityThresholdAsync(double threshold, CancellationToken cancellationToken)
    {
        await using var command = await CommandAsync("SELECT set_config('pg_trgm.word_similarity_threshold', @threshold, false)", cancellationToken,
            ("threshold", threshold.ToString(CultureInfo.InvariantCulture)));
        await command.ExecuteScalarAsync(cancellationToken);
    }

    /// <summary>A command on the context's connection (opened here when closed), with named parameters.</summary>
    private async Task<System.Data.Common.DbCommand> CommandAsync(string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await db.Database.OpenConnectionAsync(cancellationToken);
        var command = connection.CreateCommand();
#pragma warning disable CA2100 // The SQL is a constant; every value is a parameter.
        command.CommandText = sql;
#pragma warning restore CA2100
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    /// <summary>
    /// The tsquery text: "(word:* | synonym:*) &amp; (next:*)", a phrase as "a &lt;-&gt; b:*". Only letters and digits reach
    /// it, so a typed operator can never break the query.
    /// </summary>
    public static string TsQuery(SearchTerms terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        var slots = new List<string>();
        foreach (var alternatives in terms.Words)
        {
            var options = alternatives
                .Select(phrase => Tokens(phrase))
                .Where(tokens => tokens.Count > 0)
                .Select(tokens => string.Join(" <-> ", tokens.Select((t, i) => i == tokens.Count - 1 ? $"{t}:*" : t)))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (options.Count > 0)
                slots.Add(options.Count == 1 ? options[0] : $"({string.Join(" | ", options)})");
        }
        return string.Join(" & ", slots);
    }

    private static List<string> Tokens(string phrase)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var c in phrase)
        {
            if (char.IsLetterOrDigit(c))
            {
                current.Append(c);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }
        if (current.Length > 0)
            tokens.Add(current.ToString());
        return tokens;
    }
}
