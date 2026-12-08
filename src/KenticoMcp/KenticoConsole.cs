using System.Globalization;
using System.Text;
using System.Text.Json;

using ModelContextProtocol;

namespace KenticoMcp;

internal static class KenticoConsole
{
    private const string Usage = """
        Usage:
          KenticoMcp search "<query>" [--page <number>]
          KenticoMcp get-page "<url>"
          KenticoMcp --stdio
          KenticoMcp --help

        Search writes JSON. Get-page writes Markdown and also accepts the name get_page.
        Run without a command to start the HTTP MCP server.
        """;

    private static readonly JsonSerializerOptions SearchJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static bool IsCommandLine(string[] args) => args.Length > 0 &&
        (args[0] is "search" or "get-page" or "get_page" or "--stdio" or "--help" or "-h" or "help" ||
         (!args[0].StartsWith('-') && !args[0].Contains('=')));

    public static async Task<int> RunAsync(string[] args, Func<IHost> buildHost)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args is ["--help" or "-h" or "help"] ||
            args is ["search" or "get-page" or "get_page", "--help" or "-h"])
        {
            Console.WriteLine(Usage);
            return 0;
        }

        Func<KenticoDocsClient, CancellationToken, Task<string>> run;
        switch (args)
        {
            case ["search", var query, .. var options]:
                var page = 1;
                if (options.Length != 0 &&
                    (options is not ["--page", var value] ||
                     !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out page)))
                {
                    return UsageError("Search accepts an optional page number, for example --page 2.");
                }

                run = async (docs, token) => JsonSerializer.Serialize(
                    await KenticoDocsTools.SearchAsync(docs, query, page, token), SearchJson);
                break;

            case ["get-page" or "get_page", var url]:
                run = (docs, token) => KenticoDocsTools.GetPageAsync(docs, url, token);
                break;

            default:
                return UsageError("Invalid command or arguments.");
        }

        using var host = buildHost();
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        try
        {
            await host.StartAsync(stopping);
            var output = await run(host.Services.GetRequiredService<KenticoDocsClient>(), stopping);
            stopping.ThrowIfCancellationRequested();
            Console.WriteLine(output);
            return 0;
        }
        catch (McpException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (JsonException)
        {
            Console.Error.WriteLine("Kentico documentation search returned an unexpected response.");
            return 1;
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return 130;
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private static int UsageError(string message)
    {
        Console.Error.WriteLine(message);
        Console.Error.WriteLine(Usage);
        return 2;
    }
}
