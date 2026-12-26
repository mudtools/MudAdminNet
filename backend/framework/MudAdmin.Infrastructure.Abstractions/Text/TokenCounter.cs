using System.Collections.Concurrent;
using System.IO;

using Microsoft.ML.Tokenizers;

namespace MudAdmin.Infrastructure.Abstractions.Text;

/// <summary>
/// token 计数唯一实现（AI 用量估算与知识分块共用）：优先真实 tokenizer（默认 gpt-4 → cl100k_base），
/// 不可用时退化为启发式（ASCII 字母/数字每 4 字符 1 token，其余每字符 1 token）。
/// <para>
/// 放在 Abstractions 是因为模块不得引用适配器：AI 适配器与 AIKnowledge 模块都需要同一口径，
/// 复制两份会让"用量"和"裁剪"随任一侧改公式而漂移。创建失败（未知模型/数据包缺失）不抛出，只降级。
/// </para>
/// <para>
/// 模型卡可登记外部词表资产（<see cref="Configure"/> 指定的目录下的 .tiktoken/.model/tokenizer.json）；
/// 资产加载失败不会静默：<see cref="CountWithMode"/> 会把档位与原因一并返回给调用方记录诊断。
/// </para>
/// </summary>
public static class TokenCounter
{
    private const string DefaultModel = "gpt-4";

    private static readonly ConcurrentDictionary<string, Tokenizer?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>已加载外部资产快照（词表 + 文件时间戳），用于资产热更新后自动失效。</summary>
    private static readonly ConcurrentDictionary<string, (Tokenizer Tokenizer, long Stamp)> AssetCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static string? _assetDirectory;

    /// <summary>外部词表资产根目录（部署注入，如 <c>/var/lib/mudadmin/tokenizers</c>）；空表示未启用资产加载。</summary>
    public static string? AssetDirectory => _assetDirectory;

    /// <summary>配置外部词表资产目录；重复调用以最后一次为准（启动期执行一次）。</summary>
    public static void Configure(string? assetDirectory)
        => _assetDirectory = string.IsNullOrWhiteSpace(assetDirectory) ? null : assetDirectory.Trim();

    /// <summary>统计 token 数（空文本返回 0）。</summary>
    public static int Count(string? model, string? text)
        => CountWithMode(model, null, text).Tokens;

    /// <summary>
    /// 带档位的计数：<paramref name="assetId"/> 非空时优先加载模型卡登记的外部资产；
    /// 资产缺失/加载失败回落内置编码，再回落启发式——两者都会把原因写进 <see cref="EmbeddingTokenCount.Detail"/>。
    /// </summary>
    public static EmbeddingTokenCount CountWithMode(string? model, string? assetId, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new EmbeddingTokenCount(0, EmbeddingTokenizerModes.Heuristic);
        }

        var assetDetail = (string?)null;
        var trimmedAsset = assetId?.Trim();
        if (!string.IsNullOrWhiteSpace(trimmedAsset))
        {
            var asset = TryGetAsset(trimmedAsset);
            if (asset is not null)
            {
                return new EmbeddingTokenCount(asset.CountTokens(text), EmbeddingTokenizerModes.Asset);
            }
            assetDetail = $"tokenizer_asset_missing:{trimmedAsset}";
        }

        var tokenizer = TryGet(model);
        if (tokenizer is not null)
        {
            return assetDetail is null
                ? new EmbeddingTokenCount(tokenizer.CountTokens(text), EmbeddingTokenizerModes.Real)
                : new EmbeddingTokenCount(tokenizer.CountTokens(text), EmbeddingTokenizerModes.Real, assetDetail);
        }

        return new EmbeddingTokenCount(Heuristic(text), EmbeddingTokenizerModes.Heuristic, assetDetail);
    }

    /// <summary>启发式估算：英文/数字每 4 字符计 1 token，其余每字符计 1 token。</summary>
    public static int Heuristic(string text)
        => Math.Max(1, text.Count(char.IsAsciiLetterOrDigit) / 4 + text.Count(c => !char.IsAsciiLetterOrDigit(c)));

    /// <summary>
    /// 按 token 预算截断文本（保留前段）：超窗比例阶梯用同一 tokenizer 口径把输入收敛到窗口内，
    /// 先按 token/字符比例估算长度，再逐步收缩，最后避免切破代理对。
    /// </summary>
    public static string TruncateToTokenBudget(string? model, string? assetId, string text, int maxTokens)
    {
        if (string.IsNullOrEmpty(text) || maxTokens <= 0)
        {
            return text;
        }

        var total = CountWithMode(model, assetId, text).Tokens;
        if (total <= maxTokens)
        {
            return text;
        }

        var length = Math.Max(1, (int)Math.Floor(text.Length * ((double)maxTokens / total)));
        var count = CountWithMode(model, assetId, text[..length]).Tokens;
        while (count > maxTokens && length > 1)
        {
            length = (int)Math.Max(1, length * (long)maxTokens / Math.Max(1, count));
            count = CountWithMode(model, assetId, text[..length]).Tokens;
        }

        // 估算偏保守时按剩余缺口放大，尽量贴近窗口但不越界
        while (count < maxTokens && length < text.Length)
        {
            var step = Math.Max(1, (int)((maxTokens - count) * (long)text.Length / Math.Max(1, total)));
            var next = Math.Min(text.Length, length + step);
            if (next == length)
            {
                break;
            }
            var nextCount = CountWithMode(model, assetId, text[..next]).Tokens;
            if (nextCount > maxTokens)
            {
                break;
            }
            length = next;
            count = nextCount;
        }

        if (length > 1 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }
        return text[..length];
    }

    /// <summary>
    /// 返回每个 token 在原文中的字符偏移（byte-level BPE 可能把多字节字符拆到多个 token，只能按偏移切原文）；
    /// tokenizer 不可用或文本为空时返回 null，由调用方决定降级策略。
    /// </summary>
    public static IReadOnlyList<(int Start, int End)>? TryGetTokenOffsets(string? model, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var tokenizer = TryGet(model);
        if (tokenizer is null)
        {
            return null;
        }

        var tokens = tokenizer.EncodeToTokens(text, out _);
        var offsets = new (int Start, int End)[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            offsets[i] = (tokens[i].Offset.Start.Value, tokens[i].Offset.End.Value);
        }

        return offsets;
    }

    private static Tokenizer? TryGet(string? model)
    {
        var key = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
        return Cache.GetOrAdd(key, static name =>
        {
            try
            {
                return TiktokenTokenizer.CreateForModel(name);
            }
            catch
            {
                return null;
            }
        });
    }

    /// <summary>
    /// 加载模型卡登记的外部词表资产：<paramref name="assetId"/> 为绝对路径时直接读取，否则视为相对
    /// <see cref="AssetDirectory"/> 的文件名（拒绝穿越）。缓存以文件时间戳失效，资产热更新无需重启。
    /// </summary>
    private static Tokenizer? TryGetAsset(string assetId)
    {
        var directory = _assetDirectory;
        if (string.IsNullOrWhiteSpace(assetId) || string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        var candidate = Path.IsPathRooted(assetId) ? assetId : Path.Combine(directory, assetId);
        var path = Path.GetFullPath(candidate);
        var root = Path.GetFullPath(directory);
        var allowedRoot = Path.IsPathRooted(assetId)
            ? path
            : root + Path.DirectorySeparatorChar;
        if (!path.StartsWith(allowedRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        {
            return null;
        }

        long stamp;
        try
        {
            stamp = File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch
        {
            return null;
        }

        if (AssetCache.TryGetValue(path, out var cached) && cached.Stamp == stamp)
        {
            return cached.Tokenizer;
        }

        try
        {
            var tokenizer = LoadAsset(path);
            AssetCache[path] = (tokenizer, stamp);
            return tokenizer;
        }
        catch
        {
            AssetCache.TryRemove(path, out _);
            return null;
        }
    }

    /// <summary>按扩展名分派资产加载器；<tiktoken> 需要参考编码的前切分/归一化器，沿用 <c>cl100k_base</c> 口径。</summary>
#pragma warning disable CA1859 // 三种资产分别返回 Tiktoken/SentencePiece，无法收敛为单一具体返回类型
    private static Tokenizer LoadAsset(string path)
#pragma warning restore CA1859
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var stream = new MemoryStream(File.ReadAllBytes(path));
        switch (extension)
        {
            case ".tiktoken":
            {
                var reference = TryGet(DefaultModel) ?? TiktokenTokenizer.CreateForEncoding("cl100k_base");
                return TiktokenTokenizer.Create(
                    stream,
                    reference.PreTokenizer,
                    reference.Normalizer,
                    new Dictionary<string, int>(),
                    cacheSize: 0);
            }

            case ".model":
                return SentencePieceTokenizer.Create(stream, false, false, new Dictionary<string, int>());

            case ".json":
                return SentencePieceTokenizer.CreateFromTokenizerJson(stream, false, false, new Dictionary<string, int>());

            default:
                throw new NotSupportedException($"不支持的词表资产格式：{extension}");
        }
    }
}
