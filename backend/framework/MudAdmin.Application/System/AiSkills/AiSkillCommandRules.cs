using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System;

/// <summary>技能命令的无状态规则：功能开关、文本归一化与基准版本校验。</summary>
internal static class AiSkillCommandRules
{
    internal static void EnsureFeatureEnabled(AiSkillOptions options)
    {
        if (!options.Enabled)
        {
            throw new ServiceException("技能功能未启用");
        }
    }

    internal static string NormalizeContent(string? content)
    {
        var normalized = (content ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (normalized.Length == 0)
        {
            throw new ServiceException("SKILL.md 正文不能为空");
        }
        if (normalized.Length > SysAiSkillVersion.MaxSkillMdChars)
        {
            throw new ServiceException($"SKILL.md 正文不能超过 {SysAiSkillVersion.MaxSkillMdChars} 个字符");
        }
        return normalized;
    }

    internal static string NormalizeDescription(string? description)
    {
        var normalized = (description ?? string.Empty).Trim();
        if (normalized.Length == 0)
        {
            throw new ServiceException("技能描述不能为空");
        }
        if (normalized.Contains('\n') || normalized.Contains('\r'))
        {
            throw new ServiceException("技能描述不能包含换行");
        }
        if (normalized.Length > SysAiSkillVersion.MaxDescriptionLength)
        {
            throw new ServiceException($"技能描述不能超过 {SysAiSkillVersion.MaxDescriptionLength} 个字符");
        }
        return normalized;
    }

    internal static string? NormalizeRemark(string? remark)
    {
        var normalized = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim();
        if (normalized is { Length: > SysAiSkillVersion.MaxRemarkLength })
        {
            throw new ServiceException($"备注不能超过 {SysAiSkillVersion.MaxRemarkLength} 个字符");
        }
        return normalized;
    }

    internal static async Task EnsureCurrentBaseAsync(ISysAiSkillVersionRepository versionRepository,
        long skillId, long baseVersionId, CancellationToken ct)
    {
        var baseVersion = await versionRepository.GetForUpdateAsync(baseVersionId, ct)
                          ?? throw new ServiceException("基准版本不存在或已删除");
        if (baseVersion.SkillId != skillId)
        {
            throw new ServiceException("基准版本不属于该技能");
        }
        var latest = await versionRepository.GetLatestAsync(skillId, ct)
                     ?? throw new ServiceException("技能不存在可用版本");
        if (latest.Id != baseVersion.Id)
        {
            throw new ServiceException("技能已被更新，请刷新后重试");
        }
    }
}
