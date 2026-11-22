using System.Text.RegularExpressions;

using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Domain.System;

/// <summary>
/// AI 模型聚合（sys_ai_model；docs/ai-config-remediation-plan.md §5）：
/// 运营层可热更的模型清单，取代原 appsettings 的 Ai:BaseUrl/ApiKey/Model 单模型槽位。
/// 不变量：model_key 合法且唯一、端点必须是绝对 http(s)、只有启用项可设默认、同一时刻最多一个默认。
/// <c>api_key</c> 由 [EncryptField] 列加密（读取解密后才是明文），任何 DTO 都不得回传。
/// </summary>
public partial class SysAiModel : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>模型标识最大长度（前端选择值 + 请求参数值）</summary>
    public const int MaxModelKeyLength = 50;

    /// <summary>展示名最大长度</summary>
    public const int MaxDisplayNameLength = 100;

    /// <summary>供应商标识最大长度</summary>
    public const int MaxProviderLength = 50;

    /// <summary>端点最大长度</summary>
    public const int MaxBaseUrlLength = 255;

    /// <summary>密文列长度（密文膨胀后留足余量）</summary>
    public const int MaxApiKeyLength = 1000;

    /// <summary>上游模型名最大长度</summary>
    public const int MaxModelNameLength = 100;

    /// <summary>模型级指令最大长度</summary>
    public const int MaxSystemPromptLength = 2000;

    /// <summary>备注最大长度</summary>
    public const int MaxRemarkLength = 500;

    /// <summary>单次请求超时下限（秒）</summary>
    public const int MinTimeoutSeconds = 5;

    /// <summary>单次请求超时上限（秒）</summary>
    public const int MaxTimeoutSeconds = 600;

    /// <summary>默认超时（秒）</summary>
    public const int DefaultTimeoutSeconds = 60;

    /// <summary>模型级上下文上限（0 表示继承 Ai:MaxMessages）</summary>
    public const int MaxContextMessagesLimit = 200;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>模型标识（唯一；用于请求参数与会话绑定，只允许小写字母/数字/-/_）</summary>
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>展示名（空则回退上游模型名）</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>供应商标识（openai/deepseek/qwen/ollama；仅展示与统计，不做分支）</summary>
    public string? Provider { get; set; }

    /// <summary>OpenAI 兼容根地址（含 /v1）</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>API 密钥（列加密；接口永不回明文，空值表示保持原值）</summary>
    [EncryptField(Algorithm = EncryptAlgorithm.Aes)]
    public string? ApiKey { get; set; }

    /// <summary>传给上游的 model 参数（如 deepseek-chat）</summary>
    public string ModelName { get; set; } = string.Empty;

    /// <summary>单次请求超时（秒）；运行时取 min(本值, Ai:TimeoutSeconds)</summary>
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>上下文消息上限（0 = 继承 Ai:MaxMessages；非 0 时只能更小）</summary>
    public int MaxContextMessages { get; set; }

    /// <summary>模型级指令（空则继承 Ai:SystemPrompt）</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>是否支持工具调用（Y/N；N 时不挂任何工具，避免上游报错）</summary>
    public string SupportsTools { get; set; } = SystemConstants.Yes;

    /// <summary>状态（0 启用 1 停用）</summary>
    public string Status { get; set; } = SystemConstants.Normal;

    /// <summary>是否默认模型（Y/N；同一时刻最多一项为 Y）</summary>
    public string IsDefault { get; set; } = SystemConstants.No;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否启用</summary>
    public bool IsEnabled => Status == SystemConstants.Normal;

    /// <summary>是否默认</summary>
    public bool IsDefaultModel => IsDefault == SystemConstants.Yes;

    /// <summary>是否允许挂载工具</summary>
    public bool SupportsToolCalls => SupportsTools == SystemConstants.Yes;

    /// <summary>新增模型（对应源端 insertBo；唯一性与"默认项互斥"由用例在事务内保证）</summary>
    public static SysAiModel Create(string? modelKey, string? displayName, string? provider, string? baseUrl,
        string? apiKey, string? modelName, int? timeoutSeconds, int? maxContextMessages, string? systemPrompt,
        string? supportsTools, string? status, string? isDefault, string? remark)
    {
        ValidateModelKey(modelKey);
        ValidateEndpoint(baseUrl, modelName);

        return new SysAiModel
        {
            ModelKey = modelKey!.Trim(),
            DisplayName = ResolveDisplayName(displayName, modelName!),
            Provider = TrimToNull(provider),
            BaseUrl = baseUrl!.Trim(),
            ApiKey = apiKey,
            ModelName = modelName!.Trim(),
            TimeoutSeconds = ClampTimeout(timeoutSeconds),
            MaxContextMessages = ClampContextMessages(maxContextMessages),
            SystemPrompt = TrimToNull(systemPrompt),
            SupportsTools = NormalizeFlag(supportsTools, SystemConstants.Yes),
            Status = NormalizeStatus(status),
            IsDefault = NormalizeFlag(isDefault, SystemConstants.No),
            Remark = TrimToNull(remark)
        };
    }

    /// <summary>
    /// 修改模型（对应源端 updateBo）：null 字段不参与变更；
    /// <c>apiKey</c> 为 null 或空串表示"保持原值"（显式实现，避免误清空密钥）。
    /// </summary>
    public void UpdateDetails(string? displayName, string? provider, string? baseUrl, string? apiKey,
        string? modelName, int? timeoutSeconds, int? maxContextMessages, string? systemPrompt,
        string? supportsTools, string? remark)
    {
        var nextBaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? BaseUrl : baseUrl.Trim();
        var nextModelName = string.IsNullOrWhiteSpace(modelName) ? ModelName : modelName.Trim();
        ValidateEndpoint(nextBaseUrl, nextModelName);

        BaseUrl = nextBaseUrl;
        ModelName = nextModelName;

        if (displayName is not null)
        {
            DisplayName = ResolveDisplayName(displayName, ModelName);
        }
        if (provider is not null)
        {
            Provider = TrimToNull(provider);
        }
        if (!string.IsNullOrEmpty(apiKey))
        {
            ApiKey = apiKey;
        }
        if (timeoutSeconds.HasValue)
        {
            TimeoutSeconds = ClampTimeout(timeoutSeconds);
        }
        if (maxContextMessages.HasValue)
        {
            MaxContextMessages = ClampContextMessages(maxContextMessages);
        }
        if (systemPrompt is not null)
        {
            SystemPrompt = TrimToNull(systemPrompt);
        }
        if (supportsTools is not null)
        {
            SupportsTools = NormalizeFlag(supportsTools, SystemConstants.Yes);
        }
        if (remark is not null)
        {
            Remark = TrimToNull(remark);
        }
    }

    /// <summary>变更模型标识（仍走同一套格式校验；唯一性由用例在事务内保证）</summary>
    public void ChangeModelKey(string? modelKey)
    {
        ValidateModelKey(modelKey);
        ModelKey = modelKey!.Trim();
    }

    /// <summary>切换启停（停用默认模型由用例拒绝，不在此处放行）</summary>
    public void ChangeStatus(string? status) => Status = NormalizeStatus(status);

    /// <summary>标记默认/非默认</summary>
    public void MarkDefault(bool isDefault) => IsDefault = isDefault ? SystemConstants.Yes : SystemConstants.No;

    /// <summary>停用默认模型会让人无处可切，必须由用例拒绝</summary>
    public void EnsureCanDisable()
    {
        if (IsDefaultModel)
        {
            throw new DomainException("默认模型不可停用，请先将其他模型设为默认");
        }
    }

    /// <summary>默认模型删除后无模型可兜底，必须由用例拒绝</summary>
    public void EnsureCanDelete()
    {
        if (IsDefaultModel)
        {
            throw new DomainException("默认模型不可删除，请先将其他模型设为默认");
        }
    }

    /// <summary>模型标识合法性（用于 Redis 键/日志，避免分隔符注入）</summary>
    public static bool IsValidModelKey(string? modelKey)
        => !string.IsNullOrWhiteSpace(modelKey) && ModelKeyPattern().IsMatch(modelKey.Trim());

    /// <summary>模型标识校验（空/超长/非法字符统一报业务错误）</summary>
    public static void ValidateModelKey(string? modelKey)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            throw new DomainException("模型标识不能为空");
        }
        if (modelKey.Trim().Length > MaxModelKeyLength)
        {
            throw new DomainException($"模型标识不能超过 {MaxModelKeyLength} 个字符");
        }
        if (!IsValidModelKey(modelKey))
        {
            throw new DomainException("模型标识只允许小写字母、数字、连字符与下划线，且不能以连字符/下划线开头");
        }
    }

    private static void ValidateEndpoint(string? baseUrl, string? modelName)
    {
        if (string.IsNullOrWhiteSpace(modelName))
        {
            throw new DomainException("上游模型名不能为空");
        }
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new DomainException("模型端点不能为空");
        }
        if (baseUrl.Trim().Length > MaxBaseUrlLength)
        {
            throw new DomainException($"模型端点不能超过 {MaxBaseUrlLength} 个字符");
        }
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new DomainException("模型端点必须是 http/https 绝对地址（如 https://api.deepseek.com/v1）");
        }
    }

    private static string ResolveDisplayName(string? displayName, string modelName)
    {
        var trimmed = TrimToNull(displayName) ?? modelName;
        return trimmed.Length > MaxDisplayNameLength ? trimmed[..MaxDisplayNameLength] : trimmed;
    }

    private static int ClampTimeout(int? timeoutSeconds)
    {
        var value = timeoutSeconds ?? DefaultTimeoutSeconds;
        return Math.Clamp(value, MinTimeoutSeconds, MaxTimeoutSeconds);
    }

    private static int ClampContextMessages(int? maxContextMessages)
        => Math.Clamp(maxContextMessages ?? 0, 0, MaxContextMessagesLimit);

    private static string NormalizeFlag(string? value, string fallback)
        => value is null ? fallback : (value.Trim() is "Y" or "y" ? SystemConstants.Yes : SystemConstants.No);

    private static string NormalizeStatus(string? status)
        => string.IsNullOrWhiteSpace(status)
            ? SystemConstants.Normal
            : (status.Trim() == SystemConstants.Disable ? SystemConstants.Disable : SystemConstants.Normal);

    private static string? TrimToNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]*$", RegexOptions.Compiled)]
    private static partial Regex ModelKeyPattern();
}
