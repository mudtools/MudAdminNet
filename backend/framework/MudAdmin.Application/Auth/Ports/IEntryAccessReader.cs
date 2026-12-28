namespace MudAdmin.Application.Auth.Ports;

/// <summary>入口权限只读端口：按目标域实时解析角色菜单与业务应用可见范围。</summary>
public interface IEntryAccessReader
{
    Task<bool> CanEnterAsync(long userId, bool isAdmin, string domain, string deviceType,
        CancellationToken ct = default);
}
