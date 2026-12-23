using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.AI;

/// <summary>
/// AI 会话（sys_ai_chat_session；docs/需求说明-05-AI.md）：服务端历史是唯一真相，Redis 不再保存会话快照。
/// <para>
/// 口径：<see cref="SessionId"/> 由服务端生成（GUID）并与 <see cref="UserId"/> 唯一绑定，防越权续聊；
/// <see cref="ModelKey"/> 绑定创建时模型，切换即重置上下文、不复用历史；<see cref="LastMessageAt"/> 兼作活跃窗口与保留期清理依据，不复用 create_time。
/// 标题仅展示：首条用户正文前 30 字，无正文取首个附件名，再回落"新会话"。
/// </para>
/// </summary>
public class SysAiChatSession : LogicalDeleteEntity
{
    /// <summary>标题最大长度</summary>
    public const int TitleMaxLength = 30;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>归属用户（所有查询必须带上，越权按不存在处理）</summary>
    public long UserId { get; set; }

    /// <summary>对外会话标识（GUID，前端持有）</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>绑定的模型标识（切换模型即重置上下文）</summary>
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>绑定的智能体</summary>
    public long? AgentId { get; set; }

    /// <summary>绑定的智能体发布版本</summary>
    public long? AgentVersionId { get; set; }

    /// <summary>
    /// 会话检索作用域类型（<c>agent</c> / <c>knowledge</c>）；与 <see cref="ScopeId"/> 共同决定
    /// 本轮检索范围，变化即重置上下文。知识库作用域下 <see cref="ScopeId"/> 为知识库主键。
    /// </summary>
    public string ScopeKind { get; set; } = AiChatScopeKinds.Agent;

    /// <summary>作用域主体标识（智能体 ID 或知识库 ID）</summary>
    public long ScopeId { get; set; }

    /// <summary>
    /// 是否为子智能体链路会话：子智能体以独立 threadId（<c>{sessionId}_agent_{agentId}</c>）
    /// 执行，不落主会话历史；这类行仅供运行期上下文与审计，<b>不得出现在用户会话列表</b>。
    /// </summary>
    public bool IsSubAgentThread { get; set; }

    /// <summary>
    /// 是否为自动任务运行会话：由 AI 自动运行时创建（SessionId = runKey），
    /// 只供运行轨迹与审计使用，<b>不得出现在用户会话列表</b>；与子智能体同口径隐藏但语义不同。
    /// </summary>
    public bool IsAutomatedRun { get; set; }

    /// <summary>当前上下文代际；模型、智能体、版本或活跃窗口重置时递增</summary>
    public int ContextGeneration { get; set; }

    /// <summary>展示标题（首条用户正文前 30 字 / 首个附件名 / "新会话"）</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>上下文摘要：被裁剪历史的 LLM 要点，配合 <see cref="SummarySeq"/> 判定是否可复用</summary>
    public string? Summary { get; set; }

    /// <summary>摘要覆盖到的最大轮次 seq（库内摘要有效当且仅当 SummarySeq ≥ 本轮被裁剪内容的最大 seq）</summary>
    public long? SummarySeq { get; set; }

    /// <summary>最近一轮拼装上下文分类 token 快照 JSON；重置上下文时清空</summary>
    public string? ContextBreakdownJson { get; set; }

    /// <summary>已完成轮次（一轮 = 1 条 user + 1 条 assistant）</summary>
    public int TurnCount { get; set; }

    /// <summary>累计输入 token（用于展示与会话级成本归因）</summary>
    public int InputTokens { get; set; }

    /// <summary>累计输出 token</summary>
    public int OutputTokens { get; set; }

    /// <summary>最后一条消息时间（活跃窗口与清理依据）</summary>
    public DateTime LastMessageAt { get; set; }

    /// <summary>
    /// 生成会话标题：正文去换行并截断 30 字；正文为空时取首个附件名；仍为空回落到"新会话"。
    /// </summary>
    public static string BuildTitle(string? content, IEnumerable<string>? attachmentNames = null)
    {
        var text = Normalize(content);
        if (text.Length > 0)
        {
            return text.Length <= TitleMaxLength ? text : text[..TitleMaxLength];
        }

        var attachmentName = attachmentNames?
            .Select(Normalize)
            .FirstOrDefault(name => name.Length > 0);
        return string.IsNullOrEmpty(attachmentName) ? "新会话" : attachmentName;
    }

    /// <summary>把正文压成单行并去掉首尾空白</summary>
    private static string Normalize(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().ReplaceLineEndings(" ").Trim();
}
