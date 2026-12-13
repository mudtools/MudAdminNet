using System.Collections.Concurrent;

using Microsoft.Extensions.Options;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Usage;

/// <summary>
/// token 计数实现（PRD-23 §3.2）：与知识分块、上下文用量共用 <see cref="TokenCounter"/>，
/// 保证「触发」「裁剪」「用量展示」同一口径。
/// </summary>
public sealed class AiTokenCounter : IAiTokenCounter
{
    /// <summary>密度样本长度：足够抵消 tokenizer 的分块误差，又不至于每次构造超大字符串。</summary>
    private const int DensitySampleChars = 512;

    private static readonly ConcurrentDictionary<string, double> DensityCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly IOptionsMonitor<AiOptions> _options;

    public AiTokenCounter(IOptionsMonitor<AiOptions> options) => _options = options;

    /// <inheritdoc />
    public int Count(string text) => TokenCounter.Count(_options.CurrentValue.Rag.ChunkTokenizerModel, text);

    /// <inheritdoc />
    public int CharsToTokens(int charCount)
    {
        if (charCount <= 0)
        {
            return 0;
        }

        var density = DensityCache.GetOrAdd(_options.CurrentValue.Rag.ChunkTokenizerModel, static model =>
        {
            // 全角字符是中文语境下最贵的字符形态（约 1 token/字），用其实测密度做线性放大。
            var tokens = TokenCounter.Count(model, new string('字', DensitySampleChars));
            return tokens <= 0 ? 1d : (double)tokens / DensitySampleChars;
        });
        return Math.Max(1, (int)Math.Ceiling(charCount * density));
    }
}
