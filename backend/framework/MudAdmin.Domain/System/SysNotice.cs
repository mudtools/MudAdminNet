namespace MudAdmin.Domain.System;

/// <summary>
/// 通知公告聚合（sys_notice）。
/// 不变量：标题必填且 ≤50；属性 setter 仅为 FreeSql 映射保留，业务代码走工厂与行为方法。
/// </summary>
public class SysNotice : AuditableEntity, IAggregateRoot
{
    /// <summary>公告标题长度上限（源 @Size(max=50)）</summary>
    public const int MaxNoticeTitleLength = 50;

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

    /// <summary>新增公告（对应源 insertNotice）</summary>
    public static SysNotice Create(string? noticeTitle, string? noticeType, string? noticeContent,
        string? status, string? remark)
    {
        ValidateTitle(noticeTitle);
        return new SysNotice
        {
            NoticeTitle = noticeTitle!,
            NoticeType = noticeType ?? string.Empty,
            NoticeContent = noticeContent,
            Status = status ?? "0",
            Remark = remark
        };
    }

    /// <summary>修改公告（对应源 updateNotice；null 字段不参与 SET）</summary>
    public void UpdateDetails(string? noticeTitle, string? noticeType, string? noticeContent,
        string? status, string? remark)
    {
        ValidateTitle(noticeTitle);
        if (noticeTitle is not null)
        {
            NoticeTitle = noticeTitle;
        }
        if (noticeType is not null)
        {
            NoticeType = noticeType;
        }
        if (noticeContent is not null)
        {
            NoticeContent = noticeContent;
        }
        if (status is not null)
        {
            Status = status;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
    }

    private static void ValidateTitle(string? noticeTitle)
    {
        if (noticeTitle is null)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(noticeTitle))
        {
            throw new DomainException("公告标题不能为空");
        }
        if (noticeTitle.Length > MaxNoticeTitleLength)
        {
            throw new DomainException($"公告标题不能超过 {MaxNoticeTitleLength} 个字符");
        }
    }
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

/// <summary>用户消息已读记录（sys_message_read）；复合主键保证同一用户、同一消息仅一条记录。</summary>
public class SysMessageRead : AuditableEntity
{
    /// <summary>用户ID（仅由当前登录用户写入）</summary>
    public long UserId { get; set; }

    /// <summary>消息ID</summary>
    public long MessageId { get; set; }

    /// <summary>首次阅读时间</summary>
    public DateTime ReadAt { get; set; }

    /// <summary>创建首次已读记录；重复标记由持久化层的唯一键与存在即跳过语义保证幂等</summary>
    public static SysMessageRead Create(long userId, long messageId, DateTime readAt)
    {
        if (userId <= 0)
        {
            throw new DomainException("用户ID必须大于 0");
        }
        if (messageId <= 0)
        {
            throw new DomainException("消息ID必须大于 0");
        }

        return new SysMessageRead
        {
            UserId = userId,
            MessageId = messageId,
            ReadAt = readAt
        };
    }
}
