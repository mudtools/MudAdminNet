namespace MudAdmin.SharedKernel.TreeImport;

/// <summary>
/// 路径文本解析：把一行原始文本拆成路径分段，并做长度/深度/空段校验。
/// 纯函数，无状态；三结构与两条通道（Excel / 文本粘贴）共用。
/// </summary>
public static class TreeImportParser
{
    /// <summary>路径分隔符</summary>
    public const char Separator = '/';

    /// <summary>
    /// 解析单行路径。
    /// </summary>
    /// <param name="raw">原始文本行</param>
    /// <param name="maxDepth">层级上限</param>
    /// <param name="maxNameLength">节点名称长度上限（按结构传入）</param>
    /// <param name="segments">解析成功的分段</param>
    /// <param name="error">解析失败时的错误</param>
    public static bool TryParsePath(string? raw, int maxDepth, int maxNameLength,
        out IReadOnlyList<string> segments, out TreeImportPlanError error)
    {
        segments = [];
        var rowText = raw?.Trim() ?? string.Empty;
        if (rowText.Length == 0)
        {
            error = new TreeImportPlanError(0, TreeImportErrorCodes.PathRequired, "节点路径不能为空");
            return false;
        }

        var parts = rowText.Split(Separator);
        var result = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            var segment = part.Trim();
            if (segment.Length == 0)
            {
                error = new TreeImportPlanError(0, TreeImportErrorCodes.PathInvalid,
                    $"节点路径含空层级：'{rowText}'");
                return false;
            }
            if (segment.Length > maxNameLength)
            {
                error = new TreeImportPlanError(0, TreeImportErrorCodes.NameTooLong,
                    $"节点名称'{segment}'不能超过 {maxNameLength} 个字符");
                return false;
            }
            result.Add(segment);
        }

        if (result.Count > maxDepth)
        {
            error = new TreeImportPlanError(0, TreeImportErrorCodes.DepthExceeded,
                $"节点路径层级不能超过 {maxDepth} 层：'{rowText}'");
            return false;
        }

        segments = result;
        error = null!;
        return true;
    }

    /// <summary>
    /// 解析整段文本（文本粘贴通道）：逐行处理，空行静默忽略，行号为文本中的真实行号（1 基）。
    /// </summary>
    public static (IReadOnlyList<TreeImportInput> Inputs, IReadOnlyList<TreeImportPlanError> Errors) ParseText(
        string text, int maxDepth, int maxNameLength)
    {
        var inputs = new List<TreeImportInput>();
        var errors = new List<TreeImportPlanError>();

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var rowNumber = index + 1;
            if (!TryParsePath(line, maxDepth, maxNameLength, out var segments, out var parseError))
            {
                errors.Add(parseError with { RowNumber = rowNumber });
                continue;
            }

            inputs.Add(new TreeImportInput(rowNumber, segments, null));
        }

        return (inputs, errors);
    }

    /// <summary>路径唯一键：大写归一后以分隔符连接，保证大小写不敏感口径一致。</summary>
    public static string PathKey(IReadOnlyList<string> segments)
        => string.Join(Separator, segments.Select(static segment => segment.ToUpperInvariant()));
}
