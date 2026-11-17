using RuoYi.Application.Tool.Templates;
using RuoYi.Domain.Tool;

namespace RuoYi.Application.Tool;

/// <summary>代码生成视图模型（模板上下文；字段名与模板占位符一一对应）</summary>
public sealed record GenTemplateModel(string Namespace, string ClassName, string FunctionName, string BusinessName,
    string ModuleName, string PackageName, IReadOnlyList<GenTemplateColumn> Columns);

/// <summary>列视图模型（模板内 {{this.*}} 的取值来源）</summary>
public sealed record GenTemplateColumn(string FieldName, string CsType, string Comment, string ColumnName,
    bool IsPrimaryKey, bool IsRequired);

/// <summary>
/// 代码生成渲染服务（对应源 VelocityUtils.prepareContext + generateCode）：
/// 把聚合转换为模板上下文，再按模板字典逐份渲染；渲染结果以「产物路径 → 内容」返回。
/// </summary>
public sealed class GenCodeRenderer
{
    /// <summary>渲染全部模板（preview）</summary>
    public IReadOnlyDictionary<string, string> RenderAll(GenTable table)
    {
        var model = ToModel(table);
        // 模板统一以 {{Model.*}} 访问上下文，便于后续扩展 {{Options.*}} 等其它根对象
        var context = new { Model = model };
        // 键同样参与渲染（支持 Domain/{{Model.ClassName}}.cs 这类按类名命名的产物路径）
        return GenTemplates.All.ToDictionary(
            a => PlaceholderTemplateRenderer.Render(a.Key, context),
            a => PlaceholderTemplateRenderer.Render(a.Value, context));
    }

    /// <summary>聚合 → 模板上下文</summary>
    public GenTemplateModel ToModel(GenTable table) => new(
        Namespace: table.PackageName ?? "RuoYi.Application.System",
        ClassName: table.ClassName ?? table.TableName,
        FunctionName: table.FunctionName ?? table.TableComment ?? table.TableName,
        BusinessName: table.BusinessName ?? table.TableName,
        ModuleName: table.ModuleName ?? "system",
        PackageName: table.PackageName ?? "RuoYi.Application.System",
        Columns: table.Columns
            .OrderBy(c => c.Sort)
            .Select(c => new GenTemplateColumn(
                FieldName: c.JavaField ?? c.ColumnName ?? string.Empty,
                CsType: c.JavaType ?? "string",
                Comment: c.ColumnComment ?? string.Empty,
                ColumnName: c.ColumnName ?? string.Empty,
                IsPrimaryKey: c.IsPrimaryKey,
                IsRequired: c.IsRequired == "1"))
            .ToList());
}
