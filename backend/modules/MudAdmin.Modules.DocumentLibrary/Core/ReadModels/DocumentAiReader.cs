using FreeSql;

using Mediator;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Modules.DocumentLibrary.ReadModels;

/// <summary>
/// AI 文档只读端口实现（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.2.2）：
/// <b>先做功能权限门</b>，再复用既有读取命令/读模型，最后投影为 AI 瘦 DTO。
/// <para>
/// 放在 ReadModels 而不是 Application：搜索需要 <see cref="ISelect{T}"/>，按 CQRS 约定
/// 查询实现只能在读模型层。读取正文仍走 <c>ReadDocumentContentCommand</c>，
/// 由后者完成 ACL 复核、取文件与 <c>AiRead</c> 访问日志（不写第二套实现，F2）。
/// </para>
/// </summary>
public sealed class DocumentAiReader(
    IMediator mediator,
    IFreeSql fsql,
    ICurrentUser currentUser,
    IClientInfo clientInfo,
    IDocumentAccessChecker accessChecker,
    IDocumentCategoryRepository categories,
    IDocumentTagRepository tags,
    IDocumentTextExtractor extractor) : IAiDocumentReader
{
    /// <summary>文档查看功能权限码（与文档列表页同口径）</summary>
    private const string ListPermission = "document:list";

    /// <summary>文档预览功能权限码（与预览端点同口径）</summary>
    private const string PreviewPermission = "document:document:preview";

    private const string AccessDeniedMessage = "文档不存在或无权访问";

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiDocumentSummary>> SearchAsync(AiDocumentSearchCriteria criteria,
        CancellationToken ct = default)
    {
        var user = RequireUser(ListPermission);
        var limit = Math.Clamp(criteria.Limit, 1, 20);

        long[]? tagIds = null;
        if (criteria.TagNames is { Count: > 0 })
        {
            var ids = new List<long>();
            foreach (var name in criteria.TagNames.Where(name => !string.IsNullOrWhiteSpace(name)).Take(10))
            {
                var tag = await tags.GetByNameAsync(name.Trim(), ct);
                if (tag is { Id: > 0 })
                {
                    ids.Add(tag.Id);
                }
            }
            tagIds = ids.Distinct().ToArray();
            if (tagIds.Length == 0)
            {
                // 标签名全部不存在：结果必为空，直接返回，避免扫描全表
                return [];
            }
        }

        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: ct);
        select = await DocumentVisibilityQuery.ApplyAsync(select,
            new DocumentVisibilityFilter(criteria.Keyword, null, criteria.CategoryId, tagIds), fsql, categories, ct);
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderByDescending(a => a.Id)
            .Take(limit).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var categoryIds = rows.Select(a => a.CategoryId).Distinct().ToArray();
        var categoryRows = await fsql.Select<DocumentCategory>().Where(a => categoryIds.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Name }, ct);
        var categoryMap = categoryRows.ToDictionary(a => a.Id, a => a.Name);
        return rows.Select(document => new AiDocumentSummary(document.Id, document.Code, document.Name,
                document.FileSuffix, document.Status, document.FileSize,
                categoryMap.GetValueOrDefault(document.CategoryId, "未分类"),
                document.UpdateTime ?? document.CreateTime ?? default))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<AiDocumentContent> ReadAsync(AiDocumentReadRequest request, AiDocumentReadLimits limits,
        CancellationToken ct = default)
    {
        RequireUser(PreviewPermission);

        DocumentContentResult? result;
        try
        {
            // 复用既有读取命令：ACL 复核 + 取文件 + 写 AiRead 访问日志（事务语义与预览一致）
            result = await mediator.Send(new ReadDocumentContentCommand(request.DocumentId, false, clientInfo.Ip,
                clientInfo.UserAgent, false, "AiRead"), ct);
        }
        catch (NotPermissionException)
        {
            throw new NotPermissionException(AccessDeniedMessage);
        }
        catch (ServiceException ex) when (ex.Message.Contains("文档不存在", StringComparison.Ordinal))
        {
            throw new NotPermissionException(AccessDeniedMessage);
        }

        if (result is null)
        {
            throw new NotPermissionException(AccessDeniedMessage);
        }

        var document = result.Document;
        var file = result.File;
        if (limits.MaxBytes > 0 && file.Size > limits.MaxBytes)
        {
            file.Content?.Dispose();
            throw new ServiceException(
                $"文档超过 AI 读取上限（{Math.Max(1, limits.MaxBytes / (1024 * 1024))}MB），建议导入知识库后问答");
        }

        byte[] bytes;
        var stream = file.Content ?? throw new ServiceException("文件内容不存在");
        await using (stream)
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        var text = await extractor.ExtractAsync(bytes, document.GetDownloadFileName(),
            new DocumentExtractionLimits(limits.MaxParseChars, limits.MaxPdfPages, limits.MaxBytes,
                MaxOcrPages: limits.MaxOcrPages,
                OcrBudgetSeconds: limits.OcrBudgetSeconds), ct);
        if (!text.Success)
        {
            throw new ServiceException(text.Error!);
        }

        var total = text.Text.Length;
        var offset = Math.Clamp(request.Offset, 0, total);
        var maxChars = Math.Clamp(request.MaxChars, 1, Math.Max(1, limits.MaxParseChars));
        var take = Math.Min(maxChars, total - offset);
        var slice = text.Text.Substring(offset, take);
        var hasMore = offset + take < total;
        var hint = hasMore ? $"全文尚未读取完，可继续读取 offset={offset + take}" : null;
        if (text.Note is not null)
        {
            hint = hint is null ? text.Note : $"{hint}；{text.Note}";
        }

        var category = await categories.GetAsync(document.CategoryId, ct);
        return new AiDocumentContent(document.Id, document.Code, document.Name, document.FileSuffix,
            document.Status, category?.Name ?? "未分类", total, offset, take, hasMore, text.Truncated,
            text.OcrApplied, hasMore ? offset + take : null, slice, hint);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiDocumentCategory>> ListCategoriesAsync(CancellationToken ct = default)
    {
        RequireUser(ListPermission);
        var rows = await categories.ListAsync(ct);
        return rows.Select(category => new AiDocumentCategory(category.Id, category.ParentId, category.Name))
            .ToList();
    }

    /// <summary>
    /// 功能权限门（必须先于 ACL）：<c>document:list</c> / <c>document:document:preview</c>，
    /// 超管 <c>*:*:*</c> 由 <see cref="PermissionChecker"/> 统一放行。
    /// </summary>
    private LoginUser RequireUser(string permission)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        if (!PermissionChecker.HasAnyPermission(user.MenuPermission, [permission]))
        {
            throw new NotPermissionException(AccessDeniedMessage);
        }
        return user;
    }
}
