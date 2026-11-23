namespace MudAdmin.SharedKernel.Excel;

/// <summary>
/// 导入结果（对应源 ExcelResult）：Analysis 为面向用户的中文汇总（失败时由用例抛出），
/// Success/Failure 明细便于前端展示与排错。
/// </summary>
/// <typeparam name="T">导入行模型</typeparam>
public sealed class ExcelImportResult<T>
{
    /// <summary>结论里最多列出的明细条数（上万条失败会把响应体撑爆）</summary>
    public const int MaxAnalysisDetails = 50;

    /// <summary>总数据行数</summary>
    public int Total { get; set; }

    /// <summary>成功条数</summary>
    public int SuccessNum { get; set; }

    /// <summary>失败条数</summary>
    public int FailureNum { get; set; }

    /// <summary>成功提示明细（"?、账号 xxx 导入成功"）</summary>
    public List<string> SuccessMessages { get; } = [];

    /// <summary>失败明细（"?、账号 xxx 导入失败：原因"）</summary>
    public List<string> FailureMessages { get; } = [];

    /// <summary>是否存在失败</summary>
    public bool HasFailure => FailureNum > 0;

    /// <summary>
    /// 结果摘要（对应源 getAnalysis）：
    /// 有失败 → 汇总失败原因（明细限 <see cref="MaxAnalysisDetails"/> 条，其余折叠为计数）；
    /// 全部成功 → 汇总成功条数。
    /// </summary>
    public string Analysis
    {
        get
        {
            if (FailureNum > 0)
            {
                return $"很抱歉，导入失败！共 {FailureNum} 条数据格式不正确，错误如下："
                       + Environment.NewLine + Summarize(FailureMessages, FailureNum);
            }

            return $"恭喜您，数据已全部导入成功！共 {SuccessNum} 条，数据如下："
                   + Environment.NewLine + Summarize(SuccessMessages, SuccessNum);
        }
    }

    private static string Summarize(List<string> messages, int total)
    {
        var detail = string.Join(Environment.NewLine, messages.Take(MaxAnalysisDetails));
        var counted = Math.Max(messages.Count, total);
        var hidden = counted - Math.Min(MaxAnalysisDetails, messages.Count);
        return hidden > 0
            ? detail + $"{Environment.NewLine}…（另有 {hidden} 条未列出，共 {counted} 条）"
            : detail;
    }
}
