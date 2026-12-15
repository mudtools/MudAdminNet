using MudAdmin.Api.Contracts.Models;

namespace MudAdmin.Api.Contracts.Context;

/// <summary>
/// 当前登录用户访问端口（请求级）。
/// 由宿主认证管道写入、业务代码显式注入读取；实现见 MudAdmin.Hosting.Context.CurrentUserAccessor。
/// 取代原先的静态 <c>CurrentUserContext</c>：消费方不再隐式依赖全局状态，可在单测中替换实现。
/// </summary>
public interface ICurrentUser
{
    /// <summary>当前登录用户（未登录为 null）</summary>
    LoginUser? LoginUser { get; }

    /// <summary>是否已登录</summary>
    bool IsLoggedIn => LoginUser is not null;

    /// <summary>当前用户ID</summary>
    long? UserId => LoginUser?.UserId;

    /// <summary>当前部门ID</summary>
    long? DeptId => LoginUser?.DeptId;

    /// <summary>当前客户端ID（领域路由以该值查询 sys_client，禁止从 ClientKey 推断）</summary>
    string? ClientId => LoginUser?.ClientId;

    /// <summary>是否超级管理员（忽略数据权限）</summary>
    bool IsAdmin => LoginUser?.IsSuperAdmin ?? false;
}
