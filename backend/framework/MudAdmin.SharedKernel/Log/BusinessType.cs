namespace MudAdmin.SharedKernel.Log;

/// <summary>
/// 业务操作类型（对应源 org.dromara.common.log.enums.BusinessType）。
/// 编码与源端一致，落库 sys_oper_log.business_type，前端按字典回显。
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
    Clean = 9
}
