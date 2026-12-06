using FreeSql;

using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;

namespace MudAdmin.Modules.DocumentLibrary.ReadModels;

/// <summary>列表与 AI 检索共用的过滤条件（可见性谓词由调用方先应用）。</summary>
internal sealed record DocumentVisibilityFilter(string? Keyword, string? Status, long? CategoryId,
    IReadOnlyList<long>? TagIds);

/// <summary>
/// 文档过滤组合器（唯一实现，docs/PRD/PRD-AI文档工具能力完善-v1.0.md F2）：
/// 分页列表与 AI 检索共用“关键字（名称/编号）+ 状态 + 分类子树 + 标签交集”口径，
/// 不允许再写第二套过滤逻辑，否则两处必然漂移。
/// </summary>
internal static class DocumentVisibilityQuery
{
    public static async Task<ISelect<Document>> ApplyAsync(ISelect<Document> select,
        DocumentVisibilityFilter filter, IFreeSql fsql, IDocumentCategoryRepository categories,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword;
            select = select.Where(a => a.Name.Contains(keyword) || a.Code.Contains(keyword));
        }
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var status = filter.Status;
            select = select.Where(a => a.Status == status);
        }
        if (filter.CategoryId is > 0)
        {
            var all = await categories.ListAsync(ct);
            var ids = DocumentCategoryTree.Descendants(all, filter.CategoryId.Value);
            select = select.Where(a => ids.Contains(a.CategoryId));
        }
        if (filter.TagIds is { Count: > 0 })
        {
            var tagIds = filter.TagIds.Distinct().ToArray();
            var bindings = await fsql.Select<DocumentTagBinding>().Where(a => tagIds.Contains(a.TagId))
                .ToListAsync(ct);
            var ids = bindings.GroupBy(a => a.DocumentId)
                .Where(a => a.Select(b => b.TagId).Distinct().Count() == tagIds.Length)
                .Select(a => a.Key).ToArray();
            select = select.Where(a => ids.Contains(a.Id));
        }
        return select;
    }
}
