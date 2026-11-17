using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.Modules;

/// <summary>系统模块实体映射（sys_* 表）</summary>
public sealed class SystemPersistenceModule : PersistenceModule
{
    public override string Name => "System";

    public override IReadOnlyList<Type> Entities =>
    [
        typeof(SysUser), typeof(SysRole), typeof(SysMenu), typeof(SysDept), typeof(SysPost),
        typeof(SysUserRole), typeof(SysRoleMenu), typeof(SysRoleDept), typeof(SysUserPost),
        typeof(SysDictType), typeof(SysDictData), typeof(SysConfig), typeof(SysNotice), typeof(SysMessage),
        typeof(SysOperLog), typeof(SysLoginInfo), typeof(SysClient), typeof(SysOss), typeof(SysOssConfig),
        typeof(SysSocial)
    ];

    /// <summary>用户-角色/角色-菜单/角色-部门/用户-岗位 关联表均为复合主键</summary>
    public override IReadOnlyList<Type> CompositeKeyTables =>
        [typeof(SysUserRole), typeof(SysRoleMenu), typeof(SysRoleDept), typeof(SysUserPost)];
}
