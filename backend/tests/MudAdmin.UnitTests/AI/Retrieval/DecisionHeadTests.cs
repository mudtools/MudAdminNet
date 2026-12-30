using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

using NSubstitute;

namespace MudAdmin.UnitTests.AI.Retrieval;

/// <summary>
/// 判定头三实现测试：off 全量保留零调用、local 委托内部契约语义不变、
/// remote 出站合规/失败整批降级/请求只带意图与限长摘要。
/// </summary>
public sealed class DecisionHeadTests
{
    [Fact]
    public async Task 关闭态_全量保留且零调用()
    {
        var head = new NullDecisionHead();

        var outcome = await head.JudgeAsync(Request([Candidate(101, "甲"), Candidate(102, "乙")]),
            default);

        Assert.False(outcome.Degraded);
        Assert.Equal("head_off", outcome.Reason);
        Assert.Equal([101L, 102L], outcome.KeptChunkIds);
        Assert.Empty(outcome.Scores);
        Assert.Equal(0, outcome.DegradedBatches);
    }

    [Fact]
    public async Task 本地头_委托内部判官契约且语义不变()
    {
        var expected = new AiDecisionJudgeOutcome(false, null, [101L], []);
        var inner = Substitute.For<IDecisionJudge>();
        inner.JudgeAsync(Arg.Any<AiDecisionJudgeRequest>(), Arg.Any<CancellationToken>())
            .Returns(expected);
        var head = new LocalDecisionHead(inner);
        var request = Request([Candidate(101, "甲")]);

        var outcome = await head.JudgeAsync(request, default);

        Assert.Same(expected, outcome);
        await inner.Received(1).JudgeAsync(request, default);
    }

    [Fact]
    public async Task 远程_缺端点降级且不发起调用()
    {
        var handler = new FakeHandler((_, _) => Success("{}"));
        var head = CreateRemote(handler,
            new AiRagJudgeHeadOptions { Mode = "remote", Endpoint = null },
            Outbound(OutboundMode.PublicOnly));

        var outcome = await head.JudgeAsync(Request([Candidate(101, "甲")]), default);

        Assert.True(outcome.Degraded);
        Assert.Equal("endpoint_missing", outcome.Reason);
        Assert.Equal([101L], outcome.KeptChunkIds);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task 远程_私网地址被出站策略拦截()
    {
        var handler = new FakeHandler((_, _) => Success("{}"));
        var head = CreateRemote(handler,
            new AiRagJudgeHeadOptions { Mode = "remote", Endpoint = "https://127.0.0.1:8081/judge" },
            Outbound(OutboundMode.PublicOnly));

        var outcome = await head.JudgeAsync(Request([Candidate(101, "甲")]), default);

        Assert.True(outcome.Degraded);
        Assert.Equal("policy_blocked", outcome.Reason);
        Assert.Equal([101L], outcome.KeptChunkIds);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task 远程_按prob过滤_未知编号忽略_未回传保留()
    {
        var handler = new FakeHandler((_, _) => Success(
            "{\"items\":[{\"chunkId\":101,\"prob\":0.9},{\"chunkId\":102,\"prob\":0.1},{\"chunkId\":999,\"prob\":0.8}]}"));
        var head = CreateRemote(handler,
            new AiRagJudgeHeadOptions { Mode = "remote", Endpoint = "https://185.199.108.153/judge" },
            Outbound(OutboundMode.PublicOnly));

        var outcome = await head.JudgeAsync(
            Request([Candidate(101, "甲"), Candidate(102, "乙"), Candidate(103, "丙")]), default);

        Assert.False(outcome.Degraded);
        Assert.Null(outcome.Reason);
        Assert.Equal([101L, 103L], outcome.KeptChunkIds);
        Assert.Equal(2, outcome.Scores.Count);
        Assert.Equal(0.9, outcome.Scores.Single(score => score.ChunkId == 101).Score);
    }

    [Fact]
    public async Task 远程_请求体只含意图与限长摘要不外泄原始问题()
    {
        string? capturedBody = null;
        var handler = new FakeHandler((request, _) =>
        {
            capturedBody = request.Content!.ReadAsStringAsync(CancellationToken.None).GetAwaiter().GetResult();
            return Success("{\"items\":[]}");
        });
        var head = CreateRemote(handler,
            new AiRagJudgeHeadOptions { Mode = "remote", Endpoint = "https://185.199.108.153/judge" },
            Outbound(OutboundMode.PublicOnly));
        var longSnippet = new string('字', RemoteDecisionHead.MaxSnippetChars + 500);

        var outcome = await head.JudgeAsync(new AiDecisionJudgeRequest(7, "完整原始问题不外泄",
            [Candidate(101, "甲", snippet: longSnippet)], Intent: "报销额度核实", KeepTopN: 0), default);

        Assert.False(outcome.Degraded);
        Assert.NotNull(capturedBody);
        using var document = JsonDocument.Parse(capturedBody);
        Assert.Equal("报销额度核实", document.RootElement.GetProperty("intent").GetString());
        Assert.DoesNotContain("完整原始问题不外泄", capturedBody, StringComparison.Ordinal);
        var candidateElement = document.RootElement.GetProperty("candidates")[0];
        Assert.Equal(101L, candidateElement.GetProperty("chunkId").GetInt64());
        Assert.Equal(RemoteDecisionHead.MaxSnippetChars,
            candidateElement.GetProperty("snippet").GetString()?.Length);
        Assert.False(candidateElement.TryGetProperty("score", out _));
        Assert.False(candidateElement.TryGetProperty("knowledgeId", out _));
        Assert.False(candidateElement.TryGetProperty("documentId", out _));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task 远程_HTTP非成功按整批降级保留(HttpStatusCode status)
    {
        var handler = new FakeHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent("boom", Encoding.UTF8, "text/plain")
            }));
        var head = CreateRemote(handler,
            new AiRagJudgeHeadOptions { Mode = "remote", Endpoint = "https://185.199.108.153/judge" },
            Outbound(OutboundMode.PublicOnly));

        var outcome = await head.JudgeAsync(Request([Candidate(101, "甲")]), default);

        Assert.True(outcome.Degraded);
        Assert.Equal($"http_{(int)status}", outcome.Reason);
        Assert.Equal([101L], outcome.KeptChunkIds);
        Assert.Equal(1, outcome.DegradedBatches);
    }

    [Fact]
    public async Task 远程_响应不可解析按整批降级保留()
    {
        var handler = new FakeHandler((_, _) => Success("这不是 JSON"));
        var head = CreateRemote(handler,
            new AiRagJudgeHeadOptions { Mode = "remote", Endpoint = "https://185.199.108.153/judge" },
            Outbound(OutboundMode.PublicOnly));

        var outcome = await head.JudgeAsync(Request([Candidate(101, "甲")]), default);

        Assert.True(outcome.Degraded);
        Assert.Equal("parse_failed", outcome.Reason);
        Assert.Equal([101L], outcome.KeptChunkIds);
        Assert.Empty(outcome.Scores);
    }

    [Fact]
    public async Task 远程_全部候选豁免时不发起远程调用()
    {
        var handler = new FakeHandler((_, _) => Success("{}"));
        var head = CreateRemote(handler,
            new AiRagJudgeHeadOptions { Mode = "remote", Endpoint = "https://185.199.108.153/judge" },
            Outbound(OutboundMode.PublicOnly));
        var candidates = new[] { Candidate(101, "甲"), Candidate(102, "乙") };

        var outcome = await head.JudgeAsync(
            Request(candidates, keepTopN: 2), default);

        Assert.False(outcome.Degraded);
        Assert.Null(outcome.Reason);
        Assert.Equal([101L, 102L], outcome.KeptChunkIds);
        Assert.Equal(0, handler.Count);
    }

    [Theory]
    [InlineData("off", typeof(NullDecisionHead))]
    [InlineData("LOCAL", typeof(LocalDecisionHead))]
    [InlineData("remote", typeof(RemoteDecisionHead))]
    [InlineData(null, typeof(LocalDecisionHead))]
    public void 唯一装配点按Mode选路(string? mode, Type expected)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Substitute.For<IOutboundHttpClient>());
        services.AddSingleton(Substitute.For<IDecisionJudge>());
        services.AddSingleton(Monitor(new AiRagJudgeHeadOptions
        {
            Mode = mode ?? "local",
            Endpoint = "https://185.199.108.153/judge"
        }));
        services.AddSingleton(Monitor(new OutboundPolicyOptions()));
        services.AddScoped<LocalDecisionHead>();
        services.AddScoped<NullDecisionHead>();
        services.AddScoped<RemoteDecisionHead>();
        using var provider = services.BuildServiceProvider();

        var head = DecisionHeadRouting.Resolve(provider, mode);

        Assert.IsType(expected, head);
    }

    // 构造与辅助

    private static RemoteDecisionHead CreateRemote(FakeHandler handler, AiRagJudgeHeadOptions head,
        OutboundTargetOptions outboundTarget)
    {
        var outbound = Substitute.For<IOutboundHttpClient>();
        outbound.CreateClient(OutboundClientKeys.AiDecisionHead).Returns(_ => new HttpClient(handler));

        return new RemoteDecisionHead(outbound, Monitor(head),
            Monitor(new OutboundPolicyOptions { AiDecisionHead = outboundTarget }),
            NullLogger<RemoteDecisionHead>.Instance);
    }

    private static OutboundTargetOptions Outbound(OutboundMode mode, params string[] hosts)
        => new() { Mode = mode, AllowedHosts = hosts };

    private static IOptionsMonitor<T> Monitor<T>(T value)
    {
        var monitor = Substitute.For<IOptionsMonitor<T>>();
        monitor.CurrentValue.Returns(value);
        return monitor;
    }

    private static Task<HttpResponseMessage> Success(string body)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        });

    private static AiDecisionJudgeRequest Request(IReadOnlyList<AiDecisionJudgeCandidate> candidates,
        int keepTopN = 0)
        => new(7, "甲公司的主营业务是什么？", candidates, KeepTopN: keepTopN);

    private static AiDecisionJudgeCandidate Candidate(long chunkId, string fileName,
        string? heading = null, string? snippet = null)
        => new(chunkId, 1, 1, fileName, heading, snippet ?? $"片段{chunkId}", 0.8);

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        public int Count { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Count++;
            return await responder(request, cancellationToken);
        }
    }
}
