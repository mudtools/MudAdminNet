using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

public sealed record AddAiKnowledgeCommand(AiKnowledgeBo Body) : ICommand<long>;
public sealed record UpdateAiKnowledgeCommand(AiKnowledgeUpdateBo Body) : ICommand<long>;
public sealed record SetAiKnowledgeStatusCommand(long Id, int Version, bool Enabled)
    : ICommand<long>;
public sealed record DeleteAiKnowledgeCommand(long Id, int Version) : ICommand<bool>;
public sealed record SaveAiKnowledgeGrantsCommand(long KnowledgeId, SaveResourceGrantsBo Body)
    : ICommand<long>;

public sealed class SaveAiKnowledgeGrantsCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeAccessGuard accessGuard,
    IResourceGrantService grants,
    TimeProvider timeProvider) : ICommandHandler<SaveAiKnowledgeGrantsCommand, long>
{
    public async ValueTask<long> Handle(SaveAiKnowledgeGrantsCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var knowledge = await store.GetAsync(command.KnowledgeId, cancellationToken)
                        ?? throw new ServiceException("知识库不存在");
        var expectedVersion = knowledge.Version ?? 1;
        if (command.Body.Version != expectedVersion)
        {
            throw new ConcurrencyConflictException();
        }
        var items = command.Body.Items
            .Select(a => new ResourceGrantItem(a.SubjectType, a.SubjectId, a.Actions))
            .ToArray();
        await grants.ReplaceAsync(AiKnowledgeResourceAccess.ResourceType, command.KnowledgeId, items,
            cancellationToken);
        // 推进资源并发版本：并发的第二次保存会因版本不匹配而冲突，避免授权静默覆盖。
        if (!await store.TouchVersionAsync(command.KnowledgeId, expectedVersion,
                timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return command.KnowledgeId;
    }
}

public sealed class AddAiKnowledgeCommandHandler(
    IAiKnowledgeStore store,
    IAiModelCatalog modelCatalog,
    ICurrentUser currentUser,
    IBillCodeGenerator codeGenerator,
    IOptions<AiRagOptions> ragOptions) : ICommandHandler<AddAiKnowledgeCommand, long>
{
    public async ValueTask<long> Handle(AddAiKnowledgeCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new ServiceException("请先登录");
        await EnsureAiEmbeddingModelAsync.InvokeAsync(modelCatalog, command.Body.EmbeddingModelKey, cancellationToken);
        await EnsureAiRerankModelAsync.InvokeAsync(modelCatalog, command.Body.RerankModelKey, cancellationToken);
        var code = (await codeGenerator.NextAsync(
            new BillCodeRequest(SystemBillRuleCodes.AiKnowledge), cancellationToken)).Code;
        var entity = AiKnowledgeBase.Create(command.Body.Name, command.Body.Description,
            command.Body.EmbeddingModelKey, userId, code);
        entity.ChangeRerankModel(command.Body.RerankModelKey);
        // 与全局值一起校验，避免"重叠 ≥ 目标"这类组合落库后到索引期才失败。
        AiKnowledgeChunkSizing.EnsureValid(command.Body.ChunkTargetChars, command.Body.ChunkOverlapChars,
            ragOptions.Value.ChunkTargetChars, ragOptions.Value.ChunkOverlapChars);
        entity.ApplySettings(command.Body);
        // 新建时允许按请求初始化图谱/本体覆盖；尚无产物，随首次编译生效。
        entity.ApplyCompileSettings(command.Body);
        if (await store.ExistsByNameAsync(entity.Name, null, cancellationToken))
        {
            throw new ServiceException("知识库名称已存在");
        }
        await store.AddAsync(entity, cancellationToken);
        return entity.Id;
    }
}

public sealed class UpdateAiKnowledgeCommandHandler(
    IAiKnowledgeStore store,
    IAiModelCatalog modelCatalog,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    TimeProvider timeProvider,
    IOptions<AiRagOptions> ragOptions) : ICommandHandler<UpdateAiKnowledgeCommand, long>
{
    public async ValueTask<long> Handle(UpdateAiKnowledgeCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        await accessGuard.EnsureAsync(body.Id, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var entity = await store.GetAsync(body.Id, cancellationToken)
                     ?? throw new ServiceException("知识库不存在");
        entity.MarkExpectedVersion(body.Version);
        await EnsureAiEmbeddingModelAsync.InvokeAsync(modelCatalog, body.EmbeddingModelKey, cancellationToken);
        await EnsureAiRerankModelAsync.InvokeAsync(modelCatalog, body.RerankModelKey, cancellationToken);
        if (await store.ExistsByNameAsync(body.Name.Trim(), entity.Id, cancellationToken))
        {
            throw new ServiceException("知识库名称已存在");
        }
        var modelChanged = !string.Equals(entity.EmbeddingModelKey, body.EmbeddingModelKey, StringComparison.Ordinal);
        if (modelChanged
            && await AiKnowledgeReferenceText.GetSummaryAsync(knowledgeStore, entity.Id, cancellationToken)
                is { PublishedCount: > 0 } summary)
        {
            throw new ServiceException(AiKnowledgeReferenceText.Format(summary, "已发布", "更换 Embedding 模型"));
        }
        AiKnowledgeChunkSizing.EnsureValid(body.ChunkTargetChars, body.ChunkOverlapChars,
            ragOptions.Value.ChunkTargetChars, ragOptions.Value.ChunkOverlapChars);
        entity.UpdateDetails(body.Name, body.Description);
        entity.ChangeEmbeddingModel(body.EmbeddingModelKey);
        // 重排是查询期策略：只改排序行为，不参与 needReindex 判定、不影响向量目标。
        entity.ChangeRerankModel(body.RerankModelKey);
        // 编译输入开关只允许经编译设置端点变更（该路径会 force 重编）；通用更新显式拒绝，
        // 避免请求夹带编译开关造成「改了开关不重编」或静默清除库级覆盖。
        if (body.GraphEnabled is not null || body.OntologyEnabled is not null || body.ClaimsEnabled is not null)
        {
            throw new ServiceException("图谱/本体/Claim 编译开关请通过编译设置入口修改");
        }

        // 设置位一次性写入，重建判定由实体按「是否改变分段/向量结构」统一给出。
        var rebuildRequired = entity.ApplySettings(body);
        if (!await store.UpdateAsync(entity, modelChanged || rebuildRequired,
                timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return entity.Id;
    }
}

public sealed class SetAiKnowledgeStatusCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeAccessGuard accessGuard,
    IAiAgentKnowledgeStore knowledgeStore,
    TimeProvider timeProvider)
    : ICommandHandler<SetAiKnowledgeStatusCommand, long>
{
    public async ValueTask<long> Handle(SetAiKnowledgeStatusCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.Id, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var entity = await store.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("知识库不存在");
        entity.MarkExpectedVersion(command.Version);
        if (!command.Enabled)
        {
            var summary = await AiKnowledgeReferenceText.GetSummaryAsync(knowledgeStore, entity.Id,
                cancellationToken);
            if (summary.DraftCount + summary.PublishedCount > 0)
            {
                throw new ServiceException(AiKnowledgeReferenceText.Format(summary, "草稿或已发布", "停用"));
            }
            entity.Disable();
        }
        else
        {
            entity.Enable();
        }
        if (!await store.UpdateAsync(entity, false, timeProvider.GetUtcNow().UtcDateTime,
                cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return entity.Id;
    }
}

public sealed partial class DeleteAiKnowledgeCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeDocumentStore documentStore,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    IResourceGrantService grants,
    IKnowledgeFileStore fileStore,
    ILogger<DeleteAiKnowledgeCommandHandler> logger) : ICommandHandler<DeleteAiKnowledgeCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiKnowledgeCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.Id, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var entity = await store.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("知识库不存在");
        entity.MarkExpectedVersion(command.Version);
        var summary = await AiKnowledgeReferenceText.GetSummaryAsync(knowledgeStore, command.Id, cancellationToken);
        if (summary.DraftCount + summary.PublishedCount > 0)
        {
            throw new ServiceException(AiKnowledgeReferenceText.Format(summary, "草稿或已发布", "删除"));
        }
        // 仅清理直传文档的 OSS；文档中心导入的文件由文档中心持有，归档引用原样保留。
        var directOssIds = await documentStore.ListDirectDocumentOssIdsAsync(command.Id, cancellationToken);
        // 媒体对象（附件/多模态缩略图）按文档级元数据清单级联清理，含逻辑删除的历史文档。
        var media = await documentStore.ListKnowledgeMediaOssIdsAsync(command.Id, cancellationToken);
        if (media.UnparsedDocumentIds.Count > 0)
        {
            Log.LogMediaMetadataUnparsed(logger, command.Id, media.UnparsedDocumentIds.Count);
        }
        var deleted = await store.DeleteAsync(entity, cancellationToken);
        if (!deleted)
        {
            return false;
        }
        await grants.DeleteAsync(AiKnowledgeResourceAccess.ResourceType, [command.Id], cancellationToken);
        foreach (var ossId in directOssIds.Concat(media.OssIds))
        {
            try
            {
                await fileStore.DeleteAsync(ossId, cancellationToken);
            }
            catch (Exception ex)
            {
                Log.LogOssCleanupFailed(logger, ex, command.Id, ossId);
            }
        }
        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "删除知识库 {KnowledgeId} 的直传文档 OSS {OssId} 失败，已保留待人工清理")]
        public static partial void LogOssCleanupFailed(ILogger logger, Exception exception, long knowledgeId, long ossId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "删除知识库 {KnowledgeId} 时有 {Count} 个文档的媒体元数据无法解析，其附件/缩略图对象未级联清理，需人工核对")]
        public static partial void LogMediaMetadataUnparsed(ILogger logger, long knowledgeId, int count);
    }
}

internal static class AiKnowledgeReferenceText
{
    public static async Task<AiKnowledgeReferenceSummary> GetSummaryAsync(IAiAgentKnowledgeStore store,
        long knowledgeId, CancellationToken ct)
    {
        var summaries = await store.GetReferenceSummariesAsync([knowledgeId], ct);
        return summaries.TryGetValue(knowledgeId, out var summary)
            ? summary
            : new AiKnowledgeReferenceSummary(knowledgeId, 0, 0, 0, [], [], []);
    }

    public static string Format(AiKnowledgeReferenceSummary summary, string scope, string action)
    {
        var references = scope == "已发布"
            ? summary.PublishedReferences
            : [.. summary.DraftReferences, .. summary.PublishedReferences];
        var names = references
            .Select(item => $"{item.AgentName}（版本 {item.VersionNo}）")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var detail = names.Length == 0 ? "未知智能体" : string.Join("、", names);
        var total = scope == "已发布" ? summary.PublishedCount : summary.DraftCount + summary.PublishedCount;
        return scope == "已发布"
            ? $"知识库仍被 {total} 个已发布智能体版本引用：{detail}；请先处理相关智能体的已发布引用后再{action}"
            : $"知识库仍被 {total} 个智能体版本引用（草稿 {summary.DraftCount} / 已发布 {summary.PublishedCount}）：{detail}；请先发布或丢弃草稿后再{action}";
    }
}

internal static class EnsureAiEmbeddingModelAsync
{
    public static async Task InvokeAsync(IAiModelCatalog catalog, string modelKey, CancellationToken ct)
    {
        var model = await catalog.FindAsync(modelKey, ct);
        if (model is null || !model.Enabled)
        {
            throw new ServiceException($"Embedding 模型'{modelKey}'不存在或未启用");
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Embedding, StringComparison.OrdinalIgnoreCase)
            || model.Dimension is not > 0)
        {
            throw new ServiceException("知识库只能使用已配置维度的 Embedding 模型");
        }
    }
}

/// <summary>
/// 库级重排模型保存期校验：与 Embedding 不同，重排没有维度约束；
/// 空值合法（表示关闭），非空时必须存在、已启用且类型为 Rerank。
/// </summary>
internal static class EnsureAiRerankModelAsync
{
    public static async Task InvokeAsync(IAiModelCatalog catalog, string? modelKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return;
        }
        var trimmed = modelKey.Trim();
        var model = await catalog.FindAsync(trimmed, ct);
        if (model is null || !model.Enabled)
        {
            throw new ServiceException($"重排模型'{trimmed}'不存在或未启用");
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Rerank, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("知识库重排只能使用 Rerank 类型模型");
        }
    }
}
