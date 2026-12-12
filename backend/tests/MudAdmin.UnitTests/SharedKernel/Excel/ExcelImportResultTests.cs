using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.UnitTests.SharedKernel.Excel;

/// <summary>
/// 导入结果摘要（对应源 ExcelResult.getAnalysis）：
/// 失败/成功明细都限制在 <see cref="ExcelImportResult{T}.MaxAnalysisDetails"/> 条，
/// 其余折叠为计数——上万行失败不能把响应体撑爆（方案 §1.4 缺口 4、§13.6）。
/// </summary>
public class ExcelImportResultTests
{
    /// <summary>构造 n 条明细的结果</summary>
    private static ExcelImportResult<string> FailureResult(int count)
    {
        var result = new ExcelImportResult<string> { Total = count };
        for (var i = 1; i <= count; i++)
        {
            result.FailureNum++;
            result.FailureMessages.Add($"{i}、账号 user{i} 导入失败：账号已存在");
        }
        return result;
    }

    [Fact]
    public void 失败明细超过五十条应截断并给出总数()
    {
        const int count = ExcelImportResult<string>.MaxAnalysisDetails + 10;
        var result = FailureResult(count);

        var lines = result.Analysis.Split(Environment.NewLine);

        Assert.True(result.HasFailure);
        Assert.Contains($"共 {count} 条数据格式不正确", lines[0]);
        // 表头 + 50 条明细 + 折叠摘要
        Assert.Equal(ExcelImportResult<string>.MaxAnalysisDetails + 2, lines.Length);
        Assert.Contains("user50", lines[ExcelImportResult<string>.MaxAnalysisDetails]);
        Assert.DoesNotContain("user51", result.Analysis);
        Assert.Contains($"另有 10 条未列出，共 {count} 条", result.Analysis);
    }

    [Fact]
    public void 失败明细未超限时不应出现折叠摘要()
    {
        var result = FailureResult(3);

        Assert.DoesNotContain("未列出", result.Analysis);
        Assert.Equal(4, result.Analysis.Split(Environment.NewLine).Length);
    }

    [Fact]
    public void 全部成功应汇总成功条数且明细同样截断()
    {
        const int count = ExcelImportResult<string>.MaxAnalysisDetails + 5;
        var result = new ExcelImportResult<string> { Total = count };
        for (var i = 1; i <= count; i++)
        {
            result.SuccessNum++;
            result.SuccessMessages.Add($"{i}、账号 user{i} 导入成功");
        }

        Assert.False(result.HasFailure);
        Assert.Contains($"数据已全部导入成功！共 {count} 条", result.Analysis);
        Assert.Contains($"另有 5 条未列出，共 {count} 条", result.Analysis);
    }

    [Fact]
    public void 空结果不应判定为失败()
    {
        var result = new ExcelImportResult<string>();

        Assert.False(result.HasFailure);
        Assert.Contains("共 0 条", result.Analysis);
    }
}
