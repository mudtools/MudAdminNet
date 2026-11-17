using RuoYi.Api.Contracts.Models;

namespace RuoYi.Api.Contracts.Context;

/// <summary>
/// 当前登录用户上下文（AsyncLocal，请求级；docs §3.3/§5.2 数据权限上下文）。
/// 由 Api 宿主认证中间件在请求入口设置/清理；FreeSql 全局过滤器/AOP 与数据权限表达式树消费。
/// 双跑期 DataPermissionHelper 语义：{user}/{sdss} 在此落地为 CurrentUserContext + ISysDataScopeService。
/// 放置于契约层：Application（数据权限）与 Infrastructure（审计 AOP）均可无环引用。
/// </summary>
public static class CurrentUserContext
{
    private static readonly AsyncLocal<LoginUser?> _current = new();

    /// <summary>当前登录用户（未登录为 null）</summary>
    public static LoginUser? LoginUser
    {
        get => _current.Value;
        set => _current.Value = value;
    }

    public static long? UserId => LoginUser?.UserId;

    public static long? DeptId => LoginUser?.DeptId;

    public static bool IsLoggedIn => LoginUser is not null;

    /// <summary>是否管理员（超级管理员，忽略数据权限）</summary>
    public static bool IsAdmin => LoginUser is { UserId: 1761100000000000001 } ||
                                   (LoginUser?.RolePermission.Contains("superadmin") ?? false);

    public static void Clear()
    {
        // AsyncLocal 值随作用域自动清理；显式清空供测试使用
        _current.Value = null;
    }
}