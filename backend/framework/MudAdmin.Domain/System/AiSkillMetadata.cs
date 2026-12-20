using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Domain.System;

/// <summary>
/// 技能结构化元数据（frontmatter 可选字段，随版本快照冻结）：
/// 意图 / 标签 / 优先级 / 工具依赖 / 权限依赖 / MCP 依赖提示 / 参数化变量白名单。
/// 仅承载声明，不执行；存在性校验（工具键 / 权限码 / MCP 服务）由应用层按可装配端口补充。
/// </summary>
[NonPersistentDomainType]
public sealed record AiSkillMetadata
{
    public const int MaxTags = 10;
    public const int MaxIntents = 10;
    public const int MaxBoundTools = 20;
    public const int MaxRequiredPermissions = 10;
    public const int MaxMcpServerIds = 10;
    public const int MaxVariables = 20;
    public const int MaxVariableLength = 50;
    public const int MaxItemChars = 100;
    public const int MaxToolKeyChars = 200;
    public const int MaxVersionChars = 50;

    private static readonly Regex VariableNamePattern = new("^[a-z][a-z0-9_]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Storage;

    /// <summary>技能自述版本（仅展示用，区别于平台 version_no）</summary>
    public string? Version { get; init; }

    /// <summary>标签（路由与冲突检测用）</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>意图（路由与冲突检测用）</summary>
    public IReadOnlyList<string> Intents { get; init; } = [];

    /// <summary>优先级：预算裁剪时的排序依据，默认 0，越大越优先</summary>
    public int Priority { get; init; }

    /// <summary>声明的工具依赖（必须是已注册工具键）</summary>
    public IReadOnlyList<string> BoundTools { get; init; } = [];

    /// <summary>声明的权限依赖（必须是已登记权限码）</summary>
    public IReadOnlyList<string> RequiredPermissions { get; init; } = [];

    /// <summary>MCP 服务依赖提示（本期只体检提示，不驱动装配）</summary>
    public IReadOnlyList<string> McpServerIds { get; init; } = [];

    /// <summary>参数化变量白名单（仅用于 {{var}} 替换）</summary>
    public IReadOnlyList<string> Variables { get; init; } = [];

    /// <summary>空元数据（旧包兼容口径）。</summary>
    public static AiSkillMetadata Empty { get; } = new();

    /// <summary>是否未声明任何字段。</summary>
    public bool IsEmpty
    {
        get
        {
            return string.IsNullOrWhiteSpace(Version)
                   && Tags.Count == 0 && Intents.Count == 0 && BoundTools.Count == 0
                   && RequiredPermissions.Count == 0 && McpServerIds.Count == 0
                   && Variables.Count == 0 && Priority == 0;
        }
    }

    /// <summary>序列化为存储 JSON（空元数据返回 null）。</summary>
    public string? Serialize()
    {
        if (IsEmpty)
        {
            return null;
        }
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    /// <summary>解析存储 JSON；空 / 损坏一律回落空元数据（历史行与脏数据不阻断运行期）。</summary>
    public static AiSkillMetadata Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Empty;
        }
        try
        {
            return JsonSerializer.Deserialize<AiSkillMetadata>(json, JsonOptions) ?? Empty;
        }
        catch (JsonException)
        {
            return Empty;
        }
    }

    /// <summary>结构校验（不含工具键 / 权限码 / MCP 服务的存在性）：返回中文诊断列表，空表示通过。</summary>
    public IReadOnlyList<string> Validate()
    {
        var issues = new List<string>();
        if (Version is { Length: > MaxVersionChars })
        {
            issues.Add($"元数据 version 不能超过 {MaxVersionChars} 个字符");
        }
        AddListIssues(issues, nameof(Tags), Tags, MaxTags, MaxItemChars);
        AddListIssues(issues, nameof(Intents), Intents, MaxIntents, MaxItemChars);
        AddListIssues(issues, nameof(BoundTools), BoundTools, MaxBoundTools, MaxToolKeyChars);
        AddListIssues(issues, nameof(RequiredPermissions), RequiredPermissions, MaxRequiredPermissions,
            MaxItemChars);
        AddListIssues(issues, nameof(McpServerIds), McpServerIds, MaxMcpServerIds, MaxItemChars);

        if (Variables.Count > MaxVariables)
        {
            issues.Add($"元数据 variables 最多 {MaxVariables} 项");
        }
        else
        {
            foreach (var variable in Variables)
            {
                if (string.IsNullOrWhiteSpace(variable) || variable.Length > MaxVariableLength)
                {
                    issues.Add($"参数化变量名不能超过 {MaxVariableLength} 个字符：{variable}");
                }
                else if (!VariableNamePattern.IsMatch(variable))
                {
                    issues.Add($"参数化变量名只能包含小写字母、数字与下划线，且以字母开头：{variable}");
                }
            }
        }

        return issues;
    }

    /// <summary>校验并抛出首个诊断（领域创建入口使用）。</summary>
    public void EnsureValid()
    {
        var issues = Validate();
        if (issues.Count > 0)
        {
            throw new DomainException(string.Join("；", issues));
        }
    }

    private static void AddListIssues(List<string> issues, string field, IReadOnlyList<string> values,
        int maxCount, int maxChars)
    {
        if (values.Count > maxCount)
        {
            issues.Add($"元数据 {field} 最多 {maxCount} 项");
            return;
        }
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                issues.Add($"元数据 {field} 不能包含空项");
            }
            else if (value.Length > maxChars)
            {
                issues.Add($"元数据 {field} 单项不能超过 {maxChars} 个字符：{value}");
            }
        }
    }
}
