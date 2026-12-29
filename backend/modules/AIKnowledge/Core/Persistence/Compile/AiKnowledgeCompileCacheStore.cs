using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// 编译 LLM 结果缓存持久化：按 cache_key 内容寻址 upsert，读取时校验 expires_at 未过期。
/// 缓存行仅由模块存储与模型侧缓存辅助器消费，不向终端用户暴露缓存正文查询接口。
/// </summary>
public sealed class AiKnowledgeCompileCacheStore(
    IFreeSql fsql,
    TimeProvider timeProvider,
    IIdGenerator idGenerator) : IAiKnowledgeCompileCache
{
    public async Task<string?> GetAsync(string cacheKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cacheKey))
        {
            return null;
        }
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        return await fsql.Select<AiKnowledgeCompileLlmCache>()
            .Where(a => a.CacheKey == cacheKey && a.ExpiresAt > nowUtc)
            .FirstAsync(a => a.ResponseJson, ct);
    }

    public async Task SetAsync(AiKnowledgeCompileCacheEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.CacheKey))
        {
            return;
        }

        if (await UpdateByKeyAsync(entry, ct) > 0)
        {
            return;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            await fsql.Insert(new AiKnowledgeCompileLlmCache
            {
                Id = idGenerator.NextId(),
                CacheKey = entry.CacheKey,
                Kind = entry.Kind,
                ModelKey = entry.ModelKey,
                PromptVersion = entry.PromptVersion,
                ResponseJson = entry.ResponseJson,
                InputTokens = entry.InputTokens,
                OutputTokens = entry.OutputTokens,
                ExpiresAt = entry.ExpiresAtUtc,
                CreateTime = nowUtc
            }).ExecuteAffrowsAsync(ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // 并发同键首写撞唯一索引：转为对胜出行执行一次覆盖更新。
            await UpdateByKeyAsync(entry, ct);
        }
    }

    public async Task<int> DeleteExpiredAsync(DateTime nowUtc, int batchSize, CancellationToken ct = default)
    {
        var batch = Math.Clamp(batchSize <= 0 ? 500 : batchSize, 1, 10_000);
        var total = 0;
        while (true)
        {
            var ids = await fsql.Select<AiKnowledgeCompileLlmCache>()
                .Where(a => a.ExpiresAt <= nowUtc)
                .OrderBy(a => a.Id)
                .Limit(batch)
                .ToListAsync(a => a.Id, ct);
            if (ids.Count == 0)
            {
                return total;
            }
            total += await fsql.Delete<AiKnowledgeCompileLlmCache>()
                .Where(a => ids.Contains(a.Id))
                .ExecuteAffrowsAsync(ct);
            if (ids.Count < batch)
            {
                return total;
            }
        }
    }

    private Task<int> UpdateByKeyAsync(AiKnowledgeCompileCacheEntry entry, CancellationToken ct)
        => fsql.Update<AiKnowledgeCompileLlmCache>()
            .Set(a => new AiKnowledgeCompileLlmCache
            {
                Kind = entry.Kind,
                ModelKey = entry.ModelKey,
                PromptVersion = entry.PromptVersion,
                ResponseJson = entry.ResponseJson,
                InputTokens = entry.InputTokens,
                OutputTokens = entry.OutputTokens,
                ExpiresAt = entry.ExpiresAtUtc
            })
            .Where(a => a.CacheKey == entry.CacheKey)
            .ExecuteAffrowsAsync(ct);
}
