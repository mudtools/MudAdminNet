using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.SharedKernel.Options;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Compile;

/// <summary>
/// 图谱实体语义合并测试：中文短名粗筛、批次对数与字符预算、保留根选择与别名/描述保真并集、
/// 关系端点重定向与自环丢弃、裁决失败降级保留双实体。
/// </summary>
public sealed class AiKnowledgeGraphSemanticMergerTests
{
    [Fact]
    public void 粗筛应命中中文近义短名并排除同归一名同类型实体()
    {
        var entities = new[]
        {
            Entity("碳中和", "concept"),
            Entity("碳中和目标", "concept"),
            Entity("碳中和", "concept", aliases: ["碳中和（别写）"]),
            Entity("完全无关的名词", "concept")
        };

        var candidates = GraphEntityMergeCandidateScorer.FindCandidates(entities, 0.65);

        Assert.Single(candidates);
        Assert.True(candidates[0].Score >= 0.65);
        Assert.Equal("碳中和", entities[candidates[0].LeftIndex].Name);
        Assert.Equal("碳中和目标", entities[candidates[0].RightIndex].Name);
    }

    [Fact]
    public void 批次切分应满足每批至少一对且不超过五十对()
    {
        var entity = Entity("实体甲", "concept");
        var canonical = Enumerable.Range(0, 100)
            .Select(i => ($"name{i}", "concept", entity with { Name = $"实体名称长度较长{i}" }))
            .ToList();
        var candidates = Enumerable.Range(0, 100)
            .Select(i => new GraphEntityMergeCandidate(i % 50, i % 50 + 50, 0.8))
            .ToList();

        var batches = AiKnowledgeGraphSemanticMerger.BatchCandidates(candidates, canonical, charBudget: 500);

        Assert.NotEmpty(batches);
        Assert.All(batches, batch => Assert.InRange(batch.Count, 1, 50));
        Assert.Equal(candidates.Count, batches.Sum(batch => batch.Count));

        var tiny = AiKnowledgeGraphSemanticMerger.BatchCandidates(candidates, canonical, charBudget: 1);
        Assert.All(tiny, batch => Assert.Single(batch));
    }

    [Fact]
    public async Task 裁决合并应按保留名选根并合并别名描述与重定向关系且去掉自环()
    {
        var a = Entity("碳中和", "concept", description: "目标年份为2060年。", aliases: ["碳中和别名"], evidence: [1]);
        var b = Entity("碳中和目标", "concept", description: "目标年份为2060年；覆盖范围包括二氧化碳。", aliases: ["双碳目标"], evidence: [2, 3]);
        var c = Entity("可再生能源", "concept", description: "清洁电力", evidence: [4]);
        var relations = new[]
        {
            new AiKnowledgeExtractedRelation("碳中和目标", "concept", "可再生能源", "concept", "包含", 1, [2]),
            new AiKnowledgeExtractedRelation("碳中和", "concept", "碳中和目标", "concept", "相关", 1, [1])
        };
        var judge = Substitute.For<IAiKnowledgeGraphMergeJudge>();
        judge.JudgeAsync(Arg.Any<IReadOnlyList<AiKnowledgeGraphMergePairInput>>(), Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeGraphMergeJudgeResult(
                [new AiKnowledgeGraphMergeJudgment(0, true, "碳中和")], Succeeded: true));

        var result = await AiKnowledgeGraphSemanticMerger.MergeAsync([a, b, c], relations,
            new AiRagCompileGraphMergeOptions { Enabled = true, CandidateThreshold = 0.65 },
            judge, NullLogger.Instance, userId: 7);

        Assert.False(result.Degraded);
        Assert.True(result.MergedPairs >= 1);
        var merged = result.Entities.Single(e => e.Name == "碳中和");
        Assert.Contains("碳中和目标", merged.Aliases);
        Assert.Contains("碳中和别名", merged.Aliases);
        Assert.Contains("双碳目标", merged.Aliases);
        Assert.Contains("2060年", merged.Description);
        Assert.Equal(1, merged.Description!.Split("目标年份为2060年").Length - 1);
        Assert.Contains("二氧化碳", merged.Description);
        Assert.Equal([1L, 2L, 3L], merged.EvidenceChunkIds.ToArray());

        Assert.Equal(2, result.Entities.Count);
        var rewritten = Assert.Single(result.Relations);
        Assert.Equal("碳中和", rewritten.SourceName);
        Assert.Equal("可再生能源", rewritten.TargetName);
    }

    [Fact]
    public async Task 裁决失败或抛异常时应降级保留原有异名实体()
    {
        var a = Entity("碳中和", "concept");
        var b = Entity("碳中和目标", "concept");
        var failedJudge = Substitute.For<IAiKnowledgeGraphMergeJudge>();
        failedJudge.JudgeAsync(Arg.Any<IReadOnlyList<AiKnowledgeGraphMergePairInput>>(), Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeGraphMergeJudgeResult([], Succeeded: false, Error: "解析失败"));
        var throwingJudge = Substitute.For<IAiKnowledgeGraphMergeJudge>();
        throwingJudge.JudgeAsync(Arg.Any<IReadOnlyList<AiKnowledgeGraphMergePairInput>>(), Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("网络中断"));
        var options = new AiRagCompileGraphMergeOptions { Enabled = true, CandidateThreshold = 0.6 };

        var failed = await AiKnowledgeGraphSemanticMerger.MergeAsync([a, b], [], options, failedJudge,
            NullLogger.Instance, userId: 7);
        Assert.True(failed.Degraded);
        Assert.Equal(2, failed.Entities.Count);

        var thrown = await AiKnowledgeGraphSemanticMerger.MergeAsync([a, b], [], options, throwingJudge,
            NullLogger.Instance, userId: 7);
        Assert.True(thrown.Degraded);
        Assert.Equal(2, thrown.Entities.Count);
    }

    [Fact]
    public void 描述保真并集应在预算受限时优先保住数字子句与数字token()
    {
        var longPlain = new string('描', 300);
        var merged = AiKnowledgeGraphSemanticMerger.MergeDescriptionUnion(
            [$"前面是很长的普通描述{longPlain}；年减排量为120万吨", "第二项指标达到35%，符合预期"],
            maxLength: 140);

        Assert.NotNull(merged);
        Assert.True(merged!.Length <= 140);
        Assert.Contains("120万吨", merged);
        Assert.Contains("35%", merged);
        Assert.Null(AiKnowledgeGraphSemanticMerger.MergeDescriptionUnion([null, "  "]));
    }

    private static AiKnowledgeExtractedEntity Entity(string name, string type, string? description = null,
        string[]? aliases = null, long[]? evidence = null)
        => new(name, type, aliases ?? [], description, evidence ?? []);
}
