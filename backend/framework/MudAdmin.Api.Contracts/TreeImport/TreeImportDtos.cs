namespace MudAdmin.Api.Contracts.TreeImport;

/// <summary>
/// 树形批量导入预览响应：可导入节点 + 逐行错误。
/// </summary>
public sealed class TreeImportPreviewVo
{
    /// <summary>参与解析的数据行总数</summary>
    public int TotalRows { get; set; }

    /// <summary>解析通过、待创建的节点数（含自动补齐中间层）</summary>
    public int ValidRows { get; set; }

    /// <summary>错误行数</summary>
    public int ErrorCount { get; set; }

    /// <summary>待创建节点（供前端渲染预览树）</summary>
    public IReadOnlyList<TreeNodeDraftVo> Nodes { get; set; } = [];

    /// <summary>逐行错误</summary>
    public IReadOnlyList<TreeImportErrorVo> Errors { get; set; } = [];
}

/// <summary>预览树节点（名称路径 + 层级 + 排序 + 节点类型）。</summary>
public sealed class TreeNodeDraftVo
{
    /// <summary>来源行号</summary>
    public int RowNumber { get; set; }

    /// <summary>节点完整路径</summary>
    public string Path { get; set; } = "";

    /// <summary>节点名称（路径末段）</summary>
    public string Name { get; set; } = "";

    /// <summary>层级（根级为 1）</summary>
    public int Depth { get; set; }

    /// <summary>同级排序值</summary>
    public int Order { get; set; }

    /// <summary>是否为自动补齐的中间层</summary>
    public bool IsSupplement { get; set; }

    /// <summary>实际生效编码（仅文档目录，含自动生成结果）</summary>
    public string? Code { get; set; }
}

/// <summary>逐行错误（行号 + 错误码 + 中文原因）。</summary>
public sealed class TreeImportErrorVo
{
    /// <summary>来源行号</summary>
    public int RowNumber { get; set; }

    /// <summary>错误码（见 TreeImportErrorCodes）</summary>
    public string Code { get; set; } = "";

    /// <summary>中文原因</summary>
    public string Message { get; set; } = "";
}

/// <summary>确认导入结果：成功或携带错误清单（有错误时零落库）。</summary>
public sealed class TreeImportResultVo
{
    /// <summary>提交行数</summary>
    public int TotalRows { get; set; }

    /// <summary>成功创建行数（含自动补齐中间层）</summary>
    public int SuccessRows { get; set; }

    /// <summary>错误行数</summary>
    public int ErrorCount { get; set; }

    /// <summary>是否全部成功</summary>
    public bool Success { get; set; }

    /// <summary>逐行错误（入库二次校验产生）</summary>
    public IReadOnlyList<TreeImportErrorVo> Errors { get; set; } = [];
}

/// <summary>文本粘贴通道入参。</summary>
public sealed class TreeImportTextBo
{
    /// <summary>原始文本，每行一个节点路径</summary>
    public string Text { get; set; } = "";
}
