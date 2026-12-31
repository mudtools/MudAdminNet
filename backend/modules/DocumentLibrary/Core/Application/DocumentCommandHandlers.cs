using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.DocumentLibrary.Application;

public sealed class UploadDocumentCommandHandler(
    IDocumentFileStore fileStore,
    IDocumentRepository repository,
    IDocumentCategoryRepository categories,
    IDocumentTagRepository tags,
    ICurrentUser currentUser,
    IBillCodeGenerator codeGenerator,
    IOptions<DocumentLibraryOptions> options,
    TimeProvider timeProvider) : ICommandHandler<UploadDocumentCommand, long>
{
    public async ValueTask<long> Handle(UploadDocumentCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        if (command.Length <= 0 || command.Length > options.Value.MaxUploadBytes)
        {
            throw new ServiceException("上传文件为空或超过大小上限");
        }
        var (suffix, contentType) = DocumentUploadPolicy.Resolve(command.FileName, command.ContentType,
            options.Value.AllowedExtensions);
        await DocumentCommandGuard.EnsureCategoryAsync(categories, command.CategoryId, cancellationToken);
        await DocumentCommandGuard.EnsureTagsAsync(tags, command.TagIds, cancellationToken);

        var stored = await fileStore.WriteAsync(command.FileName, contentType, command.Length, command.Content,
            cancellationToken);
        command.SetCompensation(() => fileStore.DeleteAsync(stored.OssId, CancellationToken.None));
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var documentName = string.IsNullOrWhiteSpace(command.Name)
            ? Path.GetFileName(command.FileName)
            : command.Name.Trim();
        var code = (await codeGenerator.NextAsync(new BillCodeRequest(SystemBillRuleCodes.Document),
            cancellationToken)).Code;
        var document = Document.Create(documentName, code,
            command.CategoryId, stored.OssId, suffix, contentType, stored.Size, user.UserId!.Value,
            user.DeptId, now);
        await repository.AddAsync(document, cancellationToken);
        await repository.ReplaceTagsAsync(document.Id, command.TagIds, cancellationToken);
        return document.Id;
    }
}

public sealed class GenerateDocumentCommandHandler(
    IDocumentDocxGenerator docxGenerator,
    IExcelExporter excelExporter,
    IDocumentFileStore fileStore,
    IDocumentRepository repository,
    IDocumentCategoryRepository categories,
    IDocumentTagRepository tags,
    ICurrentUser currentUser,
    IBillCodeGenerator codeGenerator,
    IOptions<DocumentLibraryOptions> options,
    TimeProvider timeProvider) : ICommandHandler<GenerateDocumentCommand, long>
{
    /// <summary>xlsx 单表行数上限（与 <c>ExcelOptions.MaxExportRows</c> 的默认量级一致）</summary>
    private const int MaxSheetRows = 10_000;

    public async ValueTask<long> Handle(GenerateDocumentCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var body = command.Body;
        var format = (body.Format ?? string.Empty).Trim().ToLowerInvariant();
        if (format is not ("docx" or "xlsx"))
        {
            throw new ServiceException("仅支持生成 docx 或 xlsx 文档");
        }
        var title = (body.Title ?? string.Empty).Trim();
        if (title.Length == 0)
        {
            throw new ServiceException("文档标题不能为空");
        }

        // 分类兜底：请求分类缺失或已删除时回退到“未分类”/首个分类，仍无分类则给出可读错误
        var categoryId = await ResolveCategoryAsync(categories, body.CategoryId, cancellationToken);
        await DocumentCommandGuard.EnsureTagsAsync(tags, body.TagIds, cancellationToken);

        var generated = format == "docx"
            ? docxGenerator.Generate(new DocumentDocxRequest(title, body.Markdown))
            : new DocumentGenerateResult(await ExportExcelAsync(excelExporter, body, title, cancellationToken),
                $"{title}.xlsx",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

        if (generated.Content.Length == 0)
        {
            throw new ServiceException("生成内容为空，请补充内容后重试");
        }
        if (generated.Content.Length > options.Value.MaxUploadBytes)
        {
            throw new ServiceException("生成文档超过上传大小上限");
        }
        var (suffix, contentType) = DocumentUploadPolicy.Resolve(generated.FileName, generated.ContentType,
            options.Value.AllowedExtensions);

        var stored = await fileStore.WriteAsync(generated.FileName, contentType, generated.Content.Length,
            new MemoryStream(generated.Content), cancellationToken);
        command.SetCompensation(() => fileStore.DeleteAsync(stored.OssId, CancellationToken.None));

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var code = (await codeGenerator.NextAsync(new BillCodeRequest(SystemBillRuleCodes.Document),
            cancellationToken)).Code;
        var document = Document.Create(title, code, categoryId, stored.OssId, suffix,
            contentType, stored.Size, user.UserId!.Value, user.DeptId, now);
        await repository.AddAsync(document, cancellationToken);
        await repository.ReplaceTagsAsync(document.Id, body.TagIds, cancellationToken);
        return document.Id;
    }

    /// <summary>xlsx 复用既有导出端口（多工作表），不写第二套 NPOI 实现。</summary>
    private static Task<byte[]> ExportExcelAsync(IExcelExporter exporter, DocumentGenerateBo body, string title,
        CancellationToken ct)
    {
        var sheets = body.Tables
            .Where(table => table.Headers.Count > 0)
            .Select(table => (
                SheetName: string.IsNullOrWhiteSpace(table.SheetName) ? title : table.SheetName.Trim(),
                Headers: table.Headers,
                Rows: (IReadOnlyList<IReadOnlyList<object?>>)table.Rows
                    .Take(MaxSheetRows)
                    .Select(row => (IReadOnlyList<object?>)row.Cast<object?>().ToList())
                    .ToList()))
            .ToList();
        if (sheets.Count == 0)
        {
            throw new ServiceException("生成 xlsx 需要至少一个带表头的表格");
        }
        return exporter.ExportSheetsAsync(sheets, title, ct);
    }

    /// <summary>分类兜底：优先“未分类”，否则取排序最靠前的分类；完全没有分类时报可读错误。</summary>
    private static async Task<long> ResolveCategoryAsync(IDocumentCategoryRepository categories, long requested,
        CancellationToken ct)
    {
        var all = await categories.ListAsync(ct);
        if (all.Count == 0)
        {
            throw new ServiceException("尚未配置文档分类，无法生成文档");
        }
        if (requested > 0 && all.Any(category => category.Id == requested))
        {
            return requested;
        }
        var fallback = all.FirstOrDefault(category => category.Name is "未分类" or "默认分类")
                       ?? all.OrderBy(category => category.Sort).ThenBy(category => category.Id).First();
        return fallback.Id;
    }
}

public sealed class UpdateDocumentCommandHandler(
    IDocumentRepository repository,
    IDocumentCategoryRepository categories,
    IDocumentTagRepository tags,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<UpdateDocumentCommand, long>
{
    public async ValueTask<long> Handle(UpdateDocumentCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var document = await repository.GetAsync(command.Body.Id, cancellationToken)
                     ?? throw new ServiceException("文档不存在");
        await accessChecker.CheckAsync(user, document.Id, DocumentActions.Edit, ct: cancellationToken);
        document.MarkExpectedVersion(command.Body.Version);
        await DocumentCommandGuard.EnsureCategoryAsync(categories, command.Body.CategoryId, cancellationToken);
        await DocumentCommandGuard.EnsureTagsAsync(tags, command.Body.TagIds, cancellationToken);
        document.UpdateMetadata(command.Body.Name, command.Body.CategoryId);
        if (!await repository.UpdateAsync(document, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        await repository.ReplaceTagsAsync(document.Id, command.Body.TagIds, cancellationToken);
        return document.Id;
    }
}

public sealed class PublishDocumentCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<PublishDocumentCommand, long>
{
    public async ValueTask<long> Handle(PublishDocumentCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var document = await repository.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("文档不存在");
        await accessChecker.CheckAsync(user, document.Id, DocumentActions.Publish, ct: cancellationToken);
        document.MarkExpectedVersion(command.Version);
        document.Publish();
        if (!await repository.UpdateAsync(document, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return document.Id;
    }
}

public sealed class ArchiveDocumentCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentShareRepository shares,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<ArchiveDocumentCommand, long>
{
    public async ValueTask<long> Handle(ArchiveDocumentCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var document = await repository.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("文档不存在");
        await accessChecker.CheckAsync(user, document.Id, DocumentActions.Archive, ct: cancellationToken);
        document.MarkExpectedVersion(command.Version);
        document.Archive();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (!await repository.UpdateAsync(document, now, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        // 归档即下线：同时取消全部有效分享，避免外链继续解析未发布内容。
        await shares.CancelActiveByDocumentAsync(document.Id, user.UserId!.Value, now, cancellationToken);
        return document.Id;
    }
}

public sealed class MoveDocumentsCommandHandler(
    IDocumentRepository repository,
    IDocumentCategoryRepository categories,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<MoveDocumentsCommand, int>
{
    public async ValueTask<int> Handle(MoveDocumentsCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        await DocumentCommandGuard.EnsureCategoryAsync(categories, command.Body.CategoryId, cancellationToken);
        var count = 0;
        foreach (var id in command.Body.Ids.Distinct())
        {
            var document = await repository.GetAsync(id, cancellationToken)
                         ?? throw new ServiceException("文档不存在");
            await accessChecker.CheckAsync(user, id, DocumentActions.Edit, ct: cancellationToken);
            document.UpdateMetadata(document.Name, command.Body.CategoryId);
            if (!await repository.UpdateAsync(document, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
            count++;
        }
        return count;
    }
}

public sealed class DeleteDocumentsCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentShareRepository shares,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<DeleteDocumentsCommand, int>
{
    public async ValueTask<int> Handle(DeleteDocumentsCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var count = 0;
        foreach (var id in command.Body.Ids.Distinct())
        {
            var document = await repository.GetAsync(id, cancellationToken)
                         ?? throw new ServiceException("文档不存在");
            await accessChecker.CheckAsync(user, id, DocumentActions.Delete, ct: cancellationToken);
            document.SoftDelete(user.UserId!.Value, now);
            if (!await repository.UpdateAsync(document, now, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
            await shares.CancelActiveByDocumentAsync(document.Id, user.UserId!.Value, now, cancellationToken);
            count++;
        }
        return count;
    }
}

public sealed class RestoreDocumentsCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<RestoreDocumentsCommand, int>
{
    public async ValueTask<int> Handle(RestoreDocumentsCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var count = 0;
        foreach (var id in command.Body.Ids.Distinct())
        {
            var document = await repository.GetAsync(id, true, cancellationToken)
                         ?? throw new ServiceException("文档不存在");
            await accessChecker.CheckAsync(user, id, DocumentActions.View, true, cancellationToken);
            document.Restore();
            if (!await repository.UpdateAsync(document, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
            count++;
        }
        return count;
    }
}

public sealed class PurgeDocumentsCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeReferenceReader knowledgeReferences,
    IResourceGrantService grants,
    ICurrentUser currentUser) : ICommandHandler<PurgeDocumentsCommand, int>
{
    public async ValueTask<int> Handle(PurgeDocumentsCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var count = 0;
        foreach (var id in command.Body.Ids.Distinct())
        {
            var document = await repository.GetForUpdateAsync(id, true, cancellationToken)
                         ?? throw new ServiceException("文档不存在");
            await accessChecker.CheckAsync(user, id, DocumentActions.Delete, true, cancellationToken);
            if (await knowledgeReferences.HasReferenceAsync(id, cancellationToken))
            {
                throw new ServiceException(
                    ErrorCodes.DocumentKnowledgeReference,
                    "文档仍被知识库引用，请先移除知识库导入");
            }
            if (!await repository.PurgeAsync(document, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
            await grants.DeleteAsync(DocumentResourceAccess.ResourceType, [id], cancellationToken);
            count++;
        }
        return count;
    }
}

public sealed class ClearRecycleBinCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeReferenceReader knowledgeReferences,
    IResourceGrantService grants,
    ICurrentUser currentUser) : ICommandHandler<ClearRecycleBinCommand, int>
{
    public async ValueTask<int> Handle(ClearRecycleBinCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var ids = await repository.ListDeletedIdsAsync(int.MaxValue, cancellationToken);
        var purged = 0;
        foreach (var id in ids)
        {
            var document = await repository.GetForUpdateAsync(id, true, cancellationToken);
            if (document is null)
            {
                continue;
            }
            try
            {
                await accessChecker.CheckAsync(user, id, DocumentActions.Delete, true, cancellationToken);
            }
            catch (NotPermissionException)
            {
                // 清空是“清理我能管理的那部分”，无权的文档跳过而不是整批失败。
                continue;
            }
            // 被知识库引用的文档保留在回收站，由用户先移除引用后单独彻底删除。
            if (await knowledgeReferences.HasReferenceAsync(id, cancellationToken))
            {
                continue;
            }
            if (await repository.PurgeAsync(document, cancellationToken))
            {
                await grants.DeleteAsync(DocumentResourceAccess.ResourceType, [id], cancellationToken);
                purged++;
            }
        }
        return purged;
    }
}

public sealed class PurgeExpiredDocumentsCommandHandler(
    IDocumentRepository repository,
    IDocumentKnowledgeReferenceReader knowledgeReferences,
    IResourceGrantService grants,
    IOptions<RetentionOptions> retention,
    TimeProvider timeProvider) : ICommandHandler<PurgeExpiredDocumentsCommand, int>
{
    public async ValueTask<int> Handle(PurgeExpiredDocumentsCommand command, CancellationToken cancellationToken)
    {
        if (retention.Value.DocumentRecycleDays <= 0)
        {
            return 0;
        }
        var before = timeProvider.GetUtcNow().UtcDateTime.AddDays(-retention.Value.DocumentRecycleDays);
        var ids = await repository.ListExpiredDeletedIdsAsync(before, command.BatchSize, cancellationToken);
        var purged = 0;
        foreach (var id in ids)
        {
            var document = await repository.GetForUpdateAsync(id, true, cancellationToken);
            if (document is null || await knowledgeReferences.HasReferenceAsync(id, cancellationToken))
            {
                continue;
            }
            if (await repository.PurgeAsync(document, cancellationToken))
            {
                await grants.DeleteAsync(DocumentResourceAccess.ResourceType, [id], cancellationToken);
                purged++;
            }
        }
        return purged;
    }
}

public sealed class CreateDocumentCategoryCommandHandler(
    IDocumentCategoryRepository repository,
    TimeProvider timeProvider) : ICommandHandler<CreateDocumentCategoryCommand, long>
{
    public async ValueTask<long> Handle(CreateDocumentCategoryCommand command, CancellationToken cancellationToken)
    {
        var all = await repository.ListAsync(cancellationToken);
        DocumentCategory.ValidatePlacement(0, command.Body.ParentId, all);
        DocumentCommandGuard.EnsureUniqueCategoryName(all, 0, command.Body.ParentId, command.Body.Name);
        DocumentCommandGuard.EnsureUniqueCategoryCode(all, 0, command.Body.Code);
        var category = DocumentCategory.Create(command.Body.ParentId, command.Body.Name, command.Body.Code,
            command.Body.Color, command.Body.Icon, command.Body.Sort, command.Body.Description,
            timeProvider.GetUtcNow().UtcDateTime);
        await repository.AddAsync(category, cancellationToken);
        return category.Id;
    }
}

public sealed class UpdateDocumentCategoryCommandHandler(
    IDocumentCategoryRepository repository,
    TimeProvider timeProvider) : ICommandHandler<UpdateDocumentCategoryCommand, long>
{
    public async ValueTask<long> Handle(UpdateDocumentCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = await repository.GetAsync(command.Body.Id, cancellationToken)
                      ?? throw new ServiceException("分类不存在");
        category.MarkExpectedVersion(command.Body.Version);
        var all = await repository.ListAsync(cancellationToken);
        DocumentCommandGuard.EnsureUniqueCategoryCode(all, category.Id, command.Body.Code);
        DocumentCommandGuard.EnsureUniqueCategoryName(all, category.Id, command.Body.ParentId,
            command.Body.Name);
        category.Update(command.Body.Name, command.Body.Code, command.Body.Color, command.Body.Icon,
            command.Body.Sort, command.Body.Description, command.Body.ParentId, all);
        if (!await repository.UpdateAsync(category, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return category.Id;
    }
}

public sealed class DeleteDocumentCategoryCommandHandler(
    IDocumentCategoryRepository repository) : ICommandHandler<DeleteDocumentCategoryCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteDocumentCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = await repository.GetAsync(command.Id, cancellationToken)
                      ?? throw new ServiceException("分类不存在");
        category.EnsureMutable();
        if (await repository.HasChildrenAsync(category.Id, cancellationToken)
            || await repository.HasDocumentsAsync(category.Id, cancellationToken))
        {
            throw new ServiceException("分类存在子分类或文档，不能删除");
        }
        return await repository.DeleteAsync(category, cancellationToken);
    }
}

public sealed class CreateDocumentTagCommandHandler(
    IDocumentTagRepository repository) : ICommandHandler<CreateDocumentTagCommand, long>
{
    public async ValueTask<long> Handle(CreateDocumentTagCommand command, CancellationToken cancellationToken)
    {
        var tag = DocumentTag.Create(command.Body.Name, command.Body.Color);
        if (await repository.GetByNameAsync(tag.Name, cancellationToken) is not null)
        {
            throw new ServiceException("标签名称已存在");
        }
        await repository.AddAsync(tag, cancellationToken);
        return tag.Id;
    }
}

public sealed class UpdateDocumentTagCommandHandler(
    IDocumentTagRepository repository,
    TimeProvider timeProvider) : ICommandHandler<UpdateDocumentTagCommand, long>
{
    public async ValueTask<long> Handle(UpdateDocumentTagCommand command, CancellationToken cancellationToken)
    {
        var tag = await repository.GetAsync(command.Body.Id, cancellationToken)
                  ?? throw new ServiceException("标签不存在");
        tag.Update(command.Body.Name, command.Body.Color);
        var duplicate = await repository.GetByNameAsync(tag.Name, cancellationToken);
        if (duplicate is not null && duplicate.Id != tag.Id)
        {
            throw new ServiceException("标签名称已存在");
        }
        if (!await repository.UpdateAsync(tag, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return tag.Id;
    }
}

public sealed class DeleteDocumentTagCommandHandler(
    IDocumentTagRepository repository) : ICommandHandler<DeleteDocumentTagCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteDocumentTagCommand command, CancellationToken cancellationToken)
    {
        var tag = await repository.GetAsync(command.Id, cancellationToken)
                  ?? throw new ServiceException("标签不存在");
        if (await repository.HasBindingsAsync(tag.Id, cancellationToken))
        {
            throw new ServiceException("标签仍被文档引用，不能删除");
        }
        return await repository.DeleteAsync(tag, cancellationToken);
    }
}

public sealed class SaveDocumentGrantsCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IResourceGrantService grants,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<SaveDocumentGrantsCommand, int>
{
    public async ValueTask<int> Handle(SaveDocumentGrantsCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        // 锁住文档行：授权全量替换与文档版本校验在同一事务内完成。
        var document = await repository.GetForUpdateAsync(command.DocumentId, ct: cancellationToken)
                     ?? throw new ServiceException("文档不存在");
        await accessChecker.EnsureAclManagerAsync(user, document, cancellationToken);
        if (command.Body.Version != document.Version)
        {
            throw new ConcurrencyConflictException();
        }
        var items = command.Body.Items
            .Select(a => new ResourceGrantItem(a.SubjectType, a.SubjectId, a.Actions))
            .ToArray();
        await grants.ReplaceAsync(DocumentResourceAccess.ResourceType, document.Id, items, cancellationToken);
        // 授权变更必须递增文档版本，形成真实 CAS：并发保存的第二个会话会因版本落后而失败。
        if (!await repository.UpdateAsync(document, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return document.Version ?? 1;
    }
}

public sealed class CreateDocumentShareCommandHandler(
    IDocumentShareRepository shares,
    IDocumentRepository documents,
    IDocumentAccessChecker accessChecker,
    IPasswordVerifier passwordVerifier,
    ICurrentUser currentUser,
    IOptions<DocumentLibraryOptions> options,
    TimeProvider timeProvider) : ICommandHandler<CreateDocumentShareCommand, DocumentShareCreatedVo>
{
    public async ValueTask<DocumentShareCreatedVo> Handle(CreateDocumentShareCommand command,
        CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var document = await documents.GetAsync(command.Body.DocumentId, cancellationToken)
                     ?? throw new ServiceException("文档不存在");
        if (document.Status != DocumentStatuses.Published)
        {
            throw new ServiceException("只有已发布文档可以分享");
        }
        await accessChecker.CheckAsync(user, document.Id, DocumentActions.Share, ct: cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var maxExpireTime = now.AddDays(Math.Max(1, options.Value.ShareMaxExpireDays));
        var expireTime = command.Body.ExpireTime is { } explicitTime
            ? DocumentCommandGuard.AsUtc(explicitTime)
            : now.AddDays(command.Body.ExpireDays is > 0
                ? command.Body.ExpireDays.Value
                : options.Value.ShareDefaultExpireDays);
        if (expireTime <= now || expireTime > maxExpireTime)
        {
            throw new ServiceException($"分享有效期必须在 1 到 {options.Value.ShareMaxExpireDays} 天之间");
        }
        var passwordHash = string.IsNullOrWhiteSpace(command.Body.Password)
            ? null
            : passwordVerifier.Hash(command.Body.Password);
        var share = DocumentShare.Create(document.Id, passwordHash, expireTime, command.Body.MaxVisit, now);
        await shares.AddAsync(share, cancellationToken);
        return new DocumentShareCreatedVo { Id = share.Id, ShareCode = share.ShareCode };
    }
}

public sealed class RenewDocumentShareCommandHandler(
    IDocumentShareRepository shares,
    IDocumentRepository documents,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    IOptions<DocumentLibraryOptions> options,
    TimeProvider timeProvider) : ICommandHandler<RenewDocumentShareCommand, DocumentShareCreatedVo>
{
    public async ValueTask<DocumentShareCreatedVo> Handle(RenewDocumentShareCommand command,
        CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var share = await shares.GetAsync(command.Id, cancellationToken)
                   ?? throw new ServiceException("分享不存在");
        var document = await documents.GetAsync(share.DocumentId, cancellationToken)
                       ?? throw new ServiceException("文档不存在");
        await accessChecker.CheckAsync(user, document.Id, DocumentActions.Share, ct: cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var maxExpireTime = now.AddDays(Math.Max(1, options.Value.ShareMaxExpireDays));
        var expireTime = command.Body.ExpireTime is { } explicitTime
            ? DocumentCommandGuard.AsUtc(explicitTime)
            : now.AddDays(command.Body.ExpireDays is > 0
                ? command.Body.ExpireDays.Value
                : options.Value.ShareDefaultExpireDays);
        if (expireTime <= now || expireTime > maxExpireTime)
        {
            throw new ServiceException($"分享有效期必须在 1 到 {options.Value.ShareMaxExpireDays} 天之间");
        }
        share.MarkExpectedVersion(command.Body.Version);
        share.Renew(expireTime, command.Body.MaxVisit, command.Body.RegenerateCode, now);
        if (!await shares.UpdateAsync(share, now, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return new DocumentShareCreatedVo { Id = share.Id, ShareCode = share.ShareCode };
    }
}

public sealed class AddDocumentFavoriteCommandHandler(
    IDocumentFavoriteRepository favorites,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<AddDocumentFavoriteCommand, bool>
{
    public async ValueTask<bool> Handle(AddDocumentFavoriteCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        // 文档存在性与可见性由 CheckAsync 统一裁决：不可见文档视为不存在，不泄露 IDOR。
        await accessChecker.CheckAsync(user, command.DocumentId, DocumentActions.View, ct: cancellationToken);
        return await favorites.AddAsync(command.DocumentId, user.UserId!.Value,
            timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
    }
}

public sealed class RemoveDocumentFavoriteCommandHandler(
    IDocumentFavoriteRepository favorites,
    ICurrentUser currentUser) : ICommandHandler<RemoveDocumentFavoriteCommand, bool>
{
    public async ValueTask<bool> Handle(RemoveDocumentFavoriteCommand command,
        CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        return await favorites.RemoveAsync(command.DocumentId, user.UserId!.Value, cancellationToken);
    }
}

public sealed class CancelDocumentShareCommandHandler(
    IDocumentShareRepository shares,
    IDocumentRepository documents,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<CancelDocumentShareCommand, bool>
{
    public async ValueTask<bool> Handle(CancelDocumentShareCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var share = await shares.GetAsync(command.Id, cancellationToken)
                   ?? throw new ServiceException("分享不存在");
        var document = await documents.GetAsync(share.DocumentId, cancellationToken)
                       ?? throw new ServiceException("文档不存在");
        await accessChecker.CheckAsync(user, document.Id, DocumentActions.Share, ct: cancellationToken);
        share.MarkExpectedVersion(command.Version);
        share.Cancel(user.UserId!.Value, timeProvider.GetUtcNow().UtcDateTime);
        return await shares.UpdateAsync(share, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
    }
}

public sealed class DeleteDocumentShareCommandHandler(
    IDocumentShareRepository shares,
    IDocumentRepository documents,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser) : ICommandHandler<DeleteDocumentShareCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteDocumentShareCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var share = await shares.GetAsync(command.Id, cancellationToken)
                   ?? throw new ServiceException("分享不存在");
        var document = await documents.GetAsync(share.DocumentId, cancellationToken)
                       ?? throw new ServiceException("文档不存在");
        await accessChecker.CheckAsync(user, document.Id, DocumentActions.Share, ct: cancellationToken);
        return await shares.DeleteAsync(command.Id, cancellationToken);
    }
}

public sealed class ReadDocumentContentCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentAccessLogRepository logs,
    IDocumentFileStore fileStore,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<ReadDocumentContentCommand, DocumentContentResult?>
{
    public async ValueTask<DocumentContentResult?> Handle(ReadDocumentContentCommand command,
        CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var action = command.Download ? DocumentActions.Download : DocumentActions.View;
        await accessChecker.CheckAsync(user, command.DocumentId, action, command.IncludeDeleted,
            ct: cancellationToken);
        var document = await repository.GetAsync(command.DocumentId, command.IncludeDeleted,
                         ct: cancellationToken)
                     ?? throw new ServiceException("文档不存在");
        var file = await fileStore.ReadAsync(document.OssId, cancellationToken)
                   ?? throw new ServiceException("文件不存在或已被删除");
        // 审计动作：AI 读取传 AiRead，其余按预览/下载推导（同一个 Handler，不写第二套 ACL/日志）
        var auditAction = string.IsNullOrWhiteSpace(command.AuditAction)
            ? command.Download ? "Download" : "Preview"
            : command.AuditAction.Trim();
        try
        {
            await logs.AddAsync(DocumentAccessLog.Create(document.Id, null, user.UserId,
                auditAction, command.Ip, command.UserAgent,
                timeProvider.GetUtcNow().UtcDateTime), cancellationToken);
            var stored = file with
            {
                FileName = document.GetDownloadFileName(),
                ContentType = document.ContentType
            };
            return new DocumentContentResult(stored, document);
        }
        catch
        {
            file.Content?.Dispose();
            throw;
        }
    }
}

public sealed class ReadDocumentShareContentCommandHandler(
    IDocumentShareRepository shares,
    IDocumentRepository documents,
    IDocumentAccessLogRepository logs,
    IDocumentFileStore fileStore,
    IPasswordVerifier passwordVerifier,
    TimeProvider timeProvider) : ICommandHandler<ReadDocumentShareContentCommand, DocumentStoredFile?>
{
    public async ValueTask<DocumentStoredFile?> Handle(ReadDocumentShareContentCommand command,
        CancellationToken cancellationToken)
    {
        var share = await shares.GetByCodeAsync(command.Body.Code, cancellationToken)
                   ?? throw new ServiceException("分享不存在");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        share.EnsureAccessible(now);
        if (share.PasswordHash is not null
            && (string.IsNullOrEmpty(command.Body.Password)
                || !passwordVerifier.Verify(share.PasswordHash, command.Body.Password)))
        {
            throw new ServiceException("提取码错误");
        }
        var document = await documents.GetAsync(share.DocumentId, cancellationToken)
                       ?? throw new ServiceException("文档已下线或不可分享");
        if (document.Status != DocumentStatuses.Published)
        {
            throw new ServiceException("文档已下线或不可分享");
        }
        var file = await fileStore.ReadAsync(document.OssId, cancellationToken)
                   ?? throw new ServiceException("文件不存在或已被删除");
        try
        {
            if (!await shares.TryIncrementVisitAsync(share.Id, now, cancellationToken))
            {
                throw new ServiceException("分享已过期、取消或达到访问上限");
            }
            await logs.AddAsync(DocumentAccessLog.Create(document.Id, share.Id, null,
                command.Body.Download ? "ShareDownload" : "SharePreview", command.Ip, command.UserAgent, now),
                cancellationToken);
            return file with
            {
                FileName = document.GetDownloadFileName(),
                ContentType = document.ContentType
            };
        }
        catch
        {
            file.Content?.Dispose();
            throw;
        }
    }
}

public sealed class ReadDocumentBatchCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentAccessLogRepository logs,
    IDocumentFileStore fileStore,
    ICurrentUser currentUser,
    IOptions<DocumentLibraryOptions> options,
    TimeProvider timeProvider) : ICommandHandler<ReadDocumentBatchCommand, IReadOnlyList<DocumentStoredFile>>
{
    public async ValueTask<IReadOnlyList<DocumentStoredFile>> Handle(ReadDocumentBatchCommand command,
        CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var ids = command.DocumentIds.Distinct().ToArray();
        var maxCount = Math.Max(1, options.Value.BatchOperationMaxCount);
        if (ids.Length is 0 || ids.Length > maxCount)
        {
            throw new ServiceException($"批量下载数量必须在 1 到 {maxCount} 之间");
        }
        var maxTotalBytes = options.Value.BatchDownloadMaxBytes;
        var files = new List<DocumentStoredFile>(ids.Length);
        long totalSize = 0;
        try
        {
            foreach (var id in ids)
            {
                await accessChecker.CheckAsync(user, id, DocumentActions.Download, ct: cancellationToken);
                var document = await repository.GetAsync(id, cancellationToken)
                             ?? throw new ServiceException("文档不存在");
                totalSize += document.FileSize;
                if (maxTotalBytes > 0 && totalSize > maxTotalBytes)
                {
                    throw new ServiceException("批量下载总大小超过限制");
                }
                var file = await fileStore.ReadAsync(document.OssId, cancellationToken)
                           ?? throw new ServiceException("文件不存在或已被删除");
                try
                {
                    await logs.AddAsync(DocumentAccessLog.Create(id, null, user.UserId, "Download",
                        command.Ip, command.UserAgent, timeProvider.GetUtcNow().UtcDateTime), cancellationToken);
                    files.Add(file with
                    {
                        FileName = document.GetDownloadFileName(),
                        ContentType = document.ContentType
                    });
                }
                catch
                {
                    file.Content?.Dispose();
                    throw;
                }
            }
            return files;
        }
        catch
        {
            foreach (var file in files)
            {
                file.Content?.Dispose();
            }
            throw;
        }
    }
}

/// <summary>
/// 文档中心与知识库两侧共用的唯一导入写入口：
/// 目标库校验一次 → 按（文档, 库）对判重 → 升序加锁逐篇改写聚合 → 事件随事务入发件箱。
/// </summary>
public sealed class ImportDocumentsToKnowledgeCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeImportAuthorizer knowledgeImportAuthorizer,
    IDocumentKnowledgeImportReader importReader,
    IDocumentTextExtractor textExtractor,
    IOptions<AiRagOptions> ragOptions,
    ICurrentUser currentUser)
    : ICommandHandler<ImportDocumentsToKnowledgeCommand, DocumentBatchKnowledgeImportVo>
{
    public async ValueTask<DocumentBatchKnowledgeImportVo> Handle(ImportDocumentsToKnowledgeCommand command,
        CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        var knowledgeIds = command.Body.KnowledgeIds.Distinct().ToArray();
        // 升序加锁：与"批量删除/移动"并发时不形成逆序等待环。
        var documentIds = command.Body.DocumentIds.Distinct().OrderBy(a => a).ToArray();
        // 与 Validator 同源的上限常量；直接调用处理器（不经管道）时同样受约束。
        if (documentIds.Length is 0 or > DocumentKnowledgeImportLimits.MaxDocuments
            || knowledgeIds.Length is 0 or > DocumentKnowledgeImportLimits.MaxKnowledgeLibraries)
        {
            throw new ServiceException(
                $"单次最多导入 {DocumentKnowledgeImportLimits.MaxDocuments} 篇文档到 " +
                $"{DocumentKnowledgeImportLimits.MaxKnowledgeLibraries} 个知识库");
        }

        // 目标库只校验一次：与文档数量无关。启停也在这里裁决（停用库直接拒绝）。
        await knowledgeImportAuthorizer.EnsureCanImportAsync(knowledgeIds, cancellationToken);

        // 判重按（文档, 库）对：只对缺少的组合发事件，已在全部目标库的整篇跳过。
        var importedPairs = (await importReader.GetByDocumentIdsAsync(documentIds, cancellationToken))
            .Where(a => knowledgeIds.Contains(a.KnowledgeId))
            .GroupBy(a => a.DocumentId)
            .ToDictionary(group => group.Key, group => group.Select(a => a.KnowledgeId).ToHashSet());

        var submitted = new List<long>(documentIds.Length);
        var duplicated = new List<long>();
        foreach (var documentId in documentIds)
        {
            var missing = importedPairs.TryGetValue(documentId, out var existing)
                ? knowledgeIds.Where(knowledgeId => !existing.Contains(knowledgeId)).ToArray()
                : knowledgeIds;
            if (missing.Length == 0)
            {
                duplicated.Add(documentId);
                continue;
            }

            // 与彻底删除共用文档行锁：先导入则删除被引用检查拒绝，先删除则此处取不到文档。
            var document = await repository.GetForUpdateAsync(documentId, ct: cancellationToken)
                           ?? throw new ServiceException("文档不存在");
            await accessChecker.CheckAsync(user, documentId, DocumentActions.Edit, ct: cancellationToken);
            EnsureImportableToKnowledge(document, textExtractor, ragOptions.Value);
            document.RequestKnowledgeImport(missing, user.UserId!.Value);
            AggregateEvents.MarkSaved(document);
            submitted.Add(documentId);
        }

        return new DocumentBatchKnowledgeImportVo
        {
            SubmittedDocumentIds = submitted,
            DuplicatedDocumentIds = duplicated
        };
    }

    /// <summary>
    /// 导入前复用知识库上传侧的格式与大小校验：文档中心白名单更宽（含音视频等），
    /// 不拦截会把永不解析成功的行送进索引队列。
    /// </summary>
    private static void EnsureImportableToKnowledge(Document document, IDocumentTextExtractor textExtractor,
        AiRagOptions limits)
    {
        var extension = Path.GetExtension(document.GetDownloadFileName());
        if (document.FileSize <= 0 || document.FileSize > limits.MaxDocumentBytes)
        {
            throw new ServiceException(
                $"文件不能为空且不能超过 {limits.MaxDocumentBytes} 字节，仅支持 {string.Join("、", textExtractor.SupportedExtensions)}");
        }
        if (DocumentMediaFormats.IsAudioVideo(extension))
        {
            throw new ServiceException($"{DocumentMediaFormats.RejectedMessage}：{extension}，知识库仅支持文档类文件");
        }
        // 与知识库上传同口径：旧版二进制 Office 先拦截并给出转换指引。
        if (LegacyOfficeFormats.RejectionMessage(extension) is { } legacyMessage)
        {
            throw new ServiceException(legacyMessage);
        }
        if (string.IsNullOrEmpty(extension)
            || !textExtractor.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new ServiceException(
                $"不支持的文档类型：{extension}，仅支持 {string.Join("、", textExtractor.SupportedExtensions)}");
        }
    }
}

public sealed class CleanupDocumentAccessLogsCommandHandler(
    IDocumentAccessLogRepository repository,
    IOptions<RetentionOptions> retention,
    TimeProvider timeProvider) : ICommandHandler<CleanupDocumentAccessLogsCommand, int>
{
    public async ValueTask<int> Handle(CleanupDocumentAccessLogsCommand command, CancellationToken cancellationToken)
    {
        if (retention.Value.DocumentAccessLogDays <= 0)
        {
            return 0;
        }
        var before = timeProvider.GetUtcNow().UtcDateTime.AddDays(-retention.Value.DocumentAccessLogDays);
        var total = 0;
        while (true)
        {
            var deleted = await repository.CleanupAsync(before, command.BatchSize, cancellationToken);
            total += deleted;
            if (deleted < command.BatchSize)
            {
                break;
            }
        }
        return total;
    }
}

internal static class DocumentCommandGuard
{
    public static MudAdmin.Api.Contracts.Context.LoginUser RequireUser(ICurrentUser currentUser)
        => currentUser.LoginUser ?? throw new ServiceException("请先登录");

    public static async Task EnsureCategoryAsync(IDocumentCategoryRepository repository, long categoryId,
        CancellationToken ct)
    {
        if (categoryId <= 0 || await repository.GetAsync(categoryId, ct) is null)
        {
            throw new ServiceException("文档分类不存在");
        }
    }

    public static async Task EnsureTagsAsync(IDocumentTagRepository repository, IReadOnlyCollection<long> tagIds,
        CancellationToken ct)
    {
        foreach (var id in tagIds.Distinct())
        {
            if (id <= 0 || await repository.GetAsync(id, ct) is null)
            {
                throw new ServiceException("文档标签不存在");
            }
        }
    }

    public static DateTime AsUtc(DateTime value)
        => value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

    /// <summary>分类编码唯一（忽略大小写），与数据库唯一索引同一判据但先给出业务提示。</summary>
    public static void EnsureUniqueCategoryCode(IReadOnlyList<DocumentCategory> all, long selfId, string code)
    {
        var normalized = code.Trim();
        if (all.Any(a => a.Id != selfId && string.Equals(a.Code, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ServiceException("分类编码已存在");
        }
    }

    /// <summary>同父同名唯一（忽略大小写）：单节点新增/修改与批量导入同一口径，避免双标。</summary>
    public static void EnsureUniqueCategoryName(IReadOnlyList<DocumentCategory> all, long selfId, long parentId,
        string name)
    {
        var normalized = name.Trim();
        if (all.Any(a => a.Id != selfId && a.ParentId == parentId
                     && string.Equals(a.Name, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ServiceException("同级下已存在同名分类");
        }
    }
}
