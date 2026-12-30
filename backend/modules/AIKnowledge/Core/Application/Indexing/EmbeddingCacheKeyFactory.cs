using System.Security.Cryptography;
using System.Text;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

/// <summary>
/// Embedding 缓存键工厂：把「模型标识 + 词表资产 + 实际送入模型的输入文本」编码为带命名空间的哈希键。
/// <para>
/// 不变量：<b>缓存键必须由实际输入文本计算</b>。完整输入与裁剪后输入是两个不同的键，
/// 因此裁剪向量不会被当作完整原文的向量命中；文件名走独立命名空间，避免与普通文本互相污染。
/// </para>
/// <para>
/// 版本命名空间（<c>mud-emb-v2</c>/<c>mud-emb-filename-v2</c>）保证旧格式键永不命中，
/// 升级时无需清理存量缓存。
/// </para>
/// </summary>
internal static class EmbeddingCacheKeyFactory
{
    /// <summary>普通文本输入的键前缀。</summary>
    public const string TextKeyPrefix = "emb2:";

    /// <summary>文件名输入的键前缀。</summary>
    public const string FileNameKeyPrefix = "emb2fn:";

    private const string TextNamespace = "mud-emb-v2";
    private const string FileNameNamespace = "mud-emb-filename-v2";

    /// <summary>普通输入（正文向量、查询向量等）的缓存键。</summary>
    public static string Key(string modelKey, string? tokenizerAssetId, string inputText)
        => Build(TextKeyPrefix, TextNamespace, modelKey, tokenizerAssetId, inputText);

    /// <summary>文件名加权向量的缓存键（独立命名空间，输入恒为纯文件名）。</summary>
    public static string FileNameKey(string modelKey, string? tokenizerAssetId, string fileName)
        => Build(FileNameKeyPrefix, FileNameNamespace, modelKey, tokenizerAssetId, fileName);

    private static string Build(string prefix, string versionNamespace, string modelKey, string? tokenizerAssetId,
        string inputText)
    {
        var payload = $"{versionNamespace}|{modelKey}|{tokenizerAssetId ?? string.Empty}|{inputText}";
        return prefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }
}
