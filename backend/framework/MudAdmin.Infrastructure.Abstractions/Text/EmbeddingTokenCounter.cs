namespace MudAdmin.Infrastructure.Abstractions.Text;

/// <summary>token 计数档位：真实 tokenizer（内置编码）/ 外部资产 / 启发式兜底。</summary>
public static class EmbeddingTokenizerModes
{
    /// <summary>内置 tiktoken 编码（如 cl100k_base）。</summary>
    public const string Real = "real";

    /// <summary>从模型目录加载的外部词表资产。</summary>
    public const string Asset = "asset";

    /// <summary>启发式估算（ASCII 每 4 字符 1 token，其余每字符 1 token）。</summary>
    public const string Heuristic = "heuristic";
}

/// <summary>
/// 带档位的 token 计数结果：<see cref="Mode"/> 用于把「真实分词 / 外部资产 / 启发式兜底」暴露到诊断与指标，
/// <see cref="Detail"/> 记录词表资产缺失或加载失败原因；只要出现该原因即视为降级并进入 <see cref="FallbackLabel"/>。
/// </summary>
public readonly record struct EmbeddingTokenCount(int Tokens, string Mode, string? Detail = null)
{
    /// <summary>是否走真实分词（内置编码或外部资产）。</summary>
    public bool IsReal => Mode is EmbeddingTokenizerModes.Real or EmbeddingTokenizerModes.Asset;

    /// <summary>
    /// 降级档位标签：真实分词且无资产异常为 real/asset；指定词表资产但加载失败为 asset_missing
    /// （即便回落到了内置编码，词表口径已偏离模型卡声明，仍须告警）；未指定资产又无可用编码器为 fallback。
    /// 指标打标与索引注记共用此口径，避免各处各拼一套字符串。
    /// </summary>
    public string FallbackLabel
        => string.IsNullOrWhiteSpace(Detail)
            ? (IsReal ? Mode : "fallback")
            : "asset_missing";
}

/// <summary>
/// embedding/token 预算计数端口：唯一实现落在 <see cref="TokenCounter"/>，
/// 知识索引、对话用量估算与超窗裁剪共用同一口径，避免任一侧改公式后漂移。
/// </summary>
public interface IEmbeddingTokenCounter
{
    /// <summary>
    /// 统计 token 数并回报档位。<paramref name="assetId"/> 非空时优先按模型卡登记的外部资产计数；
    /// 资产缺失或加载失败回落启发式并显式标记，禁止静默。
    /// </summary>
    EmbeddingTokenCount Count(string? model, string? assetId, string text);
}

/// <summary>默认实现：直接委托 <see cref="TokenCounter"/>，不引入第二套计数口径。</summary>
public sealed class EmbeddingTokenCounter : IEmbeddingTokenCounter
{
    public EmbeddingTokenCount Count(string? model, string? assetId, string text)
        => TokenCounter.CountWithMode(model, assetId, text);
}
