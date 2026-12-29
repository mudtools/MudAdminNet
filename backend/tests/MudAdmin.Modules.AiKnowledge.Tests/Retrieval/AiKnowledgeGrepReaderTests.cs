using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;

using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 安全正则定位测试：非回溯引擎拒绝环视/反向引用/超长模式返回 regex_unsupported，
/// 忽略大小写命中、嵌套量词快速完成不灾难回溯。
/// </summary>
public sealed class AiKnowledgeGrepReaderTests
{
    [Fact]
    public async Task 环视反向引用非法语法与超长模式应返回不支持()
    {
        var probe = Substitute.For<IAiKnowledgeProbeStore>();
        var reader = CreateReader(probe);

        foreach (var pattern in new[] { "(?=abc)", "(a)\\1", "(", new string('a', 257) })
        {
            var result = await reader.GrepAsync(new AiKnowledgeGrepQuery(7, 100, pattern, IsRegex: true, Limit: 20));
            Assert.False(result.Compiled);
            Assert.Equal("blocked", result.Status);
            Assert.Equal(AiKnowledgeGrepErrorCodes.RegexUnsupported, result.ErrorCode);
            Assert.Empty(result.Hits);
        }

        await probe.DidNotReceive().ListVisibleChunkScansAsync(Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 正则匹配应忽略大小写且正常命中错误码为空()
    {
        var reader = CreateReader(Probe("Hello World 与 ABC abc abc"));

        var result = await reader.GrepAsync(new AiKnowledgeGrepQuery(7, 100, "abc", IsRegex: true, Limit: 10));

        Assert.True(result.Compiled);
        Assert.Equal("ok", result.Status);
        Assert.Null(result.ErrorCode);
        Assert.Equal(3, result.Hits.Count);
    }

    [Fact]
    public async Task 嵌套量词模式应在非回溯引擎下快速完成()
    {
        var text = new string('a', 20_000) + "b";
        var reader = CreateReader(Probe(text));
        var started = System.Diagnostics.Stopwatch.GetTimestamp();

        var result = await reader.GrepAsync(new AiKnowledgeGrepQuery(7, 100, "(a+)+$", IsRegex: true, Limit: 10));

        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        Assert.True(elapsed.TotalSeconds < 5, $"匹配耗时过长：{elapsed.TotalSeconds:F2}s");
        Assert.True(result.Compiled);
        Assert.Equal("ok", result.Status);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public async Task 超长关键词不应抛出未处理异常()
    {
        var reader = CreateReader(Probe("普通正文"));
        var result = await reader.GrepAsync(new AiKnowledgeGrepQuery(7, 100, new string('词', 201), IsRegex: false, Limit: 10));
        Assert.False(result.Compiled);
        Assert.Equal("blocked", result.Status);
    }

    private static IAiKnowledgeProbeStore Probe(string content)
    {
        var probe = Substitute.For<IAiKnowledgeProbeStore>();
        probe.ListVisibleChunkScansAsync(100, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeChunkScanRow(1, 10, 1, null, content, "制度.txt", "D10")]);
        return probe;
    }

    private static AiKnowledgeGrepReader CreateReader(IAiKnowledgeProbeStore probe)
    {
        var access = Substitute.For<IAiKnowledgeAccessGuard>();
        access.EnsureAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        return new AiKnowledgeGrepReader(probe, access, NullLogger<AiKnowledgeGrepReader>.Instance);
    }
}
