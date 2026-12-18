using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 读侧共享上下文：一次查询所需的 ORM、当前用户与数据权限服务。
/// 供各读模型Handler装配，避免在方法签名里反复平铺同一组依赖。
/// </summary>
public readonly record struct ReadScope(IFreeSql Fsql, ICurrentUser CurrentUser, IDataScopeService DataScope);

/// <summary>用户集合限定模式：全部 / 只含给定用户 / 排除给定用户。</summary>
public enum UserRestrictMode
{
    /// <summary>不施加用户集合约束。</summary>
    All,

    /// <summary>仅保留给定用户集合内的用户。</summary>
    Include,

    /// <summary>排除给定用户集合内的用户。</summary>
    Exclude
}

/// <summary>
/// 用户分页条件（列表 / 导出 / 下拉 / 按部门 / 已分配 / 未分配共用同一口径）。
/// 列表与导出只差分页与投影，筛选链必须一致，避免"列表能查到、导出查不到"；
/// <see cref="Page"/> 仅分页路径（列表 / 已分配 / 未分配）填写，为空表示不分页。
/// </summary>
public sealed record UserPageCriteria(
    PageQuery? Page = null,
    string? UserName = null,
    string? NickName = null,
    string? Status = null,
    string? PhoneNumber = null,
    string? Keyword = null,
    long? UserId = null,
    DateTime? BeginTime = null,
    DateTime? EndTime = null,
    long? DeptId = null,
    long? ExactDeptId = null,
    IReadOnlyList<long>? UserIds = null,
    IReadOnlyList<long>? ExcludeUserIds = null,
    IReadOnlyList<long>? RestrictedUserIds = null,
    UserRestrictMode Mode = UserRestrictMode.All);
