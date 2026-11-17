namespace RuoYi.Application.Tool.Templates;

/// <summary>
/// 代码生成产物模板（源 resources/template/*.vm 的 C# 等价物）。
/// 键即 preview/download 中的产物路径；新增模板只需在此登记，渲染链路无需改动。
/// 占位符只依赖 <see cref="GenTemplateModel"/> 与 <see cref="GenTemplateColumn"/> 的字段。
/// </summary>
public static class GenTemplates
{
    /// <summary>模板标识 → 模板内容</summary>
    public static IReadOnlyDictionary<string, string> All { get; } = new Dictionary<string, string>
    {
        ["Domain/{{Model.ClassName}}.cs"] = DomainModel,
        ["Application/{{Model.ClassName}}Dtos.cs"] = DtoModel,
        ["Application/Ports/I{{Model.ClassName}}Repository.cs"] = PortModel,
        ["Api/Controllers/{{Model.ClassName}}Controller.cs"] = ControllerModel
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

    /// <summary>DTO 模板（列表视图 + 表单对象）</summary>
    public const string DtoModel = """
namespace {{Model.Namespace}}.Dtos;

/// <summary>{{Model.FunctionName}}视图对象</summary>
public class {{Model.ClassName}}Vo
{
{{#each Model.Columns}}
    /// <summary>{{this.Comment}}</summary>
    public {{this.CsType}} {{this.FieldName}} { get; set; }
{{/each}}
}

/// <summary>{{Model.FunctionName}}业务对象</summary>
public class {{Model.ClassName}}Bo
{
{{#each Model.Columns}}
    /// <summary>{{this.Comment}}</summary>
    public {{this.CsType}} {{this.FieldName}} { get; set; }
{{/each}}
}
""";

    /// <summary>仓储端口模板（方案 B：读模型走 Infrastructure）</summary>
    public const string PortModel = """
using {{Model.Namespace}};

namespace {{Model.Namespace}}.Ports;

/// <summary>{{Model.FunctionName}}仓储端口</summary>
public interface I{{Model.ClassName}}Repository
{
    /// <summary>按主键加载</summary>
    Task<{{Model.ClassName}}?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>新增</summary>
    Task AddAsync({{Model.ClassName}} entity, CancellationToken ct = default);

    /// <summary>修改（返回 false 表示目标不存在）</summary>
    Task<bool> UpdateAsync({{Model.ClassName}} entity, CancellationToken ct = default);

    /// <summary>批量删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
""";

    /// <summary>控制器模板（薄壳：权限码 + R 包装；具体用例按项目规范补 Command/Query）</summary>
    public const string ControllerModel = """
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Filters;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Controllers.{{Model.ClassName}};

/// <summary>{{Model.FunctionName}}控制器（路由 {{Model.ModuleName}}/{{Model.BusinessName}}）</summary>
[ApiController]
[OperLog("{{Model.FunctionName}}")]
[Route("{{Model.ModuleName}}/{{Model.BusinessName}}")]
[Authorize]
public sealed class {{Model.ClassName}}Controller(IMediator mediator) : ControllerBase
{
    // TODO: 按项目约定补充 Command/Query（分页、详情、新增、修改、删除）
    // private readonly IMediator _mediator = mediator;
}
""";
}
