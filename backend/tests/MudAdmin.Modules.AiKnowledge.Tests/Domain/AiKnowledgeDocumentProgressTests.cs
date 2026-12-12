using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Domain;

public sealed class AiKnowledgeDocumentProgressTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 阶段权重按比例折算且全零回退默认()
    {
        var plan = AiKnowledgeIndexProgress.CreatePlan(15, 25, 55, 5);
        Assert.Equal(new AiKnowledgeIndexProgress.Plan(15, 40, 95), plan);
        Assert.Equal(95, plan.SyncStart);

        // 全零视为未配置，回退默认 15/25/55/5。
        Assert.Equal(new AiKnowledgeIndexProgress.Plan(15, 40, 95),
            AiKnowledgeIndexProgress.CreatePlan(0, 0, 0, 0));

        // 负数按 0 处理；其余三项均分 100（33/33/34 取整后累计）。
        Assert.Equal(new AiKnowledgeIndexProgress.Plan(0, 33, 66),
            AiKnowledgeIndexProgress.CreatePlan(-1, 1, 1, 1));
    }

    [Fact]
    public void 完成索引写满进度并清除取消标志()
    {
        var document = NewDocument();
        document.Claim(1, Now.AddMinutes(5));
        document.IndexStage = AiKnowledgeIndexProgress.StageEmbedding;
        document.IndexProgress = 60;
        document.CancelRequested = true;

        document.Complete(document.IndexGeneration, 99, 3, Now);

        // 完成命令与取消请求并发时由处理器让位；走到 Complete 说明取消未生效，标志必须复位。
        Assert.False(document.CancelRequested);
        Assert.Equal(AiKnowledgeIndexProgress.StageCompleted, document.IndexStage);
        Assert.Equal(100, document.IndexProgress);
    }

    [Fact]
    public void 待处理取消直接终态且不可被抢占只能重新索引()
    {
        var document = NewDocument();

        Assert.True(document.RequestCancel());
        Assert.Equal(AiKnowledgeDocumentStatus.Cancelled, document.Status);
        Assert.False(document.RequestCancel());

        Assert.Throws<DomainException>(() => document.Claim(1, Now.AddMinutes(5)));

        document.Reprocess(Now, AiKnowledgeOcrMode.Default);
        Assert.Equal(AiKnowledgeDocumentStatus.Pending, document.Status);
        Assert.False(document.CancelRequested);
    }

    [Fact]
    public void 处理中取消只打标志并由旧代次守卫收口为终态()
    {
        var document = NewDocument();
        document.Claim(1, Now.AddMinutes(5));

        Assert.True(document.RequestCancel());
        Assert.True(document.CancelRequested);
        Assert.Equal(AiKnowledgeDocumentStatus.Processing, document.Status);
        Assert.False(document.RequestCancel());

        Assert.Throws<DomainException>(() => document.Cancel(document.IndexGeneration + 1));

        document.Cancel(document.IndexGeneration);
        Assert.Equal(AiKnowledgeDocumentStatus.Cancelled, document.Status);
        Assert.Null(document.LeaseUntil);
        Assert.False(document.CancelRequested);
        Assert.Equal(AiKnowledgeIndexProgress.StageIdle, document.IndexStage);
        Assert.Equal(0, document.IndexProgress);
    }

    [Fact]
    public void 已完成文档不可取消()
    {
        var document = NewDocument();
        document.Claim(1, Now.AddMinutes(5));
        document.Complete(document.IndexGeneration, 99, 3, Now);

        Assert.Throws<DomainException>(() => document.RequestCancel());
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, document.Status);
    }

    private static AiKnowledgeDocument NewDocument()
        => AiKnowledgeDocument.Create(10, 1, "a.txt", "text/plain", 10, 7, $"T{Guid.NewGuid():N}");
}
