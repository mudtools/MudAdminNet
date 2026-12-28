using MudAdmin.Api.Contracts.Dtos.Install;

namespace MudAdmin.Application.Install.Ports;

/// <summary>
/// 首次安装向导应用端口。实现由基础设施层提供（安装过程需要动态构建数据库连接，
/// 但不得让应用层直接依赖 ORM）。
/// </summary>
public interface IInstallService
{
    /// <summary>读取安装状态（不需要令牌）。</summary>
    Task<InstallStatusVo> GetStatusAsync(string? token, bool localRequest, CancellationToken cancellationToken = default);

    /// <summary>环境预检（需要令牌或本机访问）。</summary>
    Task<InstallPrecheckVo> PrecheckAsync(string? token, bool localRequest, CancellationToken cancellationToken = default);

    /// <summary>测试数据库连接（需要令牌或本机访问）。</summary>
    Task<InstallTestResultVo> TestDatabaseAsync(InstallDatabaseBo database, string? token, bool localRequest, CancellationToken cancellationToken = default);

    /// <summary>测试缓存连接（需要令牌或本机访问）。</summary>
    Task<InstallTestResultVo> TestRedisAsync(InstallRedisBo redis, string? token, bool localRequest, CancellationToken cancellationToken = default);

    /// <summary>测试向量存储（需要令牌或本机访问）：检测目标库 pgvector 扩展 / Qdrant 就绪状态。</summary>
    Task<InstallVectorTestResultVo> TestVectorStoreAsync(InstallVectorTestBo? body, string? token, bool localRequest,
        CancellationToken cancellationToken = default);

    /// <summary>启动安装（后台执行，返回当前进度）。</summary>
    Task<InstallStatusVo> ExecuteAsync(InstallExecuteBo request, string? token, bool localRequest, CancellationToken cancellationToken = default);

    /// <summary>下载安装报告（脱敏，安装完成后仍需令牌或本机访问）。</summary>
    Task<byte[]> GetReportAsync(string? token, bool localRequest, CancellationToken cancellationToken = default);

    /// <summary>下载安装日志（脱敏，安装完成后仍需令牌或本机访问）。</summary>
    Task<byte[]> GetLogsAsync(string? token, bool localRequest, CancellationToken cancellationToken = default);
}
