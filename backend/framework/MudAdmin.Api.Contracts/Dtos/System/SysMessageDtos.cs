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
}

/// <summary>消息盒子（对应源 SysMessageBoxVo：按分组返回最近消息）</summary>
public class SysMessageBoxVo
{
    /// <summary>系统消息</summary>
    public List<SysMessageVo> SystemList { get; set; } = [];

    /// <summary>通知公告</summary>
    public List<SysMessageVo> NoticeList { get; set; } = [];

    /// <summary>工作流消息</summary>
    public List<SysMessageVo> WorkflowList { get; set; } = [];
}
