namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 推理档位稳定码（映射 M.E.AI <c>ReasoningEffort</c>）：
/// 空值表示不启用思考；<c>none</c> 明确关闭；其余由适配器映射到框架枚举。
/// </summary>
public static class AiReasoningEfforts
{
    public const string None = "none";
    public const string Low = "low";
    public const string Medium = "medium";
    public const string High = "high";
    public const string ExtraHigh = "extra_high";

    /// <summary>合法取值（null 表示不配置，允许）</summary>
    public static bool IsValid(string? value)
        => value is null or None or Low or Medium or High or ExtraHigh;
}

/// <summary>思考输出粒度稳定码（映射 M.E.AI <c>ReasoningOutput</c>）。</summary>
public static class AiReasoningOutputs
{
    public const string None = "none";
    public const string Summary = "summary";
    public const string Full = "full";

    /// <summary>合法取值（null 表示不配置，允许）</summary>
    public static bool IsValid(string? value) => value is null or None or Summary or Full;
}
