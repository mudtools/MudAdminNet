using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.UnitTests.Ai.Automation;

/// <summary>
/// 运行轨迹检索维度聚合：轮次只认 search_knowledge，
/// 精读/列举/大纲计入「检索工具调用」但不计轮次；工具名常量与工具目录同源不漂移。
/// </summary>
public sealed class AiRetrievalTraceAggregatorTests
{
    [Fact]
    public void 无轨迹时为零轮次与空明细()
    {
        Assert.Equal(0, AiRetrievalTraceAggregator.CountRounds(null));
        Assert.Equal(0, AiRetrievalTraceAggregator.CountRounds([]));
        Assert.Empty(AiRetrievalTraceAggregator.SelectCalls(null));
    }

    [Fact]
    public void 轮次只计多步检索_精读列举不计()
    {
        var traces = new List<AiToolCallTrace>
        {
            new(AiRetrievalToolNames.SearchKnowledge, null, 120),
            new(AiRetrievalToolNames.ReadChunk, null, 80),
            new(AiRetrievalToolNames.ListDocuments, null, 20),
            new(AiRetrievalToolNames.GetDocumentOutline, null, 30),
            new(AiRetrievalToolNames.SearchKnowledge, null, 150)
        };

        Assert.Equal(2, AiRetrievalTraceAggregator.CountRounds(traces));
        Assert.Equal(
        [
            AiRetrievalToolNames.SearchKnowledge,
            AiRetrievalToolNames.ReadChunk,
            AiRetrievalToolNames.ListDocuments,
            AiRetrievalToolNames.GetDocumentOutline,
            AiRetrievalToolNames.SearchKnowledge
        ], AiRetrievalTraceAggregator.SelectCalls(traces).Select(call => call.Name));
        // 耗时摘要原样保留，供轨迹展示
        Assert.Equal([120, 80, 20, 30, 150], AiRetrievalTraceAggregator.SelectCalls(traces)
            .Select(call => call.DurationMs));
    }

    [Fact]
    public void 非检索工具既不计数也不进明细()
    {
        var traces = new List<AiToolCallTrace>
        {
            new("search_memory", null, 10),
            new("propose_document", "命中 3 条", 60)
        };

        Assert.Equal(0, AiRetrievalTraceAggregator.CountRounds(traces));
        Assert.Empty(AiRetrievalTraceAggregator.SelectCalls(traces));
    }

    [Fact]
    public void 检索工具名常量与工具目录同源()
    {
        Assert.Equal(AiToolCatalog.SearchKnowledgeToolName, AiRetrievalToolNames.SearchKnowledge);
        Assert.Equal(AiToolCatalog.ReadChunkToolName, AiRetrievalToolNames.ReadChunk);
        Assert.Equal(AiToolCatalog.ListDocumentsToolName, AiRetrievalToolNames.ListDocuments);
        Assert.Equal(AiToolCatalog.GetDocumentOutlineToolName, AiRetrievalToolNames.GetDocumentOutline);
    }
}
