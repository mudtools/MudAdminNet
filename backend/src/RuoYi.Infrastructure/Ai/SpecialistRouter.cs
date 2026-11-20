using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// 专家路由（docs §5.8）：确定性关键词分类，把请求分派到「运维专家」或「通用助手」。
/// 为什么不用 MAF Handoff：Handoff 需要模型输出 <c>handoff_to_*</c> 工具调用（多一次模型决策且依赖模型遵从度）；
/// 这里对已知领域用关键词做零成本路由，命中率可控、行为可测试。
/// 若要语义级路由，后续可切 Handoff/条件分支工作流（见 docs/ai-maf-integration.md §5.3）。
/// </summary>
public static class SpecialistRouter
{
    /// <summary>运维专家标识</summary>
    public const string Ops = "ops";

    /// <summary>通用助手标识</summary>
    public const string General = "general";

    /// <summary>按关键词判定意图（空文本走通用）</summary>
    public static string Route(string? text, AiOptions settings)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return General;
        }

        return settings.OpsKeywords.Any(keyword =>
            !string.IsNullOrWhiteSpace(keyword)
            && text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            ? Ops
            : General;
    }
}
