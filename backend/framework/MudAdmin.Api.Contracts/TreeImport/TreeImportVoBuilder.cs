using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.Api.Contracts.TreeImport;

/// <summary>
/// 三结构树形导入共用的响应装配：错误合并排序、VO 转换与预览/结果构造只保留一份实现，
/// 避免部门 / 文档目录 / 流程分类各自复制排序口径与失败文案。
/// </summary>
public static class TreeImportVoBuilder
{
    /// <summary>合并两阶段错误（解析期 + 规划/落库校验期），按行号、错误码稳定排序。</summary>
    public static List<TreeImportPlanError> Merge(IReadOnlyList<TreeImportPlanError> first,
        IReadOnlyList<TreeImportPlanError> second)
        => first.Concat(second)
            .OrderBy(static item => item.RowNumber)
            .ThenBy(static item => item.Code)
            .ToList();

    /// <summary>构造解析预览响应。</summary>
    public static TreeImportPreviewVo Preview(int totalRows, int validRows,
        List<TreeImportPlanError> errors, IReadOnlyList<TreeNodeDraftVo> nodes)
        => new()
        {
            TotalRows = totalRows,
            ValidRows = validRows,
            ErrorCount = errors.Count,
            Nodes = nodes,
            Errors = ToErrorVos(errors)
        };

    /// <summary>构造整批失败的入库结果（零落库）。</summary>
    public static TreeImportResultVo Failure(int totalRows, List<TreeImportPlanError> errors)
        => new()
        {
            TotalRows = totalRows,
            SuccessRows = 0,
            ErrorCount = errors.Count,
            Success = false,
            Errors = ToErrorVos(errors)
        };

    /// <summary>构造整批成功的入库结果。</summary>
    public static TreeImportResultVo Success(int totalRows, int successRows)
        => new()
        {
            TotalRows = totalRows,
            SuccessRows = successRows,
            ErrorCount = 0,
            Success = true,
            Errors = []
        };

    /// <summary>规划错误 → 对外错误 VO。</summary>
    public static List<TreeImportErrorVo> ToErrorVos(List<TreeImportPlanError> errors)
        => errors.Select(item => new TreeImportErrorVo
        {
            RowNumber = item.RowNumber,
            Code = item.Code,
            Message = item.Message
        }).ToList();

    /// <summary>由路径键取父级路径键（根级返回空串）。</summary>
    public static string ParentPathKey(string pathKey)
    {
        var separator = pathKey.LastIndexOf(TreeImportParser.Separator);
        return separator < 0 ? string.Empty : pathKey[..separator];
    }
}
