using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Auth;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层；路由/树构建等纯逻辑复用 Application.SysMenuPresentation。

/// <summary>
/// 菜单列表 Handler：超管看全量，普通用户按"角色-菜单"过滤（角色须正常）
/// 筛选 menuName 模糊、visible/status/menuType/parentId 等值；排序 parentId、orderNum 升序。
/// </summary>
public sealed class GetSysMenuListQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetSysMenuListQuery, IReadOnlyList<SysMenuVo>>
{
    public async ValueTask<IReadOnlyList<SysMenuVo>> Handle(GetSysMenuListQuery query, CancellationToken cancellationToken)
    {
        var menus = await MenuQueries.LoadAsync(fsql, currentUser, false,
            query.MenuName, query.Visible, query.Status, query.MenuType, query.ParentId, cancellationToken, query.Keyword,
            domain: query.Domain, businessAppId: query.BusinessAppId, mobile: query.Mobile);
        return menus.Select(MenuQueries.Map).ToList();
    }
}

/// <summary>菜单详情 Handler</summary>
public sealed class GetSysMenuQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysMenuQuery, SysMenuVo?>
{
    public async ValueTask<SysMenuVo?> Handle(GetSysMenuQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysMenu>().Where(a => a.MenuId == query.MenuId).FirstAsync(cancellationToken);
        return entity is null ? null : MenuQueries.Map(entity);
    }
}

/// <summary>菜单下拉树 Handler</summary>
public sealed class GetSysMenuTreeSelectQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetSysMenuTreeSelectQuery, IReadOnlyList<SysMenuTreeVo>>
{
    public async ValueTask<IReadOnlyList<SysMenuTreeVo>> Handle(GetSysMenuTreeSelectQuery query, CancellationToken cancellationToken)
    {
        var menus = await MenuQueries.LoadAsync(fsql, currentUser, false,
            query.MenuName, query.Visible, query.Status, query.MenuType, query.ParentId, cancellationToken,
            domain: query.Domain);
        return SysMenuPresentation.BuildTree(menus.Select(MenuQueries.Map).ToList());
    }
}
