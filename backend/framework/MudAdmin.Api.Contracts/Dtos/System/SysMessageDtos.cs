namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 消息视图对象（对应源 SysMessageVo）。
/// data 为 dataJson 反序列化后的对象（源端 parseData），保持 JSON 结构不丢字段。
/// </summary>
public class SysMessageVo
{
    /// <summary>消息ID</summary>
    public long MessageId { get; set; }

    /// <summary>消息分组（system/notice/workflow）</summary>
    public string? Category { get; set; }

    /// <summary>消息类型</summary>
    public string? Type { get; set; }

    /// <summary>消息来源</summary>
    public string? Source { get; set; }

    /// <summary>标题</summary>
    public string? Title { get; set; }

    /// <summary>摘要消息</summary>
    public string? Message { get; set; }

    /// <summary>详细内容</summary>
    public string? Content { get; set; }

    /// <summary>扩展数据（源 dataJson 解析为对象）</summary>
    public object? Data { get; set; }

    /// <summary>前端跳转路径</summary>
    public string? Path { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>当前用户是否已读</summary>
    public bool IsRead { get; set; }

    /// <summary>当前用户首次阅读时间</summary>
    public DateTime? ReadAt { get; set; }
}

/// <summary>当前分类、当前页的消息盒子</summary>
public class SysMessageBoxVo
{
    /// <summary>当前页消息</summary>
    public List<SysMessageVo> List { get; set; } = [];

    /// <summary>是否还有下一页</summary>
    public bool HasMore { get; set; }

    /// <summary>当前分类在消息窗口内的未读数量</summary>
    public long UnreadCount { get; set; }
}

/// <summary>消息盒子查询参数</summary>
/// <summary>批量已读请求（用户身份仅取当前登录用户，不接受请求传入）</summary>
public sealed class SysMessageReadBatchBo
{
    /// <summary>消息 ID 列表</summary>
    public List<long> MessageIds { get; set; } = [];
}
