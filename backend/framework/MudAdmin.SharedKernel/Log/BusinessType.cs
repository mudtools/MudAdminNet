namespace MudAdmin.SharedKernel.Log;

/// <summary>
/// 业务操作类型（对应源 org.dromara.common.log.enums.BusinessType）。
/// 0–9 与源端一致；<see cref="Query"/>=10 是本仓库扩展值（源端把查询归入 Other，
/// 导致 sys_oper_log.business_type 长期为 0、列表无法区分查询与其它动作）。
/// 落库 sys_oper_log.business_type，前端按字典 sys_oper_type 回显。
/// </summary>
public enum BusinessType
{
    /// <summary>其它</summary>
    Other = 0,

    /// <summary>新增</summary>
    Insert = 1,

    /// <summary>修改</summary>
    Update = 2,

    /// <summary>删除</summary>
    Delete = 3,

    /// <summary>授权</summary>
    Grant = 4,

    /// <summary>导出</summary>
    Export = 5,

    /// <summary>导入</summary>
    Import = 6,

    /// <summary>强退</summary>
    Force = 7,

    /// <summary>生成代码</summary>
    GenCode = 8,

    /// <summary>清空数据</summary>
    Clean = 9,

    /// <summary>查询（本仓库扩展：只读请求统一归此类，不再落 Other）</summary>
    Query = 10
}
