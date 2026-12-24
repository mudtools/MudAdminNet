using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// Text2SQL 数据源存储（sys_ai_data_source）：只按主键读取，密文列由 [EncryptField] AOP 负责解密。
/// </summary>
public sealed class AiDataSourceRepository(IFreeSql fsql) : IAiDataSourceRepository
{
    public async Task<SysAiDataSource?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiDataSource>().Where(row => row.Id == id).FirstAsync(ct);
}
