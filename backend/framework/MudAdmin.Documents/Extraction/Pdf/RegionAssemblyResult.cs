using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 区域装配结果：输出段与同序同长的片段池（行框快照的数据源）。
/// </summary>
internal sealed record RegionAssemblyResult(
    List<DocumentSection> Sections,
    List<IReadOnlyList<TextSpan>> Groups);
