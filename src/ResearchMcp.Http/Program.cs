namespace ResearchMcp.Http;

/// <summary>Hosts independent research tools at a Streamable HTTP MCP endpoint.</summary>
internal static class Program
{
    private static Task Main(string[] args) => Build(args).RunAsync();

    internal static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.Services.AddMcpServer()
            .WithHttpTransport()
            .WithToolsFromAssembly(typeof(Program).Assembly);

        var app = builder.Build();
        app.MapMcp(MCP_PATH);
        return app;
    }

    internal const string MCP_PATH = "/mcp";
}
