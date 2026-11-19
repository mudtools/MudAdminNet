using System.Text;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

var loggerFactory = LoggerFactory.Create(b => b.AddConsole().SetMinimumLevel(LogLevel.Error));
using var provider = new ServiceCollection().AddLogging().BuildServiceProvider();

var options = new McpServerOptions
{
    ServerInfo = new Implementation { Name = "probe", Version = "1.0.0" },
    Capabilities = new ServerCapabilities { Tools = new ToolsCapability() },
    ToolCollection = new McpServerPrimitiveCollection<McpServerTool>
    {
        McpServerTool.Create(AIFunctionFactory.Create(() => "pong", "ping_tool", "探针工具"),
            new McpServerToolCreateOptions { Name = "ping_tool" })
    }
};

JsonRpcMessage Parse(string json) => JsonSerializer.Deserialize<JsonRpcMessage>(json, McpJsonUtilities.DefaultOptions)!;

async Task<(string Body, string? SessionBefore, string? SessionAfter)> PostAsync(
    StreamableHttpServerTransport transport, McpServer server, string json)
{
    var before = transport.SessionId;
    using var buffer = new MemoryStream();
    var handled = await transport.HandlePostRequestAsync(Parse(json), buffer, CancellationToken.None);
    var body = Encoding.UTF8.GetString(buffer.ToArray());
    return ($"[handled={handled}] {body}", before, transport.SessionId);
}

// 场景 A：有状态，先 initialize，再在同一 transport 上 tools/list
var transportA = new StreamableHttpServerTransport(loggerFactory) { Stateless = false };
Console.WriteLine($"A created sessionId={transportA.SessionId ?? "<null>"}");
var serverA = McpServer.Create(transportA, options, loggerFactory, provider);
_ = serverA.RunAsync(CancellationToken.None);

var init = await PostAsync(transportA, serverA,
    """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"probe","version":"1"}}}""");
Console.WriteLine("A INIT before=" + (init.SessionBefore ?? "<null>") + " after=" + (init.SessionAfter ?? "<null>"));
Console.WriteLine("A INIT BODY " + init.Body);

var listA = await PostAsync(transportA, serverA, """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
Console.WriteLine("A LIST " + listA.Body);

// 场景 B：有状态，但未 initialize 直接 tools/list
var transportB = new StreamableHttpServerTransport(loggerFactory) { Stateless = false };
var serverB = McpServer.Create(transportB, options, loggerFactory, provider);
_ = serverB.RunAsync(CancellationToken.None);
var listB = await PostAsync(transportB, serverB, """{"jsonrpc":"2.0","id":3,"method":"tools/list","params":{}}""");
Console.WriteLine("B LIST(no init) " + listB.Body);

// 场景 C：显式指定 SessionId，看是否被保留
var transportC = new StreamableHttpServerTransport(loggerFactory) { Stateless = false, SessionId = "fixed-session-1" };
var serverC = McpServer.Create(transportC, options, loggerFactory, provider);
_ = serverC.RunAsync(CancellationToken.None);
var initC = await PostAsync(transportC, serverC,
    """{"jsonrpc":"2.0","id":4,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"probe","version":"1"}}}""");
Console.WriteLine("C INIT sessionId=" + (initC.SessionAfter ?? "<null>") + " body=" + initC.Body);
