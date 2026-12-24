using MudAdmin.Domain.AI;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// Text2SQL 数据源仓储：实现位于 Persistence.FreeSql。
/// 运行期按主键读取；未找到或停用由查询服务统一转成不可用错误。
/// </summary>
public interface IAiDataSourceRepository
{
    /// <summary>按主键取数据源（含加密列的解密值）；不存在返回 null。</summary>
    Task<SysAiDataSource?> GetAsync(long id, CancellationToken ct = default);
}
