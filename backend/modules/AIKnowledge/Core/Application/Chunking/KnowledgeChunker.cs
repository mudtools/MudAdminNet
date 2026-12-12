using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块门面：按 <see cref="AiRagOptions"/> 选择策略并切分文档正文。
/// 替代原静态 <c>AiKnowledgeTextChunker</c>（未发布，直接替换，不保留旧路径）。
/// </summary>
public sealed partial class KnowledgeChunker(
    IOptions<AiRagOptions> ragOptions,
    ILogger<KnowledgeChunker>? logger = null)
{
    /// <summary>按当前配置切分纯文本（无结构化片段）；空文本抛出领域异常由索引器收口为失败。</summary>
    public IReadOnlyList<TextChunk> Chunk(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return EnsureContract(text, Resolve(null).Chunk(text, BuildOptions()));
    }

    /// <summary>
    /// 索引入口：先按 <c>ChunkingStrategy</c> 选策略，再按 <c>ParentChildEnabled</c> 决定是否做父子二次切分
    /// （父子是正交开关，不再隐式覆盖分块策略）。
    /// </summary>
    /// <param name="sections">结构化片段；与 <paramref name="text"/> 同源。</param>
    /// <param name="text">全文。</param>
    /// <param name="sentenceVectors">语义策略所需的预计算句向量；其余策略忽略。</param>
    /// <param name="sizing">知识库级数值覆盖；缺省表示全用全局值。</param>
    /// <param name="preset">库级场景预设；缺省表示沿用全局策略。</param>
    /// <param name="overlapPercent">库级重叠百分比（0–50）；缺省表示沿用固定重叠字符数。</param>
    /// <param name="notes">
    /// 分块阶段产生的文档级注记出口（当前含 presentation 单页密度告警与 qa 无效行统计）；
    /// 传 null 时只记日志，不产出注记。
    /// </param>
    /// <param name="fileName">原文件名；qa 预设据此判断是否支持（txt/csv/md）。</param>
    /// <param name="parentChild">
    /// 父子分块开关的生效值（库级覆盖或全局值）；传 null 时取全局 <c>Ai:Rag:ParentChildEnabled</c>。
    /// </param>
    /// <param name="knowledgeId">知识库标识；参与父块键计算，缺省为 0（仅分块预览场景）。</param>
    /// <param name="documentId">文档标识；参与父块键计算，缺省为 0（仅分块预览场景）。</param>
    /// <param name="tableRowsPerChunk">
    /// 库级表格行粒度（PRD-25 §4.2，BUG-02）；仅 <c>table</c> 预设且非父子模式生效，
    /// 空或 0 表示沿用整表自适应切片。
    /// </param>
    public IReadOnlyList<TextChunk> ChunkForIndex(IReadOnlyList<DocumentSection> sections, string text,
        IReadOnlyList<SentenceVector>? sentenceVectors = null, ChunkSizingOverride? sizing = null,
        string? preset = null, int? overlapPercent = null, ICollection<string>? notes = null,
        string? fileName = null, bool? parentChild = null, long knowledgeId = 0, long documentId = 0,
        int? tableRowsPerChunk = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var options = BuildOptions(sizing, overlapPercent) with { SentenceVectors = sentenceVectors };
        if (string.Equals(preset, AiKnowledgeChunkingPresets.One, StringComparison.OrdinalIgnoreCase))
        {
            // one：整文件一块（预发布阶段按预设语义直出，不再二次切分）。
            return Finalize([WholeDocumentChunk(text)]);
        }
        if (string.Equals(preset, AiKnowledgeChunkingPresets.Qa, StringComparison.OrdinalIgnoreCase))
        {
            // qa：纯规则按问答对成块，必须在“短文档整篇成块”短路之前处理，否则一行 FAQ 会被整篇吞掉。
            if (QaChunkParser.Supports(fileName))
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
                return Finalize(qa.Chunks);
            }

            // 仅对 txt/csv/md 生效；其他类型回落递归分块（沿用全局策略）。
            if (logger is not null)
            {
                Log.QaUnsupportedFile(logger, fileName ?? string.Empty);
            }
        }
        // B3 通用短路：全文不超过一个目标块时直接整篇成块，避免 1 段碎片（对所有预设与全局策略生效）。
        if (text.Length <= options.TargetChars)
        {
            return Finalize([WholeDocumentChunk(text)]);
        }

        var presentation = string.Equals(preset, AiKnowledgeChunkingPresets.Presentation,
            StringComparison.OrdinalIgnoreCase);
        var strategy = Resolve(preset);
        // table 预设 + 库级行粒度（BUG-02 / PRD-25 §4.2）：表格区域前置按数据行切片，表头进 PrefixText。
        // 仅在非父子模式下启用——父子会在区域内部再切一次，与行粒度叠加会破坏“一片 N 行”的语义。
        if (string.Equals(preset, AiKnowledgeChunkingPresets.Table, StringComparison.OrdinalIgnoreCase)
            && tableRowsPerChunk is > 0
            && !(parentChild ?? ragOptions.Value.ParentChildEnabled))
        {
            var tableChunks = ChunkTablePreset(sections, text, tableRowsPerChunk.Value, options, strategy);
            if (tableChunks is not null)
            {
                return Finalize(tableChunks);
            }
        }

        var chunks = presentation
            ? ChunkPresentation(sections, text, options, notes)
            : (parentChild ?? ragOptions.Value.ParentChildEnabled)
                ? ChunkParentChild(sections, text, strategy, options, knowledgeId, documentId)
                : strategy.ChunkSections(sections, text, options);
        return Finalize(chunks);

        // 页内坐标回填（PRD-20 §4.3.5）：仅当块起点恰好是某片段起点时落 Top/Left，其余留空。
        IReadOnlyList<TextChunk> Finalize(IReadOnlyList<TextChunk> source)
            => EnsureContract(text, ApplySectionCoordinates(ApplyRegionSemantics(source, text)));

        IReadOnlyList<TextChunk> ApplySectionCoordinates(IReadOnlyList<TextChunk> source)
        {
            if (sections is not { Count: > 0 })
            {
                return source;
            }
            var regions = SectionRegions.Build(sections, text);
            var result = new List<TextChunk>(source.Count);
            foreach (var chunk in source)
            {
                var hit = false;
                foreach (var region in regions)
                {
                    if (chunk.StartPosition == region.Start && chunk.StartPosition < region.End)
                    {
                        hit = true;
                        result.Add(chunk with { Top = region.Top, Left = region.Left });
                        break;
                    }
                }
                if (!hit)
                {
                    result.Add(chunk);
                }
            }
            return result;
        }

        // 区域语义（BUG-01 / docs/需求说明-06-AI知识库.md §4.1.3）：把视觉模型产出的区域描述送进关键词通道，
        // 并为“空正文区域”补一块占位分段。缺这一步，纯图形/空表区域在索引里既无正文也无关键词，
        // 图内信息永远召不回；而策略只看正文，天然会跳过空区域，所以必须在分块出口统一补齐。
        IReadOnlyList<TextChunk> ApplyRegionSemantics(IReadOnlyList<TextChunk> source, string fullText)
        {
            if (sections is not { Count: > 0 })
            {
                return source;
            }
            var described = SectionRegions.Build(sections, fullText)
                .Where(region => !string.IsNullOrWhiteSpace(region.SemanticDescription))
                .ToArray();
            if (described.Length == 0)
            {
                return source;
            }

            var placeholders = described.Where(region => region.Length == 0).ToArray();
            var result = new List<TextChunk>(source.Count + placeholders.Length);
            var pendingKeywords = new StringBuilder();
            var placeholderIndex = 0;
            var regionIndex = 0;
            foreach (var chunk in source.OrderBy(item => item.StartPosition))
            {
                while (placeholderIndex < placeholders.Length
                       && placeholders[placeholderIndex].Start < chunk.StartPosition)
                {
                    result.Add(CreatePlaceholder(placeholders[placeholderIndex]));
                    placeholderIndex++;
                }

                // 区域两两不重叠且按坐标有序，因此可以双指针推进：完全落在当前块之前的直接跳过。
                while (regionIndex < described.Length && described[regionIndex].End <= chunk.StartPosition)
                {
                    regionIndex++;
                }
                pendingKeywords.Clear();
                for (var index = regionIndex;
                     index < described.Length && described[index].Start < chunk.EndPosition;
                     index++)
                {
                    AppendKeyword(pendingKeywords, described[index].SemanticDescription);
                }

                result.Add(pendingKeywords.Length == 0
                    ? chunk
                    : chunk with { Keywords = pendingKeywords.ToString() });
            }

            // 空区域位于文档末尾（其后没有正文块）时在此收尾，避免静默丢失。
            while (placeholderIndex < placeholders.Length)
            {
                result.Add(CreatePlaceholder(placeholders[placeholderIndex]));
                placeholderIndex++;
            }

            for (var index = 0; index < result.Count; index++)
            {
                result[index] = result[index] with { ChunkIndex = index };
            }
            return result;
        }

        static void AppendKeyword(StringBuilder builder, string? description)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                return;
            }
            if (builder.Length > 0)
            {
                builder.Append(',');
            }
            builder.Append(RegionKeywordText(description));
        }

        /// <summary>
        /// 占位块：正文为空、坐标零长，靠 <see cref="TextChunk.Keywords"/> 与
        /// <see cref="TextChunk.SemanticDescription"/> 才“有东西可检索”。
        /// <para>
        /// 描述<b>不写进 <see cref="TextChunk.Text"/></b>：坐标契约要求 Text 是原文精确子串，
        /// 一旦混入机器描述，引用就会把模型的话当成原文回链（PRD §4.1.1）。
        /// </para>
        /// </summary>
        TextChunk CreatePlaceholder(SectionRegion region) => new()
        {
            Text = string.Empty,
            PrefixText = string.Empty,
            ChunkIndex = 0,
            StartPosition = region.Start,
            EndPosition = region.End,
            Heading = region.Heading,
            Page = region.Page,
            Top = region.Top,
            Left = region.Left,
            IsVisible = true,
            SemanticDescription = region.SemanticDescription,
            RegionLabel = region.RegionLabel,
            Keywords = RegionKeywordText(region.SemanticDescription)
        };

        /// <summary>
        /// 描述 → 关键词列文本：只做换行/空白压平，<b>不做分词</b>。
        /// <para>
        /// 关键词通道按子串出现次数打分（<c>AiKnowledgeKeywordSearch.FieldScore</c>），
        /// 保留整句才能让“示意图”“流程图”这类词被完整命中；切碎反而制造大量二元组噪声。
        /// </para>
        /// </summary>
        static string? RegionKeywordText(string? description)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                return null;
            }
            return string.Join(' ', description
                .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        }
    }

    /// <summary>按结构化片段切分；等价于 <see cref="ChunkForIndex"/>（保留既有调用点语义）。</summary>
    public IReadOnlyList<TextChunk> ChunkDocument(IReadOnlyList<DocumentSection> sections, string text)
        => ChunkForIndex(sections, text);

    /// <summary>
    /// 整篇成块（one 预设与 B3 短路共用）。整篇即子块本身，不再额外物化父行：
    /// 父子隐藏父行模型下父块是独立行，父块与子块重合时再插一行只会重复正文。
    /// </summary>
    private static TextChunk WholeDocumentChunk(string text)
    {
        var trimmed = TextSpans.Trim(text, 0, text.Length);
        var body = text[trimmed.Start..trimmed.End];
        return new TextChunk
        {
            Text = body,
            PrefixText = string.Empty,
            ChunkIndex = 0,
            StartPosition = trimmed.Start,
            EndPosition = trimmed.End
        };
    }

    /// <summary>当前策略是否需要调用方预计算句向量（父子模式下语义策略同样需要）。</summary>
    public bool RequiresSentenceEmbeddings => Resolve(null).RequiresSentenceEmbeddings;

    /// <summary>语义分块的句子拆分：超长无标点段落按目标字符上限硬切，避免单块超 embedding 上限。</summary>
    /// <param name="text">全文。</param>
    /// <param name="sizing">
    /// 知识库级数值覆盖。句拆分上限必须与分块目标取同一个生效值，
    /// 否则语义策略会按全局上限切句、再按覆盖值分块，切出超限块。
    /// </param>
    public IReadOnlyList<SentenceSpan> SplitSentences(string text, ChunkSizingOverride? sizing = null)
        => SemanticChunker.SplitSentences(text, BuildOptions(sizing).TargetChars);

    /// <summary>
    /// 父子分块（隐藏父行模型）：父块按 section 边界切（不跨章节）并作为隐藏行物化，
    /// 子块在父块正文内按当前策略再切；父行与子行共享 <see cref="TextChunk.ParentKey"/>，
    /// 父行 <see cref="TextChunk.IsVisible"/> 为 false，不参与召回与向量同步。
    /// 位置仍为全文坐标，引用回链到命中子块。
    /// </summary>
    private List<TextChunk> ChunkParentChild(IReadOnlyList<DocumentSection> sections, string text,
        IChunkingStrategy childStrategy, ChunkingOptions options, long knowledgeId, long documentId)
    {
        var rag = ragOptions.Value;
        var parentStrategy = new RecursiveChunkingStrategy();
        var parentOptions = options with
        {
            // 父块必须严格大于<b>生效</b>的子块目标（覆盖后全局 ChunkTargetChars 不再是唯一事实）：
            // 否则知识库把目标字符数调大到超过 ParentChunkTargetChars 时，父块会小于子块，父子语义反转。
            TargetChars = Math.Max(options.TargetChars + 1, rag.ParentChunkTargetChars),
            OverlapChars = 0,
            SentenceVectors = null
        };

        var regions = sections is { Count: > 0 }
            ? SectionRegions.Build(sections, text)
            : new List<SectionRegion> { new(0, text.Length, null, null, null) };

        var result = new List<TextChunk>();
        var parentOrdinal = 0;
        // 纯标题区域只入标题栈（R12）：标题行作为紧随其后的父/子块固定前缀，
        // 既不产出"只有标题"的碎片块，也不把标题文字丢掉。
        var pendingHeadings = new List<string>();
        var pendingOnly = new List<SectionRegion>();
        foreach (var region in regions)
        {
            if (region.IsHeadingOnly)
            {
                pendingHeadings.Add(HeadingLineOf(region, text));
                pendingOnly.Add(region);
                continue;
            }

            // 空正文区域（BUG-01 占位）不得进递归策略：否则整个文档会被一个空串拖崩。
            if (string.IsNullOrEmpty(text[region.Start..region.End]))
            {
                continue;
            }

            var prefix = pendingHeadings.Count == 0
                ? string.Empty
                : string.Join(" > ", pendingHeadings) + "\n";
            pendingHeadings.Clear();
            pendingOnly.Clear();

            var regionParents = parentStrategy.Chunk(text[region.Start..region.End], parentOptions);
            foreach (var parent in regionParents)
            {
                var parentStart = region.Start + parent.StartPosition;
                var parentEnd = region.Start + parent.EndPosition;
                var parentBody = text[parentStart..parentEnd];
                var parentKey = CreateParentKey(knowledgeId, documentId, parentOrdinal++, parentBody);
                // 父行占用正常 chunk_no（唯一索引要求），IsVisible=false 使其默认不进候选。
                result.Add(new TextChunk
                {
                    Text = prefix + parentBody,
                    PrefixText = prefix,
                    ChunkIndex = result.Count,
                    StartPosition = parentStart,
                    EndPosition = parentEnd,
                    Heading = region.Heading,
                    Page = region.Page,
                    ParentKey = parentKey,
                    IsVisible = false,
                    SemanticDescription = region.SemanticDescription,
                    RegionLabel = region.RegionLabel
                });
                var childOptions = options with
                {
                    SentenceVectors = SliceSentenceVectors(options.SentenceVectors, parentStart, parentEnd)
                };
                foreach (var child in childStrategy.Chunk(parentBody, childOptions))
                {
                    result.Add(child with
                    {
                        // 可见子块同样带面包屑前缀：父行不参与召回，前缀只加在父行等于白花成本。
                        Text = prefix + child.Text,
                        PrefixText = prefix + child.PrefixText,
                        ChunkIndex = result.Count,
                        StartPosition = parentStart + child.StartPosition,
                        EndPosition = parentStart + child.EndPosition,
                        Heading = region.Heading,
                        Page = region.Page,
                        ParentKey = parentKey,
                        IsVisible = true,
                        SemanticDescription = region.SemanticDescription ?? child.SemanticDescription,
                        RegionLabel = region.RegionLabel ?? child.RegionLabel
                    });
                }
            }
        }

        // 尾随标题（文档以标题结尾，或全篇只有标题）：各自成块，内容不丢
        foreach (var region in pendingOnly)
        {
            result.Add(new TextChunk
            {
                Text = text[region.Start..region.End],
                PrefixText = string.Empty,
                ChunkIndex = result.Count,
                StartPosition = region.Start,
                EndPosition = region.End,
                Heading = region.Heading,
                Page = region.Page,
                IsVisible = true
            });
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return result;
    }

    /// <summary>标题区域的实际文字：优先用 <see cref="SectionRegion.Heading"/>，缺失时取区间原文首行。</summary>
    private static string HeadingLineOf(SectionRegion region, string text)
    {
        if (!string.IsNullOrWhiteSpace(region.Heading))
        {
            return region.Heading!.Trim();
        }
        var raw = text[region.Start..region.End].Trim();
        var newline = raw.IndexOf('\n');
        return newline < 0 ? raw : raw[..newline].Trim();
    }

    /// <summary>
    /// 父块键：SHA-256(<c>knowledgeId\0documentId\0父块序号\0父块正文</c>) 截断为 16 位十六进制。
    /// 序号参与哈希，保证同一文档内正文相同的多个父块不会被提升逻辑合并成一组。
    /// </summary>
    internal static string CreateParentKey(long knowledgeId, long documentId, int parentOrdinal, string parentBody)
    {
        var raw = $"{knowledgeId}\0{documentId}\0{parentOrdinal}\0{parentBody}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>把全文句向量裁到父块区间内并平移为父块局部坐标（父子 + 语义叠加时使用）。</summary>
    private static SentenceVector[]? SliceSentenceVectors(IReadOnlyList<SentenceVector>? sentenceVectors,
        int start, int end)
    {
        if (sentenceVectors is null || sentenceVectors.Count == 0)
        {
            return null;
        }

        var sliced = sentenceVectors
            .Where(item => item.Span.Start >= start && item.Span.End <= end)
            .Select(item => new SentenceVector(
                new SentenceSpan(item.Span.Text, item.Span.Start - start, item.Span.End - start), item.Vector))
            .ToArray();
        return sliced.Length == 0 ? null : sliced;
    }

    /// <summary>
    /// <c>table</c> 预设 + 库级行粒度（PRD-25 §4.2）：逐区域处理——表格区域按「每 N 个数据行一片」切片，
    /// 表头原文进 <see cref="TextChunk.PrefixText"/>（引用高亮只覆盖数据行）；其余区域仍走回退策略。
    /// <para>
    /// 没有任何区域命中表格时返回 <c>null</c>，调用方沿用既有整篇路径，保证未配置该参数时行为逐位不变。
    /// </para>
    /// </summary>
    private static List<TextChunk>? ChunkTablePreset(IReadOnlyList<DocumentSection> sections, string text,
        int rowsPerChunk, ChunkingOptions options, IChunkingStrategy fallback)
    {
        if (sections is not { Count: > 0 })
        {
            return null;
        }

        var regions = SectionRegions.Build(sections, text);
        if (regions.All(region => region.Kind != DocumentSectionKind.Table))
        {
            return null;
        }

        var result = new List<TextChunk>();
        foreach (var region in regions)
        {
            // 空正文区域由 ApplyRegionSemantics 补占位块（BUG-01），此处跳过避免空串进策略。
            if (region.Length == 0)
            {
                continue;
            }

            if (region.Kind == DocumentSectionKind.Table
                && TableRowGrouper.TryGroupByRowCount(text, region.Start, region.End, rowsPerChunk,
                    out var slices))
            {
                foreach (var slice in slices)
                {
                    result.Add(new TextChunk
                    {
                        // 坐标契约：Text == PrefixText + text[Start..End]，前缀只出现一次。
                        Text = slice.Prefix + text[slice.Span.Start..slice.Span.End],
                        PrefixText = slice.Prefix,
                        ChunkIndex = result.Count,
                        StartPosition = slice.Span.Start,
                        EndPosition = slice.Span.End,
                        Heading = region.Heading,
                        Page = region.Page,
                        Top = region.Top,
                        Left = region.Left,
                        SemanticDescription = region.SemanticDescription,
                        RegionLabel = region.RegionLabel
                    });
                }

                continue;
            }

            var body = text[region.Start..region.End];
            foreach (var chunk in fallback.Chunk(body, options with { OverlapChars = 0 }))
            {
                result.Add(chunk with
                {
                    ChunkIndex = result.Count,
                    StartPosition = region.Start + chunk.StartPosition,
                    EndPosition = region.Start + chunk.EndPosition,
                    Heading = region.Heading,
                    Page = region.Page,
                    Top = region.Top,
                    Left = region.Left,
                    SemanticDescription = region.SemanticDescription ?? chunk.SemanticDescription,
                    RegionLabel = region.RegionLabel ?? chunk.RegionLabel
                });
            }
        }

        return result;
    }

    /// <summary>
    /// 演示/画册预设：每个结构化片段（页）一块；单页超目标时沿用递归护栏在页内切分。
    /// 位置保持全文坐标，Heading/Page 继承片段元数据。
    /// 单页正文超过 <see cref="AiRagOptions.PageChunkSoftLimit"/> 时记 Warning 并写入文档级注记
    /// （注记由调用方传入 <paramref name="notes"/> 收集，页面异常大仍照常索引）。
    /// </summary>
    private List<TextChunk> ChunkPresentation(IReadOnlyList<DocumentSection> sections, string text,
        ChunkingOptions options, ICollection<string>? notes)
    {
        var regions = sections is { Count: > 0 }
            ? SectionRegions.Build(sections, text)
            : [new SectionRegion(0, text.Length, null, null, null)];
        var softLimit = ragOptions.Value.PageChunkSoftLimit;
        var oversizedLabels = new List<string>();
        var recursive = new RecursiveChunkingStrategy();
        var result = new List<TextChunk>();
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            var body = text[region.Start..region.End];
            if (string.IsNullOrWhiteSpace(body))
            {
                continue;
            }

            if (softLimit > 0 && body.Length > softLimit)
            {
                var label = region.Page is { } page ? $"第 {page} 页" : $"第 {index + 1} 段";
                oversizedLabels.Add(label);
                if (logger is not null)
                {
                    Log.OversizedPage(logger, label, body.Length, softLimit);
                }
            }

            var regionOptions = options with { OverlapChars = 0 };
            foreach (var chunk in recursive.Chunk(body, regionOptions))
            {
                result.Add(chunk with
                {
                    ChunkIndex = result.Count,
                    StartPosition = region.Start + chunk.StartPosition,
                    EndPosition = region.Start + chunk.EndPosition,
                    Heading = region.Heading,
                    Page = region.Page,
                    SemanticDescription = region.SemanticDescription,
                    RegionLabel = region.RegionLabel
                });
            }
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        if (oversizedLabels.Count > 0)
        {
            notes?.Add($"演示预设存在超大页（{string.Join("、", oversizedLabels)}内容超过单页软上限 " +
                       $"{softLimit} 字符），已按分块目标拆分，建议检查版式或拆分页面");
        }

        return result;
    }

    private IChunkingStrategy Resolve(string? preset)
    {
        return preset?.Trim().ToLowerInvariant() switch
        {
            AiKnowledgeChunkingPresets.Paper => new HierarchicalMergerChunkingStrategy(),
            AiKnowledgeChunkingPresets.Laws => new HierarchicalMergerChunkingStrategy(),
            AiKnowledgeChunkingPresets.Table => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.Presentation => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.One => new RecursiveChunkingStrategy(),
            AiKnowledgeChunkingPresets.Qa => new RecursiveChunkingStrategy(),
            _ => KnowledgeChunkingStrategies.Resolve(ragOptions.Value.ChunkingStrategy, logger),
        };
    }

    /// <summary>坐标契约自检开关：关闭后跳过逐块校验（仅排障用）。</summary>
    private IReadOnlyList<TextChunk> EnsureContract(string fullText, IReadOnlyList<TextChunk> chunks)
    {
        if (ragOptions.Value.ChunkCoordinateStrict)
        {
            ChunkCoordinateContract.Verify(fullText, chunks);
        }

        return chunks;
    }

    private ChunkingOptions BuildOptions(ChunkSizingOverride? sizing = null, int? overlapPercent = null)
    {
        var rag = ragOptions.Value;
        // 与写入侧共用同一套取值域/配对规则，避免"接口放行、索引期才炸"。
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(sizing?.TargetChars, sizing?.OverlapChars,
            rag.ChunkTargetChars, rag.ChunkOverlapChars);
        var overlapTokens = rag.ChunkOverlapTokens;
        // B4：百分比优先（写入侧已限定 0–50，落到这里必然 ≤ 目标一半，无需再钳位）。
        if (overlapPercent is >= 0 and <= 50)
        {
            overlapChars = Math.Max(0, (int)Math.Round(targetChars * overlapPercent.Value / 100d));
            overlapTokens = Math.Max(0, (int)Math.Round(rag.ChunkTargetTokens * overlapPercent.Value / 100d));
        }
        return new ChunkingOptions
        {
            TargetChars = targetChars,
            OverlapChars = overlapChars,
            TargetTokens = rag.ChunkTargetTokens,
            OverlapTokens = overlapTokens,
            TokenizerModel = rag.ChunkTokenizerModel,
            BreakpointPercentile = rag.SemanticBreakpointPercentile,
            CrossSectionBreak = rag.SemanticCrossSectionBreak
        };
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "演示预设单页内容过大：{PageLabel} {Chars} 字符，超过单页软上限 {SoftLimit}，已按分块目标拆分")]
        public static partial void OversizedPage(ILogger logger, string pageLabel, int chars, int softLimit);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "qa 预设仅支持 txt/csv/md，已回落递归分块：{FileName}")]
        public static partial void QaUnsupportedFile(ILogger logger, string fileName);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "问答分块跳过 {Skipped} 行无效内容（空问答对或无法归属的坏行）")]
        public static partial void QaSkippedPairs(ILogger logger, int skipped);
    }
}

/// <summary>策略解析与已知取值判定，供门面与配置校验共用同一事实源。</summary>
public static class KnowledgeChunkingStrategies
{
    public const string Recursive = AiRagOptions.ChunkingStrategyRecursive;
    public const string TokenAware = AiRagOptions.ChunkingStrategyTokenAware;
    public const string Hierarchical = AiRagOptions.ChunkingStrategyHierarchical;
    public const string Semantic = AiRagOptions.ChunkingStrategySemantic;

    /// <summary>
    /// 按名称解析策略；<b>未知或空值直接抛 <see cref="DomainException"/></b>。
    /// <para>
    /// 静默回退会让"分段查看/召回调试"在非法配置下给出与实际索引完全不同的结果，比崩溃更坏；
    /// 配置自检（<c>ConfigConsistencyValidator</c>）已在启动期拦截非法值，运行期不会触达。
    /// </para>
    /// </summary>
    public static IChunkingStrategy Resolve(string? name, ILogger? logger = null)
    {
        if (string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase))
        {
            return new TokenAwareChunkingStrategy();
        }

        if (string.Equals(name, Hierarchical, StringComparison.OrdinalIgnoreCase))
        {
            return new HierarchicalMergerChunkingStrategy();
        }

        if (string.Equals(name, Semantic, StringComparison.OrdinalIgnoreCase))
        {
            return new SemanticChunkingStrategy(logger);
        }

        if (string.Equals(name, Recursive, StringComparison.OrdinalIgnoreCase))
        {
            return new RecursiveChunkingStrategy();
        }

        throw new DomainException($"未知的分块策略：{name}");
    }

    /// <summary>是否为受支持的策略名。</summary>
    public static bool IsKnown(string? name)
        => string.Equals(name, Recursive, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, TokenAware, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Hierarchical, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Semantic, StringComparison.OrdinalIgnoreCase);
}
