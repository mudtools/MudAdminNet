using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 召回测试结果导出行装配（PRD F5.4）：把预览结果映射为「问题、命中块、分数、引用证据」列。
/// 独立成纯函数便于单测；Excel 写出仍由控制器的 <c>IExcelExporter</c> 负责。
/// </summary>
public static class AiKnowledgePreviewExporter
{
    /// <summary>导出表头；与 <see cref="BuildRows"/> 的列序严格一致。</summary>
    public static readonly IReadOnlyList<string> Headers = new string[]
    {
        "问题", "知识库", "文档编号", "文件名称", "块号", "分数", "命中区间", "标题", "页码", "引用证据"
    };

    public static IReadOnlyList<IReadOnlyList<object?>> BuildRows(AiKnowledgePreviewVo preview, string query)
        => preview.Items
            .Select(item => (IReadOnlyList<object?>)new object?[]
            {
                query,
                item.KnowledgeName,
                item.DocumentCode,
                item.FileName,
                item.ChunkNo,
                item.Score,
                $"{item.StartPosition}-{item.EndPosition}",
                item.Heading,
                item.Page,
                item.Snippet
            })
            .ToArray();
}
