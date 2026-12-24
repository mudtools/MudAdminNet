using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 把抽取产出的结构化片段与行快照固化成校对基线快照 JSON：页几何、组行明细、片段元数据与媒体引用。
/// <para>
/// 纯函数，零 IO、零时间读取；行 ID 由组下标与组内序号确定性拼装，同一次抽取重复构建结果一致。
/// </para>
/// </summary>
public static class AiKnowledgeOcrBaselineBuilder
{
    /// <summary>基线构建产物：直接落 <c>ai_knowledge_ocr_snapshot</c> 的载荷与冗余列。</summary>
    public sealed record BaselineBuildResult(
        string PagesJson,
        string GroupsJson,
        string SectionPropsJson,
        string? MediaRefsJson,
        int PageCount,
        int LineCount,
        string BaselineHash);

    /// <summary>
    /// 构建基线快照载荷；没有行级快照（非本地 PDF 抽取）时拒绝，避免生成无法按行校对的假基线。
    /// </summary>
    public static BaselineBuildResult Build(DocumentTextResult extracted,
        IReadOnlyList<DocumentMediaRef>? mediaRefs)
    {
        var snapshot = extracted.LineSnapshot
            ?? throw new DomainException("当前文档没有行级抽取快照，无法生成 OCR 校对基线");

        var sections = extracted.Sections;
        var groups = snapshot.SectionGroups;
        if (groups.Count != sections.Count)
        {
            throw new DomainException(
                $"行级快照组数（{groups.Count}）与基线片段数（{sections.Count}）不一致");
        }
        if (snapshot.Pages.Count == 0)
        {
            throw new DomainException("行级抽取快照缺少页几何信息");
        }

        var ocrPages = extracted.OcrPages.ToHashSet();
        var baselineGroups = new List<AiKnowledgeOcrBaselineGroup>(groups.Count);
        var sectionProps = new List<AiKnowledgeOcrSectionProps>(sections.Count);
        var lineCount = 0;
        for (var index = 0; index < sections.Count; index++)
        {
            var section = sections[index];
            var sourceGroup = groups[index];
            if (sourceGroup.GroupIndex != index)
            {
                throw new DomainException($"行级快照第 {index} 组的下标为 {sourceGroup.GroupIndex}，与片段顺序不一致");
            }

            var lines = new List<AiKnowledgeOcrBaselineLine>(sourceGroup.Lines.Count);
            double? anchorTop = null;
            foreach (var (line, sequence) in sourceGroup.Lines.Select((line, sequence) => (line, sequence)))
            {
                anchorTop ??= line.Top;
                lines.Add(new AiKnowledgeOcrBaselineLine(
                    $"{GroupKey(index)}l{sequence}", line.Text, line.Left, line.Top, line.Right, line.Bottom,
                    line.Score));
            }

            var hasTableHtml = !string.IsNullOrEmpty(section.Html);
            var locked = hasTableHtml || string.IsNullOrEmpty(section.Text) || lines.Count == 0;
            var sourceKind = ResolveSourceKind(lines, section.Page, ocrPages);
            baselineGroups.Add(new AiKnowledgeOcrBaselineGroup(
                index, section.Page, sourceKind, section.Kind.ToString(), hasTableHtml, locked,
                anchorTop ?? section.Top, lines));
            sectionProps.Add(new AiKnowledgeOcrSectionProps(
                section.Text, section.Heading, section.HeadingLevel, section.Page, section.Html,
                section.Top, section.Left, section.Confidence, section.Kind.ToString(),
                section.RegionLabel, section.SemanticDescription, hasTableHtml));
            lineCount += lines.Count;
        }

        var pagesJson = JsonSerializer.Serialize(snapshot.Pages
            .OrderBy(page => page.Page)
            .Select(page => new AiKnowledgeOcrPageGeometry(page.Page, page.Width, page.Height))
            .ToArray(), JsonDefaults.Web);
        var groupsJson = JsonSerializer.Serialize(baselineGroups, JsonDefaults.Web);
        var propsJson = JsonSerializer.Serialize(sectionProps, JsonDefaults.Web);
        var mediaJson = mediaRefs is { Count: > 0 }
            ? JsonSerializer.Serialize(mediaRefs, JsonDefaults.Web)
            : null;

        return new BaselineBuildResult(pagesJson, groupsJson, propsJson, mediaJson,
            snapshot.PageCount, lineCount, ComputeHash(pagesJson, groupsJson));
    }

    /// <summary>组主键：与行 ID 前缀同源，跨载体（VO/载荷）保持同一写法。</summary>
    public static string GroupKey(int groupIndex) => $"g{groupIndex}";

    /// <summary>解析行 ID 或组键的组下标；非法输入返回 null。</summary>
    public static int? TryParseGroupKey(string? lineId)
    {
        if (string.IsNullOrEmpty(lineId) || lineId[0] != 'g')
        {
            return null;
        }
        var separator = lineId.IndexOf('l');
        string? numberPart = separator switch
        {
            > 1 => lineId[1..separator],
            < 0 when lineId.Length > 1 => lineId[1..],
            _ => null
        };
        return numberPart is not null && int.TryParse(numberPart, out var index) ? index : null;
    }

    private static string ResolveSourceKind(List<AiKnowledgeOcrBaselineLine> lines, int? page,
        HashSet<int> ocrPages)
    {
        if (lines.Exists(line => line.Score is not null))
        {
            return AiKnowledgeOcrProofreadShape.SourceKindOcr;
        }
        return page is int value && ocrPages.Contains(value)
            ? AiKnowledgeOcrProofreadShape.SourceKindOcr
            : AiKnowledgeOcrProofreadShape.SourceKindTextLayer;
    }

    private static string ComputeHash(string pagesJson, string groupsJson)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(pagesJson));
        hash.AppendData(Encoding.UTF8.GetBytes(groupsJson));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
