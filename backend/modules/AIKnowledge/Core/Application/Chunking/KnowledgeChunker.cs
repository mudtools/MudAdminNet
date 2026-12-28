using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块门面：解析预设与调参、装配各协作者，并在出口统一做区域语义、坐标回填与坐标契约自检。
/// <para>算法本体已下沉到 TablePresetChunker / ParentChildChunker / PresentationChunker /
/// RegionSemanticApplier / ChunkCoordinateFiller，门面只做编排。</para>
/// </summary>
public sealed partial class KnowledgeChunker(
    IOptions<AiRagOptions> ragOptions,
    ILogger<KnowledgeChunker>? logger = null)
{
    /// <summary>按当前配置切分纯文本（无结构化片段）；空文本抛出领域异常由索引器收口为失败。</summary>
    public IReadOnlyList<TextChunk> Chunk(string text)
        => Chunk(new ChunkRequest([], text), new ChunkPolicy());

    /// <summary>按结构化片段切分；等价于 <see cref="Chunk(ChunkRequest, ChunkPolicy, ICollection{string}?)"/>（保留既有调用点语义）。</summary>
    public IReadOnlyList<TextChunk> ChunkDocument(IReadOnlyList<DocumentSection> sections, string text)
        => Chunk(new ChunkRequest(sections, text), new ChunkPolicy());

    /// <summary>
    /// 索引入口：先按 <see cref="ChunkPolicy.Preset"/> 决定整篇/问答/表格/演示等特例与策略，
    /// 再按 <see cref="ChunkPolicy.ParentChild"/>（正交开关）决定是否做父子二次切分，最后统一收尾。
    /// </summary>
    public IReadOnlyList<TextChunk> Chunk(ChunkRequest request, ChunkPolicy? policy = null,
        ICollection<string>? notes = null)
    {
        policy ??= new ChunkPolicy();
        var text = request.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var options = KnowledgeChunkingStrategies.BuildOptions(ragOptions.Value, policy.Sizing,
            policy.OverlapPercent) with
        {
            SentenceVectors = request.SentenceVectors
        };

        // 单事实源裁决：库绑定管线后只按管线快照切块；manual 按人工边界物化（未覆盖区间由自动策略补齐）。
        if (policy.Pipeline is { } execution)
        {
            return ExecutePipeline(request, policy, execution, options, notes);
        }
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Manual))
        {
            if (policy.ManualBoundaries is not { Count: > 0 })
            {
                throw new DomainException("manual 预设必须提交人工切块边界");
            }

            var manualChunks = AiKnowledgeManualChunkBoundaries.MaterializeWithAutoFill(
                request.Text, policy.ManualBoundaries, options);
            return KnowledgeChunkPostProcessor.Finalize(request, manualChunks,
                ragOptions.Value.ChunkCoordinateStrict);
        }
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Dsl))
        {
            throw new DomainException("dsl 预设需绑定切块管线后启用");
        }
        return ChunkByPreset(request, policy, options, notes);
    }

    /// <summary>
    /// 按既有预设路径切块：one/qa/table/presentation/父子/策略；模板类管线折算成同一入口执行，避免行为分叉。
    /// </summary>
    private IReadOnlyList<TextChunk> ChunkByPreset(ChunkRequest request, ChunkPolicy policy,
        ChunkingOptions options, ICollection<string>? notes)
    {
        var text = request.Text;
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.One))
        {
            // one：整文件一块（预发布阶段按预设语义直出，不再二次切分）。
            return KnowledgeChunkPostProcessor.Finalize(request,
                [KnowledgeChunkPostProcessor.WholeDocumentChunk(text)], ragOptions.Value.ChunkCoordinateStrict);
        }
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Qa))
        {
            // qa：纯规则按问答对成块，必须在“短文档整篇成块”短路之前处理，否则一行 FAQ 会被整篇吞掉。
            // 门控只看内容形态，docx/pdf 等抽取后的问答文本同样可按问答成块。
            if (QaChunkParser.IsQaContent(text))
            {
                var qa = QaChunkParser.Chunk(text);
                if (qa.SkippedPairs > 0)
                {
                    if (logger is not null)
                    {
                        Log.QaSkippedPairs(logger, qa.SkippedPairs);
                    }
                    notes?.Add($"问答分块跳过 {qa.SkippedPairs} 行无效内容");
                }
                return KnowledgeChunkPostProcessor.Finalize(request, qa.Chunks,
                    ragOptions.Value.ChunkCoordinateStrict);
            }

            // 未识别为问答形态：明确提示并回落通用策略，不把普通长文硬拆成问答。
            if (logger is not null) Log.QaShapeFallback(logger, request.FileName ?? string.Empty);
        }
        // 通用短路：全文不超过一个目标块时直接整篇成块，避免 1 段碎片（对所有预设与全局策略生效）。
        if (text.Length <= options.TargetChars)
        {
            return KnowledgeChunkPostProcessor.Finalize(request,
                [KnowledgeChunkPostProcessor.WholeDocumentChunk(text)], ragOptions.Value.ChunkCoordinateStrict);
        }

        var parentChildEnabled = policy.ParentChild ?? ragOptions.Value.ParentChildEnabled;
        var strategy = KnowledgeChunkingStrategies.ResolvePreset(policy.Preset, ragOptions.Value, logger);
        // 语义预设缺句向量会静默变成递归块：把降级事件写进注记，由索引管线并入文档诊断（治理端可见）。
        if (strategy.RequiresSentenceEmbeddings
            && (request.SentenceVectors is null || request.SentenceVectors.Count == 0))
        {
            const string fallback =
                "chunking_fallback=recursive_reason：语义分块缺少预计算句向量，已退化为递归字符分块";
            notes?.Add(fallback);
            AiKnowledgeMetrics.OnChunkingFallback("recursive_reason");
            if (logger is not null) Log.ChunkingFallback(logger, policy.Preset);
        }
        // table 预设 + 库级行粒度：表格区域前置按数据行切片，表头进 PrefixText。
        // 仅在非父子模式下启用——父子会在区域内部再切一次，与行粒度叠加会破坏“一片 N 行”的语义。
        if (IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Table)
            && policy.TableRowsPerChunk is > 0
            && !parentChildEnabled)
        {
            var tableChunks = TablePresetChunker.TryChunk(request.Sections, text,
                policy.TableRowsPerChunk.Value, options, strategy);
            if (tableChunks is not null)
            {
                return KnowledgeChunkPostProcessor.Finalize(request, tableChunks,
                    ragOptions.Value.ChunkCoordinateStrict);
            }
        }

        var chunks = IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Presentation)
                     || IsPreset(policy.Preset, AiKnowledgeChunkingPresets.Picture)
            ? PresentationChunker.Chunk(request.Sections, text, options, notes,
                ragOptions.Value.PageChunkSoftLimit, logger)
            : parentChildEnabled
                ? ParentChildChunker.Chunk(request.Sections, text, strategy, options,
                    request.KnowledgeId, request.DocumentId, ragOptions.Value.ParentChunkTargetChars)
                : strategy.ChunkSections(request.Sections, text, options);
        return KnowledgeChunkPostProcessor.Finalize(request, chunks,
            ragOptions.Value.ChunkCoordinateStrict);
    }

    /// <summary>
    /// 执行绑定的切块管线：template 把快照折算成库级策略覆盖后走既有预设路径（保证两套行为不分叉），
    /// dsl 交给白名单解释器按算子序列产出；产出统一标记来源与管线版本。
    /// </summary>
    private IReadOnlyList<TextChunk> ExecutePipeline(ChunkRequest request, ChunkPolicy policy,
        AiKnowledgeChunkPipelineExecution execution, ChunkingOptions options, ICollection<string>? notes)
    {
        if (execution.Dsl is { } dsl)
        {
            // DSL 的调参只来自算子与全局默认，库级覆盖不再参与（单事实源）。
            var dslOptions = KnowledgeChunkingStrategies.BuildOptions(ragOptions.Value,
                sizing: null, overlapPercent: null) with
            {
                SentenceVectors = request.SentenceVectors
            };
            var chunks = AiKnowledgeChunkPipelineInterpreter.Execute(dsl,
                new ChunkPipelineContext(request.Text, request.Sections, dslOptions, request.SentenceVectors,
                    request.KnowledgeId, request.DocumentId, ragOptions.Value.ParentChunkTargetChars),
                logger, notes);
            return KnowledgeChunkPostProcessor.Finalize(request,
                KnowledgeChunkPostProcessor.Stamp(chunks, AiKnowledgeChunk.SourceKindDsl,
                    execution.PipelineVersionId),
                ragOptions.Value.ChunkCoordinateStrict);
        }

        // template：快照即生效策略；绑定后库级字段一律不参与（单事实源），未声明字段回落全局默认。
        var template = execution.TemplatePolicy
            ?? throw new DomainException("模板类切块管线缺少可执行的模板快照");
        if (IsPreset(template.Preset, AiKnowledgeChunkingPresets.Manual)
            || IsPreset(template.Preset, AiKnowledgeChunkingPresets.Dsl))
        {
            throw new DomainException("模板类切块管线不能固化 manual/dsl 预设，请改用对应管线种类");
        }

        var effective = policy with
        {
            Preset = template.Preset,
            Sizing = template.Sizing,
            OverlapPercent = template.OverlapPercent,
            ParentChild = template.ParentChild,
            TableRowsPerChunk = template.TableRowsPerChunk,
            Pipeline = null
        };
        var effectiveOptions = KnowledgeChunkingStrategies.BuildOptions(ragOptions.Value,
            effective.Sizing, effective.OverlapPercent) with
        {
            SentenceVectors = request.SentenceVectors
        };
        var templateChunks = ChunkByPreset(request, effective, effectiveOptions, notes);
        return KnowledgeChunkPostProcessor.Stamp(templateChunks, AiKnowledgeChunk.SourceKindAuto,
            execution.PipelineVersionId);
    }

    /// <summary>指定预设/策略是否需要调用方预计算句向量（父子模式下语义策略同样需要）。</summary>
    public bool RequiresSentenceEmbeddings(string? preset)
    {
        // manual 完全由边界决定；dsl 是否依赖句向量取决于源算子（见策略重载）。
        if (IsPreset(preset, AiKnowledgeChunkingPresets.Manual) || IsPreset(preset, AiKnowledgeChunkingPresets.Dsl))
        {
            return false;
        }

        return KnowledgeChunkingStrategies.ResolvePreset(preset, ragOptions.Value, logger)
            .RequiresSentenceEmbeddings;
    }

    /// <summary>按生效策略判定是否需要句向量：DSL 源算子为 split(sentence) 时需要。</summary>
    public bool RequiresSentenceEmbeddings(ChunkPolicy policy)
    {
        if (policy.Pipeline?.Dsl is { } dsl)
        {
            return dsl.Operators[0] is SplitOperator { Mode: "sentence" };
        }

        // 模板管线绑定后预设以快照为准，库级预设不再参与句向量门控。
        var preset = policy.Pipeline?.TemplatePolicy?.Preset ?? policy.Preset;
        return RequiresSentenceEmbeddings(preset);
    }

    /// <summary>
    /// 语义分块的句子拆分：超长无标点段落按目标字符上限硬切，避免单块超 embedding 上限。
    /// 句拆分上限必须与分块目标取同一生效值，否则会切出超限块。
    /// </summary>
    public IReadOnlyList<SentenceSpan> SplitSentences(string text, ChunkSizingOverride? sizing = null)
        => SemanticChunker.SplitSentences(text,
            KnowledgeChunkingStrategies.BuildOptions(ragOptions.Value, sizing).TargetChars);

    /// <summary>按生效策略的调参拆分句子（模板管线带快照覆盖时与切块目标一致）。</summary>
    public IReadOnlyList<SentenceSpan> SplitSentences(string text, ChunkPolicy policy)
    {
        var template = policy.Pipeline?.TemplatePolicy;
        return SemanticChunker.SplitSentences(text,
            KnowledgeChunkingStrategies.BuildOptions(ragOptions.Value,
                template?.Sizing ?? policy.Sizing,
                template?.OverlapPercent ?? policy.OverlapPercent).TargetChars);
    }

    private static bool IsPreset(string? preset, string expected)
        => string.Equals(preset, expected, StringComparison.OrdinalIgnoreCase);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "qa 预设未识别为问答形态，已回落通用分块策略：{FileName}")]
        public static partial void QaShapeFallback(ILogger logger, string fileName);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "问答分块跳过 {Skipped} 行无效内容（空问答对或无法归属的坏行）")]
        public static partial void QaSkippedPairs(ILogger logger, int skipped);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "预设 {Preset} 需要句向量但本次未产出，已退化为递归字符分块（结果不等价于语义切分）")]
        public static partial void ChunkingFallback(ILogger logger, string? preset);
    }
}

