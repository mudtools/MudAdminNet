using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.SharedKernel.Options;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Compile;

/// <summary>
/// Claim 逐字证据门与编译协作者测试：归一化定位回指原文区间、soft/hard 分支、
/// 跨块/超长/未知分段处理、限额与降级不阻断语义及指标标签。
/// </summary>
public sealed class AiKnowledgeClaimCompilerTests
{
    [Fact]
    public void 证据定位应归一化空白全半角标点与大小写并回指原文精确切片()
    {
        const string original = "甲段　Alpha：温度２５℃， 湿度 百分之六十。结尾";
        Assert.True(AiClaimEvidenceGate.TryLocate(original, "alpha:温度25℃, 湿度  百分之六十", out var start, out var end));

        var slice = original.Substring(start, end - start);
        Assert.Equal("Alpha：温度２５℃， 湿度 百分之六十", slice);
        Assert.True(start > 0 && end < original.Length);
    }

    [Fact]
    public void 证据定位对空文本或找不到的内容返回失败()
    {
        Assert.False(AiClaimEvidenceGate.TryLocate(null, "甲", out _, out _));
        Assert.False(AiClaimEvidenceGate.TryLocate("正文内容", "   ", out _, out _));
        Assert.False(AiClaimEvidenceGate.TryLocate("正文内容", "不存在的引文", out _, out _));
    }

    [Fact]
    public async Task soft门保留不可定位陈述并清空引文而丢弃未知分段与越界引用()
    {
        var chunks = new[]
        {
            Chunk(101, 1, "本段结论：温度保持在25℃。第二句补充说明。"),
            Chunk(102, 2, "另一段完全独立的正文内容，记录湿度为百分之六十。")
        };
        var extractor = Substitute.For<IAiKnowledgeClaimExtractor>();
        extractor.ExtractAsync(Arg.Any<AiKnowledgeClaimExtractRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeClaimExtractResult(
            [
                new AiKnowledgeExtractedClaim(101, "温度陈述", "温度保持在25℃"),
                new AiKnowledgeExtractedClaim(101, "幻觉陈述", "原文根本没有这句话"),
                new AiKnowledgeExtractedClaim(101, "跨块误标", "湿度为百分之六十"),
                new AiKnowledgeExtractedClaim(999, "越界分段", "正文内容"),
                new AiKnowledgeExtractedClaim(101, "超长引文", new string('测', 80))
            ], Succeeded: true));

        using var recorder = new AiKnowledgeMetricsRecorder();
        var compiler = new AiKnowledgeClaimCompiler([extractor], NullLogger<AiKnowledgeClaimCompiler>.Instance);
        var options = new AiRagCompileClaimOptions { EvidenceGate = AiRagCompileClaimOptions.EvidenceGateSoft, MaxQuoteChars = 64 };
        var claims = await compiler.CompileAsync(1, 11, 7, chunks, claimsEnabled: true, options);

        Assert.Equal(4, claims.Count);
        var exact = claims.Single(c => c.Statement == "温度陈述");
        Assert.Equal(AiKnowledgeClaimQuoteStatus.Exact, exact.QuoteStatus);
        Assert.Equal("温度保持在25℃", exact.EvidenceQuote);
        Assert.Equal("温度保持在25℃",
            chunks[0].Content.Substring(exact.QuoteStart!.Value, exact.QuoteEnd!.Value - exact.QuoteStart.Value));

        foreach (var statement in new[] { "幻觉陈述", "跨块误标", "超长引文" })
        {
            var unverified = claims.Single(c => c.Statement == statement);
            Assert.Equal(AiKnowledgeClaimQuoteStatus.Unverified, unverified.QuoteStatus);
            Assert.Null(unverified.EvidenceQuote);
            Assert.Null(unverified.QuoteStart);
            Assert.Null(unverified.QuoteEnd);
        }

        Assert.Contains(recorder.Counters, s => s.Instrument == "ai.rag.claims.evidence.rejected"
            && s.Tags.Contains("gate=soft") && s.Tags.Contains("reason=cross_chunk"));
        Assert.Contains(recorder.Counters, s => s.Instrument == "ai.rag.claims.evidence.rejected"
            && s.Tags.Contains("reason=quote_too_long"));
        Assert.Contains(recorder.Counters, s => s.Instrument == "ai.rag.claims.evidence.rejected"
            && s.Tags.Contains("reason=chunk_not_found"));
        Assert.Contains(recorder.Counters, s => s.Instrument == "ai.rag.claims.compile" && s.Tags.Contains("mode=compiled"));
    }

    [Fact]
    public async Task hard门直接丢弃未通过证据的陈述且限额只计保留项()
    {
        var chunks = new[] { Chunk(101, 1, "第一句事实甲。第二句事实乙。第三句事实丙。") };
        var extractor = Substitute.For<IAiKnowledgeClaimExtractor>();
        extractor.ExtractAsync(Arg.Any<AiKnowledgeClaimExtractRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeClaimExtractResult(
            [
                new AiKnowledgeExtractedClaim(101, "幻觉一", "不存在甲"),
                new AiKnowledgeExtractedClaim(101, "事实甲陈述", "第一句事实甲"),
                new AiKnowledgeExtractedClaim(101, "事实乙陈述", "第二句事实乙"),
                new AiKnowledgeExtractedClaim(101, "事实丙陈述", "第三句事实丙")
            ], Succeeded: true));

        var compiler = new AiKnowledgeClaimCompiler([extractor], NullLogger<AiKnowledgeClaimCompiler>.Instance);
        var options = new AiRagCompileClaimOptions
        {
            EvidenceGate = AiRagCompileClaimOptions.EvidenceGateHard,
            PerChunk = 2,
            MaxClaimsPerDoc = 10
        };
        var claims = await compiler.CompileAsync(1, 11, 7, chunks, claimsEnabled: true, options);

        Assert.Equal(2, claims.Count);
        Assert.All(claims, c => Assert.Equal(AiKnowledgeClaimQuoteStatus.Exact, c.QuoteStatus));
        Assert.Equal(["事实甲陈述", "事实乙陈述"], claims.Select(c => c.Statement).ToArray());
    }

    [Fact]
    public async Task 开关关闭或全部批次失败时返回空并按模式记指标()
    {
        var chunks = new[] { Chunk(101, 1, "正文事实内容") };
        var extractor = Substitute.For<IAiKnowledgeClaimExtractor>();
        extractor.ExtractAsync(Arg.Any<AiKnowledgeClaimExtractRequest>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("模型不可用"));

        using var recorder = new AiKnowledgeMetricsRecorder();
        var compiler = new AiKnowledgeClaimCompiler([extractor], NullLogger<AiKnowledgeClaimCompiler>.Instance);

        var disabled = await compiler.CompileAsync(1, 11, 7, chunks, claimsEnabled: false,
            new AiRagCompileClaimOptions());
        Assert.Empty(disabled);
        await extractor.DidNotReceive().ExtractAsync(Arg.Any<AiKnowledgeClaimExtractRequest>(), Arg.Any<CancellationToken>());

        var failed = await compiler.CompileAsync(1, 11, 7, chunks, claimsEnabled: true, new AiRagCompileClaimOptions());
        Assert.Empty(failed);

        var noPort = await new AiKnowledgeClaimCompiler([], NullLogger<AiKnowledgeClaimCompiler>.Instance)
            .CompileAsync(1, 11, 7, chunks, claimsEnabled: true, new AiRagCompileClaimOptions());
        Assert.Empty(noPort);

        Assert.Contains(recorder.Counters, s => s.Instrument == "ai.rag.claims.compile" && s.Tags.Contains("mode=skipped"));
        Assert.Contains(recorder.Counters, s => s.Instrument == "ai.rag.claims.compile" && s.Tags.Contains("mode=failed"));
    }

    [Fact]
    public async Task 部分批次失败仍产出成功批次Claim且按chunkId过滤隐藏分段()
    {
        var chunks = new[]
        {
            Chunk(101, 1, "第一批正文内容"),
            Chunk(102, 2, "隐藏正文内容", isVisible: false),
            Chunk(103, 3, "第二批正文内容")
        };
        var call = 0;
        var extractor = Substitute.For<IAiKnowledgeClaimExtractor>();
        extractor.ExtractAsync(Arg.Any<AiKnowledgeClaimExtractRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                call++;
                return call == 1
                    ? Task.FromException<AiKnowledgeClaimExtractResult>(new InvalidOperationException("首块超时"))
                    : Task.FromResult(new AiKnowledgeClaimExtractResult(
                        [new AiKnowledgeExtractedClaim(103, "第二批陈述", "第二批正文")], Succeeded: true));
            });

        var compiler = new AiKnowledgeClaimCompiler([extractor], NullLogger<AiKnowledgeClaimCompiler>.Instance);
        var options = new AiRagCompileClaimOptions { BatchSize = 1 };
        var claims = await compiler.CompileAsync(1, 11, 7, chunks, claimsEnabled: true, options);

        var single = Assert.Single(claims);
        Assert.Equal(103, single.ChunkId);
        Assert.Equal(2, call);
    }

    private static AiKnowledgeCompileChunkView Chunk(long chunkId, int chunkNo, string content, bool isVisible = true)
        => new(chunkId, chunkNo, content, null, null, 1, 0, content.Length, isVisible);
}
