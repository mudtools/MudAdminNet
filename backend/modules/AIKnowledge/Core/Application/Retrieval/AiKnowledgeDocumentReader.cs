using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 知识文档只读读取器（Agentic 检索工具）：列可见文档、按锚点读邻域窗口分段。
/// <para>
/// 只读投影，不引入解析与索引副作用；权限口径与引用过滤一致：
/// ReadBit ∩ 库启用 ∩ 文档 Ready ∩ 分段可见 ∩ 当前索引代，且只返回有正文的分段。
/// </para>
/// </summary>
public sealed class AiKnowledgeDocumentReader(IFreeSql fsql, IAiKnowledgeAccessGuard accessGuard)
    : IAiKnowledgeDocumentReader
{
    /// <summary>列文档默认上限（防御调用方传入超大值）。</summary>
    public const int MaxListLimit = 20;

    /// <summary>单侧邻域半径上限，避免异常参数把整篇文档拉出。</summary>
    public const int MaxNeighbors = 20;

    public async Task<IReadOnlyList<AiDocumentMeta>> ListVisibleDocumentsAsync(long userId,
        IReadOnlyCollection<long> knowledgeIds, int limit, CancellationToken ct = default)
    {
        var allowed = await AllowedKnowledgeIdsAsync(knowledgeIds, ct);
        if (allowed.Length == 0)
        {
            return [];
        }
        var take = Math.Clamp(limit, 1, MaxListLimit);
        return await fsql.Select<AiKnowledgeDocument>()
            .Where(a => allowed.Contains(a.KnowledgeId) && a.Status == AiKnowledgeDocumentStatus.Ready)
            .OrderByDescending(a => a.IndexedAt)
            .OrderByDescending(a => a.Id)
            .Limit(take)
            .ToListAsync(a => new AiDocumentMeta(a.Id, a.KnowledgeId, a.FileName, a.Code, a.ChunkCount,
                a.IndexedAt), ct);
    }

    public async Task<IReadOnlyList<AiDocumentChunkReadResult>> ReadChunksWindowAsync(long userId,
        long documentId, IReadOnlyCollection<long> anchorChunkIds, int numberNeighbors,
        IReadOnlyCollection<long>? allowedKnowledgeIds, CancellationToken ct = default)
    {
        // 绑定集合为空表示本轮没有任何可检索目标（总闸关闭/未绑定），一律拒绝，不得回退到「仅按用户权限」口径。
        if (userId <= 0 || documentId <= 0 || anchorChunkIds.Count == 0
            || allowedKnowledgeIds is not { Count: > 0 })
        {
            return [];
        }

        var boundIds = allowedKnowledgeIds.Where(id => id > 0).ToHashSet();
        var anchors = anchorChunkIds.Where(id => id > 0).Distinct().Take(50).ToArray();
        if (boundIds.Count == 0 || anchors.Length == 0)
        {
            return [];
        }

        // 先按当轮绑定集合与 ReadBit 可见性裁决库，并确认文档可读，避免越权探测。
        var knowledgeIds = await AllowedKnowledgeIdsAsync(boundIds, ct);
        if (knowledgeIds.Length == 0)
        {
            return [];
        }

        var document = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == documentId && knowledgeIds.Contains(a.KnowledgeId)
                && a.Status == AiKnowledgeDocumentStatus.Ready)
            .FirstAsync(a => new { a.Id, a.KnowledgeId, a.IndexGeneration, a.FileName, a.Code }, ct);
        if (document is null)
        {
            return [];
        }
        var knowledgeName = await fsql.Select<AiKnowledgeBase>()
            .Where(a => a.Id == document.KnowledgeId)
            .FirstAsync(a => a.Name, ct) ?? "";

        var radius = Math.Clamp(numberNeighbors, 0, MaxNeighbors);
        var anchorNos = (await fsql.Select<AiKnowledgeChunk>()
                .Where(c => c.DocumentId == documentId && anchors.Contains(c.Id)
                    && c.IsVisible && c.IndexGeneration == document.IndexGeneration
                    && c.Content != null && c.Content != "")
                .ToListAsync(c => c.ChunkNo, ct))
            .Distinct().OrderBy(n => n).ToArray();
        if (anchorNos.Length == 0)
        {
            return [];
        }

        var windows = MergeIntervals(anchorNos
            .Select(n => (Start: Math.Max(0, n - radius), End: (long)n + radius))
            .Select(w => (w.Start, End: (int)Math.Min(int.MaxValue, w.End)))
            .ToArray());
        var rows = await fsql.Select<AiKnowledgeChunk>()
            .Where(c => c.DocumentId == documentId && c.IsVisible
                && c.IndexGeneration == document.IndexGeneration
                && c.Content != null && c.Content != "")
            .Where(BuildWindowPredicate(windows))
            .OrderBy(c => c.ChunkNo)
            .ToListAsync(c => new
            {
                c.Id,
                c.ChunkNo,
                c.Content,
                c.Heading,
                c.Page,
                c.StartPosition,
                c.EndPosition
            }, ct);
        return rows.Select(row => new AiDocumentChunkReadResult(row.Id, documentId, document.KnowledgeId,
            knowledgeName, row.ChunkNo, document.FileName, document.Code, row.Content, row.Heading,
            row.Page, row.StartPosition, row.EndPosition)).ToArray();
    }

    private static List<(int Start, int End)> MergeIntervals(IReadOnlyList<(int Start, int End)> intervals)
    {
        var merged = new List<(int Start, int End)>();
        foreach (var interval in intervals)
        {
            if (merged.Count > 0 && interval.Start <= merged[^1].End + 1)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, interval.End));
            }
            else
            {
                merged.Add(interval);
            }
        }
        return merged;
    }

    private static System.Linq.Expressions.Expression<Func<AiKnowledgeChunk, bool>> BuildWindowPredicate(
        IReadOnlyList<(int Start, int End)> windows)
    {
        // 合并后的窗口区间互不重叠，用表达式树 OR 组合成单次查询，避免多区间多次往返。
        var parameter = System.Linq.Expressions.Expression.Parameter(typeof(AiKnowledgeChunk), "c");
        var chunkNo = System.Linq.Expressions.Expression.Property(parameter, nameof(AiKnowledgeChunk.ChunkNo));
        System.Linq.Expressions.Expression? body = null;
        foreach (var (start, end) in windows)
        {
            var ge = System.Linq.Expressions.Expression.GreaterThanOrEqual(chunkNo,
                System.Linq.Expressions.Expression.Constant(start));
            var le = System.Linq.Expressions.Expression.LessThanOrEqual(chunkNo,
                System.Linq.Expressions.Expression.Constant(end));
            var range = System.Linq.Expressions.Expression.AndAlso(ge, le);
            body = body is null ? range : System.Linq.Expressions.Expression.OrElse(body, range);
        }
        return System.Linq.Expressions.Expression.Lambda<Func<AiKnowledgeChunk, bool>>(body!, parameter);
    }

    /// <summary>当前用户可见（ReadBit）且仍启用的库标识集合。</summary>
    private async Task<long[]> AllowedKnowledgeIdsAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct)
    {
        var ids = knowledgeIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return (await (await accessGuard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.ReadBit, ct))
            .Where(a => ids.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync(a => a.Id, ct)).ToArray();
    }
}
