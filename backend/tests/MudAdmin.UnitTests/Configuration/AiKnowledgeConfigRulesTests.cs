using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// AI 知识库规则用例：违规命中与合规不误伤成对覆盖，配置经聚合门面读取以保持与生产一致的合并语义。
/// </summary>
public sealed class AiKnowledgeConfigRulesTests
{
    // 系统上限由 AiRagOptions.MaxRetrievalCandidates 决定（可配），测试随默认值走，避免改默认值时用例失真。
    private static readonly int MaxCandidates = new AiRagOptions().MaxRetrievalCandidates;

    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void RAG重叠不小于分段目标应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ChunkTargetChars", "100"),
            ("Ai:Rag:ChunkOverlapChars", "100")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ChunkOverlapChars"));
    }

    [Fact]
    public void 检索候选上限超出系统常量应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RerankCandidateLimit", $"{MaxCandidates + 1}")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("系统上限"));
    }

    [Fact]
    public void 关键词候选上限超出系统常量应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ($"Ai:Rag:HybridSearchCandidateLimit", $"{MaxCandidates + 1}")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("HybridSearchCandidateLimit"));
    }

    [Fact]
    public void 检索候选上限取边界值应放行()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ($"Ai:Rag:RerankCandidateLimit", $"{MaxCandidates}"),
            ($"Ai:Rag:HybridSearchCandidateLimit", $"{MaxCandidates}")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("检索候选上限"));
    }

    [Fact]
    public void 粗排池小于候选上限应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ($"Ai:Rag:CoarseTopK", $"{MaxCandidates - 1}")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("CoarseTopK"));
    }

    [Theory]
    [InlineData("63")]
    [InlineData("2001")]
    public void 粗排池越界应拒绝启动(string coarseTopK)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ($"Ai:Rag:CoarseTopK", coarseTopK)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("CoarseTopK"));
    }

    [Fact]
    public void 粗排池合法且覆盖候选上限应放行()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ($"Ai:Rag:CoarseTopK", $"{MaxCandidates * 2}")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("CoarseTopK"));
    }

    [Theory]
    [InlineData("WeightedSum")]
    [InlineData("Rrf")]
    [InlineData("Knn")]
    public void 融合模式合法值应放行(string fusionMode)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ($"Ai:Rag:FusionMode", fusionMode)), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("FusionMode"));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("201")]
    public void 区域描述条数上限越界应拒绝启动(string maxCount)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescribeMaxCount", maxCount)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("RegionDescribeMaxCount"));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("601")]
    public void 区域描述时长预算越界应拒绝启动(string budgetSeconds)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescribeBudgetSeconds", budgetSeconds)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("RegionDescribeBudgetSeconds"));
    }

    [Fact]
    public void 区域描述预算边界值与0应放行()
    {
        // 0 的语义来自 AiRagOptions：时长 0 = 不限时长，不是“关闭”；此处只确保不误报。
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescribeMaxCount", "200"),
            ("Ai:Rag:RegionDescribeBudgetSeconds", "0")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && (issue.Message.Contains("RegionDescribeMaxCount")
                || issue.Message.Contains("RegionDescribeBudgetSeconds")));
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescribeBudgetSeconds", "600")), "Production"));
    }

    [Fact]
    public void 开启区域描述但条数为0应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescriptionEnabled", "true"),
            ("Ai:Rag:RegionDescribeMaxCount", "0")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning
            && issue.Message.Contains("RegionDescriptionEnabled"));
        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error);
    }

    [Theory]
    [InlineData("Ai:Rag:Ocr:Concurrency", "0")]
    [InlineData("Ai:Rag:Ocr:Concurrency", "17")]
    [InlineData("Ai:Rag:Ocr:RecBatchLines", "-1")]
    [InlineData("Ai:Rag:Ocr:SpaceGapRatio", "11")]
    [InlineData("Ai:Rag:Ocr:PageTimeoutSeconds", "4")]
    [InlineData("Ai:Rag:Ocr:PageTimeoutSeconds", "601")]
    [InlineData("Ai:Rag:Ocr:LowConfidenceThreshold", "1.5")]
    public void OCR执行档位非法值应拒绝启动(string key, string value)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config((key, value)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
                                         && issue.Message.Contains(key.Split(':')[^1]));
    }

    [Fact]
    public void OCR后端非法值应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Ocr:Backend", "Cuda")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("Backend"));
    }

    [Fact]
    public void OCR模型规格非法值应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:OcrModelSize", "Large")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("OcrModelSize"));
    }

    [Theory]
    [InlineData("Ai:Rag:Layout:ScoreThreshold", "1.5")]
    [InlineData("Ai:Rag:Layout:Concurrency", "0")]
    [InlineData("Ai:Rag:Layout:Concurrency", "5")]
    [InlineData("Ai:Rag:Layout:MaxTablesPerPage", "-1")]
    public void 版面执行档位非法值应拒绝启动(string key, string value)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config((key, value)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
                                         && issue.Message.Contains(key.Split(':')[^1]));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("51")]
    public void 分块重叠百分比越界应拒绝启动(string percent)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ChunkOverlappedPercent", percent)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ChunkOverlappedPercent"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("50")]
    public void 分块重叠百分比边界值应放行(string percent)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ChunkOverlappedPercent", percent)), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ChunkOverlappedPercent"));
    }

    [Theory]
    [InlineData("Ai:Rag:TableContextSize", "-1")]
    [InlineData("Ai:Rag:ImageContextSize", "-1")]
    public void 表格图片上下文长度不得为负(string key, string value)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config((key, value)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && (issue.Message.Contains("TableContextSize") || issue.Message.Contains("ImageContextSize")));
    }

    [Theory]
    [InlineData("Ai:Rag:ChunkDelimiters")]
    [InlineData("Ai:Rag:ChunkChildrenDelimiters")]
    public void 分隔符表包含空项应拒绝启动(string section)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ($"{section}:0", ""),
            ($"{section}:1", "##")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains(section.Split(':')[^1]));
    }

    [Fact]
    public void 分块参数模型合法显式值不应误伤()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ChunkOverlappedPercent", "25"),
            ("Ai:Rag:TableContextSize", "32"),
            ("Ai:Rag:ImageContextSize", "32"),
            ("Ai:Rag:ChunkDelimiters:0", "##"),
            ("Ai:Rag:ChunkDelimiters:1", "\n\n")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && (issue.Message.Contains("ChunkOverlappedPercent")
                || issue.Message.Contains("TableContextSize")
                || issue.Message.Contains("ImageContextSize")
                || issue.Message.Contains("Delimiter")));
    }

    [Fact]
    public void OCR与版面合法显式值不应误伤()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:OcrModelSize", "Medium"),
            ("Ai:Rag:Ocr:Backend", "Cpu"),
            ("Ai:Rag:Ocr:Concurrency", "2"),
            ("Ai:Rag:Ocr:PageTimeoutSeconds", "30"),
            ("Ai:Rag:Layout:ScoreThreshold", "0.5"),
            ("Ai:Rag:Layout:Concurrency", "1"),
            ("Ai:Rag:Layout:MaxTablesPerPage", "12")), "Production");

        Assert.Empty(issues);
    }
}
