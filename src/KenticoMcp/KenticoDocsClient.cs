using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.WebUtilities;

using ModelContextProtocol;

namespace KenticoMcp;

public sealed partial class KenticoDocsClient(HttpClient http, IConfiguration configuration)
{
    private static readonly Uri _docsOrigin = new("https://docs.kentico.com/");
    private const int PageSize = 20;
    private const int MaxRedirects = 5;
    private static readonly string[] _inputValue = ["title", "url", "description"];

    public async Task<SearchResults> SearchAsync(string query, int page, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new McpException("Enter a search query.");
        if (page < 1)
            throw new McpException("The search page must be at least 1.");

        query = query.Trim();
        var searchUrl = QueryHelpers.AddQueryString(new Uri(_docsOrigin, "13/search").AbsoluteUri,
            new Dictionary<string, string?>
                { ["query"] = query, ["page"] = page.ToString(CultureInfo.InvariantCulture) });

        // The docs site's browser client skips queries shorter than two characters.
        if (query.Length < 2)
            return new SearchResults(query, page, PageSize, 0, 0, searchUrl, []);

        var result = await SearchPageAsync(query, page, cancellationToken);
        // Algolia can suppress totals for requests beyond its pagination limit.
        var totals = page > 1 && result.NbHits == 0
            ? await SearchPageAsync(query, 1, cancellationToken)
            : result;

        var hits = new List<SearchResult>(result.Hits.Length);
        foreach (var hit in result.Hits)
        {
            if (!Uri.TryCreate(_docsOrigin, hit.Url, out var url) || !IsDocsUrl(url))
                throw new McpException("Kentico documentation search returned an invalid result URL.");

            var excerpt = hit.SnippetResult?.Content?.Value ?? hit.HighlightResult?.Content?.Value;
            if (excerpt is not null)
            {
                excerpt = WebUtility.HtmlDecode(excerpt
                    .Replace("<em class=\"ais-Highlight\">", "", StringComparison.Ordinal)
                    .Replace("</em>", "", StringComparison.Ordinal));
            }

            var snippet = MyRegex().Replace(excerpt ?? hit.Description ?? "", " ").Trim();
            hits.Add(new SearchResult(hit.Title, url.AbsoluteUri, snippet.Length > 0 ? snippet : null));
        }

        return new SearchResults(query, page, PageSize, totals.NbHits, totals.NbPages, searchUrl, hits);
    }

    private async Task<AlgoliaPage> SearchPageAsync(string query, int page, CancellationToken cancellationToken)
    {
        var appId = configuration["KenticoSearch:ApplicationId"];
        var key = configuration["KenticoSearch:PublicSearchKey"];
        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(key))
            throw new McpException("The Kentico search backend is missing its public search configuration.");

        // These are the index and search options used by the Xperience 13 search page.
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{appId}-dsn.algolia.net/1/indexes/*/queries");
        request.Headers.Add("X-Algolia-Application-Id", appId);
        request.Headers.Add("X-Algolia-API-Key", key);
        request.Content = JsonContent.Create(new
        {
            requests = new[]
            {
                new
                {
                    indexName = "SupportedVersions",
                    query,
                    page = page - 1,
                    hitsPerPage = PageSize,
                    advancedSyntax = true,
                    distinct = true,
                    filters = "collection:13",
                    attributesToRetrieve = _inputValue
                }
            }
        });

        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new McpException($"Kentico documentation search returned HTTP {(int)response.StatusCode}.");

        var data = await response.Content.ReadFromJsonAsync<AlgoliaResponse>(cancellationToken);
        return data?.Results?.FirstOrDefault()
               ?? throw new McpException("Kentico documentation search returned an unexpected response.");
    }

    public async Task<string> GetPageAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsDocsUrl(uri))
            throw new McpException("Enter an HTTPS documentation URL on docs.kentico.com.");

        var page = new UriBuilder(uri) { Fragment = "" };
        var explicitMarkdown = page.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        var markdown = await ReadMarkdownAsync(page.Uri, cancellationToken);
        if (markdown is null)
        {
            // Kentico offers both an explicit .md URL and Accept-based content negotiation.
            page.Path = explicitMarkdown ? page.Path[..^3] : page.Path.TrimEnd('/') + ".md";
            markdown = await ReadMarkdownAsync(page.Uri, cancellationToken);
        }

        if (markdown is null)
            throw new McpException("No documentation page with Markdown content was found at that URL.");

        var content = ExtractPageBody(markdown);
        if (string.IsNullOrWhiteSpace(content))
            throw new McpException("That documentation page has no main content.");

        return content;
    }

    private async Task<string?> ReadMarkdownAsync(Uri url, CancellationToken cancellationToken)
    {
        for (var redirects = 0;; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("text/markdown");
            using var response = await SendAsync(request, cancellationToken);

            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (redirects == MaxRedirects || response.Headers.Location is not { } location ||
                    !Uri.TryCreate(url, location, out var next) || !IsDocsUrl(next))
                    throw new McpException(
                        "The Kentico documentation URL redirected to an unsupported location or too many times.");

                url = next;
                continue;
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
                throw new McpException($"Kentico documentation returned HTTP {(int)response.StatusCode}.");

            return string.Equals(response.Content.Headers.ContentType?.MediaType, "text/markdown",
                StringComparison.OrdinalIgnoreCase)
                ? await response.Content.ReadAsStringAsync(cancellationToken)
                : null;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new McpException("The Kentico documentation service could not be reached.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new McpException("The Kentico documentation request timed out.");
        }
    }

    private static bool IsDocsUrl(Uri url) => url.Scheme == Uri.UriSchemeHttps &&
                                              url is { IsDefaultPort: true, UserInfo.Length: 0 } &&
                                              string.Equals(url.Host, _docsOrigin.Host, StringComparison.OrdinalIgnoreCase);

    private static string ExtractPageBody(string markdown)
    {
        var content = markdown.ReplaceLineEndings("\n").TrimStart('\uFEFF');
        if (content.StartsWith("---\n", StringComparison.Ordinal))
        {
            var frontMatterEnd = content.IndexOf("\n---\n", 3, StringComparison.Ordinal);
            if (frontMatterEnd >= 0)
                content = content[(frontMatterEnd + 5)..].TrimStart('\n');
        }

        // Kentico inserts a site-wide index notice above the actual page body.
        if (content.StartsWith("> Agent instructions:\n", StringComparison.Ordinal) ||
            content.StartsWith("> **Documentation indexes**\n", StringComparison.Ordinal))
        {
            var noticeEnd = content.IndexOf("\n\n", StringComparison.Ordinal);
            if (noticeEnd >= 0)
                content = content[(noticeEnd + 2)..];
        }

        return content.Trim('\n');
    }

    private sealed record AlgoliaResponse(AlgoliaPage[] Results);

    private sealed record AlgoliaPage(AlgoliaHit[] Hits, int NbHits, int NbPages);

    private sealed record AlgoliaHit(
        string Title,
        string Url,
        string? Description,
        [property: JsonPropertyName("_snippetResult")]
        AlgoliaContent? SnippetResult,
        [property: JsonPropertyName("_highlightResult")]
        AlgoliaContent? HighlightResult);

    private sealed record AlgoliaContent(AlgoliaValue? Content);

    private sealed record AlgoliaValue(string Value);

    [GeneratedRegex(@"\s+")]
    private static partial Regex MyRegex();
}
