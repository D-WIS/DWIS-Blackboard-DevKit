using DWIS.DevKit.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// The DWIS Blackboard MCP server (Appendix I of the design, decision D-38): a program an AI assistant starts and
// talks to over its standard input and output (the stdio transport of the Model Context Protocol). It reaches
// the Blackboard over OPC UA through the unchanged C# client, as an application does, and the semantic service's
// HTTP API for the one thing OPC UA cannot do (validate a manifest without storing it).
//   BLACKBOARD_URL     the OPC UA endpoint of the real-time process (default opc.tcp://localhost:48030, the lab-in-a-box)
//   DWIS_SEMANTIC_API  the semantic service's API (default http://localhost:8080/api/v1, published by the lab-in-a-box)
var builder = Host.CreateApplicationBuilder(args);

// Standard output carries the protocol: every log line goes to standard error.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton<Blackboard>();
builder.Services.AddSingleton<SemanticApi>();
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<BlackboardTools>();

await builder.Build().RunAsync().ConfigureAwait(false);
