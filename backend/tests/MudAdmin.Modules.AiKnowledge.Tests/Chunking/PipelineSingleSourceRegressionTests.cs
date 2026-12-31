using Microsoft.Extensions.Options;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// 单事实源回归：绑定管线后模板快照是唯一生效配置，库级预设/尺寸不再参与；
/// QA 生效预设随管线种类与快照判定。对应 FR-KB-03 第 3 条。
/// </summary>
public sealed class PipelineSingleSourceRegressionTests
{
    [Fact]
    public void 模板管线绑定后库级预设与分块尺寸不再生效()
    {
        var rag = new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 10
        };
        var chunker = new KnowledgeChunker(Options.Create(rag));
        const string snapshot = "{\"version\":1,\"preset\":\"one\"}";
        var execution = AiKnowledgeChunkPipelineExecution.FromTemplate(7, "hash-one", snapshot);
        // 库级仍是 paper + 20 字符；绑定后必须被 one 快照完全覆盖。
        var policy = new ChunkPolicy(
            Preset: AiKnowledgeChunkingPresets.Paper,
            Sizing: new ChunkSizingOverride(100, 10),
            ParentChild: false,
            TableRowsPerChunk: null,
            Pipeline: execution);
        var request = new ChunkRequest([], new string('文', 500), FileName: "doc.txt");

        var chunks = chunker.Chunk(request, policy, []);

        Assert.Single(chunks);
        Assert.Equal(new string('文', 500), chunks[0].Text);
    }

    [Fact]
    public void DSL问答算子应按管线判定QA而忽略库级预设()
    {
        var knowledge = Knowledge(AiKnowledgeChunkingPresets.Paper);
        var dsl = AiKnowledgeChunkPipelineExecution.FromDsl(8, "hash-qa",
            "{\"version\":1,\"operators\":[{\"op\":\"qa_parse\"}]}");

        var spec = EffectiveChunkingSpec.Resolve(knowledge, new AiRagOptions(), dsl);
        Assert.Equal(AiKnowledgeChunkingPresets.Qa, spec.ChunkingPreset);
        Assert.False(spec.AutoQuestions);
    }

    [Fact]
    public void DSL问答算子回落应写入统一注记前缀()
    {
        var chunker = new KnowledgeChunker(Options.Create(new AiRagOptions()));
        var execution = AiKnowledgeChunkPipelineExecution.FromDsl(8, "hash-qa",
            "{\"version\":1,\"operators\":[{\"op\":\"qa_parse\"}]}");
        var policy = new ChunkPolicy(Pipeline: execution);
        var notes = new List<string>();

        var chunks = chunker.Chunk(
            new ChunkRequest([], string.Concat(Enumerable.Repeat("合同正文。", 30)), FileName: "合同.txt"),
            policy, notes);

        Assert.NotEmpty(chunks);
        Assert.Contains(notes, note => note.StartsWith("qa_shape_fallback:", StringComparison.Ordinal));
    }

    [Fact]
    public void 模板快照为QA时同样按管线判定QA()
    {
        var knowledge = Knowledge(AiKnowledgeChunkingPresets.Paper);
        var template = AiKnowledgeChunkPipelineExecution.FromTemplate(9, "hash-template-qa",
            "{\"version\":1,\"preset\":\"qa\"}");

        var spec = EffectiveChunkingSpec.Resolve(knowledge, new AiRagOptions(), template);
        Assert.Equal(AiKnowledgeChunkingPresets.Qa, spec.ChunkingPreset);
    }

    private static AiKnowledgeBase Knowledge(string preset)
    {
        var knowledge = AiKnowledgeBase.Create("单事实源测试库", null, "embedding-model", 1, "KB-SINGLE-SOURCE");
        knowledge.Id = 100;
        knowledge.ChunkingPreset = preset;
        return knowledge;
    }
}
