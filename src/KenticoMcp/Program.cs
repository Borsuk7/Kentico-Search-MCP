using KenticoMcp;

using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

if (args is ["--stdio"])
{
    var stdioBuilder = CreateConsoleBuilder();
    stdioBuilder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    AddDocsClient(stdioBuilder.Services);
    AddDocsTools(stdioBuilder.Services);
    stdioBuilder.Services.AddMcpServer().WithStdioServerTransport();
    await stdioBuilder.Build().RunAsync();
    return 0;
}

if (KenticoConsole.IsCommandLine(args))
{
    return await KenticoConsole.RunAsync(args, () =>
    {
        var consoleBuilder = CreateConsoleBuilder();
        AddDocsClient(consoleBuilder.Services);
        return consoleBuilder.Build();
    });
}

var builder = WebApplication.CreateBuilder(args);
AddDocsClient(builder.Services);
AddDocsTools(builder.Services);
builder.Services.AddMcpServer()
    .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless);

var app = builder.Build();
app.MapMcp("/mcp");
await app.RunAsync();
return 0;

static HostApplicationBuilder CreateConsoleBuilder()
{
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        ContentRootPath = AppContext.BaseDirectory
    });
    builder.Logging.ClearProviders();
    return builder;
}

static void AddDocsClient(IServiceCollection services)
{
    services.AddHttpClient<KenticoDocsClient>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(20);
    }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });
}

static void AddDocsTools(IServiceCollection services)
{
    services.AddSingleton(KenticoDocsTools.CreateSearchTool);
    services.AddSingleton(provider => McpServerTool.Create(KenticoDocsTools.GetPageAsync, new() { Services = provider }));
}
