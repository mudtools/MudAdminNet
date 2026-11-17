namespace RuoYi.Application.Tool.Templates;

/// <summary>
/// 代码生成产物模板（源 resources/template/*.vm 的 C# 等价物）。
/// 4.3 首片先交付「领域实体」模板，验证渲染链路；其余产物（仓储/DTO/控制器/前端）在同一字典登记后自动进入 preview/download。
/// </summary>
public static class GenTemplates
{
    /// <summary>模板标识 → 模板内容（键即 preview 返回的路径展示名）</summary>
    public static IReadOnlyDictionary<string, string> All { get; } = new Dictionary<string, string>
    {
        ["Domain/Model.cs"] = DomainModel
    };

    /// <summary>领域实体模板</summary>
    public const string DomainModel = """
using RuoYi.SharedKernel.Domain;

namespace {{Model.Namespace}};

/// <summary>
/// {{Model.FunctionName}}
/// </summary>
public class {{Model.ClassName}} : AuditableEntity
{
{{#each Model.Columns}}
    /// <summary>{{this.Comment}}</summary>
    public {{this.CsType}} {{this.FieldName}} { get; set; }
{{/each}}
}
""";
}
