using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 岗位视图对象（字段与响应契约 1:1）。
/// deptName 由 [Translation] 在响应写出前回填（源 @Translation(DEPT_ID_TO_NAME, mapper="deptId")）。
/// </summary>
public class SysPostVo
{
    /// <summary>岗位ID</summary>
    [ExcelColumn("岗位序号", Order = 1)]
    public long PostId { get; set; }

    /// <summary>部门id</summary>
    public long DeptId { get; set; }

    /// <summary>岗位编码</summary>
    [ExcelColumn("岗位编码", Order = 2)]
    public string? PostCode { get; set; }

    /// <summary>岗位名称</summary>
    [ExcelColumn("岗位名称", Order = 3)]
    public string? PostName { get; set; }

    /// <summary>岗位类别编码</summary>
    [ExcelColumn("岗位类别", Order = 4)]
    public string? PostCategory { get; set; }

    /// <summary>显示顺序</summary>
    [ExcelColumn("岗位排序", Order = 5)]
    public int PostSort { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    [ExcelColumn("状态", Order = 6, DictType = "sys_normal_disable")]
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    [ExcelColumn("创建时间", Order = 7)]
    public DateTime? CreateTime { get; set; }

    /// <summary>部门名称（翻译回填）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }

    /// <summary>乐观锁版本号（详情回显，编辑提交回传做强 CAS）</summary>
    public int? Version { get; set; }
}

/// <summary>
/// 岗位业务对象（Controller 绑定入参，校验见 SysPostValidators）。
/// 同一类同时承载列表筛选（postCode/postCategory/postName/status/deptId/belongDeptId）与新增/修改表单。
/// </summary>
public class SysPostBo
{
    /// <summary>岗位ID（编辑必填）</summary>
    public long? PostId { get; set; }

    /// <summary>部门id（单部门筛选 / 新增修改必填）</summary>
    public long? DeptId { get; set; }

    /// <summary>归属部门id（部门树搜索，取该部门及其下级）</summary>
    public long? BelongDeptId { get; set; }

    /// <summary>岗位编码</summary>
    public string? PostCode { get; set; }

    /// <summary>岗位名称</summary>
    public string? PostName { get; set; }

    /// <summary>岗位类别编码</summary>
    public string? PostCategory { get; set; }

    /// <summary>显示顺序</summary>
    public int? PostSort { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>乐观锁版本号（编辑提交回传，强 CAS 期望版本）</summary>
    public int? Version { get; set; }
}
