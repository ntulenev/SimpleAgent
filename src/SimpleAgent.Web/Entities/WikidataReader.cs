using System.Net;
using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Entities;

namespace SimpleAgent.Tools;

/// <summary>Reads bounded English candidate lists and item-valued claims from the Wikidata Action API.</summary>
internal sealed class WikidataReader : IEntityReader, IDisposable
{
    internal WikidataReader() : this(ReadResilience.Wrap(new SocketsHttpHandler
    {
        ConnectCallback = PublicHttps.ConnectAsync,
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    }))
    { }

    internal WikidataReader(HttpMessageHandler handler)
    {
        _http = new HttpClient(handler) { BaseAddress = _endpoint, MaxResponseContentBufferSize = MAX_RESPONSE_BYTES };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SimpleAgent (https://github.com/ntulenev/SimpleAgent)");
    }

    /// <inheritdoc/>
    public async Task<EntityLookupResult> SearchAsync(string query, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        if (query.Length > MAX_QUERY_LENGTH || query.Any(char.IsControl))
        {
            throw new FormatException($"Use a name of up to {MAX_QUERY_LENGTH} characters without control characters.");
        }

        query = query.Trim();
        string term = Uri.EscapeDataString(query);
        int limit = EntityLookupResult.MAX_CANDIDATES;
        var labels = await GetAsync($"action=wbsearchentities&language=en&limit={limit}&search={term}", token);
        var ranked = await SearchDescriptionsAsync(term, token);
        var exact = labels.GetProperty(SEARCH_KEY).EnumerateArray().Select(hit => IdOf(hit, "id")).ToArray();
        if (exact.Length == 0 && ranked.Length == 0)
        {
            // Models sometimes append the relation they intend to follow to the entity name.
            string? suffix = EntityProperty.Names.Select(name => " " + name.Replace(PROPERTY_SEPARATOR,
                WORD_SEPARATOR)).FirstOrDefault(name =>
                query.EndsWith(name, StringComparison.OrdinalIgnoreCase));
            if (suffix is not null)
            {
                ranked = await SearchDescriptionsAsync(Uri.EscapeDataString(query[..^suffix.Length]), token);
            }
        }

        // Keep the best label match and leave room for candidates matched by year or description.
        var ids = exact.Take(1).Concat(ranked).Concat(exact).Distinct().Take(limit).ToArray();
        if (ids.Length == 0)
        {
            return EntityLookupResult.Candidates([]);
        }

        var items = await DescribeAsync(ids, token, includeTitles: true);
        return EntityLookupResult.Candidates(ids.Select(id => items[id]));
    }

    /// <inheritdoc/>
    public async Task<EntityLookupResult> FollowAsync(EntityId id, EntityProperty property, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(property);
        var response = await GetAsync($"action=wbgetclaims&entity={id.Value}&property={property.Code}", token);
        var links = new List<(EntityId Id, string? Year)>();
        int total = 0;
        var claims = response.GetProperty(CLAIMS_KEY);
        if (claims.ValueKind == JsonValueKind.Object && claims.TryGetProperty(property.Code, out var statements))
        {
            foreach (var claim in statements.EnumerateArray())
            {
                if (claim.GetProperty(RANK_KEY).GetString() == "deprecated" ||
                    !claim.GetProperty(MAINSNAK_KEY).TryGetProperty(DATAVALUE_KEY, out var data) ||
                    data.GetProperty(TYPE_KEY).GetString() != "wikibase-entityid")
                {
                    continue;
                }

                total++;
                if (links.Count < EntityLookupResult.MAX_RELATIONS)
                {
                    links.Add((IdOf(data.GetProperty(VALUE_KEY), "id"), StatementYears(claim)));
                }
            }
        }

        var items = await DescribeAsync(links.Select(link => link.Id).Prepend(id).Distinct(), token);
        return EntityLookupResult.Relations(items[id], property, links.Select(link => (items[link.Id], link.Year)),
            total);
    }

    private async Task<EntityId[]> SearchDescriptionsAsync(string escapedTerm, CancellationToken token)
    {
        int limit = EntityLookupResult.MAX_CANDIDATES;
        var full = await GetAsync($"action=query&list=search&srnamespace=0&srlimit={limit}&srprop=&srsearch=" +
            escapedTerm, token);
        return full.GetProperty(QUERY_KEY).GetProperty(SEARCH_KEY).EnumerateArray().Select(hit => IdOf(hit, "title"))
            .ToArray();
    }

    private async Task<Dictionary<EntityId, EntityItem>> DescribeAsync(IEnumerable<EntityId> ids,
        CancellationToken token, bool includeTitles = false)
    {
        string joined = string.Join('|', ids.Select(id => id.Value));
        string fields = includeTitles ? "labels|descriptions|sitelinks&sitefilter=enwiki" : "labels|descriptions";
        var json = await GetAsync($"action=wbgetentities&ids={joined}&props={fields}" +
            "&languages=en|mul&languagefallback=1", token);
        Dictionary<EntityId, EntityItem> items = [];
        foreach (var entity in json.GetProperty(ENTITIES_KEY).EnumerateObject())
        {
            if (entity.Value.TryGetProperty(MISSING_KEY, out _))
            {
                throw new FormatException($"Wikidata item {entity.Name} was not found.");
            }

            var id = new EntityId(entity.Name);
            items.Add(id, new EntityItem(id, English(entity.Value, "labels") ?? id.Value,
                English(entity.Value, "descriptions") ?? string.Empty, EnglishTitle(entity.Value)));
        }

        return items;
    }

    private async Task<JsonElement> GetAsync(string parameters, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] bytes = await _http.GetByteArrayAsync($"?format=json&maxlag=5&{parameters}", token);
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.TryGetProperty(ERROR_KEY, out var error))
        {
            throw new InvalidDataException($"Wikidata returned {error.GetProperty(CODE_KEY).GetString()}.");
        }

        return document.RootElement.Clone();
    }

    private static EntityId IdOf(JsonElement value, string key) =>
        new(value.GetProperty(key).GetString() ?? throw new InvalidDataException("Wikidata item ID is missing."));

    private static string? EnglishTitle(JsonElement item) =>
        item.TryGetProperty(SITELINKS_KEY, out var links) && links.ValueKind == JsonValueKind.Object &&
        links.TryGetProperty(ENWIKI_KEY, out var article) ? article.GetProperty(TITLE_KEY).GetString() : null;

    private static string? English(JsonElement value, string key) =>
        value.TryGetProperty(key, out var entries) && entries.ValueKind == JsonValueKind.Object &&
        entries.TryGetProperty(EN_KEY, out var item) ? item.GetProperty(VALUE_KEY).GetString() : null;

    private static string? StatementYears(JsonElement claim)
    {
        if (!claim.TryGetProperty(QUALIFIERS_KEY, out var qualifiers) ||
            !qualifiers.TryGetProperty(POINT_IN_TIME, out var dates))
        {
            return null;
        }

        List<string> years = [];
        foreach (var date in dates.EnumerateArray())
        {
            if (!date.TryGetProperty(DATAVALUE_KEY, out var data))
            {
                continue;
            }

            var value = data.GetProperty(VALUE_KEY);
            if (value.GetProperty(PRECISION_KEY).GetInt32() >= YEAR_PRECISION &&
                value.GetProperty(TIME_KEY).GetString() is { Length: > 1 } stamp)
            {
                int end = stamp.IndexOf(DATE_SEPARATOR, 1);
                if (end > 1)
                {
                    years.Add(stamp[..end].TrimStart(POSITIVE_SIGN));
                }
            }
        }

        return years.Count == 0 ? null : string.Join(", ", years.Distinct().Take(MAX_YEARS));
    }

    /// <inheritdoc/>
    public void Dispose() => _http.Dispose();

    private const char PROPERTY_SEPARATOR = '_';
    private const char WORD_SEPARATOR = ' ';
    private const char DATE_SEPARATOR = '-';
    private const char POSITIVE_SIGN = '+';
    private const string POINT_IN_TIME = "P585";
    private const int YEAR_PRECISION = 9;
    private const int MAX_YEARS = 4;
    private const int MAX_QUERY_LENGTH = 100;
    private const int MAX_RESPONSE_BYTES = 512 * 1024;
    private static readonly Uri _endpoint = new("https://www.wikidata.org/w/api.php");
    private readonly HttpClient _http;

    private const string CLAIMS_KEY = "claims";
    private const string CODE_KEY = "code";
    private const string DATAVALUE_KEY = "datavalue";
    private const string ENTITIES_KEY = "entities";
    private const string ENWIKI_KEY = "enwiki";
    private const string EN_KEY = "en";
    private const string ERROR_KEY = "error";
    private const string MAINSNAK_KEY = "mainsnak";
    private const string MISSING_KEY = "missing";
    private const string PRECISION_KEY = "precision";
    private const string QUALIFIERS_KEY = "qualifiers";
    private const string QUERY_KEY = "query";
    private const string RANK_KEY = "rank";
    private const string SEARCH_KEY = "search";
    private const string SITELINKS_KEY = "sitelinks";
    private const string TIME_KEY = "time";
    private const string TITLE_KEY = "title";
    private const string TYPE_KEY = "type";
    private const string VALUE_KEY = "value";
}
