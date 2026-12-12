using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Domain.System;

/// <summary>
/// 提示词版本历史（sys_ai_prompt_version，docs/需求说明-05-AI.md §5.4）：追加写入，只读不改。
/// <para>
/// <b>为什么独立成表而不在主表存历史</b>：<c>sys_ai_prompt.version</c> 是乐观锁列，只用于并发与
/// 「引用版本比对」，不承载正文；历史需要「每一版正文 + 操作人 + 时间」的追加流，语义不同。
/// </para>
/// <para>
/// <b>回滚不物理回退</b>：回滚 = 把历史正文当作一次新的编辑提交，版本号继续 +1，历史行永不删除/覆盖。
/// </para>
/// </summary>
public sealed class SysAiPromptVersion : EntityBase
{
    /// <summary>主键（雪花）</summary>
    public long Id { get; set; }

    /// <summary>所属提示词</summary>
    public long PromptId { get; set; }

    /// <summary>版本号（与 <c>sys_ai_prompt.version</c> 同源；写入时取更新后的版本）</summary>
    public int Version { get; set; }

    /// <summary>该版本的名称快照</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>该版本的正文快照</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>该版本的备注快照</summary>
    public string? Remark { get; set; }

    /// <summary>操作人（由审计 AOP 按属性名自动填充）</summary>
    public long? CreateBy { get; set; }

    /// <summary>写入时间（由审计 AOP 按属性名自动填充）</summary>
    public DateTime? CreateTime { get; set; }

    public static SysAiPromptVersion Create(long promptId, int version, string? name, string? content,
        string? remark)
    {
        if (promptId <= 0)
        {
            throw new DomainException("提示词版本必须归属某条提示词");
        }
        if (version < 1)
        {
            throw new DomainException("提示词版本号必须大于零");
        }

        return new SysAiPromptVersion
        {
            PromptId = promptId,
            Version = version,
            Name = (name ?? string.Empty).Trim(),
            Content = content ?? string.Empty,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim()
        };
    }

    /// <summary>字符数（长度在前端展示，避免传输整段正文做统计）。</summary>
    public int ContentLength => Content.Length;
}
