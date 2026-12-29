using FreeSql;

using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Stores;

/// <summary>切块管线版本持久化实现：设置端写入、索引端读取与绑定展示共用。</summary>
public sealed class AiKnowledgeChunkPipelineStore(IFreeSql fsql) : IAiKnowledgeChunkPipelineStore
{
    public async Task<AiKnowledgeChunkPipeline?> GetActiveAsync(long knowledgeId, CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return null;
        }

        var binding = await fsql.Select<AiKnowledgeBase>()
            .Where(a => a.Id == knowledgeId && a.ActivePipelineVersionId != null)
            .FirstAsync(ct);
        var pipelineVersionId = binding?.ActivePipelineVersionId;
        return pipelineVersionId is null ? null : await GetAsync(pipelineVersionId.Value, ct);
    }

    public async Task<AiKnowledgeChunkPipeline?> GetAsync(long pipelineVersionId, CancellationToken ct = default)
    {
        if (pipelineVersionId <= 0)
        {
            return null;
        }

        return await fsql.Select<AiKnowledgeChunkPipeline>()
            .Where(a => a.Id == pipelineVersionId && a.Enabled)
            .FirstAsync(ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeChunkPipeline>> ListAsync(long knowledgeId,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return [];
        }

        return await fsql.Select<AiKnowledgeChunkPipeline>()
            .Where(a => a.KnowledgeId == knowledgeId)
            .OrderBy(a => a.PipelineVersion)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeChunkPipeline>> ListActiveAsync(IReadOnlyList<long> knowledgeIds,
        CancellationToken ct = default)
    {
        if (knowledgeIds.Count == 0)
        {
            return [];
        }

        var bindings = await fsql.Select<AiKnowledgeBase>()
            .Where(a => knowledgeIds.Contains(a.Id) && a.ActivePipelineVersionId != null)
            .ToListAsync(a => new { a.Id, a.ActivePipelineVersionId }, ct);
        var pipelineIds = bindings
            .Select(a => a.ActivePipelineVersionId!.Value)
            .Distinct()
            .ToArray();
        if (pipelineIds.Length == 0)
        {
            return [];
        }

        // 启用态才允许生效：绑定指向停用行时按未绑定处理，避免管理端展示出无法执行的配置。
        var enabled = await fsql.Select<AiKnowledgeChunkPipeline>()
            .Where(a => pipelineIds.Contains(a.Id) && a.Enabled)
            .ToListAsync(ct);
        return enabled;
    }

    public async Task<int> NextVersionAsync(long knowledgeId, CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return 1;
        }

        var last = await fsql.Select<AiKnowledgeChunkPipeline>()
            .Where(a => a.KnowledgeId == knowledgeId)
            .OrderByDescending(a => a.PipelineVersion)
            .FirstAsync(a => a.PipelineVersion, ct);
        return last < 1 ? 1 : last + 1;
    }

    public async Task AddAsync(AiKnowledgeChunkPipeline entity, CancellationToken ct = default)
        => await fsql.Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task<bool> DeleteAsync(long knowledgeId, long pipelineVersionId, CancellationToken ct = default)
    {
        if (knowledgeId <= 0 || pipelineVersionId <= 0)
        {
            return false;
        }

        return await fsql.Delete<AiKnowledgeChunkPipeline>()
                   .Where(a => a.Id == pipelineVersionId && a.KnowledgeId == knowledgeId)
                   .ExecuteAffrowsAsync(ct)
               > 0;
    }
}
