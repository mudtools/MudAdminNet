namespace MudAdmin.Api.Contracts.Persistence;

/// <summary>
/// 安装状态只读端口：发件箱中继等基础设施服务用它判断目标库是否已完成安装，
/// 避免在安装向导执行前自动建表而阻断首次安装。宿主未注册时视为未提供状态（按已就绪处理）。
/// </summary>
public interface IInstallStateReader
{
    Task<bool> IsInstalledAsync(CancellationToken ct = default);
}
