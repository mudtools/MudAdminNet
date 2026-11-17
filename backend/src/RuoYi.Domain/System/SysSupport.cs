using RuoYi.Domain.Common;

namespace RuoYi.Domain.System;

/// <summary>字典类型表（sys_dict_type）</summary>
public class SysDictType : AuditableEntity
{
    /// <summary>字典主键</summary>
    public long DictId { get; set; }

    /// <summary>字典名称</summary>
    public string? DictName { get; set; } = string.Empty;

    /// <summary>字典类型</summary>
    public string? DictType { get; set; } = string.Empty;

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>字典数据表（sys_dict_data）</summary>
public class SysDictData : AuditableEntity
{
    /// <summary>字典编码</summary>
    public long DictCode { get; set; }

    /// <summary>字典排序</summary>
    public int DictSort { get; set; }

    /// <summary>字典标签</summary>
    public string? DictLabel { get; set; } = string.Empty;

    /// <summary>字典键值</summary>
    public string? DictValue { get; set; } = string.Empty;

    /// <summary>字典类型</summary>
    public string? DictType { get; set; } = string.Empty;

    /// <summary>样式属性（其他样式扩展）</summary>
    public string? CssClass { get; set; }

    /// <summary>表格回显样式</summary>
    public string? ListClass { get; set; }

    /// <summary>是否默认（Y是 N否）</summary>
    public string? IsDefault { get; set; } = "N";

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>参数配置表（sys_config）</summary>
public class SysConfig : AuditableEntity
{
    /// <summary>参数主键</summary>
    public long ConfigId { get; set; }

    /// <summary>参数名称</summary>
    public string? ConfigName { get; set; } = string.Empty;

    /// <summary>参数键名</summary>
    public string? ConfigKey { get; set; } = string.Empty;

    /// <summary>参数键值</summary>
    public string? ConfigValue { get; set; } = string.Empty;

    /// <summary>系统内置（Y是 N否）</summary>
    public string? ConfigType { get; set; } = "N";

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>通知公告表（sys_notice）</summary>
public class SysNotice : AuditableEntity
{
    /// <summary>公告ID</summary>
    public long NoticeId { get; set; }

    /// <summary>公告标题</summary>
    public string NoticeTitle { get; set; } = string.Empty;

    /// <summary>公告类型（1通知 2公告）</summary>
    public string NoticeType { get; set; } = string.Empty;

    /// <summary>公告内容</summary>
    public string? NoticeContent { get; set; }

    /// <summary>公告状态（0正常 1关闭）</summary>
    public string? Status { get; set; } = "0";

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>消息记录表（sys_message）</summary>
public class SysMessage : AuditableEntity
{
    /// <summary>消息ID</summary>
    public long MessageId { get; set; }

    /// <summary>消息分组(system/notice/workflow)</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>消息类型</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>消息来源</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>标题</summary>
    public string? Title { get; set; } = string.Empty;

    /// <summary>摘要消息</summary>
    public string? Message { get; set; } = string.Empty;

    /// <summary>详细内容</summary>
    public string? Content { get; set; }

    /// <summary>扩展数据JSON</summary>
    public string? DataJson { get; set; }

    /// <summary>前端跳转路径</summary>
    public string? Path { get; set; }

    /// <summary>目标用户ID串，0表示全局</summary>
    public string? SendUserIds { get; set; } = "0";
}