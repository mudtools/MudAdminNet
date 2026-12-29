using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// 知识编译应用服务：管理端重编入口与索引完成钩子共用同一入队端口。
/// 只校验权限、库存在性与编译开关，校验通过即接受；实际编译由派发服务异步执行，
/// 耗时与失败原因落编译状态表，不阻塞调用方。
/// </summary>
public sealed partial class AiKnowledgeCompiler(
    IAiKnowledgeStore store,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeCompileStore compileStore,
    AiKnowledgeCompileRequestChannel channel,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions,
    ILogger<AiKnowledgeCompiler> logger) : IAiKnowledgeCompiler
{
    /// <summary>重编入队状态：编译总开关关闭。</summary>
    private const string StatusDisabled = "disabled";

    /// <summary>重编入队状态：已接受。</summary>
    private const string StatusAccepted = "accepted";

    public async Task<AiKnowledgeCompileEnqueueResult> RecompileAsync(long knowledgeId, long? documentId, bool force,
        CancellationToken ct = default)
    {
        // 与上传/重跑同口径：编译写产物属于维护动作，按 EditBit 授权。
        await accessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.EditBit, ct);
        var knowledge = await store.GetAsync(knowledgeId, ct)
                        ?? throw new ServiceException("知识库不存在");
        // 总开关按库级有效值判定：库级显式关闭或未覆盖且全局关闭时拒绝入队。
        if (!(knowledge.CompileEnabled ?? ragOptions.Value.Compile.Enabled))
        {
            Log.Disabled(logger, knowledgeId);
            return new AiKnowledgeCompileEnqueueResult(false, StatusDisabled, "知识编译未启用");
        }

        if (documentId is null)
        {
            var documentIds = await compileStore.ListReadyDocumentIdsAsync(knowledge.Id, ct);
            foreach (var id in documentIds)
            {
                await channel.EnqueueAsync(new AiKnowledgeCompileRequest(knowledge.Id, id, force), ct);
            }
            Log.EnqueuedLibrary(logger, knowledge.Id, documentIds.Count);
            return new AiKnowledgeCompileEnqueueResult(true, StatusAccepted,
                $"已投递 {documentIds.Count} 篇就绪文档的编译请求");
        }

        var document = await documentStore.GetDocumentAsync(documentId.Value, ct);
        if (document is null || document.KnowledgeId != knowledge.Id)
        {
            throw new ServiceException("知识文档不存在或不属于该知识库");
        }
        await channel.EnqueueAsync(new AiKnowledgeCompileRequest(knowledge.Id, document.Id, force), ct);
        Log.EnqueuedDocument(logger, knowledge.Id, document.Id);
        return new AiKnowledgeCompileEnqueueResult(true, StatusAccepted, "已投递该文档的编译请求");
    }

    public async Task<AiKnowledgeCompileHealthVo> GetHealthAsync(long knowledgeId, long? documentId,
        CancellationToken ct = default)
    {
        // 健康视图与文档清单同属查询面：QueryBit 可见即可读。
        await accessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.QueryBit, ct);
        var knowledge = await store.GetAsync(knowledgeId, ct);
        return await compileStore.LoadHealthAsync(knowledgeId, documentId,
            knowledge?.CompileEnabled ?? ragOptions.Value.Compile.Enabled,
            ragOptions.Value.Compile.Enabled, knowledge?.CompileEnabled is not null, ct);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "重编请求被拒绝：知识编译未启用，knowledgeId={KnowledgeId}")]
        public static partial void Disabled(ILogger logger, long knowledgeId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "整库重编已入队：knowledgeId={KnowledgeId}, documents={DocumentCount}")]
        public static partial void EnqueuedLibrary(ILogger logger, long knowledgeId, int documentCount);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "单篇重编已入队：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void EnqueuedDocument(ILogger logger, long knowledgeId, long documentId);
    }
}
