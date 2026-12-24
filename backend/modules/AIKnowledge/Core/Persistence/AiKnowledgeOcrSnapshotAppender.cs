using FreeSql;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// OCR 基线快照追加写入器：只追加不覆盖，旧代次供重跑后校对稿合并回溯。
/// 由快照存储与索引发布存储共用，避免发布链路反向依赖快照端口。
/// </summary>
internal static class AiKnowledgeOcrSnapshotAppender
{
    public static async Task AppendAsync(IFreeSql fsql, IIdGenerator idGenerator,
        AiKnowledgeOcrSnapshot snapshot, int? expectedVersion, CancellationToken ct)
    {
        var latest = await fsql.Select<AiKnowledgeOcrSnapshot>()
            .Where(a => a.DocumentId == snapshot.DocumentId)
            .OrderByDescending(a => a.Id).FirstAsync(ct);
        var nextVersion = (latest?.Version ?? 0) + 1;
        if (expectedVersion is not null && latest is not null && (latest.Version ?? 1) != expectedVersion)
        {
            throw new ConcurrencyConflictException("基线快照版本已变化");
        }
        snapshot.Id = idGenerator.NextId();
        snapshot.Version = nextVersion;
        await fsql.Insert(snapshot).ExecuteAffrowsAsync(ct);
    }
}
