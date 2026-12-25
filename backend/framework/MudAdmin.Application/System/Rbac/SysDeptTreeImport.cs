using Mediator;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.TreeImport;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.Application.System;

/// <summary>
/// 部门批量导入行模型：单列必填「节点路径」，名称取路径末段。
/// </summary>
public sealed class SysDeptImportRowVo : IExcelRow
{
    /// <summary>节点路径（/ 分隔，根级只写名称）</summary>
    [ExcelColumn("节点路径", Order = 1, Required = true)]
    public string? Path { get; set; }

    /// <summary>显示排序（留空按行序自增）</summary>
    [ExcelColumn("排序", Order = 2)]
    public int? Order { get; set; }

    /// <summary>部门类别编码</summary>
    [ExcelColumn("部门类别", Order = 3)]
    public string? DeptCategory { get; set; }

    /// <summary>联系电话</summary>
    [ExcelColumn("联系电话", Order = 4)]
    public string? Phone { get; set; }

    /// <summary>邮箱</summary>
    [ExcelColumn("邮箱", Order = 5)]
    public string? Email { get; set; }

    /// <summary>Excel 行号（由导入适配器回填）</summary>
    public int RowNumber { get; set; }
}

/// <summary>解析预览（Excel）：只读，逐行错误不触碰数据库。</summary>
public sealed record PreviewSysDeptImportCommand(byte[] Content) : ICommand<TreeImportPreviewVo>, INonTransactionalCommand;

/// <summary>解析预览（文本粘贴）：只读。</summary>
public sealed record PreviewSysDeptImportTextCommand(string Text) : ICommand<TreeImportPreviewVo>, INonTransactionalCommand;

/// <summary>确认导入（Excel）：整批事务写入，任一行非法即零落库。</summary>
public sealed record ImportSysDeptTreeCommand(byte[] Content) : ICommand<TreeImportResultVo>;

/// <summary>确认导入（文本粘贴）：整批事务写入。</summary>
public sealed record ImportSysDeptTreeTextCommand(string Text) : ICommand<TreeImportResultVo>;

/// <summary>
/// 部门批量导入用例：Excel / 文本两条通道共用同一解析、规划与落库内核。
/// 结构特定逻辑（行模型、字段映射、数据范围）收在本文件，通用路径/重名/层级判定在共享内核。
/// </summary>
public sealed class SysDeptTreeImportHandler(
    ISysDeptRepository repository,
    ICurrentUser currentUser,
    ICacheStore cache,
    IExcelImporter importer)
    : ICommandHandler<PreviewSysDeptImportCommand, TreeImportPreviewVo>,
        ICommandHandler<PreviewSysDeptImportTextCommand, TreeImportPreviewVo>,
        ICommandHandler<ImportSysDeptTreeCommand, TreeImportResultVo>,
        ICommandHandler<ImportSysDeptTreeTextCommand, TreeImportResultVo>
{
    public async ValueTask<TreeImportPreviewVo> Handle(PreviewSysDeptImportCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, _, errors, total) = ParseExcel(command.Content);
        return await BuildPreviewAsync(inputs, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportPreviewVo> Handle(PreviewSysDeptImportTextCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, _, errors, total) = ParseText(command.Text);
        return await BuildPreviewAsync(inputs, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportResultVo> Handle(ImportSysDeptTreeCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, rows, errors, total) = ParseExcel(command.Content);
        return await ImportAsync(inputs, rows, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportResultVo> Handle(ImportSysDeptTreeTextCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, rows, errors, total) = ParseText(command.Text);
        return await ImportAsync(inputs, rows, errors, total, cancellationToken);
    }

    private (IReadOnlyList<TreeImportInput> Inputs, Dictionary<int, SysDeptImportRowVo> Rows,
        List<TreeImportPlanError> Errors, int Total) ParseExcel(byte[] content)
    {
        using var stream = new MemoryStream(content);
        var parsed = importer.Import<SysDeptImportRowVo>(stream);

        // 超限在规划前直接拒绝：错误带首个超限量行号，预览仍可渲染错误明细
        var limitError = TreeImportRowGuard.Check(parsed.Rows.Select(static row => row.RowNumber)
            .Concat(parsed.Errors.Select(static item => item.RowNumber)));
        if (limitError is not null)
        {
            return ([], [], [limitError], parsed.Total);
        }

        var errors = parsed.Errors
            .Select(item => new TreeImportPlanError(item.RowNumber, MapExcelErrorCode(item.Column), item.ToString()))
            .ToList();

        var inputs = new List<TreeImportInput>();
        var rows = new Dictionary<int, SysDeptImportRowVo>();
        foreach (var row in parsed.Rows)
        {
            if (!TreeImportParser.TryParsePath(row.Path, TreeImportLimits.MaxDepth, SysDept.MaxDeptNameLength,
                    out var segments, out var error))
            {
                errors.Add(error with { RowNumber = row.RowNumber });
                continue;
            }

            var rowErrors = ValidateOptionalFields(row).ToList();
            if (rowErrors.Count > 0)
            {
                errors.AddRange(rowErrors);
                continue;
            }

            rows[row.RowNumber] = row;
            inputs.Add(new TreeImportInput(row.RowNumber, segments, row.Order));
        }

        return (inputs, rows, errors, parsed.Total);
    }

    private static (IReadOnlyList<TreeImportInput> Inputs, Dictionary<int, SysDeptImportRowVo> Rows,
        List<TreeImportPlanError> Errors, int Total) ParseText(string text)
    {
        var (inputs, errors) = TreeImportParser.ParseText(text, TreeImportLimits.MaxDepth, SysDept.MaxDeptNameLength);
        var limitError = TreeImportRowGuard.Check(inputs.Select(static input => input.RowNumber)
            .Concat(errors.Select(static error => error.RowNumber)));
        if (limitError is not null)
        {
            return ([], [], [limitError], inputs.Count + errors.Count);
        }

        return (inputs, [], errors.ToList(), inputs.Count + errors.Count);
    }

    /// <summary>
    /// 选填列长度校验：领域工厂仍会兜底，但导入需要在规划前给出可定位的逐行错误。
    /// </summary>
    private static IEnumerable<TreeImportPlanError> ValidateOptionalFields(SysDeptImportRowVo row)
    {
        if (row.DeptCategory is { Length: > SysDept.MaxDeptCategoryLength })
        {
            yield return TooLong(row.RowNumber, "部门类别", SysDept.MaxDeptCategoryLength);
        }

        if (row.Phone is { Length: > SysDept.MaxPhoneLength })
        {
            yield return TooLong(row.RowNumber, "联系电话", SysDept.MaxPhoneLength);
        }

        if (row.Email is { Length: > SysDept.MaxEmailLength })
        {
            yield return TooLong(row.RowNumber, "邮箱", SysDept.MaxEmailLength);
        }
    }

    private static TreeImportPlanError TooLong(int rowNumber, string field, int max)
        => new(rowNumber, TreeImportErrorCodes.FieldTooLong, $"{field}长度不能超过 {max} 个字符");

    private async Task<TreeImportPreviewVo> BuildPreviewAsync(IReadOnlyList<TreeImportInput> inputs,
        IReadOnlyList<TreeImportPlanError> parseErrors, int total, CancellationToken ct)
    {
        var plan = await PlanAsync(inputs, ct);
        var errors = TreeImportVoBuilder.Merge(parseErrors, plan.Errors);

        return TreeImportVoBuilder.Preview(total, plan.Nodes.Count, errors,
            plan.Nodes.Select(node => new TreeNodeDraftVo
            {
                RowNumber = node.RowNumber,
                Path = node.Path,
                Name = node.Name,
                Depth = node.Depth,
                Order = node.Order,
                IsSupplement = node.Kind == TreeImportNodeKind.Supplement
            }).ToList());
    }

    private async ValueTask<TreeImportResultVo> ImportAsync(IReadOnlyList<TreeImportInput> inputs,
        Dictionary<int, SysDeptImportRowVo> rows,
        IReadOnlyList<TreeImportPlanError> parseErrors, int total, CancellationToken ct)
    {
        var existing = await repository.ListAsync(ct);
        var plan = TreeImportPlanner.Plan(inputs,
            existing.Select(item => new TreeImportNode(item.DeptId, item.ParentId, item.DeptName)).ToList(),
            TreeImportLimits.MaxDepth);

        var errors = TreeImportVoBuilder.Merge(parseErrors, plan.Errors);
        if (errors.Count > 0)
        {
            return TreeImportVoBuilder.Failure(total, errors);
        }

        var deptById = existing.ToDictionary(static item => item.DeptId);
        var idByPath = new Dictionary<string, long>(plan.ExistingIdByPath, StringComparer.Ordinal);
        var ancestorsByPath = new Dictionary<string, string?>(StringComparer.Ordinal);

        // 第一遍：解析父级归属（规划保证父级先于子级输出）并做父状态与数据范围校验；此阶段不写库。
        // idByPath 先含库内复用祖先，再按遍历顺序补入本批规划节点的临时主键；真实主键在落库后覆盖临时值，
        // 因此第二遍必须用父路径键实时取值，而不是本轮缓存下来的负数。
        var parentKeys = new string[plan.Nodes.Count];
        var plannedParentIds = new long[plan.Nodes.Count];
        for (var index = 0; index < plan.Nodes.Count; index++)
        {
            var node = plan.Nodes[index];
            var parentKey = TreeImportVoBuilder.ParentPathKey(node.PathKey);
            if (parentKey.Length == 0)
            {
                parentKeys[index] = string.Empty;
                plannedParentIds[index] = 0;
            }
            else if (!idByPath.TryGetValue(parentKey, out var parentId))
            {
                errors.Add(new TreeImportPlanError(node.RowNumber,
                    TreeImportErrorCodes.PathInvalid, $"节点'{node.Path}'的父级路径未能解析"));
                break;
            }
            else
            {
                parentKeys[index] = parentKey;
                plannedParentIds[index] = parentId;
            }

            if (!idByPath.ContainsKey(node.PathKey))
            {
                idByPath[node.PathKey] = -(index + 1);
            }
        }

        // 每个父级只校验一次，但错误必须落到引用它的首个节点行号上（同父多行只报一行，避免重复刷屏）。
        // parentId 为 0 表示挂到根下；负数是本批新建父级的临时主键，随本批落库不单独判可见性。
        var parentRowNumbers = new Dictionary<long, int>();
        for (var index = 0; index < plan.Nodes.Count; index++)
        {
            var parentId = plannedParentIds[index];
            if (parentId >= 0)
            {
                parentRowNumbers.TryAdd(parentId, plan.Nodes[index].RowNumber);
            }
        }

        foreach (var (parentId, rowNumber) in parentRowNumbers)
        {
            if (parentId != 0 && deptById.GetValueOrDefault(parentId) is { Status: not null } parent
                && parent.Status != SystemConstants.Normal)
            {
                errors.Add(new TreeImportPlanError(rowNumber, TreeImportErrorCodes.ParentDisabled,
                    $"上级部门'{parent.DeptName}'已停用，不允许新增子部门"));
            }
            else if (!currentUser.IsAdmin && !await repository.IsVisibleAsync(parentId, ct))
            {
                errors.Add(new TreeImportPlanError(rowNumber, TreeImportErrorCodes.DataScopeDenied,
                    $"没有权限在部门 {parentId} 下新增子部门"));
            }
        }

        if (errors.Count > 0)
        {
            return TreeImportVoBuilder.Failure(total, errors);
        }

        // 第二遍：按深度升序落库（父级先写，子级从 idByPath 取到刚回填的真实主键）
        foreach (var (node, index) in plan.Nodes.Select((node, index) => (node, index)))
        {
            var parentId = parentKeys[index].Length == 0 ? 0 : idByPath[parentKeys[index]];
            var parentAncestors = ParentAncestors(node.PathKey, ancestorsByPath, parentId, deptById);
            await repository.PurgeDeletedAsync(parentId, node.Name, ct);

            var row = node.Kind == TreeImportNodeKind.New && rows.TryGetValue(node.RowNumber, out var matched)
                ? matched
                : null;
            var entity = SysDept.Create(parentId, node.Name, row?.DeptCategory, node.Order, null,
                row?.Phone, row?.Email, null, parentAncestors);
            if (node.Depth == 1)
            {
                // 顶层节点祖先链固定为根前缀，与种子约定一致
                entity.Ancestors = SystemConstants.RootDeptAncestors;
            }

            await repository.AddAsync(entity, ct);

            idByPath[node.PathKey] = entity.DeptId;
            ancestorsByPath[node.PathKey] = entity.Ancestors;
        }

        await cache.IncrementAsync(CacheConstants.DeptScopeVersionKey, ct: ct);
        return TreeImportVoBuilder.Success(total, plan.Nodes.Count);
    }

    private async Task<TreeImportPlan> PlanAsync(IReadOnlyList<TreeImportInput> inputs, CancellationToken ct)
    {
        var existing = await repository.ListAsync(ct);
        return TreeImportPlanner.Plan(inputs,
            existing.Select(item => new TreeImportNode(item.DeptId, item.ParentId, item.DeptName)).ToList(),
            TreeImportLimits.MaxDepth);
    }

    private static string? ParentAncestors(string pathKey, Dictionary<string, string?> ancestorsByPath,
        long parentId, Dictionary<long, SysDept> deptById)
    {
        var parentKey = TreeImportVoBuilder.ParentPathKey(pathKey);
        if (parentKey.Length == 0)
        {
            return SystemConstants.RootDeptAncestors;
        }

        if (ancestorsByPath.TryGetValue(parentKey, out var tracked))
        {
            return tracked;
        }

        return deptById.GetValueOrDefault(parentId)?.Ancestors;
    }

    private static string MapExcelErrorCode(string? column) => column switch
    {
        "排序" => TreeImportErrorCodes.OrderInvalid,
        "节点路径" => TreeImportErrorCodes.PathRequired,
        _ => TreeImportErrorCodes.PathInvalid
    };
}
