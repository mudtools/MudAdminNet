using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// 模型模板预设（<c>sys_ai_provider_model_preset</c>；PRD-23 §3.3 / FR-5.11）：
/// 模型页「从模板快速填充」的后端唯一真源，替代前端静态预设。
/// <para>
/// 口径：同供应商内模型名唯一；Embedding 模板必须带正整数维度；Rerank 不得带维度（端点由后端补 /rerank）；
/// 仅 Chat 可声明 <see cref="SupportsTools"/>。
/// </para>
/// </summary>
public sealed class SysAiProviderModelPreset : AuditableEntity, IAggregateRoot
{
    public const int MaxProviderLength = 50;
    public const int MaxModelTypeLength = 20;
    public const int MaxModelNameLength = 200;
    public const int MaxBaseUrlLength = 500;
    public const int MaxDocsUrlLength = 1_000;

    public long Id { get; set; }

    /// <summary>供应商标识（如 openai/deepseek/qwen/ollama/zhipu）</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>模型用途（Chat/Embedding/Rerank）</summary>
    public string ModelType { get; set; } = string.Empty;

    /// <summary>上游模型名</summary>
    public string ModelName { get; set; } = string.Empty;

    /// <summary>向量维度（仅 Embedding 必填正整数）</summary>
    public int? Dimension { get; set; }

    /// <summary>是否支持工具调用（仅 Chat 可声明）</summary>
    public bool SupportsTools { get; set; }

    /// <summary>OpenAI 兼容根地址（可空，表示由用户填写）</summary>
    public string? BaseUrl { get; set; }

    /// <summary>官方文档链接（前端展示）</summary>
    public string? DocsUrl { get; set; }

    /// <summary>排序权重（小在前）</summary>
    public int Sort { get; set; }

    /// <summary>创建预设（用于种子与运营维护）。</summary>
    public static SysAiProviderModelPreset Create(string provider, string modelType, string modelName,
        int? dimension, bool supportsTools, string? baseUrl, string? docsUrl, int sort)
    {
        if (string.IsNullOrWhiteSpace(provider) || provider.Length > MaxProviderLength)
        {
            throw new DomainException("供应商不能为空且不超过 50 个字符");
        }
        if (string.IsNullOrWhiteSpace(modelName) || modelName.Length > MaxModelNameLength)
        {
            throw new DomainException("模型名不能为空且不超过 200 个字符");
        }
        var type = SysAiModel.NormalizeModelType(modelType);
        if (type == SysAiModel.EmbeddingModelType && dimension is not ( > 0))
        {
            throw new DomainException("Embedding 模板必须声明正整数维度");
        }
        if (type == SysAiModel.RerankModelType && dimension is not null and > 0)
        {
            throw new DomainException("Rerank 模板不得声明维度");
        }
        if (type != SysAiModel.ChatModelType && supportsTools)
        {
            throw new DomainException("仅 Chat 模板可声明支持工具");
        }

        return new SysAiProviderModelPreset
        {
            Provider = provider.Trim(),
            ModelType = type,
            ModelName = modelName.Trim(),
            Dimension = type == SysAiModel.EmbeddingModelType ? dimension : null,
            SupportsTools = supportsTools,
            BaseUrl = baseUrl,
            DocsUrl = docsUrl,
            Sort = sort
        };
    }
}
