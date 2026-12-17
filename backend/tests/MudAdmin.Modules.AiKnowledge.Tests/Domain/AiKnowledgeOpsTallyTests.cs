using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.ReadModels;

namespace MudAdmin.Modules.AiKnowledge.Tests.Domain;

public sealed class AiKnowledgeOpsTallyTests
{
    [Fact]
    public void 应按文档状态与向量状态双维度累计()
    {
        var tally = new AiKnowledgeOpsTally();
        tally.Add(AiKnowledgeDocumentStatus.Pending, AiKnowledgeVectorSyncStatus.Pending, 2);
        tally.Add(AiKnowledgeDocumentStatus.Processing, AiKnowledgeVectorSyncStatus.Syncing, 1);
        tally.Add(AiKnowledgeDocumentStatus.Ready, AiKnowledgeVectorSyncStatus.Synced, 3);
        tally.Add(AiKnowledgeDocumentStatus.Failed, AiKnowledgeVectorSyncStatus.Failed, 4);
        tally.Add(AiKnowledgeDocumentStatus.Cancelled, null, 5);

        Assert.Equal(15, tally.Total);
        Assert.Equal(2, tally.DocumentCount(AiKnowledgeDocumentStatus.Pending));
        Assert.Equal(1, tally.DocumentCount(AiKnowledgeDocumentStatus.Processing));
        Assert.Equal(3, tally.DocumentCount(AiKnowledgeDocumentStatus.Ready));
        Assert.Equal(4, tally.DocumentCount(AiKnowledgeDocumentStatus.Failed));
        Assert.Equal(5, tally.DocumentCount(AiKnowledgeDocumentStatus.Cancelled));
        Assert.Equal(2, tally.VectorCount(AiKnowledgeVectorSyncStatus.Pending));
        Assert.Equal(1, tally.VectorCount(AiKnowledgeVectorSyncStatus.Syncing));
        Assert.Equal(3, tally.VectorCount(AiKnowledgeVectorSyncStatus.Synced));
        Assert.Equal(4, tally.VectorCount(AiKnowledgeVectorSyncStatus.Failed));
    }

    [Fact]
    public void 未登记状态按自身键累计且不影响已登记状态()
    {
        var tally = new AiKnowledgeOpsTally();
        tally.Add("Unknown", "Unknown", 7);

        Assert.Equal(7, tally.Total);
        Assert.Equal(7, tally.DocumentCount("Unknown"));
        Assert.Equal(7, tally.VectorCount("Unknown"));
        // 已登记但本次未出现的状态仍读作 0，与改造前 switch 默认值一致。
        Assert.Equal(0, tally.DocumentCount(AiKnowledgeDocumentStatus.Ready));
        Assert.Equal(0, tally.VectorCount(AiKnowledgeVectorSyncStatus.Synced));
    }

    [Fact]
    public void 非正计数应被忽略()
    {
        var tally = new AiKnowledgeOpsTally();
        tally.Add(AiKnowledgeDocumentStatus.Pending, AiKnowledgeVectorSyncStatus.Pending, 0);
        tally.Add(AiKnowledgeDocumentStatus.Pending, AiKnowledgeVectorSyncStatus.Pending, -1);

        Assert.Equal(0, tally.Total);
        Assert.Equal(0, tally.DocumentCount(AiKnowledgeDocumentStatus.Pending));
    }

    [Fact]
    public void 空向量状态不应抛错且不计入向量计数()
    {
        var tally = new AiKnowledgeOpsTally();
        tally.Add(AiKnowledgeDocumentStatus.Ready, null, 2);

        Assert.Equal(2, tally.Total);
        Assert.Equal(2, tally.DocumentCount(AiKnowledgeDocumentStatus.Ready));
        Assert.Equal(0, tally.VectorCount(null));
    }
}
