namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 参数配置视图对象（对应源 SysConfigVo；字段与响应契约 1:1，configId 经全局管线转字符串）。
/// </summary>
public class SysConfigVo
{
    /// <summary>参数主键</summary>
    public long ConfigId { get; set; }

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

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>
/// 参数配置业务对象（对应源 SysConfigBo；Controller 绑定入参，字段校验见 SysConfigValidator）。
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