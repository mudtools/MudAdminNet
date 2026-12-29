using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 新建切块管线版本。模板类只固化既有预设与调参，DSL 类走闭集白名单解释器；
/// 两类载荷互斥，版本号在库内递增（唯一索引兜底并发）。
/// </summary>
public sealed record CreateAiKnowledgeChunkPipelineCommand(long KnowledgeId, AiKnowledgeChunkPipelineBo Body)
    : ICommand<AiKnowledgeChunkPipelineVo>;

public sealed class CreateAiKnowledgeChunkPipelineCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeChunkPipelineStore pipelineStore,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions)
    : ICommandHandler<CreateAiKnowledgeChunkPipelineCommand, AiKnowledgeChunkPipelineVo>
{
    public async ValueTask<AiKnowledgeChunkPipelineVo> Handle(CreateAiKnowledgeChunkPipelineCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var knowledge = await store.GetAsync(command.KnowledgeId, cancellationToken)
                         ?? throw new ServiceException("知识库不存在");
        var kind = command.Body.Kind?.Trim().ToLowerInvariant();
        string? snapshot;
        string? dsl;
        string hash;
        switch (kind)
        {
            case AiKnowledgeChunkPipeline.KindDsl:
                if (string.IsNullOrWhiteSpace(command.Body.DslJson))
                {
                    throw new ServiceException("请提供切块管线 DSL 定义");
                }

                if (HasTemplatePayload(command.Body))
                {
                    throw new ServiceException("DSL 类切块管线不得携带模板字段");
                }

                var parsed = ChunkPipelineDsl.Parse(command.Body.DslJson);
                dsl = command.Body.DslJson.Trim();
                snapshot = null;
                hash = parsed.Hash;
                break;
            case AiKnowledgeChunkPipeline.KindTemplate:
                if (!string.IsNullOrWhiteSpace(command.Body.DslJson))
                {
                    throw new ServiceException("模板类切块管线不得携带 DSL 定义");
                }

                var policy = BuildTemplatePolicy(command.Body, ragOptions.Value);
                snapshot = AiKnowledgeChunkPipelineExecution.BuildTemplateSnapshot(policy);
                // 快照必须能反解回可执行策略：创建期即完成格式契约自检，避免坏快照绑定后才在索引期失败。
                _ = AiKnowledgeChunkPipelineExecution.FromTemplate(0, "", snapshot);
                dsl = null;
                hash = AiKnowledgeChunkPipelineExecution.ComputeTemplateHash(snapshot);
                break;
            default:
                throw new ServiceException("切块管线种类只能是 template 或 dsl");
        }

        var pipelineVersion = await pipelineStore.NextVersionAsync(knowledge.Id, cancellationToken);
        var entity = AiKnowledgeChunkPipeline.Create(knowledge.Id, command.Body.Name, kind!, snapshot, dsl,
            pipelineVersion, hash);
        await pipelineStore.AddAsync(entity, cancellationToken);
        return AiKnowledgeMapping.ToPipelineVo(entity);
    }

    private static bool HasTemplatePayload(AiKnowledgeChunkPipelineBo body)
        => body.ChunkingPreset is not null
           || body.ChunkTargetChars is not null
           || body.ChunkOverlapChars is not null
           || body.ChunkOverlapPercent is not null
           || body.ParentChild is not null
           || body.TableRowsPerChunk is not null;

    /// <summary>
    /// 由设置表单构建模板策略：与库级设置同一校验口径（预设存在性 + 数值合法性），
    /// 保证「固化」后的行为与库级配置一致，不产生第二套语义。
    /// </summary>
    private static ChunkPolicy BuildTemplatePolicy(AiKnowledgeChunkPipelineBo body, AiRagOptions ragOptions)
    {
        var preset = string.IsNullOrWhiteSpace(body.ChunkingPreset)
            ? null
            : body.ChunkingPreset.Trim().ToLowerInvariant();
        if (preset is not null && !AiKnowledgeChunkingPresets.IsKnown(preset))
        {
            throw new ServiceException($"未知的分块预设：{body.ChunkingPreset}");
        }

        // manual/dsl 是管线种类而非可固化模板；放行会在绑定后命中策略解析异常。
        if (preset is AiKnowledgeChunkingPresets.Manual or AiKnowledgeChunkingPresets.Dsl)
        {
            throw new ServiceException("manual/dsl 不能固化为模板管线，请直接创建对应种类的切块管线");
        }

        AiKnowledgeChunkSizing.EnsureValid(body.ChunkTargetChars, body.ChunkOverlapChars,
            ragOptions.ChunkTargetChars, ragOptions.ChunkOverlapChars);
        return new ChunkPolicy(preset, new ChunkSizingOverride(body.ChunkTargetChars, body.ChunkOverlapChars),
            body.ChunkOverlapPercent, body.ParentChild, body.TableRowsPerChunk);
    }
}

/// <summary>
/// 删除库内未绑定的切块管线版本（硬删）。生效中的版本是库级唯一事实源，必须先解绑再删除；
/// 误删对已生成索引无影响：分段只落版本号与哈希，不回链版本行。
/// </summary>
public sealed record DeleteAiKnowledgeChunkPipelineCommand(long KnowledgeId, long PipelineVersionId)
    : ICommand<bool>;

public sealed class DeleteAiKnowledgeChunkPipelineCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeChunkPipelineStore pipelineStore,
    IAiKnowledgeAccessGuard accessGuard)
    : ICommandHandler<DeleteAiKnowledgeChunkPipelineCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiKnowledgeChunkPipelineCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var knowledge = await store.GetAsync(command.KnowledgeId, cancellationToken)
                         ?? throw new ServiceException("知识库不存在");
        if (knowledge.ActivePipelineVersionId == command.PipelineVersionId)
        {
            throw new ServiceException("生效中的切块管线需先解绑后再删除");
        }

        if (!await pipelineStore.DeleteAsync(command.KnowledgeId, command.PipelineVersionId, cancellationToken))
        {
            throw new ServiceException("切块管线版本不存在或已删除");
        }

        return true;
    }
}

/// <summary>
/// 绑定/解绑库级生效管线。<see cref="AiKnowledgePipelineBindingBo.PipelineVersionId"/> 为空即解绑。
/// 绑定变化必然改变切块输入，因此整库重建（重置文档代次并打删除墓碑）。
/// </summary>
public sealed record BindAiKnowledgeChunkPipelineCommand(long KnowledgeId, AiKnowledgePipelineBindingBo Body)
    : ICommand<bool>;

public sealed class BindAiKnowledgeChunkPipelineCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeChunkPipelineStore pipelineStore,
    IAiKnowledgeAccessGuard accessGuard,
    TimeProvider timeProvider) : ICommandHandler<BindAiKnowledgeChunkPipelineCommand, bool>
{
    public async ValueTask<bool> Handle(BindAiKnowledgeChunkPipelineCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var knowledge = await store.GetAsync(command.KnowledgeId, cancellationToken)
                         ?? throw new ServiceException("知识库不存在");
        if (knowledge.Version != command.Body.Version)
        {
            throw new ConcurrencyConflictException();
        }

        knowledge.MarkExpectedVersion(command.Body.Version);
        var changed = command.Body.PipelineVersionId is { } pipelineVersionId
            ? await BindAsync(knowledge, pipelineVersionId, cancellationToken)
            : knowledge.UnbindActivePipeline();
        if (!changed)
        {
            // 幂等：重复提交同一绑定不触发无意义的全库重建。
            return true;
        }

        if (!await store.UpdateAsync(knowledge, requiresReindex: true,
                timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        return true;
    }

    private async Task<bool> BindAsync(AiKnowledgeBase knowledge, long pipelineVersionId,
        CancellationToken cancellationToken)
    {
        var pipeline = await pipelineStore.GetAsync(pipelineVersionId, cancellationToken)
                         ?? throw new ServiceException("切块管线版本不存在或已停用");
        if (pipeline.KnowledgeId != knowledge.Id)
        {
            throw new ServiceException("切块管线不属于当前知识库");
        }

        return knowledge.BindActivePipeline(pipeline.Id);
    }
}

/// <summary>
/// 提交/清除单篇文档的人工切块边界。结构在提交期校验（可读原因），
/// 坐标契约（越界、重叠）在索引期结合全文复验后直接物化为 manual 块。
/// </summary>
public sealed record ReplaceAiKnowledgeDocumentManualBoundariesCommand(long KnowledgeId, long DocumentId,
    AiKnowledgeManualBoundariesBo Body) : ICommand<bool>;

public sealed class ReplaceAiKnowledgeDocumentManualBoundariesCommandHandler(
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeAccessGuard accessGuard,
    TimeProvider timeProvider)
    : ICommandHandler<ReplaceAiKnowledgeDocumentManualBoundariesCommand, bool>
{
    public async ValueTask<bool> Handle(ReplaceAiKnowledgeDocumentManualBoundariesCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var json = command.Body.BoundariesJson;
        if (!string.IsNullOrWhiteSpace(json))
        {
            // 提前给出可读原因：越界/重叠等坐标问题会在索引期复验，结构问题在提交期就拒绝。
            _ = AiKnowledgeManualChunkBoundaries.Parse(json);
            json = json.Trim();
        }
        else
        {
            json = null;
        }

        if (!await documentStore.ApplyManualBoundariesAsync(command.KnowledgeId, command.DocumentId, json,
                timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ServiceException("知识文档不存在");
        }

        return true;
    }
}
