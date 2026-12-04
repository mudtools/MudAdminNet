using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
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
        var document = Document.Create(documentName, DocumentCodes.Generate(now),
            command.CategoryId, stored.OssId, suffix, contentType, stored.Size, user.UserId!.Value,
            user.DeptId, now);
        await repository.AddAsync(document, cancellationToken);
        await repository.ReplaceTagsAsync(document.Id, command.TagIds, cancellationToken);
        return document.Id;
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
                throw new ServiceException("文档仍被知识库引用，请先移除知识库导入");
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
    IOptions<DocumentLibraryOptions> options,
    TimeProvider timeProvider) : ICommandHandler<PurgeExpiredDocumentsCommand, int>
{
    public async ValueTask<int> Handle(PurgeExpiredDocumentsCommand command, CancellationToken cancellationToken)
    {
        if (options.Value.RecycleRetentionDays <= 0)
        {
            return 0;
        }
        var before = timeProvider.GetUtcNow().UtcDateTime.AddDays(-options.Value.RecycleRetentionDays);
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
    IDocumentTagRepository repository,
    TimeProvider timeProvider) : ICommandHandler<CreateDocumentTagCommand, long>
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
    IDocumentRepository documents,
    IDocumentFavoriteRepository favorites,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<AddDocumentFavoriteCommand, bool>
{
    public async ValueTask<bool> Handle(AddDocumentFavoriteCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        await documents.GetAsync(command.DocumentId, cancellationToken);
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
    TimeProvider timeProvider) : ICommandHandler<ReadDocumentContentCommand, DocumentStoredFile?>
{
    public async ValueTask<DocumentStoredFile?> Handle(ReadDocumentContentCommand command,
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
        try
        {
            await logs.AddAsync(DocumentAccessLog.Create(document.Id, null, user.UserId,
                command.Download ? "Download" : "Preview", command.Ip, command.UserAgent,
                timeProvider.GetUtcNow().UtcDateTime), cancellationToken);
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
                    await logs.AddAsync(DocumentAccessLog.Create(id, null, user.UserId, "Download", null, null,
                        timeProvider.GetUtcNow().UtcDateTime), cancellationToken);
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

public sealed class ImportDocumentToKnowledgeCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeImportAuthorizer knowledgeImportAuthorizer,
    ICurrentUser currentUser) : ICommandHandler<ImportDocumentToKnowledgeCommand, long>
{
    public async ValueTask<long> Handle(ImportDocumentToKnowledgeCommand command, CancellationToken cancellationToken)
    {
        var user = DocumentCommandGuard.RequireUser(currentUser);
        // 与彻底删除共用文档行锁：先导入则删除被引用检查拒绝，先删除则此处取不到文档。
        var document = await repository.GetForUpdateAsync(command.DocumentId, ct: cancellationToken)
                     ?? throw new ServiceException("文档不存在");
        await accessChecker.CheckAsync(user, document.Id, DocumentActions.Edit, ct: cancellationToken);
        // 文档编辑权只覆盖源文档；目标知识库必须逐个通过 edit 授权校验。
        await knowledgeImportAuthorizer.EnsureCanImportAsync(command.KnowledgeIds, cancellationToken);
        document.RequestKnowledgeImport(command.KnowledgeIds, user.UserId!.Value);
        AggregateEvents.MarkSaved(document);
        return document.Id;
    }
}

public sealed class CleanupDocumentAccessLogsCommandHandler(
    IDocumentAccessLogRepository repository,
    IOptions<DocumentLibraryOptions> options,
    TimeProvider timeProvider) : ICommandHandler<CleanupDocumentAccessLogsCommand, int>
{
    public async ValueTask<int> Handle(CleanupDocumentAccessLogsCommand command, CancellationToken cancellationToken)
    {
        if (options.Value.AccessLogRetentionDays <= 0)
        {
            return 0;
        }
        var before = timeProvider.GetUtcNow().UtcDateTime.AddDays(-options.Value.AccessLogRetentionDays);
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
    public static MudAdmin.Api.Contracts.Models.LoginUser RequireUser(ICurrentUser currentUser)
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
}

internal static class DocumentCodes
{
    public static string Generate(DateTime nowUtc)
        => $"DOC{nowUtc:yyyyMMddHHmmss}{Guid.NewGuid():N}".ToUpperInvariant();
}
