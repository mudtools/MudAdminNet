namespace RuoYi.Domain.System;

/// <summary>
/// 部门聚合（sys_dept）。
/// 领域规则集中在工厂/行为里：名称必填与长度、祖级列表（ancestors）维护、启用/停用状态流转；
/// 属性 setter 仅为 FreeSql 映射保留，业务代码一律走 <see cref="Create"/> 与行为方法。
/// </summary>
public class SysDept : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>部门名称长度上限（源 @Size(max=30)）</summary>
    public const int MAX_DEPT_NAME_LENGTH = 30;

    /// <summary>部门类别编码长度上限（源 @Size(max=100)）</summary>
    public const int MAX_DEPT_CATEGORY_LENGTH = 100;

    /// <summary>联系电话长度上限（源 @Size(max=11)）</summary>
    public const int MAX_PHONE_LENGTH = 11;

    /// <summary>邮箱长度上限（源 @Size(max=50)）</summary>
    public const int MAX_EMAIL_LENGTH = 50;

    /// <summary>部门id</summary>
    public long DeptId { get; set; }

    /// <summary>父部门id</summary>
    public long ParentId { get; set; }

    /// <summary>祖级列表（逗号分隔的祖先部门 id，根部门为 0）</summary>
    public string? Ancestors { get; set; } = SystemConstants.ROOT_DEPT_ANCESTORS;

    /// <summary>部门名称</summary>
    public string DeptName { get; set; } = string.Empty;

    /// <summary>部门类别编码</summary>
    public string? DeptCategory { get; set; }

    /// <summary>显示顺序</summary>
    public int OrderNum { get; set; }

    /// <summary>负责人（用户ID）</summary>
    public long? Leader { get; set; }

    /// <summary>联系电话</summary>
    public string? Phone { get; set; }

    /// <summary>邮箱</summary>
    public string? Email { get; set; }

    /// <summary>部门状态（0正常 1停用）</summary>
    public string? Status { get; set; } = SystemConstants.NORMAL;

    /// <summary>是否停用</summary>
    public bool IsDisabled => Status == SystemConstants.DISABLE;

    /// <summary>
    /// 新增部门（对应源 insertDept）：父部门必须存在且为正常状态（由用例校验后传入祖先链）。
    /// 祖级列表 = 父部门 ancestors + 父部门 id（源 dept.setAncestors(info.getAncestors() + SEPARATOR + parentId)）。
    /// </summary>
    public static SysDept Create(long parentId, string? deptName, string? deptCategory, int orderNum,
        long? leader, string? phone, string? email, string? status, string? parentAncestors)
    {
        Validate(deptName, deptCategory, phone, email);

        return new SysDept
        {
            ParentId = parentId,
            Ancestors = BuildAncestors(parentAncestors, parentId),
            DeptName = deptName!,
            DeptCategory = deptCategory,
            OrderNum = orderNum,
            Leader = leader,
            Phone = phone,
            Email = email,
            Status = status ?? SystemConstants.NORMAL
        };
    }

    /// <summary>
    /// 修改部门（对应源 updateDept）：父部门未变化时继承原祖先链（由调用方传入），
    /// 变化时由调用方先行 <see cref="MoveTo"/> 再调用本方法。
    /// </summary>
    public void UpdateDetails(string? deptName, string? deptCategory, int orderNum,
        long? leader, string? phone, string? email, string? status)
    {
        Validate(deptName, deptCategory, phone, email);

        DeptName = deptName!;
        DeptCategory = deptCategory;
        OrderNum = orderNum;
        Leader = leader;
        Phone = phone;
        Email = email;
        if (status is not null)
        {
            Status = status;
        }
    }

    /// <summary>迁移到新父部门（对应源 updateDept 的 parentId 变更分支）：重算祖级列表</summary>
    public void MoveTo(SysDept newParent)
    {
        ParentId = newParent.DeptId;
        Ancestors = BuildAncestors(newParent.Ancestors, newParent.DeptId);
    }

    /// <summary>迁移到根（parentId=0，祖级列表归位根）</summary>
    public void MoveToRoot()
    {
        ParentId = 0;
        Ancestors = SystemConstants.ROOT_DEPT_ANCESTORS;
    }

    /// <summary>
    /// 父部门迁移后重算后代祖先链（对应源 updateDeptChildren 的 replaceOnce 语义）：
    /// 只替换祖级列表中首次出现的旧前缀，保持后续层级不变。
    /// </summary>
    public void RebaseAncestors(string? oldAncestors, string? newAncestors)
    {
        if (string.IsNullOrEmpty(oldAncestors) || string.IsNullOrEmpty(newAncestors))
        {
            return;
        }

        var current = Ancestors ?? string.Empty;
        var index = current.IndexOf(oldAncestors, StringComparison.Ordinal);
        if (index < 0)
        {
            Ancestors = newAncestors;
            return;
        }

        Ancestors = string.Concat(current.AsSpan(0, index), newAncestors, current.AsSpan(index + oldAncestors.Length));
    }

    /// <summary>停用部门（幂等；父部门状态级联由用例决定）</summary>
    public void Disable()
    {
        if (Status == SystemConstants.DISABLE)
        {
            return;
        }
        Status = SystemConstants.DISABLE;
    }

    /// <summary>启用部门（幂等）</summary>
    public void Enable()
    {
        if (Status == SystemConstants.NORMAL)
        {
            return;
        }
        Status = SystemConstants.NORMAL;
    }

    /// <summary>拼接祖级列表：父级 ancestors + 父级 id（父级为空时以根 0 起算）</summary>
    public static string BuildAncestors(string? parentAncestors, long parentId)
    {
        var prefix = string.IsNullOrWhiteSpace(parentAncestors) ? SystemConstants.ROOT_DEPT_ANCESTORS : parentAncestors;
        return $"{prefix},{parentId}";
    }

    /// <summary>拆分祖级列表为部门 id（忽略非法项，用于父级状态级联）</summary>
    public static IReadOnlyList<long> ParseAncestors(string? ancestors)
    {
        if (string.IsNullOrWhiteSpace(ancestors))
        {
            return [];
        }

        // 刻意不用 LINQ：Domain 程序集内的 lambda 会生成编译器闭包类型，干扰"领域实体必须显式映射"门禁
        var result = new List<long>();
        foreach (var text in ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(text, out var id) && id > 0)
            {
                result.Add(id);
            }
        }
        return result;
    }

    private static void Validate(string? deptName, string? deptCategory, string? phone, string? email)
    {
        if (string.IsNullOrWhiteSpace(deptName))
        {
            throw new DomainException("部门名称不能为空");
        }
        if (deptName.Length > MAX_DEPT_NAME_LENGTH)
        {
            throw new DomainException($"部门名称长度不能超过 {MAX_DEPT_NAME_LENGTH} 个字符");
        }
        if (deptCategory is { Length: > MAX_DEPT_CATEGORY_LENGTH })
        {
            throw new DomainException($"部门类别编码长度不能超过 {MAX_DEPT_CATEGORY_LENGTH} 个字符");
        }
        if (phone is { Length: > MAX_PHONE_LENGTH })
        {
            throw new DomainException($"联系电话长度不能超过 {MAX_PHONE_LENGTH} 个字符");
        }
        if (email is { Length: > MAX_EMAIL_LENGTH })
        {
            throw new DomainException($"邮箱长度不能超过 {MAX_EMAIL_LENGTH} 个字符");
        }
    }
}

/// <summary>用户与岗位关联表（sys_user_post，复合主键）</summary>
public class SysUserPost
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>岗位ID</summary>
    public long PostId { get; set; }
}
