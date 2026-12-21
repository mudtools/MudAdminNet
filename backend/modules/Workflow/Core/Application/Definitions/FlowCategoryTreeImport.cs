using Mediator;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.TreeImport;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>
/// 流程分类批量导入行模型：单列必填「节点路径」，名称取路径末段。
/// </summary>
public sealed class FlowCategoryImportRowVo : IExcelRow
{
    /// <summary>节点路径（/ 分隔，根级只写名称）</summary>
    [ExcelColumn("节点路径", Order = 1, Required = true)]
    public string? Path { get; set; }

    /// <summary>显示排序（留空按行序自增）</summary>
    [ExcelColumn("排序", Order = 2)]
    public int? Order { get; set; }

    /// <summary>Excel 行号（由导入适配器回填）</summary>
    public int RowNumber { get; set; }
}

/// <summary>解析预览（Excel）：只读，逐行错误不触碰数据库。</summary>
public sealed record PreviewFlowCategoryImportCommand(byte[] Content) : ICommand<TreeImportPreviewVo>;

/// <summary>解析预览（文本粘贴）：只读。</summary>
public sealed record PreviewFlowCategoryImportTextCommand(string Text) : ICommand<TreeImportPreviewVo>;

/// <summary>确认导入（Excel）：整批事务写入，任一行非法即零落库。</summary>
public sealed record ImportFlowCategoryTreeCommand(byte[] Content)
    : ICommand<TreeImportResultVo>, ITransactionalCommand;

/// <summary>确认导入（文本粘贴）：整批事务写入。</summary>
public sealed record ImportFlowCategoryTreeTextCommand(string Text)
    : ICommand<TreeImportResultVo>, ITransactionalCommand;

/// <summary>
/// 流程分类批量导入用例：与部门导入共用共享内核的路径解析/规划与祖级链维护。
/// 本文件只负责行模型、实体工厂与墓碑清理。
/// </summary>
public sealed class FlowCategoryTreeImportHandler(
    IFlowCategoryRepository repository,
    IExcelImporter importer)
    : ICommandHandler<PreviewFlowCategoryImportCommand, TreeImportPreviewVo>,
        ICommandHandler<PreviewFlowCategoryImportTextCommand, TreeImportPreviewVo>,
        ICommandHandler<ImportFlowCategoryTreeCommand, TreeImportResultVo>,
        ICommandHandler<ImportFlowCategoryTreeTextCommand, TreeImportResultVo>
{
    public async ValueTask<TreeImportPreviewVo> Handle(PreviewFlowCategoryImportCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, errors, total) = ParseExcel(command.Content);
        return await BuildPreviewAsync(inputs, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportPreviewVo> Handle(PreviewFlowCategoryImportTextCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, errors, total) = ParseText(command.Text);
        return await BuildPreviewAsync(inputs, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportResultVo> Handle(ImportFlowCategoryTreeCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, errors, total) = ParseExcel(command.Content);
        return await ImportAsync(inputs, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportResultVo> Handle(ImportFlowCategoryTreeTextCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, errors, total) = ParseText(command.Text);
        return await ImportAsync(inputs, errors, total, cancellationToken);
    }

    private (IReadOnlyList<TreeImportInput> Inputs, List<TreeImportPlanError> Errors, int Total) ParseExcel(
        byte[] content)
    {
        using var stream = new MemoryStream(content);
        var parsed = importer.Import<FlowCategoryImportRowVo>(stream);

        var errors = parsed.Errors
            .Select(item => new TreeImportPlanError(item.RowNumber, MapExcelErrorCode(item.Column), item.ToString()))
            .ToList();

        var inputs = new List<TreeImportInput>();
        foreach (var row in parsed.Rows)
        {
            if (!TreeImportParser.TryParsePath(row.Path, TreeImportLimits.MaxDepth, FlowCategory.MaxCategoryNameLength,
                    out var segments, out var error))
            {
                errors.Add(error with { RowNumber = row.RowNumber });
                continue;
            }

            inputs.Add(new TreeImportInput(row.RowNumber, segments, row.Order));
        }

        EnsureWithinRowLimit(inputs.Count + errors.Count);
        return (inputs, errors, inputs.Count + errors.Count);
    }

    private static (IReadOnlyList<TreeImportInput> Inputs, List<TreeImportPlanError> Errors, int Total) ParseText(
        string text)
    {
        var (inputs, errors) = TreeImportParser.ParseText(text, TreeImportLimits.MaxDepth,
            FlowCategory.MaxCategoryNameLength);
        EnsureWithinRowLimit(inputs.Count + errors.Count);
        return (inputs, errors.ToList(), inputs.Count + errors.Count);
    }

    /// <summary>单批行数上限：超出直接拒绝，避免大事务（Excel 适配器的 5000 行上限不是本场景口径）。</summary>
    private static void EnsureWithinRowLimit(int total)
    {
        if (total > TreeImportLimits.MaxRows)
        {
            throw new ServiceException($"单次导入不能超过 {TreeImportLimits.MaxRows} 行，请拆分后重试");
        }
    }

    private async Task<TreeImportPreviewVo> BuildPreviewAsync(IReadOnlyList<TreeImportInput> inputs,
        IReadOnlyList<TreeImportPlanError> parseErrors, int total, CancellationToken ct)
    {
        var existing = await repository.ListAsync(ct);
        var plan = TreeImportPlanner.Plan(inputs,
            existing.Select(item => new TreeImportNode(item.CategoryId, item.ParentId, item.CategoryName)).ToList(),
            TreeImportLimits.MaxDepth);
        var errors = Merge(parseErrors, plan.Errors);

        return new TreeImportPreviewVo
        {
            TotalRows = total,
            ValidRows = plan.Nodes.Count,
            ErrorCount = errors.Count,
            Nodes = plan.Nodes.Select(node => new TreeNodeDraftVo
            {
                RowNumber = node.RowNumber,
                Path = node.Path,
                Name = node.Name,
                Depth = node.Depth,
                Order = node.Order,
                IsSupplement = node.Kind == TreeImportNodeKind.Supplement
            }).ToList(),
            Errors = ToErrorVos(errors)
        };
    }

    private async ValueTask<TreeImportResultVo> ImportAsync(IReadOnlyList<TreeImportInput> inputs,
        IReadOnlyList<TreeImportPlanError> parseErrors, int total, CancellationToken ct)
    {
        var existing = await repository.ListAsync(ct);
        var plan = TreeImportPlanner.Plan(inputs,
            existing.Select(item => new TreeImportNode(item.CategoryId, item.ParentId, item.CategoryName)).ToList(),
            TreeImportLimits.MaxDepth);

        var errors = Merge(parseErrors, plan.Errors);
        if (errors.Count > 0)
        {
            return Failure(total, errors);
        }

        var categoryById = existing.ToDictionary(static item => item.CategoryId);
        var idByPath = new Dictionary<string, long>(plan.ExistingIdByPath, StringComparer.Ordinal);
        var ancestorsByPath = new Dictionary<string, string?>(StringComparer.Ordinal);

        // 规划输出按深度升序：先把本批节点的临时主键补进映射，子级才能解析父级
        foreach (var (node, index) in plan.Nodes.Select((node, index) => (node, index)))
        {
            if (!idByPath.ContainsKey(node.PathKey))
            {
                idByPath[node.PathKey] = -(index + 1);
            }
        }

        // 再按同样顺序落库：父级先写，子级拿到真实主键拼祖级链
        foreach (var node in plan.Nodes)
        {
            var parentId = node.Depth == 1 ? 0 : idByPath[ParentPathKey(node.PathKey)];
            var parentAncestors = ParentAncestors(node.PathKey, ancestorsByPath, parentId, categoryById);
            await repository.PurgeDeletedAsync(parentId, node.Name, ct);

            var entity = FlowCategory.Create(parentId, parentAncestors, node.Name, node.Order);
            if (node.Depth == 1)
            {
                // 顶层节点祖先链固定为根前缀，与种子约定一致
                entity.Ancestors = FlowCategory.RootAncestors;
            }

            await repository.AddAsync(entity, ct);

            idByPath[node.PathKey] = entity.CategoryId;
            ancestorsByPath[node.PathKey] = entity.Ancestors;
        }

        return new TreeImportResultVo
        {
            TotalRows = total,
            SuccessRows = plan.Nodes.Count,
            ErrorCount = 0,
            Success = true,
            Errors = []
        };
    }

    private static string ParentPathKey(string pathKey)
    {
        var separator = pathKey.LastIndexOf(TreeImportParser.Separator);
        return separator < 0 ? string.Empty : pathKey[..separator];
    }

    private static string? ParentAncestors(string pathKey, Dictionary<string, string?> ancestorsByPath,
        long parentId, Dictionary<long, FlowCategory> categoryById)
    {
        var parentKey = ParentPathKey(pathKey);
        if (parentKey.Length == 0)
        {
            return FlowCategory.RootAncestors;
        }

        if (ancestorsByPath.TryGetValue(parentKey, out var tracked))
        {
            return tracked;
        }

        return categoryById.GetValueOrDefault(parentId)?.Ancestors;
    }

    private static List<TreeImportPlanError> Merge(IReadOnlyList<TreeImportPlanError> first,
        IReadOnlyList<TreeImportPlanError> second)
        => first.Concat(second)
            .OrderBy(static item => item.RowNumber)
            .ThenBy(static item => item.Code)
            .ToList();

    private static List<TreeImportErrorVo> ToErrorVos(List<TreeImportPlanError> errors)
        => errors.Select(item => new TreeImportErrorVo
        {
            RowNumber = item.RowNumber,
            Code = item.Code,
            Message = item.Message
        }).ToList();

    private static TreeImportResultVo Failure(int total, List<TreeImportPlanError> errors)
        => new()
        {
            TotalRows = total,
            SuccessRows = 0,
            ErrorCount = errors.Count,
            Success = false,
            Errors = ToErrorVos(errors)
        };

    private static string MapExcelErrorCode(string? column) => column switch
    {
        "排序" => TreeImportErrorCodes.OrderInvalid,
        "节点路径" => TreeImportErrorCodes.PathRequired,
        _ => TreeImportErrorCodes.PathInvalid
    };
}
