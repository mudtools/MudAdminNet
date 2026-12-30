using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// 引用审计指标：逐条结果计数 + 覆盖量累计，标签只含闭合结果集与档位，不携带正文/片段定位。
/// </summary>
public sealed class AiCitationAuditMetricsTests
{
    [Fact]
    public void 引用审计指标按结果与覆盖量计数且标签不含正文()
    {
        using var recorder = new AiChatMetricsRecorder();
        var result = new AiCitationAuditResult(
            new[] { new AiCitationAuditItem(1, true), new AiCitationAuditItem(2, false) },
            new AiCitationAuditSummary(2, 1, 1, AiCitationAuditModes.Warn));

        AiChatMetrics.OnCitationAudit(result, AiCitationAuditModes.Warn);

        Assert.Equal(4, recorder.CitationAudits.Count);
        Assert.Contains(recorder.CitationAudits,
            item => item.Result == "verified" && item.Mode == AiCitationAuditModes.Warn && item.Value == 1);
        Assert.Contains(recorder.CitationAudits,
            item => item.Result == "unverified" && item.Mode == AiCitationAuditModes.Warn && item.Value == 1);
        Assert.Contains(recorder.CitationAudits,
            item => item.Result == "total" && item.Mode == AiCitationAuditModes.Warn && item.Value == 2);
        Assert.Contains(recorder.CitationAudits,
            item => item.Result == "verified" && item.Mode == AiCitationAuditModes.Warn && item.Value == 1);
        Assert.All(recorder.CitationAudits,
            item => Assert.False(item.Result.Contains("正文", StringComparison.Ordinal)
                                 || item.Result.Contains("片段", StringComparison.Ordinal)));
    }
}
