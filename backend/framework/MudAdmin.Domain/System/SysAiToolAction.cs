namespace MudAdmin.Domain.System;

/// <summary>
/// AI 工具动作（sys_ai_tool_action；docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.5）：
/// 承载“提议 + 确认”两阶段写工具的<b>待确认提案</b>。
/// <para>
/// 口径约定：
/// <list type="bullet">
/// <item>模型只能写入 Pending 提案，<b>不得</b>直接写业务数据；真正落库由用户确认端点执行；</item>
/// <item>提案与 <see cref="UserId"/> 唯一绑定，越权查询按不存在处理；</item>
/// <item>Pending 超过 <see cref="ExpireTime"/> 即失效，由确认/取消端点惰性标记为 Expired；</item>
/// <item><see cref="PayloadJson"/> 只存动作参数（如文档草稿内容），不存文件字节。</item>
/// </list>
/// </para>
/// </summary>
public class SysAiToolAction : AuditableEntity
{
    /// <summary>状态：待确认</summary>
    public const string StatusPending = "Pending";

    /// <summary>状态：已确认（动作已执行）</summary>
    public const string StatusConfirmed = "Confirmed";

    /// <summary>状态：已取消</summary>
    public const string StatusCancelled = "Cancelled";

    /// <summary>状态：已过期（超过有效期未处理）</summary>
    public const string StatusExpired = "Expired";

    /// <summary>状态列最大长度</summary>
    public const int StatusMaxLength = 16;

    /// <summary>工具键最大长度（与 <c>sys_ai_tool_authorization.tool_key</c> 同口径）</summary>
    public const int ToolKeyMaxLength = 200;

    /// <summary>会话标识最大长度（与 <c>sys_ai_chat_session.session_id</c> 一致）</summary>
    public const int SessionIdMaxLength = 64;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>发起提案的会话标识（仅用于审计与排查）</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>归属用户（所有查询必须带上，越权按不存在处理）</summary>
    public long UserId { get; set; }

    /// <summary>工具授权键（如 <c>business:propose_document</c>）</summary>
    public string ToolKey { get; set; } = string.Empty;

    /// <summary>动作参数（JSON；确认时由执行方反序列化）</summary>
    public string PayloadJson { get; set; } = string.Empty;

    /// <summary>状态（Pending / Confirmed / Cancelled / Expired）</summary>
    public string Status { get; set; } = StatusPending;

    /// <summary>有效期截止时间（UTC）</summary>
    public DateTime ExpireTime { get; set; }
}
