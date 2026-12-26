namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// AI 模型视图：密钥**永不回明文**，只回掩码与"是否已配置"。
/// </summary>
public class SysAiModelVo
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>模型标识（前端选择值与请求参数值）</summary>
    public string? ModelKey { get; set; }

    /// <summary>模型类型（Chat / Embedding / Rerank）</summary>
    public string? ModelType { get; set; }

    /// <summary>展示名</summary>
    public string? DisplayName { get; set; }

    /// <summary>供应商标识</summary>
    public string? Provider { get; set; }

    /// <summary>OpenAI 兼容根地址</summary>
    public string? BaseUrl { get; set; }

    /// <summary>密钥掩码（如 sk-****abcd；未配置为 null）</summary>
    public string? ApiKeyMasked { get; set; }

    /// <summary>是否已配置密钥</summary>
    public bool HasApiKey { get; set; }

    /// <summary>上游模型名</summary>
    public string? ModelName { get; set; }

    /// <summary>单次请求超时（秒）</summary>
    public int TimeoutSeconds { get; set; }

    /// <summary>上下文消息上限（0 = 只使用智能体编排预算）</summary>
    public int MaxContextMessages { get; set; }

    /// <summary>上下文窗口 token 上限（0 = 未配置，按会话字符预算折算）</summary>
    public int ContextWindowTokens { get; set; }

    /// <summary>模型级兜底指令（智能体冻结提示词为空时生效）</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>是否支持工具调用（Y/N）</summary>
    public string? SupportsTools { get; set; }

    /// <summary>是否支持图片输入（Y/N；对话页据此允许图片附件）</summary>
    public string? SupportsVision { get; set; }

    /// <summary>是否支持结构化 JSON 输出（Y/N；发布体检据此核对 LLM/Agent 节点声明）</summary>
    public string? SupportsStructuredOutput { get; set; }

    /// <summary>是否支持推理档位/思考输出（Y/N；发布体检据此核对 LLM 节点声明）</summary>
    public string? SupportsReasoning { get; set; }

    /// <summary>Chat 采样温度（可空；有效范围 [0,2]）</summary>
    public double? Temperature { get; set; }

    /// <summary>Chat 核采样概率（可空；有效范围 (0,1]）</summary>
    public double? TopP { get; set; }

    /// <summary>Chat 最大输出 token 数（可空；必须为正整数）</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>Embedding 输出维度（Embedding 模型必填且必须为正整数）</summary>
    public int? Dimension { get; set; }

    /// <summary>分词资产标识（仅 Embedding；外部词表文件名或绝对路径，空 = 只用内置编码）</summary>
    public string? TokenizerAssetId { get; set; }

    /// <summary>Embedding 输入窗口 token 上限（仅 Embedding；空时按 provider 约定解析）</summary>
    public int? MaxTokens { get; set; }

    /// <summary>Embedding 单批最大条数（仅 Embedding；空时用全局批量）</summary>
    public int? BatchSize { get; set; }

    /// <summary>推理档位（可空；仅 Chat）</summary>
    public string? ReasoningEffort { get; set; }

    /// <summary>思考输出粒度（可空；仅 Chat）</summary>
    public string? ReasoningOutput { get; set; }

    /// <summary>状态（0 启用 1 停用）</summary>
    public string? Status { get; set; }

    /// <summary>是否默认（Y/N）</summary>
    public string? IsDefault { get; set; }

    /// <summary>有序降级链（≤3 层；空 = 未配置降级；替代原单层 FallbackModelKey）</summary>
    public IReadOnlyList<string>? FallbackChain { get; set; }

    /// <summary>模型级默认：每用户每日调用次数上限（0 = 不限；仅 Chat 生效）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>模型级默认：每用户每日 token 上限（0 = 不限；仅 Chat 生效）</summary>
    public int DailyTokenLimit { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }
}

/// <summary>AI 模型业务对象（新增/修改/启停/设默认共用；<c>ApiKey</c> 留空 = 保持原值）</summary>
public class SysAiModelBo
{
    /// <summary>主键（编辑/启停/设默认必填）</summary>
    public long? Id { get; set; }

    /// <summary>模型标识（新增必填；只允许小写字母/数字/-/_）</summary>
    public string? ModelKey { get; set; }

    /// <summary>模型类型（新增必填；修改 null = 不变）</summary>
    public string? ModelType { get; set; }

    /// <summary>展示名（空则回退上游模型名）</summary>
    public string? DisplayName { get; set; }

    /// <summary>供应商标识</summary>
    public string? Provider { get; set; }

    /// <summary>OpenAI 兼容根地址（含 /v1）</summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// 密钥（修改时留空 = 保持原值）。
    /// 新增时允许留空，但**仅本地/内网端点（回环、私网、单标签主机名、.local）可用**：
    /// 本地推理（Ollama / LM Studio / vLLM）不校验 Authorization；公网端点留空会在对话与
    /// 连通性测试时明确提示"未配置密钥"。
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>上游模型名</summary>
    public string? ModelName { get; set; }

    /// <summary>单次请求超时（秒，默认 60）</summary>
    public int? TimeoutSeconds { get; set; }

    /// <summary>上下文消息上限（0 = 只使用智能体编排预算）</summary>
    public int? MaxContextMessages { get; set; }

    /// <summary>上下文窗口 token 上限（0 = 未配置，按会话字符预算折算）</summary>
    public int? ContextWindowTokens { get; set; }

    /// <summary>模型级兜底指令（智能体冻结提示词为空时生效）</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>是否支持工具调用（Y/N，Chat 默认 Y，其他类型只能为 N）</summary>
    public string? SupportsTools { get; set; }

    /// <summary>是否支持图片输入（Y/N，默认 N；仅 Chat 可为 Y）</summary>
    public string? SupportsVision { get; set; }

    /// <summary>是否支持结构化 JSON 输出（Y/N，默认 N；仅 Chat 可为 Y）</summary>
    public string? SupportsStructuredOutput { get; set; }

    /// <summary>是否支持推理档位/思考输出（Y/N，默认 N；仅 Chat 可为 Y）</summary>
    public string? SupportsReasoning { get; set; }

    /// <summary>Chat 采样温度（可空；有效范围 [0,2]；修改 null = 清除，恢复供应商默认）</summary>
    public double? Temperature { get; set; }

    /// <summary>Chat 核采样概率（可空；有效范围 (0,1]；修改 null = 清除，恢复供应商默认）</summary>
    public double? TopP { get; set; }

    /// <summary>Chat 最大输出 token 数（可空；必须为正整数；修改 null = 清除，恢复供应商默认）</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>Embedding 输出维度（可空；Embedding 必填且必须为正整数）</summary>
    public int? Dimension { get; set; }

    /// <summary>分词资产标识（仅 Embedding；修改 null = 保持原值，空串 = 清除）</summary>
    public string? TokenizerAssetId { get; set; }

    /// <summary>Embedding 输入窗口 token 上限（仅 Embedding；修改 null = 保持原值，0/负数 = 清除）</summary>
    public int? MaxTokens { get; set; }

    /// <summary>Embedding 单批最大条数（仅 Embedding；修改 null = 保持原值，0/负数 = 清除）</summary>
    public int? BatchSize { get; set; }

    /// <summary>推理档位（可空；none/low/medium/high/extra_high；修改 null = 清除；仅 Chat）</summary>
    public string? ReasoningEffort { get; set; }

    /// <summary>思考输出粒度（可空；none/summary/full；修改 null = 清除；仅 Chat）</summary>
    public string? ReasoningOutput { get; set; }

    /// <summary>状态（0 启用 1 停用）</summary>
    public string? Status { get; set; }

    /// <summary>是否默认（Y/N）</summary>
    public string? IsDefault { get; set; }

    /// <summary>
    /// 降级模型标识：主模型在"首字节前"失败时单层降级到该模型；
    /// 修改时 null/空串 = 清除；仅 Chat 模型可配置。目标必须存在、启用且为 Chat。
    /// </summary>
    /// <summary>有序降级链（≤3 层；null/空 = 清除降级；仅 Chat 可配）</summary>
    public IReadOnlyList<string>? FallbackChain { get; set; }

    /// <summary>模型级默认：每用户每日调用次数上限（0/不传 = 不限；仅 Chat 生效）</summary>
    public int? DailyCallLimit { get; set; }

    /// <summary>模型级默认：每用户每日 token 上限（0/不传 = 不限；仅 Chat 生效）</summary>
    public int? DailyTokenLimit { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>
/// AI 模型列表筛选器（独立于 Bo：避免 OpenAPI 把新增/修改业务字段全暴露成 query 参数）。
/// </summary>
public class SysAiModelQueryBo
{
    /// <summary>模型标识（模糊）</summary>
    public string? ModelKey { get; set; }

    /// <summary>展示名（模糊）</summary>
    public string? DisplayName { get; set; }

    /// <summary>模型类型（Chat / Embedding / Rerank，精确匹配）</summary>
    public string? ModelType { get; set; }

    /// <summary>状态（0 启用 1 停用）</summary>
    public string? Status { get; set; }
}
