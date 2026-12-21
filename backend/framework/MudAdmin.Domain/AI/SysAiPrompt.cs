using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// AI 提示词资产（sys_ai_prompt）。PromptKey 创建后稳定不变，正文与模型指令分离；
/// 已发布智能体保存正文快照，因此后续修改或逻辑删除不影响历史版本。
/// </summary>
public sealed partial class SysAiPrompt : ConcurrencyEntity, IAggregateRoot
{
    public const int MaxPromptKeyLength = 100;
    public const int MaxNameLength = 100;
    public const int MaxContentLength = 100_000;
    public const int MaxRemarkLength = 500;

    private static readonly Regex KeyPattern = GetKeyPatternRegex();

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>稳定键（全局唯一，创建后不可修改）</summary>
    public string PromptKey { get; set; } = string.Empty;

    /// <summary>展示名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>提示词正文（保留用户输入的空白与换行）</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    public static SysAiPrompt Create(string? promptKey, string? name, string? content, string? remark)
    {
        var key = NormalizeKey(promptKey);
        return new SysAiPrompt
        {
            PromptKey = key,
            Name = NormalizeName(name),
            Content = NormalizeContent(content),
            Remark = NormalizeRemark(remark)
        };
    }

    /// <summary>修改展示信息与正文；稳定键不参与编辑，避免已发布快照的引用含义漂移。</summary>
    public void UpdateDetails(string? name, string? content, string? remark)
    {
        Name = NormalizeName(name);
        Content = NormalizeContent(content);
        Remark = NormalizeRemark(remark);
    }

    public static bool IsValidKey(string? promptKey)
        => !string.IsNullOrWhiteSpace(promptKey) && promptKey.Trim().Length <= MaxPromptKeyLength
           && KeyPattern.IsMatch(promptKey.Trim());

    public static string NormalizeKey(string? promptKey)
    {
        if (string.IsNullOrWhiteSpace(promptKey))
        {
            throw new DomainException("提示词标识不能为空");
        }

        var key = promptKey.Trim();
        if (key.Length > MaxPromptKeyLength || !KeyPattern.IsMatch(key))
        {
            throw new DomainException("提示词标识只允许小写字母、数字、点、连字符与下划线，且必须以字母开头");
        }
        return key;
    }

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("提示词名称不能为空");
        }

        var value = name.Trim();
        if (value.Length > MaxNameLength)
        {
            throw new DomainException($"提示词名称不能超过 {MaxNameLength} 个字符");
        }
        return value;
    }

    private static string NormalizeContent(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new DomainException("提示词正文不能为空");
        }
        if (content.Length > MaxContentLength)
        {
            throw new DomainException($"提示词正文不能超过 {MaxContentLength} 个字符");
        }
        return content;
    }

    private static string? NormalizeRemark(string? remark)
    {
        if (string.IsNullOrWhiteSpace(remark))
        {
            return null;
        }
        var value = remark.Trim();
        return value.Length > MaxRemarkLength ? value[..MaxRemarkLength] : value;
    }

    [GeneratedRegex("^[a-z][a-z0-9._-]*$", RegexOptions.Compiled)]
    private static partial Regex GetKeyPatternRegex();
}
