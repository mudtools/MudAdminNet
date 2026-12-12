using MudAdmin.SharedKernel.Security;

namespace MudAdmin.UnitTests.SharedKernel.Security;

/// <summary>
/// 权限判定规则测试（docs/需求说明-02-组织机构权限架构.md）：
/// 权限通配全通、角色纯集合匹配（不再内嵌 superadmin 旁路）、ALL 模式须全部持有。
/// </summary>
public class PermissionCheckerTests
{
    [Fact]
    public void 通配权限应全通()
    {
        var granted = new[] { PermissionConstants.AllPermission };

        Assert.True(PermissionChecker.HasAnyPermission(granted, ["system:user:list"]));
        Assert.True(PermissionChecker.HasAllPermissions(granted, ["system:user:list", "system:role:list"]));
    }

    [Fact]
    public void 任一权限命中即通过()
    {
        var granted = new[] { "system:user:list" };

        Assert.True(PermissionChecker.HasAnyPermission(granted, ["system:user:list", "system:role:list"]));
        Assert.False(PermissionChecker.HasAnyPermission(granted, ["system:role:list"]));
    }

    [Fact]
    public void 全部权限须同时持有()
    {
        var granted = new[] { "system:user:list", "system:role:list" };

        Assert.True(PermissionChecker.HasAllPermissions(granted, ["system:user:list", "system:role:list"]));
        Assert.False(PermissionChecker.HasAllPermissions(granted, ["system:user:list", "system:menu:list"]));
    }

    [Fact]
    public void 角色判定不应内嵌超管旁路()
    {
        // 持有 superadmin 标识符不等于满足任意角色要求；超管豁免由 LoginUser.IsSuperAdmin 统一判定
        var granted = new[] { PermissionConstants.SuperAdmin };

        Assert.False(PermissionChecker.HasAnyRole(granted, ["admin"]));
        Assert.False(PermissionChecker.HasAllRoles(granted, ["admin"]));
        Assert.True(PermissionChecker.HasAnyRole(granted, [PermissionConstants.SuperAdmin]));
    }

    [Fact]
    public void 任一角色命中即通过()
    {
        var granted = new[] { "common", "audit" };

        Assert.True(PermissionChecker.HasAnyRole(granted, ["admin", "audit"]));
        Assert.False(PermissionChecker.HasAnyRole(granted, ["admin"]));
    }

    [Fact]
    public void 全部角色须同时持有()
    {
        var granted = new[] { "common", "audit" };

        Assert.True(PermissionChecker.HasAllRoles(granted, ["common", "audit"]));
        Assert.False(PermissionChecker.HasAllRoles(granted, ["common", "admin"]));
    }
}