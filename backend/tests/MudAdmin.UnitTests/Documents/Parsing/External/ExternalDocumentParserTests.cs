using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Parsing.External;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Documents.Parsing.External;

/// <summary>
/// 外部文档解析器（MinerU/Docling）契约测试：响应映射、失败回落口径、出站策略、超时/取消与成本归因事件。
/// </summary>
public sealed class ExternalDocumentParserTests
{
    private const string MinerUUrl = "http://mineru.internal:9000";
    private const string DoclingUrl = "http://docling.internal:5001";
    private static readonly byte[] Content = "文档内容"u8.ToArray();

    [Fact]
    public async Task 成功映射结构化块并回填页码与区块类型()
    {
        var usages = new List<ExternalDocumentParseUsage>();
        var handler = JsonHandler(HttpStatusCode.OK,
            """{"code":0,"data":{"blocks":[{"type":"text","text":"第一段"},{"type":"title","text":"标题","page":2}]}}""");
        var parser = Create(handler, onUsage: Record(usages));

        var result = await parser.ParseAsync(Request());

        Assert.True(result.Success, result.Error);
        Assert.Equal("第一段\n标题", result.Text);
        Assert.Equal(DocumentSectionKind.Body, result.Sections[0].Kind);
        Assert.Equal(DocumentSectionKind.Title, result.Sections[1].Kind);
        Assert.Equal(2, result.Sections[1].Page);
        Assert.Equal($"{MinerUUrl}/api/v1/extract", Assert.Single(handler.Requests).Uri!.ToString());
        var usage = Assert.Single(usages);
        Assert.Equal(42, usage.UserId);
        Assert.Equal(AiKnowledgeParseProfile.MinerU, usage.Profile);
        Assert.True(usage.Success);
    }

    [Fact]
    public async Task Docling逐页响应应回退pages数组并拼接页码()
    {
        var handler = JsonHandler(HttpStatusCode.OK,
            """{"document":{"pages":[{"text":"页一"},{"md":"页二","page_idx":3}]}}""");
        var parser = Create(handler);

        var result = await parser.ParseAsync(Request(AiKnowledgeParseProfile.Docling));

        Assert.True(result.Success, result.Error);
        Assert.Equal(["页一", "页二"], result.Sections.Select(section => section.Text));
        Assert.Equal(1, result.Sections[0].Page);
        Assert.Equal(3, result.Sections[1].Page);
        Assert.Equal($"{DoclingUrl}/v1/convert", Assert.Single(handler.Requests).Uri!.ToString());
    }

    [Fact]
    public async Task 缺少结构化块时应退化为整篇文本单段()
    {
        var handler = JsonHandler(HttpStatusCode.OK, """{"data":{"text":"整篇正文"}}""");
        var parser = Create(handler);

        var result = await parser.ParseAsync(Request());

        Assert.True(result.Success, result.Error);
        Assert.Equal("整篇正文", result.Text);
        var section = Assert.Single(result.Sections);
        Assert.Equal("整篇正文", section.Text);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "HTTP 500")]
    [InlineData(HttpStatusCode.BadGateway, "HTTP 502")]
    public async Task 上游非2xx应返回失败结果并上报失败归因(HttpStatusCode status, string expected)
    {
        var usages = new List<ExternalDocumentParseUsage>();
        var parser = Create(JsonHandler(status, "{}"), onUsage: Record(usages));

        var result = await parser.ParseAsync(Request());

        Assert.False(result.Success);
        Assert.Contains(expected, result.Error);
        Assert.False(Assert.Single(usages).Success);
    }

    [Fact]
    public async Task 上游重定向应提示改用最终地址()
    {
        var parser = Create(JsonHandler(HttpStatusCode.Redirect, "{}"));

        var result = await parser.ParseAsync(Request());

        Assert.False(result.Success);
        Assert.Contains("重定向", result.Error);
    }

    [Fact]
    public async Task 传输层中断应按超时回落本地()
    {
        var usages = new List<ExternalDocumentParseUsage>();
        var handler = new StubHandler((_, ct) => throw new OperationCanceledException(ct));
        var parser = Create(handler, onUsage: Record(usages));

        var result = await parser.ParseAsync(Request());

        Assert.False(result.Success);
        Assert.Contains("超时", result.Error);
        Assert.False(Assert.Single(usages).Success);
    }

    [Fact]
    public async Task MinerU数字错误码应识别为业务失败()
    {
        var parser = Create(JsonHandler(HttpStatusCode.OK, """{"code":500,"data":{}}"""));

        var result = await parser.ParseAsync(Request());

        Assert.False(result.Success);
        Assert.Contains("code=500", result.Error);
    }

    [Fact]
    public async Task 响应无法识别应判失败而不伪造内容()
    {
        var parser = Create(JsonHandler(HttpStatusCode.OK, """{"data":{"foo":1}}"""));

        var result = await parser.ParseAsync(Request());

        Assert.False(result.Success);
        Assert.Contains("没有可识别的文本字段", result.Error);
    }

    [Fact]
    public async Task 出站策略禁用或白名单未命中应拒绝调用()
    {
        var disabled = Create(JsonHandler(HttpStatusCode.OK, """{"data":{"text":"正文"}}"""),
            configureOutbound: policy => policy.AiParser = new OutboundTargetOptions { Mode = OutboundMode.Disabled });
        var rejected = await disabled.ParseAsync(Request());
        Assert.Contains("出站已禁用", rejected.Error);

        var notListed = Create(JsonHandler(HttpStatusCode.OK, """{"data":{"text":"正文"}}"""),
            configureRag: rag => rag.ExternalParser.MinerUUrl = "http://other.internal:9000");
        var missed = await notListed.ParseAsync(Request());
        Assert.Contains("不在白名单内", missed.Error);
    }

    [Fact]
    public async Task 档位未配置服务地址时不应发请求()
    {
        var handler = JsonHandler(HttpStatusCode.OK, """{"data":{"text":"正文"}}""");
        var parser = Create(handler, configureRag: rag => rag.ExternalParser.MinerUUrl = "");

        Assert.False(parser.IsConfigured(AiKnowledgeParseProfile.MinerU));
        var result = await parser.ParseAsync(Request());
        Assert.Contains("未配置或未知", result.Error);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task 文档超过外部解析体积上限应拒绝()
    {
        var parser = Create(JsonHandler(HttpStatusCode.OK, """{"data":{"text":"正文"}}"""),
            configureRag: rag => rag.MaxDocumentBytes = 1024);

        var result = await parser.ParseAsync(Request(length: 4096));

        Assert.Contains("外部解析上限", result.Error);
    }

    [Fact]
    public async Task 调用方取消应上抛且不产生归因记录()
    {
        var usages = new List<ExternalDocumentParseUsage>();
        var handler = new StubHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var parser = Create(handler, onUsage: Record(usages));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            parser.ParseAsync(Request(), cts.Token));
        Assert.Empty(usages);
    }

    [Fact]
    public async Task 出站策略AllowList应支持子域通配()
    {
        var parser = Create(JsonHandler(HttpStatusCode.OK, """{"data":{"text":"正文"}}"""),
            configureRag: rag => rag.ExternalParser.MinerUUrl = "http://mineru.corp.internal:9000",
            configureOutbound: policy => policy.AiParser = new OutboundTargetOptions
            {
                Mode = OutboundMode.AllowList,
                AllowedHosts = ["*.corp.internal"]
            });

        var result = await parser.ParseAsync(Request());

        Assert.True(result.Success, result.Error);
    }

    private static StubHandler JsonHandler(HttpStatusCode status, string body)
        => new((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        }));

    private static ExternalDocumentParseUsageHandler Record(List<ExternalDocumentParseUsage> usages)
        => (usage, _) =>
        {
            usages.Add(usage);
            return Task.CompletedTask;
        };

    private static ExternalDocumentParseRequest Request(string profile = AiKnowledgeParseProfile.MinerU,
        long length = 8)
        => new(profile, 42, "文件.pdf", "application/pdf", length, new MemoryStream(Content));

    private static ExternalDocumentParser Create(StubHandler handler,
        Action<AiRagOptions>? configureRag = null,
        Action<OutboundPolicyOptions>? configureOutbound = null,
        ExternalDocumentParseUsageHandler? onUsage = null)
    {
        var rag = new AiRagOptions();
        rag.ExternalParser.MinerUUrl = MinerUUrl;
        rag.ExternalParser.DoclingUrl = DoclingUrl;
        configureRag?.Invoke(rag);
        var outbound = new OutboundPolicyOptions();
        outbound.AiParser = new OutboundTargetOptions
        {
            Mode = OutboundMode.AllowList,
            AllowedHosts = ["mineru.internal", "docling.internal"]
        };
        configureOutbound?.Invoke(outbound);
        return new ExternalDocumentParser(new StubFactory(handler),
            new FakeOptionsMonitor<AiOptions>(new AiOptions { Rag = rag }),
            new FakeOptionsMonitor<OutboundPolicyOptions>(outbound),
            NullLogger<ExternalDocumentParser>.Instance, onUsage);
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IOutboundHttpClient
    {
        public HttpClient CreateClient(string clientKey) => new(handler, disposeHandler: false);
    }

    /// <summary>桩处理器：<c>respond</c> 抛出的 <see cref="OperationCanceledException"/> 视为传输层取消。</summary>
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri));
            return await respond(request, cancellationToken);
        }
    }

    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
