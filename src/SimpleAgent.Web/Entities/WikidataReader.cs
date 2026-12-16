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
        var exact = labels.GetProperty("search").EnumerateArray().Select(hit => IdOf(hit, "id")).ToArray();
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
        var claims = response.GetProperty("claims");
        if (claims.ValueKind == JsonValueKind.Object && claims.TryGetProperty(property.Code, out var statements))
        {
            foreach (var claim in statements.EnumerateArray())
            {
                if (claim.GetProperty("rank").GetString() == "deprecated" ||
                    !claim.GetProperty("mainsnak").TryGetProperty("datavalue", out var data) ||
                    data.GetProperty("type").GetString() != "wikibase-entityid")
                {
                    continue;
                }

                total++;
                if (links.Count < EntityLookupResult.MAX_RELATIONS)
                {
                    links.Add((IdOf(data.GetProperty("value"), "id"), StatementYears(claim)));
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
        return full.GetProperty("query").GetProperty("search").EnumerateArray().Select(hit => IdOf(hit, "title"))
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
        foreach (var entity in json.GetProperty("entities").EnumerateObject())
        {
            if (entity.Value.TryGetProperty("missing", out _))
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
        if (document.RootElement.TryGetProperty("error", out var error))
        {
            throw new InvalidDataException($"Wikidata returned {error.GetProperty("code").GetString()}.");
        }

        return document.RootElement.Clone();
    }

    private static EntityId IdOf(JsonElement value, string key) =>
        new(value.GetProperty(key).GetString() ?? throw new InvalidDataException("Wikidata item ID is missing."));

    private static string? EnglishTitle(JsonElement item) =>
        item.TryGetProperty("sitelinks", out var links) && links.ValueKind == JsonValueKind.Object &&
        links.TryGetProperty("enwiki", out var article) ? article.GetProperty("title").GetString() : null;

    private static string? English(JsonElement value, string key) =>
        value.TryGetProperty(key, out var entries) && entries.ValueKind == JsonValueKind.Object &&
        entries.TryGetProperty("en", out var item) ? item.GetProperty("value").GetString() : null;

    private static string? StatementYears(JsonElement claim)
    {
        if (!claim.TryGetProperty("qualifiers", out var qualifiers) ||
            !qualifiers.TryGetProperty(POINT_IN_TIME, out var dates))
        {
            return null;
        }

        List<string> years = [];
        foreach (var date in dates.EnumerateArray())
        {
            if (!date.TryGetProperty("datavalue", out var data))
            {
                continue;
            }

            var value = data.GetProperty("value");
            if (value.GetProperty("precision").GetInt32() >= YEAR_PRECISION &&
                value.GetProperty("time").GetString() is { Length: > 1 } stamp)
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
}
