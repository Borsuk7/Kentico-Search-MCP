using System.ComponentModel;
using System.Text.Json.Nodes;

using ModelContextProtocol.Server;

namespace KenticoMcp;

public static class KenticoDocsTools
{
    internal static McpServerTool CreateSearchTool(IServiceProvider services) => McpServerTool.Create(SearchAsync, new()
    {
        Services = services,
        SchemaCreateOptions = new()
        {
            TransformSchemaNode = (context, schema) =>
            {
                if (context.PropertyInfo?.Name == "snippet" && schema is JsonObject property && property["type"] is JsonArray types)
                {
                    // Keep nullability while advertising one type per schema branch.
                    property.Remove("type");
                    property["anyOf"] = new JsonArray(types.Select(type =>
                        (JsonNode)new JsonObject { ["type"] = type?.DeepClone() }).ToArray());
                }

                return schema;
            }
        }
    });

    [McpServerTool(Name = "search", ReadOnly = true, UseStructuredContent = true)]
    [Description("Search the Kentico Xperience 13 documentation. Returns titles, URLs, excerpts, and pagination.")]
    public static Task<SearchResults> SearchAsync(
        KenticoDocsClient docs,
        [Description("Search keywords or phrase.")] string query,
        [Description("One-based search results page. Defaults to 1.")] int page = 1,
        CancellationToken cancellationToken = default) => docs.SearchAsync(query, page, cancellationToken);

    [McpServerTool(Name = "get_page", ReadOnly = true)]
    [Description("Read only the main Markdown content of a Kentico documentation page.")]
    public static Task<string> GetPageAsync(
        KenticoDocsClient docs,
        [Description("HTTPS URL on docs.kentico.com, such as a URL returned by search.")] string url,
        CancellationToken cancellationToken = default) => docs.GetPageAsync(url, cancellationToken);
}

public sealed record SearchResults(
    string Query, int Page, int PageSize, int TotalResults, int TotalPages, string SearchUrl,
    IReadOnlyList<SearchResult> Results);

public sealed record SearchResult(string Title, string Url, string? Snippet);
