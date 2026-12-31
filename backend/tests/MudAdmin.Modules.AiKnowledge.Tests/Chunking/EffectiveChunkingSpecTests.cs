using Microsoft.Extensions.Options;

using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// 生效切块策略快照：参数来源优先级、自动增强开关统一、句向量门控与父子目标硬约束。
/// </summary>
public sealed class EffectiveChunkingSpecTests
{
    [Fact]
    public void 问答预设应强制关闭自动生成问题()
    {
        var knowledge = Knowledge();
        knowledge.ChangeChunkingPreset(AiKnowledgeChunkingPresets.Qa);
        knowledge.ChangeAutoQuestions(true);

        var spec = EffectiveChunkingSpec.Resolve(knowledge, new AiRagOptions());

        Assert.Equal(AiKnowledgeChunkingPresets.Qa, spec.ChunkingPreset);
        Assert.False(spec.AutoQuestions);
    }

    [Fact]
    public void 非问答预设应按库级覆盖优先解析自动生成问题()
    {
        var knowledge = Knowledge();
        knowledge.ChangeAutoQuestions(true);
        var rag = new AiRagOptions { AutoQuestions = false };

        var spec = EffectiveChunkingSpec.Resolve(knowledge, rag);

        Assert.True(spec.AutoQuestions);
    }

    [Fact]
    public void 管线绑定后只消费全局增强开关且忽略库级切块字段()
    {
        var snapshot = AiKnowledgeChunkPipelineExecution.BuildTemplateSnapshot(
            new ChunkPolicy(Preset: AiKnowledgeChunkingPresets.One));
        var pipeline = AiKnowledgeChunkPipelineExecution.FromTemplate(7, "hash-one", snapshot);
        var rag = new AiRagOptions { AutoQuestions = true, ChunkTargetChars = 120, ChunkOverlapChars = 10 };

        var knowledge = Knowledge();
        knowledge.ChangeChunkSizing(800, 100);
        knowledge.ChangeAutoQuestions(false);
        knowledge.ChangeParentChild(true);

        var spec = EffectiveChunkingSpec.Resolve(knowledge, rag, pipeline);

        Assert.Equal(EffectiveChunkingSpec.SourcePipelineTemplate, spec.Source);
        Assert.Equal(120, spec.TargetChars);
        Assert.Equal(10, spec.OverlapChars);
        Assert.True(spec.AutoQuestions);
        // 快照未声明父子开关时只回落全局默认，库级 true 不继承。
        Assert.False(spec.ParentChildEnabled);
    }

    [Fact]
    public void DSL管线继承全局问题开关而不继承库级设置()
    {
        var knowledge = Knowledge();
        knowledge.ChangeAutoQuestions(true);
        var dsl = AiKnowledgeChunkPipelineExecution.FromDsl(8, "hash-dsl",
            "{\"version\":1,\"operators\":[{\"op\":\"split\",\"mode\":\"char\"}]}");

        var spec = EffectiveChunkingSpec.Resolve(knowledge, new AiRagOptions(), dsl);

        Assert.Equal(EffectiveChunkingSpec.SourcePipelineDsl, spec.Source);
        Assert.False(spec.AutoQuestions);
    }

    [Fact]
    public void 父子父目标小于子目标下界应抛出领域异常()
    {
        var knowledge = Knowledge();
        var rag = new AiRagOptions
        {
            ParentChildEnabled = true,
            ChunkTargetChars = 500,
            ChunkOverlapChars = 0,
            ParentChunkTargetChars = 400
        };

        var exception = Assert.Throws<DomainException>(
            () => EffectiveChunkingSpec.Resolve(knowledge, rag));

        Assert.Contains("父目标", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 语义策略与DSL句切分应标记需要句向量()
    {
        var semantic = EffectiveChunkingSpec.Resolve(Knowledge(),
            new AiRagOptions { ChunkingStrategy = AiRagOptions.ChunkingStrategySemantic });
        var dsl = AiKnowledgeChunkPipelineExecution.FromDsl(8, "hash-sentence",
            "{\"version\":1,\"operators\":[{\"op\":\"split\",\"mode\":\"sentence\"}]}");
        var sentence = EffectiveChunkingSpec.Resolve(Knowledge(), new AiRagOptions(), dsl);
        var paper = EffectiveChunkingSpec.Resolve(Knowledge(),
            new AiRagOptions { ChunkingStrategy = AiRagOptions.ChunkingStrategySemantic });

        Assert.True(semantic.RequiresSentenceEmbeddings);
        Assert.True(sentence.RequiresSentenceEmbeddings);
        Assert.True(paper.RequiresSentenceEmbeddings);
    }

    [Fact]
    public void 策略快照构造的切块策略应保持目标尺寸与父子开关()
    {
        var knowledge = Knowledge();
        var rag = new AiRagOptions
        {
            ChunkTargetChars = 321,
            ChunkOverlapChars = 12,
            ParentChildEnabled = true,
            ParentChunkTargetChars = 900
        };
        var spec = EffectiveChunkingSpec.Resolve(knowledge, rag);
        var document = AiKnowledgeDocument.Create(1, 2, "文件.txt", "text/plain", 10, 1, "T1");

        var policy = spec.ToChunkPolicy(document, null);

        Assert.Equal(321, policy.Sizing?.TargetChars);
        Assert.Equal(12, policy.Sizing?.OverlapChars);
        Assert.True(policy.ParentChild);
    }

    private static AiKnowledgeBase Knowledge()
    {
        var knowledge = AiKnowledgeBase.Create("策略快照测试库", null, "embedding-model", 1, "KB-SPEC");
        knowledge.Id = 100;
        return knowledge;
    }
}
