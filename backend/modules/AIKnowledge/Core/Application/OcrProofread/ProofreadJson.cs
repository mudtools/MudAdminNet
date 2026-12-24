using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 校对载荷 JSON 编解码：快照四份载荷与稀疏差异页统一走 <see cref="JsonDefaults.Web"/>，
/// 反序列化失败视为数据损坏并抛业务异常，禁止静默返回空载荷覆盖用户草稿。
/// </summary>
internal static class ProofreadJson
{
    /// <summary>解码页几何；缺失或损坏时拒绝。</summary>
    public static IReadOnlyList<AiKnowledgeOcrPageGeometry> DecodePages(string json)
        => Decode<AiKnowledgeOcrPageGeometry>(json, "基线快照页几何");

    /// <summary>解码基线行组；缺失或损坏时拒绝。</summary>
    public static IReadOnlyList<AiKnowledgeOcrBaselineGroup> DecodeGroups(string json)
        => Decode<AiKnowledgeOcrBaselineGroup>(json, "基线快照行组");

    /// <summary>解码片段元数据；缺省表示基线无可重建元数据。</summary>
    public static IReadOnlyList<AiKnowledgeOcrSectionProps> DecodeSectionProps(string? json)
        => string.IsNullOrWhiteSpace(json)
            ? []
            : Decode<AiKnowledgeOcrSectionProps>(json, "基线快照片段元数据");

    /// <summary>解码媒体引用；缺省表示抽取未产出多模态引用。</summary>
    public static IReadOnlyList<DocumentMediaRef>? DecodeMediaRefs(string? json)
        => string.IsNullOrWhiteSpace(json) ? null : Decode<DocumentMediaRef>(json, "基线快照媒体引用");

    /// <summary>解码稀疏差异页载荷；空白按空载荷处理。</summary>
    public static IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> DecodePayload(string? json)
        => string.IsNullOrWhiteSpace(json) || json == AiKnowledgeOcrCorrection.EmptyPayload
            ? []
            : Decode<AiKnowledgeOcrProofreadPagePayload>(json, "校对差异页载荷");

    /// <summary>编码稀疏差异页载荷；空集合固定为空数组占位，保证哈希可比。</summary>
    public static string EncodePayload(IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> pages)
        => JsonSerializer.Serialize(pages.OrderBy(page => page.Page).ToArray(), JsonDefaults.Web);

    /// <summary>差异页载荷规范化 SHA256（小写十六进制），用于任务载荷指纹。</summary>
    public static string ComputePayloadHash(IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> pages)
    {
        var bytes = Encoding.UTF8.GetBytes(EncodePayload(pages));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>判断载荷是否存在任何差异页。</summary>
    public static bool HasChanges(IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> pages)
        => pages.Count > 0;

    private static T[] Decode<T>(string json, string label)
    {
        try
        {
            return JsonSerializer.Deserialize<T[]>(json, JsonDefaults.Web)
                ?? throw new DomainException($"{label}为空");
        }
        catch (JsonException)
        {
            throw new DomainException("机器基线快照异常，请重新索引文档后再校对");
        }
    }
}
