namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 知识文档解析档位（外部解析器）：<see cref="Local"/> 走内置引擎；
/// <see cref="MinerU"/> / <see cref="Docling"/> 走部署注入的外部 HTTP 解析器，失败自动回落本地。
/// <para>
/// 文档行记录的是<b>实际生效档位</b>：外部档调用失败并成功回落后写 <see cref="Local"/>，
/// 避免回落前后分段复用混淆（docs/PRD-RAG-01-RAG能力完善方案.md FR-A.3）。
/// </para>
/// </summary>
public static class AiKnowledgeParseProfile
{
    /// <summary>本地引擎：内置解析链路。</summary>
    public const string Local = "local";

    /// <summary>MinerU 外部解析器。</summary>
    public const string MinerU = "mineru";

    /// <summary>Docling 外部解析器。</summary>
    public const string Docling = "docling";

    /// <summary>默认档位：本地引擎（外部解析器依赖网络，必须显式开启）。</summary>
    public const string Default = Local;

    /// <summary>判断是否为已知解析档位（大小写不敏感）。</summary>
    public static bool IsValid(string? profile)
        => string.Equals(profile, Local, StringComparison.OrdinalIgnoreCase)
           || string.Equals(profile, MinerU, StringComparison.OrdinalIgnoreCase)
           || string.Equals(profile, Docling, StringComparison.OrdinalIgnoreCase);

    /// <summary>档位的中文显示名：用量模型名、注记与日志共用，避免各链路自行翻译漂移。</summary>
    public static string DisplayName(string? profile) => Normalize(profile) switch
    {
        MinerU => "MinerU",
        Docling => "Docling",
        _ => "本地"
    };

    /// <summary>把档位归一到规范写法；未知值回退到默认档位。</summary>
    public static string Normalize(string? profile)
    {
        if (string.Equals(profile, MinerU, StringComparison.OrdinalIgnoreCase))
        {
            return MinerU;
        }
        if (string.Equals(profile, Docling, StringComparison.OrdinalIgnoreCase))
        {
            return Docling;
        }
        return Default;
    }
}
