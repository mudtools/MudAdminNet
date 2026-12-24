using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 任务失败异常的内存归一与聚类：数字/路径/引号内容先归一，避免同一类被拆散。
/// 纯函数、无 IO，供诊断 Handler 与测试直接复用。
/// </summary>
internal static partial class JobExceptionClustering
{
    /// <summary>返回给模型的异常聚类上限</summary>
    public const int MaxExceptionClusters = 8;

    /// <summary>归一化首行长度上限</summary>
    public const int MaxFirstLineLength = 200;

    /// <summary>按「异常类型 + 归一化首行」计数</summary>
    public static List<JobExceptionClusterVo> Cluster(IReadOnlyList<JobFailureTimelineItemVo> failures)
    {
        return failures
            .Where(item => !string.IsNullOrWhiteSpace(item.ExceptionSummary))
            .Select(item =>
            {
                var (exceptionType, firstLine) = ParseException(item.ExceptionSummary!);
                return (item.OccurredAt, ExceptionType: exceptionType, FirstLine: firstLine);
            })
            .GroupBy(item => (item.ExceptionType, item.FirstLine))
            .Select(groupItem => new JobExceptionClusterVo(
                groupItem.Key.ExceptionType,
                groupItem.Key.FirstLine,
                groupItem.Count(),
                groupItem.Max(item => item.OccurredAt)))
            .OrderByDescending(cluster => cluster.Count)
            .ThenByDescending(cluster => cluster.LastSeen)
            .ThenBy(cluster => cluster.ExceptionType, StringComparer.Ordinal)
            .ThenBy(cluster => cluster.FirstLine, StringComparer.Ordinal)
            .Take(MaxExceptionClusters)
            .ToList();
    }

    /// <summary>异常摘要：截断到首行并去掉毫秒级细节，控制 token 成本</summary>
    public static string? SummarizeException(string? exceptionInfo)
    {
        if (string.IsNullOrWhiteSpace(exceptionInfo))
        {
            return null;
        }

        var firstLine = exceptionInfo.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[0];
        return firstLine.Length <= MaxFirstLineLength ? firstLine : firstLine[..MaxFirstLineLength] + "…";
    }

    /// <summary>解析异常类型与归一化首行（异常类型前缀与消息分离，消息去数字/路径/引号内容）</summary>
    public static (string ExceptionType, string FirstLine) ParseException(string summary)
    {
        var line = summary.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? summary.Trim();
        var exceptionType = ExtractExceptionType(line);
        var message = line;
        var colon = line.IndexOf(':');
        if (colon > 0 && IsExceptionTypeLike(line[..colon].Trim()))
        {
            message = line[(colon + 1)..];
        }

        var normalized = NormalizeFirstLine(message);
        return (exceptionType, normalized.Length == 0 ? "（无异常消息）" : normalized);
    }

    private static string ExtractExceptionType(string line)
    {
        var colon = line.IndexOf(':');
        if (colon > 0)
        {
            var prefix = line[..colon].Trim();
            if (IsExceptionTypeLike(prefix))
            {
                return LastTypeSegment(prefix);
            }
        }

        var match = ExceptionTypePattern.Match(line);
        return match.Success ? LastTypeSegment(match.Value) : "Unknown";
    }

    private static bool IsExceptionTypeLike(string text) => IsExceptionTypePattern.IsMatch(text);

    private static string LastTypeSegment(string typeName)
    {
        var dot = typeName.LastIndexOf('.');
        return dot >= 0 && dot < typeName.Length - 1 ? typeName[(dot + 1)..] : typeName;
    }

    /// <summary>归一化：引号内容、路径与数字替换为占位符，压缩空白并限制长度</summary>
    private static string NormalizeFirstLine(string text)
    {
        var normalized = QuotedContentPattern.Replace(text, "?");
        normalized = WindowsPathPattern.Replace(normalized, "<path>");
        normalized = UnixPathPattern.Replace(normalized, "<path>");
        normalized = NumberPattern.Replace(normalized, "<n>");
        normalized = WhitespacePattern.Replace(normalized, " ").Trim();
        return normalized.Length <= MaxFirstLineLength ? normalized : normalized[..MaxFirstLineLength] + "…";
    }

    private static readonly Regex ExceptionTypePattern = GetExceptionTypePattern();

    private static readonly Regex IsExceptionTypePattern = GetIsExceptionTypePattern();

    private static readonly Regex QuotedContentPattern = GetQuotedContentPattern();

    private static readonly Regex WindowsPathPattern = GetWindowsPathPattern();

    private static readonly Regex UnixPathPattern = GetUnixPathPattern();

    private static readonly Regex NumberPattern = GetNumberPattern();

    private static readonly Regex WhitespacePattern = GetWhitespacePattern();

    [GeneratedRegex(@"\b[A-Za-z_][\w.]*(?:Exception|Error)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetExceptionTypePattern();
    [GeneratedRegex(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetWhitespacePattern();
    [GeneratedRegex(@"\d+(?:\.\d+)?", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetNumberPattern();
    [GeneratedRegex(@"(?<!\w)/[\w.-]+(?:/[\w.-]+)+", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetUnixPathPattern();
    [GeneratedRegex(@"[A-Za-z]:\\[^\s]+", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetWindowsPathPattern();
    [GeneratedRegex(@"'[^']*'|""[^""]*""|`[^`]*`|“[^”]*”|‘[^’]*’", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetQuotedContentPattern();
    [GeneratedRegex(@"^(?:[A-Za-z_][\w.]*)?(?:Exception|Error)$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetIsExceptionTypePattern();
}
