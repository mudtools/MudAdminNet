using System.Globalization;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;
namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 引用规范与 provenance 绑定（PRD F5.1，D5）。
/// <para>
/// 链路：抽取答案中的 <c>[ID:n]</c>（n 为注入片段 1 基序号）→ 回库校验分段存在、文档 Ready、
/// 库 Enabled 且当前用户可见 → 合法 marker 重写为正式引用标记 <c>[k]</c>（k 为输出引用编号），
/// 越界或不可见的 marker 直接删除。输出只包含「真正被引用且可核查」的片段，
/// 未被引用的注入片段不再出现在引用列表里。
/// </para>
/// <para>实现约定：<see cref="AiCitationAccessChecker"/> 负责历史会话复核，本类型负责当轮绑定，二者口径一致。</para>
/// </summary>
public sealed partial class AiCitationBinder(
    IFreeSql fsql,
    IAiKnowledgeAccessGuard accessGuard,
    ILogger<AiCitationBinder> logger) : IAiCitationBinder
{
    private readonly ILogger _logger = logger;

    /// <summary>答案中的注入片段标记；与 prompt 规范中的 <c>[ID:n]</c> 一一对应。</summary>
    private static readonly Regex MarkerRegex = GetMarkerRegex();

    private static readonly Regex BareMarkerRegex = GetBareMarkerRegex();

    /// <summary>抽取答案中出现的全部片段序号：按首次出现去重、保持出现顺序（含越界值，重写时删除）。</summary>
    public static IReadOnlyList<int> ExtractCitedIds(string answer)
    {
        var ids = new List<int>();
        var seen = new HashSet<int>();
        foreach (Match match in MarkerRegex.Matches(answer))
        {
            var id = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (seen.Add(id))
            {
                ids.Add(id);
            }
        }
        return ids;
    }

    /// <summary>
    /// 把 marker 重写为正式引用标记：合法且存活的 <c>[ID:n]</c> → <c>[k]</c>（k 为 <paramref name="kept"/> 中的 1 基序号）；
    /// 越界或不可见的 marker 直接删除（不还原为文本，避免把内部标记泄露给用户）。
    /// </summary>
    public static string RewriteAnswer(string answer, IReadOnlyList<AiChatCitation> injected,
        IReadOnlyList<AiChatCitation> kept)
    {
        var finalIndexByChunkId = new Dictionary<long, int>();
        for (var index = 0; index < kept.Count; index++)
        {
            finalIndexByChunkId[kept[index].ChunkId] = index + 1;
        }
        return MarkerRegex.Replace(answer, match =>
        {
            var id = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (id < 1 || id > injected.Count)
            {
                return string.Empty;
            }
            return finalIndexByChunkId.TryGetValue(injected[id - 1].ChunkId, out var finalIndex)
                ? $"[{finalIndex}]"
                : string.Empty;
        });
    }

    /// <summary>
    /// 模型偶尔把规范要求的 [ID:n] 简写成裸 [n]，统一归一化为 [ID:n] 后进入绑定；
    /// 越界编号与 [ID:n] 一样在重写阶段剔除，避免残留不可点击的死编号。
    /// </summary>
    public static string NormalizeBareMarkers(string answer)
        => BareMarkerRegex.Replace(answer, "[ID:$1]");

    public async Task<AiCitationBindResult> BindAsync(AiCitationBindRequest request, CancellationToken ct = default)
    {
        var injected = request.Injected;
        if (request.UserId <= 0 || injected.Count == 0)
        {
            return new AiCitationBindResult(request.Answer, []);
        }
        var normalized = NormalizeBareMarkers(request.Answer);
        var citedIds = ExtractCitedIds(normalized);
        if (citedIds.Count == 0)
        {
            return new AiCitationBindResult(request.Answer, []);
        }

        var positions = await ResolveVisiblePositionsAsync(injected, ct);
        var kept = new List<AiChatCitation>(citedIds.Count);
        foreach (var id in citedIds)
        {
            // 越界序号： Resolve 阶段无法校验，直接丢弃（重写时删除对应 marker）。
            if (id < 1 || id > injected.Count)
            {
                continue;
            }
            var citation = injected[id - 1];
            if (!positions.TryGetValue(citation.ChunkId, out var position))
            {
                continue;
            }
            if (kept.Any(item => item.ChunkId == citation.ChunkId))
            {
                continue;
            }
            kept.Add(citation with
            {
                StartPosition = position.StartPosition,
                EndPosition = position.EndPosition,
                Heading = position.Heading,
                Page = position.Page
            });
        }

        var rewritten = RewriteAnswer(normalized, injected, kept);
        Log.LogCitationBound(_logger, injected.Count, citedIds.Count, kept.Count);
        return new AiCitationBindResult(rewritten, kept);
    }

    /// <summary>
    /// 回库解析可引用的片段位置：分段存在 + 文档 Ready + 库 Enabled + 当前用户对该库有读权限。
    /// 与 <c>AiCitationAccessChecker</c> 共用同一套过滤条件，保证当轮绑定与历史复核口径一致。
    /// </summary>
    private async Task<IReadOnlyDictionary<long, AiKnowledgeChunkPosition>> ResolveVisiblePositionsAsync(
        IReadOnlyList<AiChatCitation> injected, CancellationToken ct)
    {
        var chunkIds = injected.Select(a => a.ChunkId).Distinct().ToArray();
        var allowedKnowledgeIds = (await (await accessGuard.ApplyVisibilityAsync(
                AiKnowledgeResourceAccess.ReadBit, ct))
            .ToListAsync(a => a.Id, ct))
            .ToHashSet();
        if (allowedKnowledgeIds.Count == 0)
        {
            return new Dictionary<long, AiKnowledgeChunkPosition>();
        }
        var rows = await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeBase>()
            .InnerJoin<AiKnowledgeDocument>((chunk, document) => chunk.DocumentId == document.Id)
            .InnerJoin<AiKnowledgeBase>((chunk, knowledge) => chunk.KnowledgeId == knowledge.Id)
            // 正文为空的一律不可引用：纯图形/空表占位块的内容是机器描述，
            // 让它变成可核查引用等于把模型的话伪装成原文。与检索侧构建引用的过滤条件保持一致。
            .Where((chunk, document, knowledge) => chunkIds.Contains(chunk.Id)
                                                      && !string.IsNullOrEmpty(chunk.Content)
                                                      && allowedKnowledgeIds.Contains(chunk.KnowledgeId)
                                                      && document.Status == AiKnowledgeDocumentStatus.Ready
                                                      && knowledge.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync((chunk, document, knowledge) => new AiKnowledgeChunkPosition(
                chunk.Id, chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page), ct);
        return rows.ToDictionary(a => a.ChunkId);
    }

    /// <summary>分段位置投影（仅供绑定填充引用字段）。</summary>
    private sealed record AiKnowledgeChunkPosition(long ChunkId, int StartPosition, int EndPosition,
        string? Heading, int? Page);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "引用绑定完成：注入 {Injected} 条，答案标注 {MarkerCount} 个，最终引用 {Kept} 条")]
        public static partial void LogCitationBound(ILogger logger, int injected, int markerCount, int kept);
    }

    [GeneratedRegex(@"\[ID:(\d{1,9})\]", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetMarkerRegex();
    [GeneratedRegex(@"\[([1-9]\d{0,2})\](?!\()", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetBareMarkerRegex();
}
