namespace RuoYi.Domain.Tool;

/// <summary>
/// 代码生成业务表聚合（gen_table）。
/// 承载「导入数据库表 → 生成配置 → 模板渲染」中的配置侧状态：
/// 类名/包名/模块名/业务名/功能名、模板类别、生成方式与路径；列定义随聚合（gen_table_column）。
/// 说明：列名 java_type/java_field 沿用既有库结构（前端字段名不变），值为 .NET 侧类型与属性名。
/// </summary>
public class GenTable : AuditableEntity, IAggregateRoot
{
    /// <summary>模板类别：单表（crud）</summary>
    public const string TPL_CRUD = "crud";

    /// <summary>模板类别：树表（tree）</summary>
    public const string TPL_TREE = "tree";

    /// <summary>生成方式：zip 压缩包</summary>
    public const string GEN_TYPE_ZIP = "0";

    /// <summary>生成方式：自定义路径</summary>
    public const string GEN_TYPE_CUSTOM = "1";

    private readonly List<GenTableColumn> _columns = [];

    /// <summary>编号</summary>
    public long TableId { get; set; }

    /// <summary>数据源名称</summary>
    public string? DataName { get; set; } = string.Empty;

    /// <summary>表名称</summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>表描述</summary>
    public string? TableComment { get; set; } = string.Empty;

    /// <summary>实体类名称</summary>
    public string? ClassName { get; set; } = string.Empty;

    /// <summary>使用的模板（crud 单表 / tree 树表）</summary>
    public string? TplCategory { get; set; } = TPL_CRUD;

    /// <summary>前端模板类型</summary>
    public string? FrontendType { get; set; } = "vue";

    /// <summary>生成包路径</summary>
    public string? PackageName { get; set; }

    /// <summary>生成模块名</summary>
    public string? ModuleName { get; set; }

    /// <summary>生成业务名</summary>
    public string? BusinessName { get; set; }

    /// <summary>生成功能名</summary>
    public string? FunctionName { get; set; }

    /// <summary>生成功能作者</summary>
    public string? FunctionAuthor { get; set; }

    /// <summary>生成代码方式（0 zip / 1 自定义路径）</summary>
    public string? GenType { get; set; } = GEN_TYPE_ZIP;

    /// <summary>生成路径</summary>
    public string? GenPath { get; set; } = "/";

    /// <summary>其它生成选项</summary>
    public string? Options { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>列定义（聚合内导航，不参与映射）</summary>
    public IReadOnlyList<GenTableColumn> Columns => _columns;

    /// <summary>是否单表模板</summary>
    public bool IsCrud => TplCategory == TPL_CRUD;

    /// <summary>主键列（无主键返回 null）</summary>
    public GenTableColumn? PrimaryColumn => _columns.FirstOrDefault(a => a.IsPrimaryKey);

    /// <summary>装配列定义（导入/同步时整体替换）</summary>
    public void SetColumns(IEnumerable<GenTableColumn> columns)
    {
        _columns.Clear();
        _columns.AddRange(columns);
        foreach (var column in _columns)
        {
            column.TableId = TableId;
        }
    }

    /// <summary>
    /// 由数据库表元数据创建（对应源 GenUtils.initTable）：
    /// 默认包名/模块名/业务名/功能名按表名推导，作者取当前登录用户昵称（由用例传入）。
    /// </summary>
    public static GenTable FromDbTable(string tableName, string? tableComment, string? authorNickName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            throw new DomainException("表名称不能为空");
        }

        return new GenTable
        {
            TableName = tableName,
            TableComment = tableComment ?? string.Empty,
            ClassName = Capitalize(BusinessNameOf(tableName)),
            TplCategory = TPL_CRUD,
            FrontendType = "vue",
            PackageName = "RuoYi.Application.System",
            ModuleName = "system",
            BusinessName = BusinessNameOf(tableName),
            FunctionName = tableComment ?? tableName,
            FunctionAuthor = authorNickName ?? string.Empty,
            GenType = GEN_TYPE_ZIP,
            GenPath = "/"
        };
    }

    /// <summary>修改生成配置（对应源 GenController.edit 提交的字段；null 不参与变更）</summary>
    public void UpdateConfig(string? tableComment, string? className, string? tplCategory, string? packageName,
        string? moduleName, string? businessName, string? functionName, string? functionAuthor, string? genType,
        string? genPath, string? remark)
    {
        if (className is not null && string.IsNullOrWhiteSpace(className))
        {
            throw new DomainException("实体类名称不能为空");
        }

        if (tableComment is not null)
        {
            TableComment = tableComment;
        }
        if (className is not null)
        {
            ClassName = className;
        }
        if (tplCategory is not null)
        {
            TplCategory = tplCategory;
        }
        if (packageName is not null)
        {
            PackageName = packageName;
        }
        if (moduleName is not null)
        {
            ModuleName = moduleName;
        }
        if (businessName is not null)
        {
            BusinessName = businessName;
        }
        if (functionName is not null)
        {
            FunctionName = functionName;
        }
        if (functionAuthor is not null)
        {
            FunctionAuthor = functionAuthor;
        }
        if (genType is not null)
        {
            GenType = genType;
        }
        if (genPath is not null)
        {
            GenPath = genPath;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
    }

    /// <summary>业务名首字母大写（实体类名，源 GenUtils.initTable 的 className 规则）</summary>
    public static string Capitalize(string? value)
        => string.IsNullOrEmpty(value) ? string.Empty : char.ToUpperInvariant(value[0]) + value[1..];

    /// <summary>
    /// 表名 → 业务名（源 GenUtils.getBusinessName：去掉常见前缀后转小驼峰）。
    /// 例：sys_user → user；biz_order_item → orderItem。
    /// </summary>
    public static string BusinessNameOf(string tableName)
    {
        var name = tableName;
        foreach (var prefix in new[] { "sys_", "biz_", "t_", "tb_" })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length)
            {
                name = name[prefix.Length..];
                break;
            }
        }

        var parts = name.Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return name;
        }

        var first = parts[0].ToLowerInvariant();
        var rest = string.Concat(parts.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        return first + rest;
    }
}

/// <summary>代码生成业务表字段（gen_table_column）</summary>
public class GenTableColumn : AuditableEntity
{
    /// <summary>编号</summary>
    public long ColumnId { get; set; }

    /// <summary>归属表编号</summary>
    public long TableId { get; set; }

    /// <summary>列名称</summary>
    public string? ColumnName { get; set; }

    /// <summary>列描述</summary>
    public string? ColumnComment { get; set; }

    /// <summary>列类型（数据库原始类型）</summary>
    public string? ColumnType { get; set; }

    /// <summary>目标语言类型（沿用列名 java_type；值为 C# 类型）</summary>
    public string? JavaType { get; set; }

    /// <summary>目标语言字段名（沿用列名 java_field；值为 C# 属性名）</summary>
    public string? JavaField { get; set; }

    /// <summary>是否主键（1 是）</summary>
    public string? IsPk { get; set; }

    /// <summary>是否自增（1 是）</summary>
    public string? IsIncrement { get; set; }

    /// <summary>是否必填（1 是）</summary>
    public string? IsRequired { get; set; }

    /// <summary>是否为插入字段（1 是）</summary>
    public string? IsInsert { get; set; }

    /// <summary>是否编辑字段（1 是）</summary>
    public string? IsEdit { get; set; }

    /// <summary>是否列表字段（1 是）</summary>
    public string? IsList { get; set; }

    /// <summary>是否查询字段（1 是）</summary>
    public string? IsQuery { get; set; }

    /// <summary>查询方式（EQ/NE/GT/LT/LIKE/BETWEEN）</summary>
    public string? QueryType { get; set; } = "EQ";

    /// <summary>显示类型（input/textarea/select/radio/datetime/imageUpload）</summary>
    public string? HtmlType { get; set; }

    /// <summary>字典类型</summary>
    public string? DictType { get; set; } = string.Empty;

    /// <summary>排序</summary>
    public int? Sort { get; set; }

    /// <summary>是否主键</summary>
    public bool IsPrimaryKey => IsPk == "1";

    /// <summary>
    /// 由列元数据创建（对应源 GenUtils.initColumnField + 默认勾选策略）：
    /// 非主键列默认全部进入列表/查询/编辑/插入；审计与逻辑删除列默认只读展示。
    /// </summary>
    public static GenTableColumn FromDbColumn(string columnName, string? columnComment, string? dbType,
        bool isPrimaryKey, bool isIncrement, bool isRequired, int sort)
    {
        var mapping = GenColumnTypeMapper.Map(columnName, dbType);
        var auditColumn = IsAuditColumn(columnName);

        return new GenTableColumn
        {
            ColumnName = columnName,
            ColumnComment = columnComment ?? string.Empty,
            ColumnType = dbType,
            JavaType = mapping.CsType,
            JavaField = GenColumnTypeMapper.ToPascalCase(columnName),
            IsPk = isPrimaryKey ? "1" : "0",
            IsIncrement = isIncrement ? "1" : "0",
            IsRequired = isRequired ? "1" : "0",
            IsInsert = isPrimaryKey || auditColumn ? "0" : "1",
            IsEdit = isPrimaryKey || auditColumn ? "0" : "1",
            IsList = auditColumn ? "1" : "1",
            IsQuery = isPrimaryKey || auditColumn ? "0" : "1",
            QueryType = mapping.QueryType,
            HtmlType = mapping.HtmlType,
            DictType = string.Empty,
            Sort = sort
        };
    }

    /// <summary>审计/逻辑删除列（生成时不参与增删改与查询）</summary>
    private static bool IsAuditColumn(string? columnName)
    {
        var name = columnName?.ToLowerInvariant();
        return name is "create_by" or "create_time" or "create_dept" or "update_by" or "update_time"
            or "del_flag" or "tenant_id";
    }
}
