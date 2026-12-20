using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// 技能运行事件：装配期装载/裁剪与对话期「技能引导工具」归因，追加写入、不改写。
/// <para>独立于 <c>sys_ai_usage</c>（后者只记模型调用计费），用于技能页指标统计。</para>
/// </summary>
public sealed class SysAiSkillEvent : AuditableEntity
{
    /// <summary>事件类型列长度</summary>
    public const int MaxEventTypeLength = 32;

    /// <summary>工具名列长度（bound_tools 中的工具键）</summary>
    public const int MaxToolNameLength = 128;

    /// <summary>会话标识列长度</summary>
    public const int MaxSessionIdLength = 64;

    /// <summary>事件类型：本轮技能装配后实际装载进提示词</summary>
    public const string TypeLoad = "skill_load";

    /// <summary>事件类型：本轮技能装配因数量/字符预算被裁剪</summary>
    public const string TypeTrimmed = "skill_trimmed";

    /// <summary>事件类型：技能声明的依赖工具在本轮被成功调用（按轮去重）</summary>
    public const string TypeGuidedTool = "skill_guided_tool";

    public long Id { get; set; }

    /// <summary>技能资产 ID（数据隔离与指标聚合维度）</summary>
    public long SkillId { get; set; }

    /// <summary>技能版本行 ID（精确到发布冻结版本）</summary>
    public long SkillVersionId { get; set; }

    /// <summary>会话标识；列举/授权页等非对话场景为空</summary>
    public string? SessionId { get; set; }

    /// <summary>事件类型：skill_load / skill_trimmed / skill_guided_tool（见 Type* 常量）</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>引导归因命中的工具键（仅 skill_guided_tool 有值）</summary>
    public string? ToolName { get; set; }

    /// <summary>装载事件的注入字符数（仅 skill_load 有值）</summary>
    public int? Chars { get; set; }
}
