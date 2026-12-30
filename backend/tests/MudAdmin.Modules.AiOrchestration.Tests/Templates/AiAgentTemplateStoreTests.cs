using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Install;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Modules.AiOrchestration.Tests.Install;

namespace MudAdmin.Modules.AiOrchestration.Tests.Templates;

/// <summary>模板读存储：列表排序/分类过滤与逻辑删除可见性，均走真实 sqlite 映射。</summary>
public class AiAgentTemplateStoreTests : IDisposable
{
    private readonly AiOrchestrationSeedDatabase database = new();
    private readonly AiAgentTemplateStore store;
    private readonly AiOrchestrationInstallSeedContributor contributor = new();

    public AiAgentTemplateStoreTests()
    {
        store = new(database.Fsql);
    }

    public void Dispose()
    {
        database.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task 列表应返回全部内置模板并按主键升序()
    {
        await contributor.SeedAsync(database.Seed, CancellationToken.None);

        var rows = await store.ListAsync(null, CancellationToken.None);

        Assert.Equal(9, rows.Count);
        Assert.True(rows.SequenceEqual(rows.OrderBy(static row => row.Id)));
        Assert.Equal(["研究分析", "数据处理", "内容创作", "客户服务", "数据分析", "网页分析", "数据分析", "批量处理", "知识问答"],
            rows.Select(static row => row.CanvasCategory));
    }

    [Fact]
    public async Task 应按画布分类筛选且忽略首尾空白()
    {
        await contributor.SeedAsync(database.Seed, CancellationToken.None);

        var rows = await store.ListAsync(" 研究分析 ", CancellationToken.None);

        var row = Assert.Single(rows);
        Assert.Equal("deep-research", row.TemplateKey);
    }

    [Fact]
    public async Task 逻辑删除的模板不得出现在列表也不得按键读取()
    {
        await contributor.SeedAsync(database.Seed, CancellationToken.None);
        await database.Fsql.Update<SysAiAgentTemplate>()
            .Set(row => row.DelFlag, "2")
            .Where(row => row.TemplateKey == "report-writer")
            .ExecuteAffrowsAsync(CancellationToken.None);

        var rows = await store.ListAsync(null, CancellationToken.None);
        Assert.Equal(8, rows.Count);
        Assert.DoesNotContain(rows, static row => row.TemplateKey == "report-writer");
        Assert.Null(await store.GetByTemplateKeyAsync("report-writer", CancellationToken.None));
    }

    [Fact]
    public async Task 按键读取应命中存在模板并对未登记键返回空()
    {
        await contributor.SeedAsync(database.Seed, CancellationToken.None);

        var row = await store.GetByTemplateKeyAsync("text2sql", CancellationToken.None);

        Assert.NotNull(row);
        Assert.Equal("Text2SQL 问数", row!.Name);
        Assert.Null(await store.GetByTemplateKeyAsync("not-registered", CancellationToken.None));
    }
}
