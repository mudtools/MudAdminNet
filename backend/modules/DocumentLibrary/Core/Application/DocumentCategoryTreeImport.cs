using Mediator;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.TreeImport;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.Modules.DocumentLibrary.Application;

/// <summary>
/// 文档分类批量导入行模型：单列必填「节点路径」，名称取路径末段；
/// 编码留空时由后端按名称自动生成并在预览回显。
/// </summary>
public sealed class DocumentCategoryImportRowVo : IExcelRow
{
    /// <summary>节点路径（/ 分隔，根级只写名称）</summary>
    [ExcelColumn("节点路径", Order = 1, Required = true)]
    public string? Path { get; set; }

    /// <summary>分类编码（选填，留空自动生成）</summary>
    [ExcelColumn("分类编码", Order = 2)]
    public string? Code { get; set; }

    /// <summary>显示排序（留空按行序自增）</summary>
    [ExcelColumn("排序", Order = 3)]
    public int? Order { get; set; }

    /// <summary>分类展示色</summary>
    [ExcelColumn("颜色", Order = 4)]
    public string? Color { get; set; }

    /// <summary>分类图标标识</summary>
    [ExcelColumn("图标", Order = 5)]
    public string? Icon { get; set; }

    /// <summary>分类描述</summary>
    [ExcelColumn("描述", Order = 6)]
    public string? Description { get; set; }

    /// <summary>Excel 行号（由导入适配器回填）</summary>
    public int RowNumber { get; set; }
}

/// <summary>解析预览（Excel）：只读，逐行错误不触碰数据库。</summary>
public sealed record PreviewDocumentCategoryImportCommand(byte[] Content) : ICommand<TreeImportPreviewVo>, INonTransactionalCommand;

/// <summary>解析预览（文本粘贴）：只读。</summary>
public sealed record PreviewDocumentCategoryImportTextCommand(string Text) : ICommand<TreeImportPreviewVo>, INonTransactionalCommand;

/// <summary>确认导入（Excel）：整批事务写入，任一行非法即零落库。</summary>
public sealed record ImportDocumentCategoryTreeCommand(byte[] Content)
    : ICommand<TreeImportResultVo>;

/// <summary>确认导入（文本粘贴）：整批事务写入。</summary>
public sealed record ImportDocumentCategoryTreeTextCommand(string Text)
    : ICommand<TreeImportResultVo>;

/// <summary>
/// 文档分类批量导入用例：与部门导入共用共享内核的路径解析/规划，
/// 本文件负责编码生成、层级校验与实体工厂。
/// </summary>
public sealed class DocumentCategoryTreeImportHandler(
    IDocumentCategoryRepository repository,
    TimeProvider timeProvider,
    IExcelImporter importer)
    : ICommandHandler<PreviewDocumentCategoryImportCommand, TreeImportPreviewVo>,
        ICommandHandler<PreviewDocumentCategoryImportTextCommand, TreeImportPreviewVo>,
        ICommandHandler<ImportDocumentCategoryTreeCommand, TreeImportResultVo>,
        ICommandHandler<ImportDocumentCategoryTreeTextCommand, TreeImportResultVo>
{
    /// <summary>自动生成编码的基名长度上限</summary>
    private const int MaxCodeBaseLength = 20;

    /// <summary>自动生成编码的兜底基名</summary>
    private const string FallbackCodeBase = "NODE";

    public async ValueTask<TreeImportPreviewVo> Handle(PreviewDocumentCategoryImportCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, rows, errors, total) = ParseExcel(command.Content);
        return await BuildPreviewAsync(inputs, rows, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportPreviewVo> Handle(PreviewDocumentCategoryImportTextCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, rows, errors, total) = ParseText(command.Text);
        return await BuildPreviewAsync(inputs, rows, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportResultVo> Handle(ImportDocumentCategoryTreeCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, rows, errors, total) = ParseExcel(command.Content);
        return await ImportAsync(inputs, rows, errors, total, cancellationToken);
    }

    public async ValueTask<TreeImportResultVo> Handle(ImportDocumentCategoryTreeTextCommand command,
        CancellationToken cancellationToken)
    {
        var (inputs, rows, errors, total) = ParseText(command.Text);
        return await ImportAsync(inputs, rows, errors, total, cancellationToken);
    }

    private (IReadOnlyList<TreeImportInput> Inputs, Dictionary<int, DocumentCategoryImportRowVo> Rows,
        List<TreeImportPlanError> Errors, int Total) ParseExcel(byte[] content)
    {
        using var stream = new MemoryStream(content);
        var parsed = importer.Import<DocumentCategoryImportRowVo>(stream);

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
        var rows = new Dictionary<int, DocumentCategoryImportRowVo>();
        foreach (var row in parsed.Rows)
        {
            if (!TreeImportParser.TryParsePath(row.Path, TreeImportLimits.MaxDepth, MaxNameLength,
                    out var segments, out var error))
            {
                errors.Add(error with { RowNumber = row.RowNumber });
                continue;
            }

            var rowErrors = ValidateOptionalFields(row).ToList();
            if (rowErrors.Count > 0)
            {
                // 选填列非法的行不进入规划：避免带着错误数据参与编码/层级判定
                errors.AddRange(rowErrors);
                continue;
            }

            inputs.Add(new TreeImportInput(row.RowNumber, segments, row.Order));
            rows[row.RowNumber] = row;
        }

        return (inputs, rows, errors, parsed.Total);
    }

    private static (IReadOnlyList<TreeImportInput> Inputs, Dictionary<int, DocumentCategoryImportRowVo> Rows,
        List<TreeImportPlanError> Errors, int Total) ParseText(string text)
    {
        var (inputs, errors) = TreeImportParser.ParseText(text, TreeImportLimits.MaxDepth, MaxNameLength);
        var limitError = TreeImportRowGuard.Check(inputs.Select(static input => input.RowNumber)
            .Concat(errors.Select(static error => error.RowNumber)));
        if (limitError is not null)
        {
            return ([], [], [limitError], inputs.Count + errors.Count);
        }

        return (inputs, new Dictionary<int, DocumentCategoryImportRowVo>(), errors.ToList(),
            inputs.Count + errors.Count);
    }

    /// <summary>选填字段长度校验（领域上限与单节点表单一致）。</summary>
    private static IEnumerable<TreeImportPlanError> ValidateOptionalFields(DocumentCategoryImportRowVo row)
    {
        if (row.Code is { Length: > MaxCodeLength })
        {
            yield return new TreeImportPlanError(row.RowNumber, TreeImportErrorCodes.CodeTooLong,
                $"分类编码不能超过 {MaxCodeLength} 个字符");
        }

        if (row.Color is { Length: > MaxColorLength })
        {
            yield return new TreeImportPlanError(row.RowNumber, TreeImportErrorCodes.FieldTooLong,
                $"颜色不能超过 {MaxColorLength} 个字符");
        }

        if (row.Icon is { Length: > MaxIconLength })
        {
            yield return new TreeImportPlanError(row.RowNumber, TreeImportErrorCodes.FieldTooLong,
                $"图标不能超过 {MaxIconLength} 个字符");
        }

        if (row.Description is { Length: > MaxDescriptionLength })
        {
            yield return new TreeImportPlanError(row.RowNumber, TreeImportErrorCodes.FieldTooLong,
                $"描述不能超过 {MaxDescriptionLength} 个字符");
        }
    }

    private async Task<TreeImportPreviewVo> BuildPreviewAsync(IReadOnlyList<TreeImportInput> inputs,
        IReadOnlyDictionary<int, DocumentCategoryImportRowVo> rows, IReadOnlyList<TreeImportPlanError> parseErrors,
        int total, CancellationToken ct)
    {
        var existing = await repository.ListAsync(ct);
        var plan = TreeImportPlanner.Plan(inputs,
            existing.Select(item => new TreeImportNode(item.Id, item.ParentId, item.Name)).ToList(),
            TreeImportLimits.MaxDepth);

        var resolved = ResolveNodes(plan, existing, rows, out var resolveErrors);
        var errors = TreeImportVoBuilder.Merge(TreeImportVoBuilder.Merge(parseErrors, plan.Errors), resolveErrors);

        return TreeImportVoBuilder.Preview(total, resolved.Count, errors,
            resolved.Select(item => item.Draft).ToList());
    }

    private async ValueTask<TreeImportResultVo> ImportAsync(IReadOnlyList<TreeImportInput> inputs,
        IReadOnlyDictionary<int, DocumentCategoryImportRowVo> rows, IReadOnlyList<TreeImportPlanError> parseErrors,
        int total, CancellationToken ct)
    {
        var existing = await repository.ListAsync(ct);
        var plan = TreeImportPlanner.Plan(inputs,
            existing.Select(item => new TreeImportNode(item.Id, item.ParentId, item.Name)).ToList(),
            TreeImportLimits.MaxDepth);

        var resolved = ResolveNodes(plan, existing, rows, out var resolveErrors);
        var errors = TreeImportVoBuilder.Merge(TreeImportVoBuilder.Merge(parseErrors, plan.Errors), resolveErrors);
        if (errors.Count > 0)
        {
            return TreeImportVoBuilder.Failure(total, errors);
        }

        var idByPath = new Dictionary<string, long>(plan.ExistingIdByPath, StringComparer.Ordinal);

        // 按深度升序落库：父级先写，子级才能拿到真实主键
        foreach (var item in resolved)
        {
            var node = item.Node;
            var parentId = node.Depth == 1 ? 0 : idByPath[TreeImportVoBuilder.ParentPathKey(node.PathKey)];
            var entity = DocumentCategory.Create(parentId, node.Name, item.Code, item.Color, item.Icon,
                node.Order, item.Description, timeProvider.GetUtcNow().UtcDateTime);
            await repository.AddAsync(entity, ct);

            idByPath[node.PathKey] = entity.Id;
        }

        return TreeImportVoBuilder.Success(total, resolved.Count);
    }

    /// <summary>
    /// 解析每个待创建节点的生效编码与父级归属，并做层级/编码唯一校验。
    /// 返回值携带回显草稿；层级校验把已规划的节点并入全集，避免中间层不可见导致误判。
    /// 任一节点校验失败会连同其所有后代一起跳过（登记到错误行），避免子节点取不到父级主键而崩溃。
    /// </summary>
    private static List<(TreeImportPlannedNode Node, string Code, string? Color, string? Icon,
        string? Description, TreeNodeDraftVo Draft)> ResolveNodes(TreeImportPlan plan,
        IReadOnlyList<DocumentCategory> existing, IReadOnlyDictionary<int, DocumentCategoryImportRowVo> rows,
        out List<TreeImportPlanError> errors)
    {
        var result = new List<(TreeImportPlannedNode, string, string?, string?, string?, TreeNodeDraftVo)>();
        errors = [];
        var takenCodes = existing
            .Select(item => item.Code)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var idByPath = new Dictionary<string, long>(plan.ExistingIdByPath, StringComparer.Ordinal);
        var all = new List<DocumentCategory>(existing);
        var failedKeys = new HashSet<string>(StringComparer.Ordinal);
        var nextTempId = -1;

        foreach (var node in plan.Nodes)
        {
            var parentKey = TreeImportVoBuilder.ParentPathKey(node.PathKey);
            if (parentKey.Length > 0
                && (!idByPath.ContainsKey(parentKey) || IsUnderFailedNode(failedKeys, parentKey)))
            {
                errors.Add(new TreeImportPlanError(node.RowNumber, TreeImportErrorCodes.PathInvalid,
                    $"节点'{node.Path}'的父级未通过校验，已跳过"));
                failedKeys.Add(node.PathKey);
                continue;
            }

            var parentId = parentKey.Length == 0 ? 0 : idByPath[parentKey];
            // 批次内新建父级使用负数临时 ID：层级深度已由规划器按路径段上限拦截，此处不再走领域校验
            if (parentId >= 0)
            {
                try
                {
                    DocumentCategory.ValidatePlacement(0, parentId, all);
                }
                catch (DomainException ex)
                {
                    errors.Add(new TreeImportPlanError(node.RowNumber, TreeImportErrorCodes.PathInvalid, ex.Message));
                    failedKeys.Add(node.PathKey);
                    continue;
                }
            }

            // 仅叶子新节点使用行上附带的选填字段；自动补齐层不带用户数据
            var row = node.Kind == TreeImportNodeKind.New ? rows.GetValueOrDefault(node.RowNumber) : null;
            var (code, codeError) = ResolveCode(node, row, takenCodes);
            if (codeError is not null)
            {
                errors.Add(codeError);
                failedKeys.Add(node.PathKey);
                continue;
            }

            var draft = new TreeNodeDraftVo
            {
                RowNumber = node.RowNumber,
                Path = node.Path,
                Name = node.Name,
                Depth = node.Depth,
                Order = node.Order,
                IsSupplement = node.Kind == TreeImportNodeKind.Supplement,
                Code = code
            };

            var tempId = nextTempId--;
            idByPath[node.PathKey] = tempId;
            all.Add(new DocumentCategory
            {
                Id = tempId,
                ParentId = parentId,
                Name = node.Name,
                Code = code
            });
            result.Add((node, code, row?.Color, row?.Icon, row?.Description, draft));
        }

        return result;
    }

    /// <summary>判断路径是否位于某个已失败节点之下（含其本身）。</summary>
    private static bool IsUnderFailedNode(HashSet<string> failedKeys, string pathKey)
    {
        foreach (var failed in failedKeys)
        {
            if (pathKey.StartsWith(failed + TreeImportParser.Separator, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 生效编码：显式填写则校验长度与全局唯一；留空按名称生成 BASE[-NNN] 并保证唯一。
    /// </summary>
    private static (string Code, TreeImportPlanError? Error) ResolveCode(TreeImportPlannedNode node,
        DocumentCategoryImportRowVo? row, HashSet<string> takenCodes)
    {
        var explicitCode = row?.Code?.Trim();
        if (!string.IsNullOrEmpty(explicitCode))
        {
            if (explicitCode.Length > MaxCodeLength)
            {
                return (string.Empty, new TreeImportPlanError(node.RowNumber,
                    TreeImportErrorCodes.CodeTooLong, $"分类编码不能超过 {MaxCodeLength} 个字符"));
            }

            if (!takenCodes.Add(explicitCode))
            {
                return (string.Empty, new TreeImportPlanError(node.RowNumber,
                    TreeImportErrorCodes.CodeDuplicate, $"分类编码'{explicitCode}'已存在"));
            }

            return (explicitCode.ToUpperInvariant(), null);
        }

        var code = GenerateUniqueCode(node.Name, takenCodes);
        takenCodes.Add(code);
        return (code, null);
    }

    /// <summary>按名称生成唯一编码：取 ASCII 字母数字大写作基名（为空用 NODE），冲突追加 -002、-003…</summary>
    internal static string GenerateUniqueCode(string name, IReadOnlyCollection<string> takenCodes)
    {
        var baseName = new string(name.Where(char.IsAsciiLetterOrDigit).ToArray())
            .ToUpperInvariant();
        if (baseName.Length > MaxCodeBaseLength)
        {
            baseName = baseName[..MaxCodeBaseLength];
        }

        if (baseName.Length == 0)
        {
            baseName = FallbackCodeBase;
        }

        var candidate = baseName;
        var suffix = 1;
        while (takenCodes.Contains(candidate))
        {
            suffix++;
            candidate = $"{baseName}-{suffix:D3}";
        }

        return candidate;
    }

    private static string MapExcelErrorCode(string? column) => column switch
    {
        "排序" => TreeImportErrorCodes.OrderInvalid,
        "节点路径" => TreeImportErrorCodes.PathRequired,
        _ => TreeImportErrorCodes.PathInvalid
    };

    // 领域上限集中在此，避免导入通道与单节点表单两套口径
    private const int MaxNameLength = 100;
    private const int MaxCodeLength = 64;
    private const int MaxColorLength = 32;
    private const int MaxIconLength = 100;
    private const int MaxDescriptionLength = 500;
}
