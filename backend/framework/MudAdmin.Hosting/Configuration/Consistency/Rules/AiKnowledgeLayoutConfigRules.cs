using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// AI 知识库版面/表格识别档位与印章识别成本告警。
/// </summary>
internal sealed class AiKnowledgeLayoutConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        // 版面/表格执行档位。
        var rag = context.GetSection("Ai:Rag");
        var ragDefaults = new AiRagOptions();
        var layoutSection = context.GetSection("Ai:Rag:Layout");
        var layoutDefaults = new AiRagLayoutOptions();
        var scoreThreshold = layoutSection.GetValue("ScoreThreshold", layoutDefaults.ScoreThreshold);
        var layoutConcurrency = layoutSection.GetValue("Concurrency", layoutDefaults.Concurrency);
        var maxTablesPerPage = layoutSection.GetValue("MaxTablesPerPage", layoutDefaults.MaxTablesPerPage);
        if (scoreThreshold is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Layout:ScoreThreshold 必须在 0..1 之间"));
        }
        if (layoutConcurrency is < 1 or > 4)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Layout:Concurrency 必须在 1..4 之间"));
        }
        if (maxTablesPerPage < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Layout:MaxTablesPerPage 不能为负（0 表示禁用表格结构识别）"));
        }
        // 版面关闭但印章识别开着：印章只能退回“整页检测”，每页多一次检测推理。
        // 配置本身可跑，只是成本高于预期，因此只告警不拒绝启动。
        if (rag.GetValue("SealRecognitionEnabled", ragDefaults.SealRecognitionEnabled)
            && !rag.GetValue("LayoutAnalysisEnabled", ragDefaults.LayoutAnalysisEnabled))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Rag:LayoutAnalysisEnabled 为 false 且 SealRecognitionEnabled 为 true，" +
                "印章将退回整页检测（每页一次额外推理），如无印章文档建议关闭 SealRecognitionEnabled"));
        }

        return issues;
    }
}
