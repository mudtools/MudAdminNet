using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Domain.AI;

/// <summary>AI 模型聚合（sys_ai_model）：运营层可热更的模型清单。不变量：model_key 合法唯一、端点须绝对 http(s)、仅启用项可设默认、每类型最多一个默认；api_key 列加密，DTO 不得回传。</summary>
public partial class SysAiModel : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>模型标识最大长度（前端选择值 + 请求参数值）</summary>
    public const int MaxModelKeyLength = 50;

    public const int MaxDisplayNameLength = 100;

    public const int MaxProviderLength = 50;

    public const int MaxBaseUrlLength = 255;

    /// <summary>密文列长度（密文膨胀后留足余量）</summary>
    public const int MaxApiKeyLength = 1000;

    public const int MaxModelNameLength = 100;

    public const int MaxSystemPromptLength = 2000;

    public const int MaxRemarkLength = 500;

    public const int MinTimeoutSeconds = 5;

    public const int MaxTimeoutSeconds = 600;

    public const int DefaultTimeoutSeconds = 60;

    /// <summary>模型级上下文上限（0 表示只使用智能体编排预算）</summary>
    public const int MaxContextMessagesLimit = 200;

    /// <summary>模型上下文窗口 token 上限取值上界（0 表示未配置）</summary>
    public const int MaxContextWindowTokensLimit = 10_000_000;

    /// <summary>每用户每日调用次数上限的取值上界（防止误填天文数字）</summary>
    public const int MaxDailyCallLimit = 100_000;

    /// <summary>每用户每日 token 上限的取值上界</summary>
    public const int MaxDailyTokenLimit = 100_000_000;

    public const string ChatModelType = AiModelTypes.Chat;

    public const string EmbeddingModelType = AiModelTypes.Embedding;

    public const string RerankModelType = AiModelTypes.Rerank;

    public const int MaxModelTypeLength = 20;

    /// <summary>降级链最大层数（有序重试，超过视为配置误填）</summary>
    public const int MaxFallbackChainLength = 3;

    /// <summary>降级链 JSON 长度上限（层数 × 标识长度 + 分隔符）</summary>
    public const int MaxFallbackChainJsonLength = 300;

    /// <summary>分词资产标识列宽（文件名或绝对路径，留足余量）</summary>
    public const int MaxTokenizerAssetIdLength = 255;

    /// <summary>Embedding 输入窗口未配置时的 provider 约定默认值（对齐主流 OpenAI 兼容端点）</summary>
    public const int DefaultEmbeddingMaxTokens = 8_192;

    /// <summary>Embedding 输入窗口取值上界（防止误填天文数字触发无意义裁剪）</summary>
    public const int MaxEmbeddingMaxTokens = 1_000_000;

    /// <summary>Embedding 单批条数下界（必须至少 1 条）</summary>
    public const int MinEmbeddingBatchSize = 1;

    /// <summary>Embedding 单批条数上界（供应商批量限制普遍在 64~256）</summary>
    public const int MaxEmbeddingBatchSize = 256;

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Storage;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>模型标识（唯一；用于请求参数与会话绑定，只允许小写字母/数字/-/_）</summary>
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>模型用途（Chat / Embedding / Rerank）</summary>
    public string ModelType { get; set; } = ChatModelType;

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

    /// <summary>上下文消息上限（0 = 只使用智能体编排预算；非 0 时与编排预算取较小值）</summary>
    public int MaxContextMessages { get; set; }

    /// <summary>上下文窗口 token 上限（0 = 未配置，按会话字符预算折算）</summary>
    public int ContextWindowTokens { get; set; }

    /// <summary>模型级兜底指令（仅当智能体发布快照的冻结提示词为空时生效，再空则回退 Ai:SystemPrompt）</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>是否支持工具调用（Y/N；N 时不挂任何工具，避免上游报错）</summary>
    public string SupportsTools { get; set; } = SystemConstants.Yes;

    /// <summary>是否支持图片输入（Y/N）：Y 时才允许携带图片附件，否则请求阶段显式拒绝；文本类附件不受限。</summary>
    public string SupportsVision { get; set; } = SystemConstants.No;

    /// <summary>是否支持结构化 JSON 输出（Y/N）：N 时发布体检拒绝声明 <c>structuredOutput</c> 的 LLM/Agent 节点。</summary>
    public string SupportsStructuredOutput { get; set; } = SystemConstants.No;

    /// <summary>是否支持推理档位/思考输出（Y/N）：N 时发布体检拒绝声明 <c>reasoningEffort</c>/<c>reasoningOutput</c> 的节点。</summary>
    public string SupportsReasoning { get; set; } = SystemConstants.No;

    /// <summary>Chat 采样温度（可空；有效范围 [0,2]）</summary>
    public double? Temperature { get; set; }

    /// <summary>Chat 核采样概率（可空；有效范围 (0,1]）</summary>
    public double? TopP { get; set; }

    /// <summary>Chat 最大输出 token 数（可空；必须为正整数）</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>Embedding 输出维度（可空；Embedding 模型必须为正整数）</summary>
    public int? Dimension { get; set; }

    /// <summary>
    /// 分词资产标识（仅 Embedding）：外部词表根目录（Ai:Rag:TokenizerAssetDirectory）下的
    /// <c>.tiktoken</c>/<c>.model</c>/<c>tokenizer.json</c> 文件名或绝对路径；空表示只用内置编码。
    /// </summary>
    public string? TokenizerAssetId { get; set; }

    /// <summary>Embedding 输入窗口 token 上限（仅 Embedding；空时按 provider 约定解析）</summary>
    public int? MaxTokens { get; set; }

    /// <summary>Embedding 单批最大条数（仅 Embedding；空时用全局 <c>Ai:Rag:EmbeddingBatchSize</c>）</summary>
    public int? BatchSize { get; set; }

    /// <summary>推理档位（可空；none/low/medium/high/extra_high，仅 Chat 可配置）</summary>
    public string? ReasoningEffort { get; set; }

    /// <summary>思考输出粒度（可空；none/summary/full，仅 Chat 可配置）</summary>
    public string? ReasoningOutput { get; set; }

    /// <summary>状态（0 启用 1 停用）</summary>
    public string Status { get; set; } = SystemConstants.Normal;

    /// <summary>是否默认模型（Y/N；同一模型类型最多一项为 Y）</summary>
    public string IsDefault { get; set; } = SystemConstants.No;

    /// <summary>有序降级链（JSON 字符串数组；空/null = 未配置）：主模型在“首字节前”失败时按顺序重试；每层合法性由用例层校验。</summary>
    public string? FallbackChainJson { get; set; }

    /// <summary>模型级默认：每用户每日调用次数上限（0 = 不限；仅 Chat 生效）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>模型级默认：每用户每日 token 上限（0 = 不限；仅 Chat 生效）</summary>
    public int DailyTokenLimit { get; set; }

    public string? Remark { get; set; }

    public bool IsEnabled => Status == SystemConstants.Normal;

    public bool IsDefaultModel => IsDefault == SystemConstants.Yes;

    /// <summary>是否允许挂载工具（仅 Chat 模型生效）</summary>
    public bool SupportsToolCalls => ModelType == ChatModelType && SupportsTools == SystemConstants.Yes;

    /// <summary>是否支持图片输入（视觉能力位，仅 Chat 模型生效）</summary>
    public bool SupportsImageInput => ModelType == ChatModelType && SupportsVision == SystemConstants.Yes;

    /// <summary>是否可用于结构化 JSON 输出（仅 Chat 模型生效）</summary>
    public bool CanUseStructuredOutput => ModelType == ChatModelType
                                          && SupportsStructuredOutput == SystemConstants.Yes;

    /// <summary>是否可用于推理档位/思考输出（仅 Chat 模型生效）</summary>
    public bool CanUseReasoning => ModelType == ChatModelType && SupportsReasoning == SystemConstants.Yes;

    public bool HasFallback => GetFallbackChain().Count > 0;

    /// <summary>解析降级链（持久化 JSON → 有序去重列表）</summary>
    public IReadOnlyList<string> GetFallbackChain() => ParseFallbackChain(FallbackChainJson);

    /// <summary>新增模型（唯一性与"同类型默认项互斥"由用例在事务内保证）</summary>
    public static SysAiModel Create(string? modelKey, string? modelType, string? displayName, string? provider,
        string? baseUrl, string? apiKey, string? modelName, int? timeoutSeconds, int? maxContextMessages,
        string? systemPrompt, string? supportsTools, string? status, string? isDefault, string? remark,
        IReadOnlyList<string>? fallbackChain = null, int? dailyCallLimit = null, int? dailyTokenLimit = null,
        string? supportsVision = null,
        double? temperature = null, double? topP = null, int? maxOutputTokens = null, int? dimension = null,
        string? reasoningEffort = null, string? reasoningOutput = null,
        int? contextWindowTokens = null,
        string? supportsStructuredOutput = null, string? supportsReasoning = null,
        string? tokenizerAssetId = null, int? maxTokens = null, int? batchSize = null)
    {
        ValidateModelKey(modelKey);
        ValidateEndpoint(baseUrl, modelName);
        ValidateTextLengths(provider, systemPrompt, remark);

        var key = modelKey!.Trim();
        var type = NormalizeModelType(modelType);
        if (type != ChatModelType && fallbackChain is { Count: > 0 })
        {
            throw new DomainException("仅 Chat 模型可配置降级链");
        }
        ValidateEmbeddingResourceConfiguration(type, tokenizerAssetId, maxTokens, batchSize);
        var tools = NormalizeCapabilityFlag(supportsTools, type == ChatModelType ? SystemConstants.Yes : SystemConstants.No);
        var vision = NormalizeCapabilityFlag(supportsVision, SystemConstants.No);
        var structured = NormalizeCapabilityFlag(supportsStructuredOutput, SystemConstants.No);
        var reasoningEnabled = NormalizeCapabilityFlag(supportsReasoning, SystemConstants.No);
        var effort = NormalizeReasoningEffort(reasoningEffort);
        var output = NormalizeReasoningOutput(reasoningOutput);
        ValidateConfiguration(type, tools, vision, structured, reasoningEnabled, temperature, topP,
            maxOutputTokens, dimension, effort, output);

        return new SysAiModel
        {
            ModelKey = key,
            ModelType = type,
            DisplayName = ResolveDisplayName(displayName, modelName!),
            Provider = TrimToNull(provider),
            BaseUrl = baseUrl!.Trim(),
            ApiKey = apiKey,
            ModelName = modelName!.Trim(),
            TimeoutSeconds = ClampTimeout(timeoutSeconds),
            MaxContextMessages = ClampContextMessages(maxContextMessages),
            ContextWindowTokens = ClampContextWindowTokens(contextWindowTokens),
            SystemPrompt = TrimToNull(systemPrompt),
            SupportsTools = tools,
            SupportsVision = vision,
            SupportsStructuredOutput = structured,
            SupportsReasoning = reasoningEnabled,
            Temperature = temperature,
            TopP = topP,
            MaxOutputTokens = maxOutputTokens,
            Dimension = dimension,
            TokenizerAssetId = type == EmbeddingModelType ? TrimToNull(tokenizerAssetId) : null,
            MaxTokens = type == EmbeddingModelType ? ResolveMaxTokens(maxTokens) : null,
            BatchSize = type == EmbeddingModelType ? ClampBatchSize(batchSize) : null,
            ReasoningEffort = effort,
            ReasoningOutput = output,
            Status = NormalizeStatus(status),
            IsDefault = NormalizeFlag(isDefault, SystemConstants.No),
            FallbackChainJson = SerializeFallbackChain(fallbackChain, key),
            DailyCallLimit = type == ChatModelType ? ClampCallLimit(dailyCallLimit) : 0,
            DailyTokenLimit = type == ChatModelType ? ClampTokenLimit(dailyTokenLimit) : 0,
            Remark = TrimToNull(remark)
        };
    }

    /// <summary>
    /// 修改模型（PUT 全量语义）：采样/推理参数与降级链 null = 清除；apiKey null/空 = 保持原值。
    /// 展示名/供应商/模型指令/备注 null = 不变、空串 = 清除；切换类型时清理新类型不支持的参数与能力位。
    /// </summary>
    public void UpdateDetails(string? displayName, string? provider, string? baseUrl, string? apiKey,
        string? modelName, int? timeoutSeconds, int? maxContextMessages, string? systemPrompt,
        string? supportsTools, string? remark, IReadOnlyList<string>? fallbackChain = null,
        int? dailyCallLimit = null, int? dailyTokenLimit = null,
        string? supportsVision = null, string? modelType = null, double? temperature = null, double? topP = null,
        int? maxOutputTokens = null, int? dimension = null, string? reasoningEffort = null,
        string? reasoningOutput = null, int? contextWindowTokens = null,
        string? supportsStructuredOutput = null, string? supportsReasoning = null,
        string? tokenizerAssetId = null, int? maxTokens = null, int? batchSize = null)
    {
        var nextBaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? BaseUrl : baseUrl.Trim();
        var nextModelName = string.IsNullOrWhiteSpace(modelName) ? ModelName : modelName.Trim();
        ValidateEndpoint(nextBaseUrl, nextModelName);
        ValidateTextLengths(provider, systemPrompt, remark);

        var nextType = modelType is null ? ModelType : NormalizeModelType(modelType);
        if (nextType != ChatModelType && fallbackChain is { Count: > 0 })
        {
            throw new DomainException("仅 Chat 模型可配置降级链");
        }
        // PUT 全量语义：null = 清空降级链
        var nextFallback = SerializeFallbackChain(fallbackChain, ModelKey);
        var nextTools = supportsTools is not null
            ? NormalizeCapabilityFlag(supportsTools)
            : (nextType == ChatModelType ? SupportsTools : SystemConstants.No);
        var nextVision = supportsVision is not null
            ? NormalizeCapabilityFlag(supportsVision)
            : (nextType == ChatModelType ? SupportsVision : SystemConstants.No);
        var nextStructured = supportsStructuredOutput is not null
            ? NormalizeCapabilityFlag(supportsStructuredOutput)
            : (nextType == ChatModelType ? SupportsStructuredOutput : SystemConstants.No);
        var nextReasoningEnabled = supportsReasoning is not null
            ? NormalizeCapabilityFlag(supportsReasoning)
            : (nextType == ChatModelType ? SupportsReasoning : SystemConstants.No);
        // PUT 全量语义：null = 清除该参数（回到供应商默认），不再沿用旧值
        var nextTemperature = nextType == ChatModelType ? temperature : null;
        var nextTopP = nextType == ChatModelType ? topP : null;
        var nextMaxOutputTokens = nextType == ChatModelType ? maxOutputTokens : null;
        var nextDimension = dimension ?? (nextType == EmbeddingModelType ? Dimension : null);
        ValidateEmbeddingResourceConfiguration(nextType, tokenizerAssetId ?? TokenizerAssetId, maxTokens,
            batchSize);
        var nextEffort = nextType == ChatModelType ? NormalizeReasoningEffort(reasoningEffort) : null;
        var nextOutput = nextType == ChatModelType ? NormalizeReasoningOutput(reasoningOutput) : null;
        ValidateConfiguration(nextType, nextTools, nextVision, nextStructured, nextReasoningEnabled,
            nextTemperature, nextTopP, nextMaxOutputTokens, nextDimension, nextEffort, nextOutput);

        BaseUrl = nextBaseUrl;
        ModelName = nextModelName;
        ModelType = nextType;
        SupportsTools = nextTools;
        SupportsVision = nextVision;
        SupportsStructuredOutput = nextStructured;
        SupportsReasoning = nextReasoningEnabled;
        Temperature = nextTemperature;
        TopP = nextTopP;
        MaxOutputTokens = nextMaxOutputTokens;
        Dimension = nextDimension;
        // PUT 语义：三个新增可选字段 null = 保持原值；显式空串 / 0 / 负数 = 清除。
        if (nextType != EmbeddingModelType || tokenizerAssetId is not null)
        {
            TokenizerAssetId = nextType == EmbeddingModelType ? TrimToNull(tokenizerAssetId) : null;
        }
        if (nextType != EmbeddingModelType || maxTokens.HasValue)
        {
            MaxTokens = nextType == EmbeddingModelType ? ResolveMaxTokens(maxTokens) : null;
        }
        if (nextType != EmbeddingModelType || batchSize.HasValue)
        {
            BatchSize = nextType == EmbeddingModelType ? ClampBatchSize(batchSize) : null;
        }
        ReasoningEffort = nextEffort;
        ReasoningOutput = nextOutput;
        FallbackChainJson = nextFallback;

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
        if (contextWindowTokens.HasValue)
        {
            ContextWindowTokens = ClampContextWindowTokens(contextWindowTokens);
        }
        if (systemPrompt is not null)
        {
            SystemPrompt = TrimToNull(systemPrompt);
        }
        // 非 Chat 模型不参与对话配额，直接清零避免残留配置误导
        DailyCallLimit = nextType == ChatModelType ? ClampCallLimit(dailyCallLimit ?? DailyCallLimit) : 0;
        DailyTokenLimit = nextType == ChatModelType ? ClampTokenLimit(dailyTokenLimit ?? DailyTokenLimit) : 0;
        if (remark is not null)
        {
            Remark = TrimToNull(remark);
        }
    }

    /// <summary>变更模型标识（格式同新增，唯一性由用例保证）：剔除降级链中指向旧标识的条目，避免改名后悬空。</summary>
    public void ChangeModelKey(string? modelKey)
    {
        ValidateModelKey(modelKey);
        var next = modelKey!.Trim();
        if (!string.IsNullOrWhiteSpace(FallbackChainJson))
        {
            var remaining = GetFallbackChain()
                .Where(item => !string.Equals(item, next, StringComparison.Ordinal))
                .ToArray();
            FallbackChainJson = SerializeFallbackChain(remaining, next);
        }
        ModelKey = next;
    }

    /// <summary>切换启停（停用默认模型由用例拒绝，不在此处放行）</summary>
    public void ChangeStatus(string? status) => Status = NormalizeStatus(status);

    public void MarkDefault(bool isDefault) => IsDefault = isDefault ? SystemConstants.Yes : SystemConstants.No;

    /// <summary>停用本类型的默认模型会让人无处可切，必须由用例拒绝</summary>
    public void EnsureCanDisable()
    {
        if (IsDefaultModel)
        {
            throw new DomainException($"默认{DescribeModelType(ModelType)}模型不可停用，请先将同类型其他模型设为默认");
        }
    }

    /// <summary>删除本类型的默认模型后无模型可兜底，必须由用例拒绝</summary>
    public void EnsureCanDelete()
    {
        if (IsDefaultModel)
        {
            throw new DomainException($"默认{DescribeModelType(ModelType)}模型不可删除，请先将同类型其他模型设为默认");
        }
    }

    /// <summary>模型类型合法性（大小写不敏感，落库统一为规范值）</summary>
    public static bool IsValidModelType(string? modelType)
        => TryNormalizeModelType(modelType, out _);

    /// <summary>模型类型归一化：Chat / Embedding / Rerank</summary>
    public static string NormalizeModelType(string? modelType)
    {
        if (!TryNormalizeModelType(modelType, out var normalized))
        {
            throw new DomainException("模型类型不能为空且仅支持 Chat、Embedding、Rerank");
        }
        return normalized;
    }

    private static bool TryNormalizeModelType(string? modelType, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(modelType))
        {
            return false;
        }
        var value = modelType.Trim();
        if (string.Equals(value, ChatModelType, StringComparison.OrdinalIgnoreCase))
        {
            normalized = ChatModelType;
            return true;
        }
        if (string.Equals(value, EmbeddingModelType, StringComparison.OrdinalIgnoreCase))
        {
            normalized = EmbeddingModelType;
            return true;
        }
        if (string.Equals(value, RerankModelType, StringComparison.OrdinalIgnoreCase))
        {
            normalized = RerankModelType;
            return true;
        }
        return false;
    }

    private static string DescribeModelType(string modelType)
        => modelType switch
        {
            ChatModelType => "对话（Chat）",
            EmbeddingModelType => "向量（Embedding）",
            RerankModelType => "重排（Rerank）",
            _ => modelType
        };

    private static void ValidateConfiguration(string modelType, string supportsTools, string supportsVision,
        string supportsStructuredOutput, string supportsReasoning, double? temperature, double? topP,
        int? maxOutputTokens, int? dimension, string? reasoningEffort, string? reasoningOutput)
    {
        if (temperature.HasValue && (!double.IsFinite(temperature.Value) || temperature.Value is < 0 or > 2))
        {
            throw new DomainException("采样温度必须在 0 到 2 之间");
        }
        if (topP.HasValue && (!double.IsFinite(topP.Value) || topP.Value is <= 0 or > 1))
        {
            throw new DomainException("核采样概率 TopP 必须大于 0 且不超过 1");
        }
        if (maxOutputTokens is <= 0)
        {
            throw new DomainException("最大输出 token 数必须大于 0");
        }
        if (dimension is <= 0)
        {
            throw new DomainException("输出维度必须大于 0");
        }
        if (modelType != ChatModelType && (temperature.HasValue || topP.HasValue || maxOutputTokens.HasValue))
        {
            throw new DomainException("仅 Chat 模型可配置采样参数");
        }
        if (modelType != ChatModelType
            && (supportsTools == SystemConstants.Yes || supportsVision == SystemConstants.Yes
                || supportsStructuredOutput == SystemConstants.Yes || supportsReasoning == SystemConstants.Yes))
        {
            throw new DomainException("仅 Chat 模型可启用工具、视觉、结构化输出或推理能力");
        }
        if (modelType == EmbeddingModelType && dimension is null)
        {
            throw new DomainException("Embedding 模型必须配置大于 0 的输出维度");
        }
        if (modelType != EmbeddingModelType && dimension.HasValue)
        {
            throw new DomainException("仅 Embedding 模型可配置输出维度");
        }
        if (modelType != ChatModelType
            && (reasoningEffort is not null || reasoningOutput is not null))
        {
            throw new DomainException("仅 Chat 模型可配置推理档位与思考输出");
        }
    }

    private static readonly string[] ReasoningEfforts = ["none", "low", "medium", "high", "extra_high"];
    private static readonly string[] ReasoningOutputs = ["none", "summary", "full"];

    /// <summary>推理档位归一：空 → null；非法取值拒绝。</summary>
    public static string? NormalizeReasoningEffort(string? value)
    {
        var trimmed = TrimToNull(value)?.ToLowerInvariant();
        if (trimmed is null)
        {
            return null;
        }
        return ReasoningEfforts.Contains(trimmed, StringComparer.Ordinal)
            ? trimmed
            : throw new DomainException("推理档位仅支持 none、low、medium、high、extra_high");
    }

    /// <summary>思考输出粒度归一：空 → null；非法取值拒绝。</summary>
    public static string? NormalizeReasoningOutput(string? value)
    {
        var trimmed = TrimToNull(value)?.ToLowerInvariant();
        if (trimmed is null)
        {
            return null;
        }
        return ReasoningOutputs.Contains(trimmed, StringComparer.Ordinal)
            ? trimmed
            : throw new DomainException("思考输出仅支持 none、summary、full");
    }

    /// <summary>模型标识合法性：仅要求可见 ASCII，只拦空白/控制字符（避免污染 Redis 计数键与日志）。</summary>
    public static bool IsValidModelKey(string? modelKey)
        => !string.IsNullOrWhiteSpace(modelKey) && ValidationPatterns.AiModelIdentifier().IsMatch(modelKey.Trim());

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
            throw new DomainException("模型标识不能包含空格、控制字符或中文，其余字符不限");
        }
    }

    /// <summary>端点与上游模型名校验（全仓唯一口径，保存与连通性测试共用）：非法输入抛 <see cref="DomainException"/>。</summary>
    public static void ValidateEndpoint(string? baseUrl, string? modelName)
    {
        if (string.IsNullOrWhiteSpace(modelName))
        {
            throw new DomainException("上游模型名不能为空");
        }
        if (modelName.Trim().Length > MaxModelNameLength)
        {
            throw new DomainException($"上游模型名不能超过 {MaxModelNameLength} 个字符");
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

    /// <summary>可选文本列长度校验（避免超长值穿透到数据库层变成 500）</summary>
    private static void ValidateTextLengths(string? provider, string? systemPrompt, string? remark)
    {
        if (!string.IsNullOrWhiteSpace(provider) && provider.Trim().Length > MaxProviderLength)
        {
            throw new DomainException($"供应商标识不能超过 {MaxProviderLength} 个字符");
        }
        if (!string.IsNullOrWhiteSpace(systemPrompt) && systemPrompt.Trim().Length > MaxSystemPromptLength)
        {
            throw new DomainException($"模型指令不能超过 {MaxSystemPromptLength} 个字符");
        }
        if (!string.IsNullOrWhiteSpace(remark) && remark.Trim().Length > MaxRemarkLength)
        {
            throw new DomainException($"备注不能超过 {MaxRemarkLength} 个字符");
        }
    }

    private static int ClampTimeout(int? timeoutSeconds)
    {
        var value = timeoutSeconds ?? DefaultTimeoutSeconds;
        return Math.Clamp(value, MinTimeoutSeconds, MaxTimeoutSeconds);
    }

    private static int ClampContextMessages(int? maxContextMessages)
        => Math.Clamp(maxContextMessages ?? 0, 0, MaxContextMessagesLimit);

    private static int ClampContextWindowTokens(int? value)
        => Math.Clamp(value ?? 0, 0, MaxContextWindowTokensLimit);

    private static int ClampCallLimit(int? value)
        => Math.Clamp(value ?? 0, 0, MaxDailyCallLimit);

    /// <summary>
    /// Embedding 资源位校验：分词资产/窗口/批量仅 Embedding 可配，且取值必须在护栏内。
    /// </summary>
    private static void ValidateEmbeddingResourceConfiguration(string modelType, string? tokenizerAssetId,
        int? maxTokens, int? batchSize)
    {
        if (!string.IsNullOrWhiteSpace(tokenizerAssetId))
        {
            if (modelType != EmbeddingModelType)
            {
                throw new DomainException("仅 Embedding 模型可配置分词资产");
            }
            if (tokenizerAssetId.Trim().Length > MaxTokenizerAssetIdLength)
            {
                throw new DomainException($"分词资产标识不能超过 {MaxTokenizerAssetIdLength} 个字符");
            }
        }
        if (maxTokens.HasValue && maxTokens.Value is <= 0 or > MaxEmbeddingMaxTokens)
        {
            throw new DomainException($"Embedding 输入窗口必须大于 0 且不超过 {MaxEmbeddingMaxTokens}");
        }
        if (batchSize.HasValue && batchSize.Value is < MinEmbeddingBatchSize or > MaxEmbeddingBatchSize)
        {
            throw new DomainException(
                $"Embedding 单批条数必须在 {MinEmbeddingBatchSize} 到 {MaxEmbeddingBatchSize} 之间");
        }
    }

    /// <summary>Embedding 窗口落库值：未配置保持 null，运行时按 provider 约定解析。</summary>
    private static int? ResolveMaxTokens(int? value)
        => value is > 0 ? Math.Clamp(value.Value, 1, MaxEmbeddingMaxTokens) : null;

    /// <summary>Embedding 批量落库值：未配置保持 null，运行时回退全局批量。</summary>
    private static int? ClampBatchSize(int? value)
        => value.HasValue ? Math.Clamp(value.Value, MinEmbeddingBatchSize, MaxEmbeddingBatchSize) : null;

    private static int ClampTokenLimit(int? value)
        => Math.Clamp(value ?? 0, 0, MaxDailyTokenLimit);

    /// <summary>降级链序列化：去空白项、去重保序、限制层数并拒绝自环；空集合 / null → null，目标合法性与环由用例层校验。</summary>
    public static string? SerializeFallbackChain(IReadOnlyList<string>? fallbackChain, string selfKey)
    {
        if (fallbackChain is null || fallbackChain.Count == 0)
        {
            return null;
        }

        var normalized = new List<string>(Math.Min(fallbackChain.Count, MaxFallbackChainLength));
        foreach (var item in fallbackChain)
        {
            var trimmed = TrimToNull(item);
            if (trimmed is null)
            {
                continue;
            }
            if (!IsValidModelKey(trimmed))
            {
                throw new DomainException("降级链模型标识格式不合法（不能包含空格、控制字符或中文）");
            }
            if (string.Equals(trimmed, selfKey, StringComparison.Ordinal))
            {
                throw new DomainException("降级链不能包含自身");
            }
            if (normalized.Contains(trimmed))
            {
                continue;
            }
            normalized.Add(trimmed);
        }

        if (normalized.Count == 0)
        {
            return null;
        }
        if (normalized.Count > MaxFallbackChainLength)
        {
            throw new DomainException($"降级链最多 {MaxFallbackChainLength} 层");
        }

        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        if (json.Length > MaxFallbackChainJsonLength)
        {
            throw new DomainException($"降级链序列化正文不能超过 {MaxFallbackChainJsonLength} 个字符");
        }
        return json;
    }

    /// <summary>解析降级链 JSON；空回落空集合，非法 JSON 直接拒绝。</summary>
    public static IReadOnlyList<string> ParseFallbackChain(string? fallbackChainJson)
    {
        if (string.IsNullOrWhiteSpace(fallbackChainJson))
        {
            return [];
        }
        try
        {
            var parsed = JsonSerializer.Deserialize<string[]>(fallbackChainJson, JsonOptions);
            return parsed ?? [];
        }
        catch (JsonException)
        {
            throw new DomainException("降级链 JSON 格式不合法");
        }
    }

    private static string NormalizeFlag(string? value, string fallback)
        => value is null ? fallback : (value.Trim() is "Y" or "y" ? SystemConstants.Yes : SystemConstants.No);

    private static string NormalizeCapabilityFlag(string? value, string fallback = SystemConstants.No)
    {
        if (value is null)
        {
            return fallback;
        }
        var trimmed = value.Trim();
        if (trimmed is "Y" or "y")
        {
            return SystemConstants.Yes;
        }
        if (trimmed is "N" or "n")
        {
            return SystemConstants.No;
        }
        throw new DomainException("工具、视觉、结构化输出或推理能力位只能为 Y 或 N");
    }

    private static string NormalizeStatus(string? status)
        => string.IsNullOrWhiteSpace(status)
            ? SystemConstants.Normal
            : (status.Trim() == SystemConstants.Disable ? SystemConstants.Disable : SystemConstants.Normal);

    private static string? TrimToNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

}
