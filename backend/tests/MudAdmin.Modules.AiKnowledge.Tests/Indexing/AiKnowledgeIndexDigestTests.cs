using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;


namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing;

/// <summary>
/// 索引 digest（docs/需求说明-06-AI知识库.md /）：
/// 抽取生效值（流水线版本、OCR 模型规格、版面/方向/展平/印章开关、页数/DPI）任一变化都必须改变摘要，
/// 否则改配置后重索引会静默复用旧分段。
/// </summary>
public sealed class AiKnowledgeIndexDigestTests
{
    private static readonly byte[] Content = "知识文档正文"u8.ToArray();

    [Fact]
    public void 相同输入应得到相同摘要()
    {
        var knowledge = Knowledge();

        var first = Digest(Content, knowledge, new AiRagOptions());
        var second = Digest(Content, knowledge, new AiRagOptions());

        Assert.Equal(first, second);
    }

    [Fact]
    public void 字节哈希入口与显式SHA256入口应产出同一摘要()
    {
        var knowledge = Knowledge();
        var rag = new AiRagOptions();
        var parseInputs = new IndexDigest.DocumentParseInputs("local", true);
        var contentSha256 = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(Content)).ToLowerInvariant();

        var fromBytes = IndexDigest.ComputeIndexDigest(Content, knowledge, AiKnowledgeOcrMode.Default, rag,
            parseInputs, effectiveProofreadHash: "proofread-hash");
        var fromSha256 = IndexDigest.ComputeIndexDigestFromSha256(contentSha256, knowledge,
            AiKnowledgeOcrMode.Default, rag, parseInputs, effectiveProofreadHash: "proofread-hash");

        Assert.Equal(fromBytes, fromSha256);
    }

    [Fact]
    public void 人工校对指纹应进入摘要且未应用时为none()
    {
        var knowledge = Knowledge();
        var rag = new AiRagOptions();
        var parseInputs = new IndexDigest.DocumentParseInputs("local", true);

        var none = IndexDigest.ComputeIndexDigest(Content, knowledge, AiKnowledgeOcrMode.Default, rag,
            parseInputs);
        var corrected = IndexDigest.ComputeIndexDigest(Content, knowledge, AiKnowledgeOcrMode.Default, rag,
            parseInputs, effectiveProofreadHash: "corrected-hash");
        var other = IndexDigest.ComputeIndexDigest(Content, knowledge, AiKnowledgeOcrMode.Default, rag,
            parseInputs, effectiveProofreadHash: "other-hash");

        Assert.NotEqual(none, corrected);
        Assert.NotEqual(corrected, other);
        Assert.NotEqual(none, other);
        Assert.Equal(IndexDigest.DigestSchemaVersion, 7);
    }

    [Fact]
    public void 绑定切块管线后库级切块字段不再参与摘要()
    {
        // 绑定后管线快照是唯一切块事实源：目标/重叠/预设/百分比/父子/表格行等库级覆盖全部中和，
        // 否则「顺手改一个无关数值」会让整库分段静默重建。
        var chunkInputs = new IndexDigest.DocumentChunkInputs(7, "hash-a", IndexDigest.NoProofreadHash);

        var configured = Knowledge();
        configured.ChangeChunkingPreset("qa");
        configured.ChangeChunkOverlapPercent(10);
        configured.ChangeAutoQuestions(true);
        configured.ChangeParentChild(true);
        configured.ChangeTableRowsPerChunk(4);
        configured.ChangeChunkSizing(800, 100);

        var snapshot = AiKnowledgeChunkPipelineExecution.BuildTemplateSnapshot(
            new ChunkPolicy(Preset: AiKnowledgeChunkingPresets.One));
        var pipeline = AiKnowledgeChunkPipelineExecution.FromTemplate(7, "hash-a", snapshot);

        var baseline = Digest(Content, Knowledge(), new AiRagOptions(), chunkInputs: chunkInputs,
            pipeline: pipeline);
        var changed = Digest(Content, configured, new AiRagOptions(), chunkInputs: chunkInputs,
            pipeline: pipeline);

        Assert.Equal(baseline, changed);
    }

    [Fact]
    public void 未绑定管线时库级切块字段仍参与摘要()
    {
        var baselineKnowledge = Knowledge();
        var changedKnowledge = Knowledge();
        changedKnowledge.ChangeTableRowsPerChunk(2);

        var baseline = Digest(Content, baselineKnowledge, new AiRagOptions());
        var changed = Digest(Content, changedKnowledge, new AiRagOptions());

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 切块管线版本或哈希变化应改变摘要()
    {
        var snapshot = AiKnowledgeChunkPipelineExecution.BuildTemplateSnapshot(
            new ChunkPolicy(Preset: AiKnowledgeChunkingPresets.One));
        var baseline = Digest(Content, Knowledge(), new AiRagOptions(),
            chunkInputs: new IndexDigest.DocumentChunkInputs(7, "hash-a", IndexDigest.NoProofreadHash),
            pipeline: AiKnowledgeChunkPipelineExecution.FromTemplate(7, "hash-a", snapshot));

        var versionChanged = Digest(Content, Knowledge(), new AiRagOptions(),
            chunkInputs: new IndexDigest.DocumentChunkInputs(8, "hash-a", IndexDigest.NoProofreadHash),
            pipeline: AiKnowledgeChunkPipelineExecution.FromTemplate(8, "hash-a", snapshot));
        var hashChanged = Digest(Content, Knowledge(), new AiRagOptions(),
            chunkInputs: new IndexDigest.DocumentChunkInputs(7, "hash-b", IndexDigest.NoProofreadHash),
            pipeline: AiKnowledgeChunkPipelineExecution.FromTemplate(7, "hash-b", snapshot));

        Assert.NotEqual(baseline, versionChanged);
        Assert.NotEqual(baseline, hashChanged);
    }

    [Fact]
    public void 人工切块边界指纹只在manual预设下进入摘要()
    {
        var manual = Knowledge();
        manual.ChangeChunkingPreset(AiKnowledgeChunkingPresets.Manual);
        var bound = new IndexDigest.DocumentChunkInputs(7, "hash-a", IndexDigest.NoProofreadHash);
        var none = Digest(Content, manual, new AiRagOptions(), chunkInputs: bound);
        var manualBound = Digest(Content, manual, new AiRagOptions(),
            chunkInputs: bound with { ManualBoundariesHash = IndexDigest.ComputeManualBoundariesHash("""
                {"version":1,"boundaries":[{"start":0,"end":10}]}
                """) });
        var otherManual = Digest(Content, manual, new AiRagOptions(),
            chunkInputs: bound with { ManualBoundariesHash = IndexDigest.ComputeManualBoundariesHash("""
                {"version":1,"boundaries":[{"start":0,"end":20}]}
                """) });

        Assert.NotEqual(none, manualBound);
        Assert.NotEqual(manualBound, otherManual);

        // 非 manual 来源不解析人工边界，编辑边界不得改变摘要（否则全库白跑重建）。
        var libraryNone = Digest(Content, Knowledge(), new AiRagOptions(), chunkInputs: bound);
        var libraryBound = Digest(Content, Knowledge(), new AiRagOptions(),
            chunkInputs: bound with { ManualBoundariesHash = IndexDigest.ComputeManualBoundariesHash("""
                {"version":1,"boundaries":[{"start":0,"end":10}]}
                """) });
        Assert.Equal(libraryNone, libraryBound);
        Assert.Equal(IndexDigest.NoProofreadHash, IndexDigest.ComputeManualBoundariesHash(null));
        Assert.Equal(IndexDigest.NoProofreadHash, IndexDigest.ComputeManualBoundariesHash(""));
    }

    [Fact]
    public void 库级重叠百分比变化应改变摘要()
    {
        var knowledge = Knowledge();
        knowledge.ChangeChunkSizing(500, 100);
        knowledge.ChangeChunkOverlapPercent(10);

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        knowledge.ChangeChunkOverlapPercent(20);
        var changed = Digest(Content, knowledge, new AiRagOptions());

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 内容变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest("另一篇正文"u8.ToArray(), knowledge, new AiRagOptions());

        Assert.NotEqual(baseline, changed);
    }

    [Theory]
    [InlineData("Tiny")]
    [InlineData("Medium")]
    public void OCR模型规格变化应改变摘要(string modelSize)
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { OcrModelSize = modelSize });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 版面分析开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { LayoutAnalysisEnabled = false });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 方向校正开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { OrientationCorrectionEnabled = false });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 展平开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { UnwarpEnabled = true });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 印章识别开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { SealRecognitionEnabled = false });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 解析档位变化应改变摘要()
    {
        var knowledge = Knowledge();

        var basic = Digest(Content, knowledge, new AiRagOptions(), AiKnowledgeOcrMode.Basic);
        var enhanced = Digest(Content, knowledge, new AiRagOptions(), AiKnowledgeOcrMode.Enhanced);
        var vision = Digest(Content, knowledge, new AiRagOptions(), AiKnowledgeOcrMode.Vision);

        Assert.NotEqual(basic, enhanced);
        Assert.NotEqual(enhanced, vision);
    }

    [Fact]
    public void 表格行粒度变化应改变摘要()
    {
        var baselineKnowledge = Knowledge();
        var changedKnowledge = Knowledge();
        changedKnowledge.ChangeTableRowsPerChunk(2);

        var baseline = Digest(Content, baselineKnowledge, new AiRagOptions());
        var changed = Digest(Content, changedKnowledge, new AiRagOptions());

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 摘要开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { AutoSummary = true });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 分块参数模型变化应改变摘要()
    {
        var knowledge = Knowledge();
        var baseline = Digest(Content, knowledge, new AiRagOptions());

        var changed = new[]
        {
            new AiRagOptions { ChunkOverlappedPercent = 20 },
            new AiRagOptions { ChunkDelimiters = ["#"] },
            new AiRagOptions { ChunkChildrenDelimiters = ["#"] },
            new AiRagOptions { TableContextSize = 16 },
            new AiRagOptions { ImageContextSize = 16 }
        };

        Assert.All(changed, options => Assert.NotEqual(baseline, Digest(Content, knowledge, options)));

        // 解析档、附件索引开关与多模态引用开关都是 digest 输入：任一变化必须令旧摘要失配。
        Assert.NotEqual(baseline, Digest(Content, knowledge, new AiRagOptions(),
            parseInputs: new IndexDigest.DocumentParseInputs("mineru", true)));
        Assert.NotEqual(baseline, Digest(Content, knowledge, new AiRagOptions(),
            parseInputs: new IndexDigest.DocumentParseInputs("local", false)));
        Assert.NotEqual(baseline, Digest(Content, knowledge,
            new AiRagOptions { MediaRefsEnabled = true }));
    }

    [Fact]
    public void tokenizer资产标识变化应改变摘要()
    {
        var knowledge = Knowledge();
        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions(), tokenizerAssetId: "bpe-asset");

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 文件名权重变化应改变摘要()
    {
        var knowledge = Knowledge();
        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { FileNameEmbdWeight = 0.3 });

        Assert.NotEqual(baseline, changed);
    }

    private static string Digest(ReadOnlySpan<byte> content, AiKnowledgeBase knowledge, AiRagOptions rag,
        string? ocrMode = null, IndexDigest.DocumentParseInputs? parseInputs = null,
        IndexDigest.DocumentChunkInputs? chunkInputs = null, string? tokenizerAssetId = null,
        AiKnowledgeChunkPipelineExecution? pipeline = null)
        => IndexDigest.ComputeIndexDigest(content, knowledge, ocrMode ?? AiKnowledgeOcrMode.Default, rag,
            parseInputs ?? new IndexDigest.DocumentParseInputs("local", true), chunkInputs ?? default,
            tokenizerAssetId: tokenizerAssetId,
            chunkSpec: pipeline is null
                ? null
                : EffectiveChunkingSpec.Resolve(knowledge, rag, pipeline,
                    chunkInputs?.ManualBoundariesHash, tokenizerAssetId));

    private static AiKnowledgeBase Knowledge()
        => AiKnowledgeBase.Create("测试库", null, "embedding-model", 1, "KB0001");
}
