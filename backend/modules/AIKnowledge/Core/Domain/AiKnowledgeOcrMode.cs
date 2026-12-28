namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 知识文档解析档位：<see cref="Basic"/> 跟随全局 OCR 预算；<see cref="Enhanced"/> 用更高 DPI、更多页数与更长时长；
/// <see cref="Vision"/> 在增强档基础上把仍不可读的页交给视觉模型转录。
/// <para>
/// 默认 <see cref="Enhanced"/>：知识库的价值在于可检索内容，扫描件缺页造成的召回缺失比多花 OCR 预算代价更高。
/// </para>
/// </summary>
public static class AiKnowledgeOcrMode
{
    /// <summary>基础档：文字层 + 全局配置的 OCR 页数/时长预算。</summary>
    public const string Basic = "Basic";

    /// <summary>增强档：更高渲染 DPI、更多 OCR 页数与更长时长预算。</summary>
    public const string Enhanced = "Enhanced";

    /// <summary>视觉档：增强档预算 + 不可读页经视觉模型转录（受部署开关与页数/时长预算约束）。</summary>
    public const string Vision = "Vision";

    /// <summary>默认档位（库级默认与文档级缺省均取此值）。</summary>
    public const string Default = Enhanced;

    /// <summary>判断是否为已知解析档位（大小写不敏感）。</summary>
    public static bool IsValid(string? mode)
        => string.Equals(mode, Basic, StringComparison.OrdinalIgnoreCase)
           || string.Equals(mode, Enhanced, StringComparison.OrdinalIgnoreCase)
           || string.Equals(mode, Vision, StringComparison.OrdinalIgnoreCase);

    /// <summary>把档位归一到规范写法；未知值回退到默认档位。</summary>
    public static string Normalize(string? mode)
    {
        if (string.Equals(mode, Basic, StringComparison.OrdinalIgnoreCase))
        {
            return Basic;
        }
        return string.Equals(mode, Vision, StringComparison.OrdinalIgnoreCase) ? Vision : Default;
    }

    /// <summary>视觉转录档位（增强预算 + 不可读页视觉补录）。</summary>
    public static bool IsVision(string? mode) => string.Equals(mode, Vision, StringComparison.OrdinalIgnoreCase);
}
