using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>编译 digest 输入参数集：只包含影响编译产物内容的开关、模型键、上限与提示词版本。</summary>
public sealed record AiKnowledgeCompileDigestInput(
    IReadOnlyList<AiKnowledgeCompileChunkView> Chunks,
    int IndexGeneration,
    bool WikiSummaryEnabled,
    string? SummarizerModelKey,
    bool GraphEnabled,
    bool OntologyEnabled,
    bool ClaimsEnabled,
    bool GraphMergeEnabled)
{
    public int MaxEntitiesPerDoc { get; init; } = 200;
    public int MaxRelationsPerDoc { get; init; } = 1_000;
    public int StructureMaxNodes { get; init; } = 200;
    public int ParagraphWindowSize { get; init; } = 5;
    public int WikiMaxSections { get; init; } = 24;
    public int WikiMaxContentChars { get; init; } = 6_000;

    public int MaxClaimsPerDoc { get; init; } = 300;
    public int ClaimPerChunk { get; init; } = 12;
    public int ClaimBatchSize { get; init; } = 4;
    public string ClaimEvidenceGate { get; init; } = AiRagCompileClaimOptions.EvidenceGateSoft;
    public int MaxQuoteChars { get; init; } = 512;

    public double GraphMergeCandidateThreshold { get; init; } = 0.65;
    public double GraphMergeBatchWindowUsage { get; init; } = 0.2;

    public string WikiPromptVersion { get; init; } = AiKnowledgeCompilePromptVersions.WikiV1;
    public string ClaimPromptVersion { get; init; } = AiKnowledgeCompilePromptVersions.ClaimExtractV1;
    public string GraphExtractPromptVersion { get; init; } = AiKnowledgeCompilePromptVersions.GraphExtractV1;
    public string GraphMergePromptVersion { get; init; } = AiKnowledgeCompilePromptVersions.GraphMergeV1;
}

/// <summary>
/// 编译输入 digest：收敛可见分段内容、结构元数据、编译版本、各产物有效开关/护栏与提示词版本。
/// 只按当前版本计算与比对，不保留旧 digest 兼容或旧产物双读。
/// </summary>
public static class AiKnowledgeCompileDigest
{
    public const int CurrentVersion = 5;

    public static string Compute(AiKnowledgeCompileDigestInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, $"v{CurrentVersion}");
        Append(hash, input.WikiSummaryEnabled.ToString());
        Append(hash, input.SummarizerModelKey ?? "");
        Append(hash, input.GraphEnabled.ToString());
        Append(hash, input.OntologyEnabled.ToString());
        Append(hash, input.ClaimsEnabled.ToString());
        Append(hash, input.GraphMergeEnabled.ToString());
        Append(hash, input.MaxEntitiesPerDoc.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.MaxRelationsPerDoc.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.StructureMaxNodes.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.ParagraphWindowSize.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.WikiMaxSections.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.WikiMaxContentChars.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.MaxClaimsPerDoc.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.ClaimPerChunk.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.ClaimBatchSize.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.ClaimEvidenceGate);
        Append(hash, input.MaxQuoteChars.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.GraphMergeCandidateThreshold.ToString("R", CultureInfo.InvariantCulture));
        Append(hash, input.GraphMergeBatchWindowUsage.ToString("R", CultureInfo.InvariantCulture));
        Append(hash, input.WikiPromptVersion);
        Append(hash, input.ClaimPromptVersion);
        Append(hash, input.GraphExtractPromptVersion);
        Append(hash, input.GraphMergePromptVersion);

        // 编译产物必须严格绑定产生它的索引代次：代次一变旧产物立即失效，复用判定不可命中。
        Append(hash, input.IndexGeneration.ToString(CultureInfo.InvariantCulture));
        Append(hash, input.Chunks.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var chunk in input.Chunks)
        {
            Append(hash, chunk.ChunkId.ToString(CultureInfo.InvariantCulture));
            Append(hash, chunk.ChunkNo.ToString(CultureInfo.InvariantCulture));
            Append(hash, chunk.StartPosition.ToString(CultureInfo.InvariantCulture));
            Append(hash, chunk.EndPosition.ToString(CultureInfo.InvariantCulture));
            Append(hash, (chunk.Page ?? -1).ToString(CultureInfo.InvariantCulture));
            Append(hash, (chunk.HeadingLevel ?? -1).ToString(CultureInfo.InvariantCulture));
            Append(hash, chunk.Heading ?? "");
            Append(hash, chunk.Content);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void Append(IncrementalHash hash, string? value)
    {
        var text = value ?? "";
        hash.AppendData(Encoding.UTF8.GetBytes($"{text.Length}:{text}|"));
    }
}
