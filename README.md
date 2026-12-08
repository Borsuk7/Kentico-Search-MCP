# Kentico Docs MCP

Search Kentico Xperience 13 documentation and read Kentico documentation pages from the terminal or an MCP client.

## Run locally

Install the .NET 10 SDK and run these commands from the repository root. The solution is `KenticoMcp.slnx` and the server project is under `src/KenticoMcp`.

```sh
dotnet build KenticoMcp.slnx
dotnet run --project src/KenticoMcp -- --urls http://127.0.0.1:5000
```

## Run from the terminal

```sh
dotnet run --no-launch-profile --project src/KenticoMcp -- search "page builder" --page 2
dotnet run --no-launch-profile --project src/KenticoMcp -- get-page "https://docs.kentico.com/13/developing-websites/page-builder-development"
dotnet run --no-launch-profile --project src/KenticoMcp -- --help
```

`search` writes JSON to stdout and defaults to page 1. `get-page` (also `get_page`) writes the article Markdown to stdout. Run the built `KenticoMcp.dll` with `dotnet` to pipe or redirect the output. Errors go to stderr, with exit code 1 for tool failures and 2 for invalid command syntax.

## Connect an MCP client over stdio

Build the solution, then configure the client to launch `dotnet` with the absolute path to the built DLL and `--stdio` as arguments. For clients that use `mcpServers`, the configuration looks like this:

```json
{
  "mcpServers": {
    "kentico-docs": {
      "command": "dotnet",
      "args": ["/absolute/path/to/src/KenticoMcp/bin/Debug/net10.0/KenticoMcp.dll", "--stdio"]
    }
  }
}
```

## Test with MCP Inspector

Leave the server running. In a second terminal with a supported Node.js version, open MCP Inspector with the local Streamable HTTP endpoint and select modern MCP (`2026-07-28`). Inspector defaults to the legacy handshake when no era is specified.

```sh
npx @modelcontextprotocol/inspector --server-url http://127.0.0.1:5000/mcp --transport http --protocol-era modern
```

1. Connect and check that Connection Info shows **Modern** and **Sessionless**. List the tools and check that `search` and `get_page` appear.
2. Select `search` and check that **Schema portability** reports zero errors and warnings. Call it with `query` set to `test` and `page` set to `2`. Check that the response reports page `2` and includes titles, URLs, snippets, and pagination totals.
3. Copy a result URL into `get_page`. Check that the response contains the article as Markdown with no navigation or footer.

[MCP Inspector protocol eras](https://modelcontextprotocol.io/docs/2026-07-28/tools/inspector/protocol-eras)

## Tools

| Tool | Example arguments | Response |
| --- | --- | --- |
| `search` | `{"query":"test","page":2}` | Ranked titles, URLs, and snippets with the search URL and pagination totals. Pages start at 1 and default to 1. |
| `get_page` | `{"url":"https://docs.kentico.com/13/developing-websites/page-builder-development"}` | Main page content as Markdown. Accepts standard Kentico docs URLs and `.md` links. |

Search uses the same public Algolia index and collection filter as the [Kentico Xperience 13 search page](https://docs.kentico.com/13/search?query=test&page=2). The public browser search settings are in `src/KenticoMcp/appsettings.json` and can be overridden with `KenticoSearch__ApplicationId` and `KenticoSearch__PublicSearchKey`.
