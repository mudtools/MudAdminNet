using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// PRD F5.4：召回测试导出行装配——表头与列数一致、逐列取值正确、空结果可导出。
/// </summary>
public class AiKnowledgePreviewExporterTests
{
    [Fact]
    public void 表头与数据列数应严格一致()
    {
        var preview = new AiKnowledgePreviewVo(
        [
            new AiKnowledgePreviewItem(100, "制度库", 200, "DOC-1", "报销制度.pdf", 300, 2,
                "分段正文", 0.87, 120, 180, "第三章 报销标准", 5)
        ], 12);

        var rows = AiKnowledgePreviewExporter.BuildRows(preview, "差旅费怎么报销");

        Assert.Equal(AiKnowledgePreviewExporter.Headers.Count, Assert.Single(rows).Count);
    }

    [Fact]
    public void 行内容应按问题_知识库_文档_块_分数_证据顺序映射()
    {
        var preview = new AiKnowledgePreviewVo(
        [
            new AiKnowledgePreviewItem(100, "制度库", 200, "DOC-1", "报销制度.pdf", 300, 2,
                "分段正文", 0.87, 120, 180, "第三章 报销标准", 5)
        ], 12);

        var row = Assert.Single(AiKnowledgePreviewExporter.BuildRows(preview, "差旅费怎么报销"));

        Assert.Equal("差旅费怎么报销", row[0]);
        Assert.Equal("制度库", row[1]);
        Assert.Equal("DOC-1", row[2]);
        Assert.Equal("报销制度.pdf", row[3]);
        Assert.Equal(2, row[4]);
        Assert.Equal(0.87, row[5]);
        Assert.Equal("120-180", row[6]);
        Assert.Equal("第三章 报销标准", row[7]);
        Assert.Equal(5, row[8]);
        Assert.Equal("分段正文", row[9]);
    }

    [Fact]
    public void 空预览结果应产出空行集而不是异常()
    {
        var preview = new AiKnowledgePreviewVo([], 3);

        Assert.Empty(AiKnowledgePreviewExporter.BuildRows(preview, "没有命中的问题"));
    }

    [Fact]
    public void 缺失标题与页码应以null占位保持列对齐()
    {
        var preview = new AiKnowledgePreviewVo(
        [
            new AiKnowledgePreviewItem(100, "制度库", 200, "", "附件.txt", 300, 1,
                "正文", 0.5)
        ], 1);

        var row = Assert.Single(AiKnowledgePreviewExporter.BuildRows(preview, "问题"));

        Assert.Null(row[7]);
        Assert.Null(row[8]);
        Assert.Equal("0-0", row[6]);
    }
}
