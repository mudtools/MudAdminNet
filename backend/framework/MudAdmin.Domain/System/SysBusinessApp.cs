namespace MudAdmin.Domain.System;

/// <summary>
/// 业务应用聚合（sys_business_app）。编码创建后不可修改，并配合数据库唯一索引永久保留；
/// 状态、可见范围与发布/删除不变量统一在领域行为中维护。
/// </summary>
public class SysBusinessApp : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>应用编码长度上限</summary>
    public const int MaxCodeLength = 64;

    /// <summary>应用名称长度上限</summary>
    public const int MaxNameLength = 50;

    /// <summary>应用描述长度上限</summary>
    public const int MaxDescriptionLength = 500;

    private readonly List<SysBusinessAppScope> _scopes = [];

    /// <summary>应用ID</summary>
    public long Id { get; set; }

    /// <summary>应用编码（永久唯一，创建后不可修改）</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>应用名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>负责人用户ID（仅用于标识负责人，不构成数据权限）</summary>
    public long OwnerUserId { get; set; }

    /// <summary>状态：draft/published/offline</summary>
    public string Status { get; set; } = SysBusinessAppStatuses.Draft;

    /// <summary>应用描述</summary>
    public string? Description { get; set; }

    /// <summary>可见范围（由用例随聚合在事务内替换）</summary>
    public IReadOnlyList<SysBusinessAppScope> Scopes => _scopes;

    /// <summary>是否已发布</summary>
    public bool IsPublished => Status == SysBusinessAppStatuses.Published;

    /// <summary>新增草稿应用</summary>
    public static SysBusinessApp Create(string? code, string? name, long ownerUserId, string? description)
    {
        ValidateCode(code);
        ValidateName(name);
        if (ownerUserId <= 0)
        {
            throw new DomainException("应用负责人不能为空");
        }
        ValidateDescription(description);

        return new SysBusinessApp
        {
            Code = code!,
            Name = name!,
            OwnerUserId = ownerUserId,
            Status = SysBusinessAppStatuses.Draft,
            Description = description
        };
    }

    /// <summary>修改名称、负责人和描述；编码保持不变，避免永久唯一标识被复用或篡改</summary>
    public void UpdateDetails(string? name, long ownerUserId, string? description)
    {
        ValidateName(name);
        if (ownerUserId <= 0)
        {
            throw new DomainException("应用负责人不能为空");
        }
        ValidateDescription(description);

        Name = name!;
        OwnerUserId = ownerUserId;
        Description = description;
    }

    /// <summary>替换应用可见范围（允许草稿阶段没有范围，空集合表示清空）</summary>
    public void ReplaceScopes(IEnumerable<SysBusinessAppScope> scopes)
    {
        var normalized = scopes.Select(SysBusinessAppScope.Normalize).ToList();
        if (normalized.Select(a => (a.ScopeType, a.ScopeId)).Distinct().Count() != normalized.Count)
        {
            throw new DomainException("应用可见范围不能重复");
        }

        foreach (var scope in normalized)
        {
            scope.BusinessAppId = Id;
        }
        _scopes.Clear();
        _scopes.AddRange(normalized);
    }

    /// <summary>发布应用；仅允许草稿或已下架应用重新发布</summary>
    public void Publish(int usableBizMenuCount)
    {
        if (Status == SysBusinessAppStatuses.Published)
        {
            throw new DomainException("应用已发布，无需重复发布");
        }
        if (Status is not (SysBusinessAppStatuses.Draft or SysBusinessAppStatuses.Offline))
        {
            throw new DomainException("应用状态非法，无法发布");
        }
        if (usableBizMenuCount <= 0)
        {
            throw new DomainException("应用至少需要一个正常可用的业务菜单才能发布");
        }
        if (_scopes.Count == 0)
        {
            throw new DomainException("应用至少需要一个可见范围才能发布");
        }

        Status = SysBusinessAppStatuses.Published;
    }

    /// <summary>下架已发布应用；下架后立即从我的应用和业务路由中移除</summary>
    public void Offline()
    {
        if (Status == SysBusinessAppStatuses.Offline)
        {
            throw new DomainException("应用已下架，无需重复下架");
        }
        if (Status != SysBusinessAppStatuses.Published)
        {
            throw new DomainException("只有已发布应用可以下架");
        }

        Status = SysBusinessAppStatuses.Offline;
    }

    /// <summary>删除前校验：未发布（草稿/已下架）且无关联菜单允许直接删除</summary>
    public void EnsureDeletable(int associatedMenuCount)
    {
        if (Status is not (SysBusinessAppStatuses.Draft or SysBusinessAppStatuses.Offline))
        {
            throw new DomainException("已发布应用禁止直接删除，请先下架");
        }
        if (associatedMenuCount > 0)
        {
            throw new DomainException("应用仍有关联菜单，请先解除菜单归属");
        }
    }

    private static void ValidateCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new DomainException("应用编码不能为空");
        }
        if (code.Length > MaxCodeLength)
        {
            throw new DomainException($"应用编码长度不能超过 {MaxCodeLength} 个字符");
        }
    }

    private static void ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("应用名称不能为空");
        }
        if (name.Length > MaxNameLength)
        {
            throw new DomainException($"应用名称长度不能超过 {MaxNameLength} 个字符");
        }
    }

    private static void ValidateDescription(string? description)
    {
        if (description is { Length: > MaxDescriptionLength })
        {
            throw new DomainException($"应用描述长度不能超过 {MaxDescriptionLength} 个字符");
        }
    }
}

/// <summary>业务应用状态常量。</summary>
public static class SysBusinessAppStatuses
{
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Offline = "offline";
}

/// <summary>
/// 业务应用可见范围（sys_business_app_scope，复合主键）。
/// All 的 ScopeId 固定为 0；Dept 范围匹配部门及其全部后代。
/// </summary>
public class SysBusinessAppScope
{
    /// <summary>应用ID</summary>
    public long BusinessAppId { get; set; }

    /// <summary>范围类型：All/Role/Dept/User</summary>
    public string ScopeType { get; set; } = SysBusinessAppScopeTypes.All;

    /// <summary>角色、部门或用户ID；All 固定为 0</summary>
    public long ScopeId { get; set; }

    /// <summary>归一化并校验范围；null/空 ScopeType 不作为有效范围</summary>
    public static SysBusinessAppScope Normalize(SysBusinessAppScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.ScopeType == SysBusinessAppScopeTypes.All)
        {
            return new SysBusinessAppScope
            {
                BusinessAppId = scope.BusinessAppId,
                ScopeType = SysBusinessAppScopeTypes.All,
                ScopeId = 0
            };
        }
        if (scope.ScopeType is not (SysBusinessAppScopeTypes.Role
            or SysBusinessAppScopeTypes.Dept or SysBusinessAppScopeTypes.User))
        {
            throw new DomainException("应用可见范围类型非法");
        }
        if (scope.ScopeId <= 0)
        {
            throw new DomainException("应用可见范围对象ID不能为空");
        }

        return new SysBusinessAppScope
        {
            BusinessAppId = scope.BusinessAppId,
            ScopeType = scope.ScopeType,
            ScopeId = scope.ScopeId
        };
    }
}

/// <summary>业务应用范围类型常量。</summary>
public static class SysBusinessAppScopeTypes
{
    public const string All = "All";
    public const string Role = "Role";
    public const string Dept = "Dept";
    public const string User = "User";
}
