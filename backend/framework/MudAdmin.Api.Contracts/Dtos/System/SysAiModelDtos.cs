namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// AI 模型视图（对应源端 Vo 口径）：密钥**永不回明文**，只回掩码与"是否已配置"。
/// </summary>
public class SysAiModelVo
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>模型标识（前端选择值与请求参数值）</summary>
    public string? ModelKey { get; set; }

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

    /// <summary>上下文消息上限（0 = 继承 Ai:MaxMessages）</summary>
    public int MaxContextMessages { get; set; }

    /// <summary>模型级指令（空 = 继承 Ai:SystemPrompt）</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>是否支持工具调用（Y/N）</summary>
    public string? SupportsTools { get; set; }

    /// <summary>是否支持图片输入（Y/N；对话页据此允许图片附件）</summary>
    public string? SupportsVision { get; set; }

    /// <summary>状态（0 启用 1 停用）</summary>
    public string? Status { get; set; }

    /// <summary>是否默认（Y/N）</summary>
    public string? IsDefault { get; set; }

    /// <summary>降级模型标识（空 = 未配置降级链）</summary>
    public string? FallbackModelKey { get; set; }

    /// <summary>每用户每日调用上限（0 = 不限）</summary>
    public int DailyQuota { get; set; }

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

    /// <summary>上下文消息上限（0 = 继承 Ai:MaxMessages）</summary>
    public int? MaxContextMessages { get; set; }

    /// <summary>模型级指令（空 = 继承 Ai:SystemPrompt）</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>是否支持工具调用（Y/N，默认 Y）</summary>
    public string? SupportsTools { get; set; }

    /// <summary>是否支持图片输入（Y/N，默认 N；开启后对话页才允许图片附件）</summary>
    public string? SupportsVision { get; set; }

    /// <summary>状态（0 启用 1 停用）</summary>
    public string? Status { get; set; }

    /// <summary>是否默认（Y/N）</summary>
    public string? IsDefault { get; set; }

    /// <summary>
    /// 降级模型标识（P3）：主模型在"首字节前"失败时单层降级到该模型；
    /// 修改时 null = 不变，空串 = 清除。目标必须存在且启用。
    /// </summary>
    public string? FallbackModelKey { get; set; }

    /// <summary>每用户每日调用上限（0/不传 = 不限）</summary>
    public int? DailyQuota { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>
/// AI 模型列表筛选器（独立于 Bo：避免 OpenAPI 把一个 15 字段的 Bo 全暴露成 query 参数）。
/// </summary>
public class SysAiModelQueryBo
{
    /// <summary>模型标识（模糊）</summary>
    public string? ModelKey { get; set; }

    /// <summary>展示名（模糊）</summary>
    public string? DisplayName { get; set; }

    /// <summary>状态（0 启用 1 停用）</summary>
    public string? Status { get; set; }
}
