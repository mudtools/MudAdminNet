using System.Globalization;
using System.Text.Json;

using RuoYi.Application.Tool.Templates;
using RuoYi.Domain.Tool;

namespace RuoYi.Application.Tool;

/// <summary>代码生成视图模型（模板上下文；字段名与模板占位符一一对应，模板统一以 {{Model.*}} 访问）</summary>
public sealed record GenTemplateModel(
    string Namespace,           // 生成命名空间（源 packageName，如 RuoYi.Application.System）
    string ClassName,           // 实体类名（首字母大写，如 Order）
    string ClassNameLower,      // 类名小驼峰（如 order，用于变量/文件名）
    string FunctionName,        // 功能名称（如表单标题）
    string BusinessName,        // 业务名（小驼峰，如 order）
    string BusinessNameCap,     // 业务名首字母大写（如 Order，用于控制器局部命名）
    string ModuleName,          // 模块名（如 system）
    string ModuleNamePascal,    // 模块名首字母大写（如 System，用于命名空间/目录）
    string PackageName,         // 包路径（等同 Namespace）
    string TableName,           // 表名（如 biz_order）
    string BasePackage,         // 包前缀（源 getPackagePrefix：去掉最后一段）
    string Author,              // 生成作者（sys_user 登录名）
    string DateTime,            // 生成时间（yyyy-MM-dd HH:mm:ss）
    string PermissionPrefix,    // 权限前缀（moduleName:businessName）
    string ParentMenuId,        // 上级菜单 ID（默认 1761400000000000003，对应源"系统工具"）
    string TplCategory,         // 模板类别（crud/tree）
    string FrontendType,        // 前端模板类型（vue）
    bool TplTree,               // 是否为树表模板
    bool HasDelFlag,            // 表是否含 del_flag（决定逻辑/物理删除与实体基类）
    string EntityBaseClass,     // 实体基类名（LogicalDeleteEntity / AuditableEntity）
    bool HasDeptAndUser,        // 表是否同时含 dept_id 与 user_id（决定数据权限过滤）
    bool HasVersion,            // 表是否含 version 列（决定乐观锁 CAS）
    GenTemplateColumn? PkColumn,       // 主键列（无主键取首列）
    IReadOnlyList<GenTemplateColumn> Columns,       // 全列（按 Sort 升序）
    IReadOnlyList<GenTemplateColumn> ListColumns,   // 列表展示列（isList=1）
    IReadOnlyList<GenTemplateColumn> FormColumns,   // 表单列（isInsert 或 isEdit）
    IReadOnlyList<GenTemplateColumn> FormFields,    // 表单业务列（去审计列；参数列表渲染用，@last 尾逗号守卫才正确）
    IReadOnlyList<GenTemplateColumn> QueryColumns,  // 查询列（isQuery=1）
    string Dicts,               // 字典表达式（带引号逗号分隔，供前端 import 使用）
    bool NeedDict,              // 是否引用字典
    bool NeedSelect,            // 表单含下拉框
    bool NeedRadio,             // 表单含单选
    bool NeedCheckbox,          // 表单含复选框
    bool NeedSwitch,            // 列表/表单含开关
    bool NeedDatetime,          // 表单含日期时间控件
    bool NeedImageUpload,       // 表单含图片上传
    bool NeedFileUpload,        // 表单含文件上传
    bool NeedEditor,            // 表单含富文本
    bool NeedTextArea,          // 表单含文本域
    bool NeedDigit,             // 表单含数字输入
    bool HasBetween);           // 查询含区间（BETWEEN）

/// <summary>列视图模型（模板内 {{this.*}} 的取值来源）</summary>
public sealed record GenTemplateColumn(
    string FieldName,           // C# 属性名（PascalCase）
    string FieldNameLower,      // 属性名小驼峰（用于参数/变量）
    string CsType,              // C# 类型（可空，如 long?）
    string CsTypeNonNull,       // C# 类型去可空（long/string）
    string Comment,             // 列注释
    string ColumnName,          // 数据库列名
    bool IsPrimaryKey,          // 是否主键
    bool IsRequired,            // 是否必填
    bool IsInsert,              // 是否插入字段
    bool IsEdit,                // 是否编辑字段
    bool IsList,                // 是否列表字段
    bool IsQuery,               // 是否查询字段
    bool IsAudit,               // 是否审计/基类列（create_*/update_*/del_flag，实体内不重复声明）
    bool IsVersion,             // 是否乐观锁版本列（更新走 CAS，不进通用 Set 循环）
    string QueryType,           // 查询方式（EQ/LIKE/BETWEEN）
    string HtmlType,            // 显示类型（input/select/radio/datetime/...）
    string DictType,            // 字典类型（空串表示无字典）
    bool IsString,              // 是否字符串类型（映射是否声明 StringLength）
    int StringLength);          // 字符串长度（列类型解析，缺省 255）

/// <summary>
/// 代码生成渲染服务（对应源 VelocityUtils.prepareContext + generateCode）：
/// 把聚合转换为模板上下文，再按模板字典逐份渲染；渲染结果以「产物路径 → 内容」返回。
/// </summary>
public sealed class GenCodeRenderer
{
    /// <summary>渲染全部模板（preview / download 共用）</summary>
    public IReadOnlyDictionary<string, string> RenderAll(GenTable table)
    {
        var model = ToModel(table);
        // 模板统一以 {{Model.*}} 访问上下文；键同样参与渲染（支持按类名命名的产物路径）
        var context = new { Model = model };
        return GenTemplates.All.ToDictionary(
            a => PlaceholderTemplateRenderer.Render(a.Key, context),
            a => PlaceholderTemplateRenderer.Render(a.Value, context));
    }

    /// <summary>聚合 → 模板上下文（派生列分组/控件开关/字典/菜单等，供模板直接消费）</summary>
    public GenTemplateModel ToModel(GenTable table)
    {
        var columns = table.Columns
            .OrderBy(c => c.Sort)
            .Select(c => new GenTemplateColumn(
                FieldName: c.JavaField ?? c.ColumnName ?? string.Empty,
                FieldNameLower: LowerFirst(c.JavaField ?? c.ColumnName ?? string.Empty),
                CsType: c.JavaType ?? "string",
                CsTypeNonNull: (c.JavaType ?? "string").TrimEnd('?'),
                Comment: c.ColumnComment ?? string.Empty,
                ColumnName: c.ColumnName ?? string.Empty,
                IsPrimaryKey: c.IsPrimaryKey,
                IsRequired: c.IsRequired == "1",
                IsInsert: c.IsInsert == "1",
                IsEdit: c.IsEdit == "1",
                IsList: c.IsList == "1",
                IsQuery: c.IsQuery == "1",
                IsAudit: IsAuditColumn(c.ColumnName),
                IsVersion: string.Equals(c.ColumnName, "version", StringComparison.OrdinalIgnoreCase),
                QueryType: c.QueryType ?? "EQ",
                HtmlType: c.HtmlType ?? "input",
                DictType: c.DictType ?? string.Empty,
                IsString: (c.JavaType ?? "string") == "string",
                StringLength: ParseStringLength(c.ColumnType)))
            .ToList();

        var options = ParseOptions(table.Options);
        var className = table.ClassName ?? table.TableName;
        var moduleName = table.ModuleName ?? "system";
        var hasDelFlag = columns.Any(c => string.Equals(c.ColumnName, "del_flag", StringComparison.OrdinalIgnoreCase));
        var hasDept = columns.Any(c => string.Equals(c.ColumnName, "dept_id", StringComparison.OrdinalIgnoreCase));
        var hasUser = columns.Any(c => string.Equals(c.ColumnName, "user_id", StringComparison.OrdinalIgnoreCase));
        var hasVersion = columns.Any(c => string.Equals(c.ColumnName, "version", StringComparison.OrdinalIgnoreCase));
        var dicts = BuildDicts(columns);

        return new GenTemplateModel(
            Namespace: table.PackageName ?? "RuoYi.Application.System",
            ClassName: className,
            ClassNameLower: LowerFirst(className),
            FunctionName: table.FunctionName ?? table.TableComment ?? table.TableName,
            BusinessName: table.BusinessName ?? table.TableName,
            BusinessNameCap: Capitalize(table.BusinessName ?? table.TableName),
            ModuleName: moduleName,
            ModuleNamePascal: Capitalize(moduleName),
            PackageName: table.PackageName ?? "RuoYi.Application.System",
            TableName: table.TableName,
            BasePackage: GetPackagePrefix(table.PackageName),
            Author: table.FunctionAuthor ?? string.Empty,
            DateTime: DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture),
            PermissionPrefix: $"{table.ModuleName ?? "system"}:{table.BusinessName ?? table.TableName}",
            ParentMenuId: GetOption(options, "parentMenuId", "parent_menu_id") is { Length: > 0 } pid ? pid : "1761400000000000003",
            TplCategory: table.TplCategory ?? GenTable.TplCrud,
            FrontendType: string.IsNullOrWhiteSpace(table.FrontendType) ? "vue" : table.FrontendType,
            TplTree: table.TplCategory == GenTable.TplTree,
            HasDelFlag: hasDelFlag,
            EntityBaseClass: hasDelFlag ? "LogicalDeleteEntity" : "AuditableEntity",
            HasDeptAndUser: hasDept && hasUser,
            HasVersion: hasVersion,
            PkColumn: columns.FirstOrDefault(c => c.IsPrimaryKey) ?? columns.FirstOrDefault(),
            Columns: columns,
            ListColumns: columns.Where(c => c.IsList).ToList(),
            FormColumns: columns.Where(c => c.IsInsert || c.IsEdit).ToList(),
            FormFields: columns.Where(c => (c.IsInsert || c.IsEdit) && !c.IsAudit && !c.IsVersion).ToList(),
            QueryColumns: columns.Where(c => c.IsQuery).ToList(),
            Dicts: string.Join(", ", dicts),
            NeedDict: dicts.Count > 0,
            NeedSelect: columns.Any(c => (c.IsInsert || c.IsEdit || c.IsQuery) && c.HtmlType is "select" or "radio" or "switch"),
            NeedRadio: columns.Any(c => (c.IsInsert || c.IsEdit || c.IsQuery) && c.HtmlType == "radio"),
            NeedCheckbox: columns.Any(c => (c.IsInsert || c.IsEdit) && c.HtmlType == "checkbox"),
            NeedSwitch: columns.Any(c => (c.IsInsert || c.IsEdit || c.IsList) && c.HtmlType == "switch"),
            NeedDatetime: columns.Any(c => (c.IsInsert || c.IsEdit) && c.HtmlType == "datetime"),
            NeedImageUpload: columns.Any(c => (c.IsInsert || c.IsEdit) && c.HtmlType == "imageUpload"),
            NeedFileUpload: columns.Any(c => (c.IsInsert || c.IsEdit) && c.HtmlType == "fileUpload"),
            NeedEditor: columns.Any(c => (c.IsInsert || c.IsEdit) && c.HtmlType == "editor"),
            NeedTextArea: columns.Any(c => (c.IsInsert || c.IsEdit) && c.HtmlType == "textarea"),
            NeedDigit: columns.Any(c => (c.IsInsert || c.IsEdit) && c.HtmlType == "input_number"),
            HasBetween: columns.Any(c => c.IsQuery && c.QueryType == "BETWEEN"));
    }

    /// <summary>字典集合（源 getDicts：字典列且控件为下拉/单选/复选/开关）</summary>
    private static List<string> BuildDicts(IEnumerable<GenTemplateColumn> columns)
        => columns
            .Where(c => !string.IsNullOrEmpty(c.DictType) && c.HtmlType is "select" or "radio" or "checkbox" or "switch")
            .Select(c => $"'{c.DictType}'")
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>解析 options JSON 为键值（兼容 camelCase 与 snake_case 键）</summary>
    private static Dictionary<string, string> ParseOptions(string? optionsJson)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(optionsJson))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(optionsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True
                    or JsonValueKind.False)
                {
                    result[property.Name] = property.Value.ToString();
                }
            }
        }
        catch (JsonException)
        {
            // options 非 JSON（历史脏数据）时忽略，按默认值处理
        }

        return result;
    }

    private static string? GetOption(Dictionary<string, string> options, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (options.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>审计/基类列（create_*/update_*/del_flag；实体类由基类承载，不重复声明属性）</summary>
    private static bool IsAuditColumn(string? columnName) => columnName?.ToLowerInvariant() is
        "create_by" or "create_time" or "create_dept" or "update_by" or "update_time" or "del_flag" or "tenant_id";

    /// <summary>首字母小写（源 StringUtils.uncapitalize）</summary>
    private static string LowerFirst(string? value)
        => string.IsNullOrEmpty(value) ? string.Empty : char.ToLowerInvariant(value[0]) + value[1..];

    /// <summary>首字母大写（源 StringUtils.capitalize）</summary>
    private static string Capitalize(string? value)
        => string.IsNullOrEmpty(value) ? string.Empty : char.ToUpperInvariant(value[0]) + value[1..];

    /// <summary>字符串列长度（varchar(64) → 64；无法解析缺省 255）</summary>
    private static int ParseStringLength(string? columnType)
    {
        if (columnType is not null)
        {
            var open = columnType.IndexOf('(');
            var close = columnType.IndexOf(')');
            if (open >= 0 && close > open
                && int.TryParse(columnType[(open + 1)..close], out var length) && length > 0)
            {
                return length;
            }
        }
        return 255;
    }

    /// <summary>包前缀（源 TemplateEngineUtils.getPackagePrefix：去掉最后一段）</summary>
    private static string GetPackagePrefix(string? packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName))
        {
            return "RuoYi.Application";
        }

        var lastDot = packageName.LastIndexOf('.');
        return lastDot > 0 ? packageName[..lastDot] : packageName;
    }
}