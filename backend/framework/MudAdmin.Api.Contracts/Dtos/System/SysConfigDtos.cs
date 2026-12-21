using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 参数配置视图对象（字段与响应契约 1:1，configId 经全局管线转字符串）。
/// </summary>
public class SysConfigVo
{
    /// <summary>参数主键</summary>
    [ExcelColumn("参数主键", Order = 1)]
    public long ConfigId { get; set; }

    /// <summary>参数名称</summary>
    [ExcelColumn("参数名称", Order = 2)]
    public string? ConfigName { get; set; }

    /// <summary>参数键名</summary>
    [ExcelColumn("参数键名", Order = 3)]
    public string? ConfigKey { get; set; }

    /// <summary>参数键值</summary>
    [ExcelColumn("参数键值", Order = 4)]
    public string? ConfigValue { get; set; }

    /// <summary>系统内置（Y是 N否）</summary>
    [ExcelColumn("系统内置", Order = 5, ReadConverterExp = "Y=是,N=否")]
    public string? ConfigType { get; set; }

    /// <summary>备注</summary>
    [ExcelColumn("备注", Order = 6)]
    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    [ExcelColumn("创建时间", Order = 7)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>
/// 参数配置业务对象（Controller 绑定入参，字段校验见 SysConfigValidator）。
/// </summary>
public class SysConfigBo
{
    /// <summary>参数主键（编辑必填；updateByKey 场景为空，按 configKey 更新）</summary>
    public long? ConfigId { get; set; }

    /// <summary>参数名称</summary>
    public string? ConfigName { get; set; }

    /// <summary>参数键名</summary>
    public string? ConfigKey { get; set; }

    /// <summary>参数键值</summary>
    public string? ConfigValue { get; set; }

    /// <summary>系统内置（Y是 N否）</summary>
    public string? ConfigType { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}