namespace RuoYi.Api.Contracts.Dtos.System;

/// <summary>
/// 字典类型视图对象（对应源 SysDictTypeVo；字段与响应契约 1:1，dictId 经全局管线转字符串）。
/// </summary>
public class SysDictTypeVo
{
    /// <summary>字典主键</summary>
    public long DictId { get; set; }

    /// <summary>字典名称</summary>
    public string? DictName { get; set; }

    /// <summary>字典类型</summary>
    public string? DictType { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>
/// 字典类型业务对象（对应源 SysDictTypeBo；Controller 绑定入参，校验见 SysDictValidators）。
/// 同一个类同时承载列表筛选（dictName/dictType）与新增/修改表单。
/// </summary>
public class SysDictTypeBo
{
    /// <summary>字典主键（编辑必填）</summary>
    public long? DictId { get; set; }

    /// <summary>字典名称</summary>
    public string? DictName { get; set; }

    /// <summary>字典类型</summary>
    public string? DictType { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>
/// 字典数据视图对象（对应源 SysDictDataVo；字段与响应契约 1:1）。
/// </summary>
public class SysDictDataVo
{
    /// <summary>字典编码</summary>
    public long DictCode { get; set; }

    /// <summary>字典排序</summary>
    public int DictSort { get; set; }

    /// <summary>字典标签</summary>
    public string? DictLabel { get; set; }

    /// <summary>字典键值</summary>
    public string? DictValue { get; set; }

    /// <summary>字典类型</summary>
    public string? DictType { get; set; }

    /// <summary>样式属性（其他样式扩展）</summary>
    public string? CssClass { get; set; }

    /// <summary>表格回显样式</summary>
    public string? ListClass { get; set; }

    /// <summary>是否默认（Y是 N否）</summary>
    public string? IsDefault { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>
/// 字典数据业务对象（对应源 SysDictDataBo；Controller 绑定入参，校验见 SysDictValidators）。
/// 同一个类同时承载列表筛选（dictSort/dictLabel/dictType）与新增/修改表单；
/// createDept 由持久化 AOP 自动填充，不参与绑定。
/// </summary>
public class SysDictDataBo
{
    /// <summary>字典编码（编辑必填）</summary>
    public long? DictCode { get; set; }

    /// <summary>字典排序</summary>
    public int? DictSort { get; set; }

    /// <summary>字典标签</summary>
    public string? DictLabel { get; set; }

    /// <summary>字典键值</summary>
    public string? DictValue { get; set; }

    /// <summary>字典类型</summary>
    public string? DictType { get; set; }

    /// <summary>样式属性（其他样式扩展）</summary>
    public string? CssClass { get; set; }

    /// <summary>表格回显样式</summary>
    public string? ListClass { get; set; }

    /// <summary>是否默认（Y是 N否）</summary>
    public string? IsDefault { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>
/// 字典类型通用 DTO（对应源 ruoyi-common-core 的 DictTypeDTO，供跨模块只读消费方使用）。
/// </summary>
public class DictTypeDto
{
    /// <summary>字典主键</summary>
    public long DictId { get; set; }

    /// <summary>字典名称</summary>
    public string? DictName { get; set; }

    /// <summary>字典类型</summary>
    public string? DictType { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>
/// 字典数据通用 DTO（对应源 ruoyi-common-core 的 DictDataDTO，供跨模块只读消费方使用）。
/// </summary>
public class DictDataDto
{
    /// <summary>字典标签</summary>
    public string? DictLabel { get; set; }

    /// <summary>字典键值</summary>
    public string? DictValue { get; set; }

    /// <summary>是否默认（Y是 N否）</summary>
    public string? IsDefault { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}