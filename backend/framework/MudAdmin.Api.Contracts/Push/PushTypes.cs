namespace MudAdmin.Api.Contracts.Push;

/// <summary>
/// 推送消息类型常量（对应源 PushTypeEnum）。
/// </summary>
public static class PushType
{
    /// <summary>通用消息</summary>
    public const string Message = "message";

    /// <summary>通知公告</summary>
    public const string Notice = "notice";

    /// <summary>大模型消息</summary>
    public const string Llm = "llm";

    /// <summary>自定义消息</summary>
    public const string Custom = "custom";
}

/// <summary>
/// 推送消息来源常量（对应源 PushSourceEnum）。
/// </summary>
public static class PushSource
{
    /// <summary>后端系统消息</summary>
    public const string Backend = "backend";

    /// <summary>通知公告</summary>
    public const string Notice = "notice";

    /// <summary>工作流</summary>
    public const string Workflow = "workflow";

    /// <summary>大模型</summary>
    public const string Llm = "llm";

    /// <summary>客户端消息</summary>
    public const string Client = "client";
}