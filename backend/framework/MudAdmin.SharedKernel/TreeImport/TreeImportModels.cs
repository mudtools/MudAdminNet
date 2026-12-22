namespace MudAdmin.SharedKernel.TreeImport;

/// <summary>
/// 树形批量导入错误码（唯一来源，三结构共用；文案在规划器内统一生成）。
/// </summary>
public static class TreeImportErrorCodes
{
    /// <summary>路径为空</summary>
    public const string PathRequired = "PATH_REQUIRED";

    /// <summary>路径含空段（如 A//B、A/）</summary>
    public const string PathInvalid = "PATH_INVALID";

    /// <summary>节点名称超长</summary>
    public const string NameTooLong = "NAME_TOO_LONG";

    /// <summary>选填字段超长（颜色/图标/描述等）</summary>
    public const string FieldTooLong = "FIELD_TOO_LONG";

    /// <summary>层级超过上限</summary>
    public const string DepthExceeded = "DEPTH_EXCEEDED";

    /// <summary>排序列非整数</summary>
    public const string OrderInvalid = "ORDER_INVALID";

    /// <summary>同父下命中多个同名节点，路径有歧义</summary>
    public const string AmbiguousParent = "AMBIGUOUS_PARENT";

    /// <summary>同一批次内重复（父, 名）</summary>
    public const string DuplicateInSheet = "DUPLICATE_IN_SHEET";

    /// <summary>与库内已有（父, 名）冲突</summary>
    public const string DuplicateExisting = "DUPLICATE_EXISTING";

    /// <summary>编码超长</summary>
    public const string CodeTooLong = "CODE_TOO_LONG";

    /// <summary>编码与库内或本批冲突</summary>
    public const string CodeDuplicate = "CODE_DUPLICATE";

    /// <summary>目标父节点超出当前用户数据范围</summary>
    public const string DataScopeDenied = "DATA_SCOPE_DENIED";

    /// <summary>上级节点已停用，不允许新增子节点</summary>
    public const string ParentDisabled = "PARENT_DISABLED";

    /// <summary>单批行数超上限</summary>
    public const string TooManyRows = "TOO_MANY_ROWS";
}

/// <summary>树形批量导入公共上限。</summary>
public static class TreeImportLimits
{
    /// <summary>单批最大行数（超出在解析前拒绝，避免大事务）</summary>
    public const int MaxRows = 1000;

    /// <summary>树层级上限（三结构统一口径）</summary>
    public const int MaxDepth = 8;
}

/// <summary>
/// 单批行数闸门：按去重后的来源行号判断是否超限，并把错误定位到首个超出上限的行。
/// 文本通道的空行会被解析器忽略、Excel 中被跳过的行只在错误里登记，两者都只按真实数据行计数。
/// </summary>
public static class TreeImportRowGuard
{
    /// <summary>未超限返回 null；超限返回带行号的 TOO_MANY_ROWS 错误（不抛异常，保证预览可继续渲染）。</summary>
    public static TreeImportPlanError? Check(IEnumerable<int> rowNumbers)
    {
        var ordered = rowNumbers.Where(static number => number > 0)
            .Distinct()
            .OrderBy(static number => number)
            .ToList();
        if (ordered.Count <= TreeImportLimits.MaxRows)
        {
            return null;
        }

        // ordered[MaxRows] 即第 MaxRows+1 个数据行的行号（0 基索引）
        return new TreeImportPlanError(ordered[TreeImportLimits.MaxRows], TreeImportErrorCodes.TooManyRows,
            $"单次导入不能超过 {TreeImportLimits.MaxRows} 行，请拆分后重试");
    }
}

/// <summary>
/// 中性树节点视图：共享内核只做路径/重名/层级判定，不感知具体实体。
/// </summary>
/// <param name="Id">节点主键</param>
/// <param name="ParentId">父节点主键（0 表示根级）</param>
/// <param name="Name">节点名称</param>
public sealed record TreeImportNode(long Id, long ParentId, string Name);

/// <summary>一条待解析的输入行：行号 + 路径段 + 可选排序。</summary>
/// <param name="RowNumber">来源行号（Excel 行号或文本行号，1 基）</param>
/// <param name="Segments">路径分段（已去空白、无空段）</param>
/// <param name="Order">显式排序；null 表示按出现顺序自增</param>
public sealed record TreeImportInput(int RowNumber, IReadOnlyList<string> Segments, int? Order);

/// <summary>规划产物节点类型：New=用户填写的新节点；Supplement=自动补齐的中间层。</summary>
public enum TreeImportNodeKind
{
    /// <summary>用户填写的新节点</summary>
    New,

    /// <summary>自动补齐的中间层</summary>
    Supplement
}

/// <summary>
/// 规划后的待创建节点（已解析出父级归属与排序，按深度升序输出）。
/// </summary>
/// <param name="RowNumber">来源行号</param>
/// <param name="Path">完整路径（展示用）</param>
/// <param name="Name">节点名称（路径末段）</param>
/// <param name="Depth">层级（根级为 1）</param>
/// <param name="Order">同级排序值</param>
/// <param name="Kind">新节点或自动补齐层</param>
/// <param name="PathKey">路径唯一键（大写归一，供入库时回填父级 ID）</param>
public sealed record TreeImportPlannedNode(int RowNumber, string Path, string Name, int Depth, int Order,
    TreeImportNodeKind Kind, string PathKey);

/// <summary>规划期错误（行号 + 错误码 + 中文原因）。</summary>
public sealed record TreeImportPlanError(int RowNumber, string Code, string Message);

/// <summary>
/// 规划结果：待创建节点 + 逐行错误 + 已复用库节点的路径键映射（入库时解析父级 ID）。
/// </summary>
public sealed record TreeImportPlan(IReadOnlyList<TreeImportPlannedNode> Nodes,
    IReadOnlyList<TreeImportPlanError> Errors, int TotalRows, IReadOnlyDictionary<string, long> ExistingIdByPath);
