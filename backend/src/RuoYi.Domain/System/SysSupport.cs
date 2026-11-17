namespace RuoYi.Domain.System;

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