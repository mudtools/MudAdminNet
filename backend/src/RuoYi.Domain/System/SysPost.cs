using RuoYi.SharedKernel.Constants;

namespace RuoYi.Domain.System;

/// <summary>
/// 岗位聚合（sys_post）。
/// 不变量：岗位编码必填（≤64）、岗位名称必填（≤50）、类别编码 ≤100、所属部门必填；
/// 状态流转（停用/启用）走领域行为，属性 setter 仅为 FreeSql 映射保留。
/// </summary>
public class SysPost : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>岗位编码长度上限（源 @Size(max=64)）</summary>
    public const int MAX_POST_CODE_LENGTH = 64;

    /// <summary>岗位名称长度上限（源 @Size(max=50)）</summary>
    public const int MAX_POST_NAME_LENGTH = 50;

    /// <summary>岗位类别编码长度上限（源 @Size(max=100)）</summary>
    public const int MAX_POST_CATEGORY_LENGTH = 100;

    /// <summary>岗位ID</summary>
    public long PostId { get; set; }

    /// <summary>部门id</summary>
    public long DeptId { get; set; }

    /// <summary>岗位编码</summary>
    public string PostCode { get; set; } = string.Empty;

    /// <summary>岗位类别编码</summary>
    public string? PostCategory { get; set; }

    /// <summary>岗位名称</summary>
    public string PostName { get; set; } = string.Empty;

    /// <summary>显示顺序</summary>
    public int PostSort { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    public string? Status { get; set; } = SystemConstants.NORMAL;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否停用</summary>
    public bool IsDisabled => Status == SystemConstants.DISABLE;

    /// <summary>新增岗位（对应源 insertPost）</summary>
    public static SysPost Create(long deptId, string? postCode, string? postName, string? postCategory,
        int postSort, string? status, string? remark)
    {
        Validate(postCode, postName, postCategory);
        if (deptId <= 0)
        {
            throw new DomainException("部门id不能为空");
        }

        return new SysPost
        {
            DeptId = deptId,
            PostCode = postCode!,
            PostName = postName!,
            PostCategory = postCategory,
            PostSort = postSort,
            Status = status ?? SystemConstants.NORMAL,
            Remark = remark
        };
    }

    /// <summary>修改岗位（对应源 updatePost）</summary>
    public void UpdateDetails(long deptId, string? postCode, string? postName, string? postCategory,
        int postSort, string? status, string? remark)
    {
        Validate(postCode, postName, postCategory);
        if (deptId <= 0)
        {
            throw new DomainException("部门id不能为空");
        }

        DeptId = deptId;
        PostCode = postCode!;
        PostName = postName!;
        PostCategory = postCategory;
        PostSort = postSort;
        if (status is not null)
        {
            Status = status;
        }
        Remark = remark;
    }

    /// <summary>停用岗位（幂等；已分配用户时由用例拒绝）</summary>
    public void Disable()
    {
        if (Status == SystemConstants.DISABLE)
        {
            return;
        }
        Status = SystemConstants.DISABLE;
    }

    /// <summary>启用岗位（幂等）</summary>
    public void Enable()
    {
        if (Status == SystemConstants.NORMAL)
        {
            return;
        }
        Status = SystemConstants.NORMAL;
    }

    private static void Validate(string? postCode, string? postName, string? postCategory)
    {
        if (string.IsNullOrWhiteSpace(postCode))
        {
            throw new DomainException("岗位编码不能为空");
        }
        if (postCode.Length > MAX_POST_CODE_LENGTH)
        {
            throw new DomainException($"岗位编码长度不能超过 {MAX_POST_CODE_LENGTH} 个字符");
        }
        if (string.IsNullOrWhiteSpace(postName))
        {
            throw new DomainException("岗位名称不能为空");
        }
        if (postName.Length > MAX_POST_NAME_LENGTH)
        {
            throw new DomainException($"岗位名称长度不能超过 {MAX_POST_NAME_LENGTH} 个字符");
        }
        if (postCategory is { Length: > MAX_POST_CATEGORY_LENGTH })
        {
            throw new DomainException($"类别编码长度不能超过 {MAX_POST_CATEGORY_LENGTH} 个字符");
        }
    }
}
