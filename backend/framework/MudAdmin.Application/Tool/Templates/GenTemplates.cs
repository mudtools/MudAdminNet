using MudAdmin.Api.Contracts.Commands;
namespace MudAdmin.Application.Tool.Templates;

/// <summary>
/// 代码生成产物模板（源 resources/template/*.vm 的 C# 等价物）。
/// 键即 preview/download 中的产物路径；新增模板只需在此登记，渲染链路无需改动。
/// 占位符只依赖 <see cref="GenTemplateModel"/> 与 <see cref="GenTemplateColumn"/> 的字段；
/// 支持 {{Model.*}} 取值、{{#each}} 循环、{{#if}}/{{#unless}} 条件（三者可嵌套）。
/// </summary>
public static class GenTemplates
{
    /// <summary>模板标识 → 模板内容</summary>
    public static IReadOnlyDictionary<string, string> All { get; } = new Dictionary<string, string>
    {
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Domain/{{Model.ClassName}}.cs"] = DomainModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Dtos/{{Model.ClassName}}Dtos.cs"] = DtoModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Application/Ports/I{{Model.ClassName}}Repository.cs"] = PortModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Application/{{Model.ClassName}}Queries.cs"] = QueryModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Application/{{Model.ClassName}}Commands.cs"] = CommandModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Persistence/{{Model.ClassName}}Repository.cs"] = RepositoryModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Persistence/{{Model.ModuleNamePascal}}EntityMappings.cs"] = MappingModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/ReadModels/{{Model.ClassName}}QueryHandlers.cs"] = QueryHandlerModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Controllers/{{Model.ClassName}}Controller.cs"] = ControllerModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/MudAdmin.Modules.{{Model.ModuleNamePascal}}.csproj"] = ProjectModel,
        ["modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/{{Model.ModuleNamePascal}}Module.cs"] = ModuleModel,
        ["frontend/src/api/{{Model.ModuleName}}/{{Model.BusinessName}}/index.ts"] = ApiModel,
        ["frontend/src/api/{{Model.ModuleName}}/{{Model.BusinessName}}/types.ts"] = TypesModel,
        ["frontend/src/views/{{Model.ModuleName}}/{{Model.BusinessName}}/index.vue"] = IndexVueModel,
        ["frontend/src/views/{{Model.ModuleName}}/{{Model.BusinessName}}/form.vue"] = FormVueModel,
        ["sql/{{Model.BusinessName}}Menu.sql"] = SqlModel
    };

    /// <summary>领域实体模板（含默认工厂/行为方法；审计与逻辑删除列由基类承载）</summary>
    public const string DomainModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
// 提示：按业务在不变量层补充校验与领域事件，属性 setter 仅为 ORM 映射保留。
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.Domain;

/// <summary>
/// {{Model.FunctionName}}
/// </summary>
public class {{Model.ClassName}} : {{Model.EntityBaseClass}}, IAggregateRoot
{
{{#each Model.Columns}}
{{#unless this.IsAudit}}
    /// <summary>{{this.Comment}}</summary>
    public {{this.CsType}} {{this.FieldName}} { get; set; }{{#if this.IsString}} = string.Empty;{{/if}}
{{/unless}}
{{/each}}

    /// <summary>
    /// 新增（对应源新增接口；不变量校验在后续业务迭代补充）
    /// </summary>
    public static {{Model.ClassName}} Create({{#each Model.FormFields}}{{this.CsType}} {{this.FieldNameLower}}{{#unless @last}}, {{/unless}}{{/each}})
        => new {{Model.ClassName}}
        {
{{#each Model.FormFields}}
            {{this.FieldName}} = {{this.FieldNameLower}},
{{/each}}
        };

    /// <summary>
    /// 修改（对应源修改接口；null 字段不参与变更可按业务调整）
    /// </summary>
    public void UpdateDetails({{#each Model.FormFields}}{{this.CsType}} {{this.FieldNameLower}}{{#unless @last}}, {{/unless}}{{/each}})
    {
{{#each Model.FormFields}}
        if ({{this.FieldNameLower}} is not null)
        {
            {{this.FieldName}} = {{this.FieldNameLower}};
        }
{{/each}}
    }
}
""";

    /// <summary>DTO 模板（Vo 含审计列用于回显；Bo 为新增/修改入参）</summary>
    public const string DtoModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
using System;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.Dtos;

/// <summary>{{Model.FunctionName}}视图对象</summary>
public class {{Model.ClassName}}Vo
{
{{#each Model.Columns}}
    /// <summary>{{this.Comment}}</summary>
    public {{this.CsType}} {{this.FieldName}} { get; set; }{{#if this.IsString}} = string.Empty;{{/if}}
{{/each}}
}

/// <summary>{{Model.FunctionName}}业务对象（新增/修改入参）</summary>
public class {{Model.ClassName}}Bo
{
    /// <summary>{{Model.PkColumn.Comment}}（修改时必填）</summary>
    public {{Model.PkColumn.CsType}} {{Model.PkColumn.FieldName}} { get; set; }{{#if Model.PkColumn.IsString}} = string.Empty;{{/if}}
{{#each Model.FormColumns}}
{{#unless this.IsAudit}}
{{#unless this.IsVersion}}
    /// <summary>{{this.Comment}}</summary>
    public {{this.CsType}} {{this.FieldName}} { get; set; }{{#if this.IsString}} = string.Empty;{{/if}}
{{/unless}}
{{/unless}}
{{/each}}
}
""";

    /// <summary>仓储端口模板（方案 B：读侧走 ReadModels，写侧仅聚合最小操作）</summary>
    public const string PortModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Domain;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.Application.Ports;

/// <summary>{{Model.FunctionName}}仓储端口</summary>
public interface I{{Model.ClassName}}Repository
{
    /// <summary>按主键加载聚合（不存在或不在数据权限内返回 null）</summary>
    Task<{{Model.ClassName}}?> GetAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>新增聚合（主键/审计字段由持久化 AOP 填充）</summary>
    Task AddAsync({{Model.ClassName}} entity, CancellationToken cancellationToken = default);

    /// <summary>保存聚合变更（按 Version 做乐观锁 CAS；返回 false 表示并发冲突或不可见）</summary>
    Task<bool> UpdateAsync({{Model.ClassName}} entity, CancellationToken cancellationToken = default);

    /// <summary>批量{{#if Model.HasDelFlag}}逻辑{{/if}}{{#unless Model.HasDelFlag}}物理{{/unless}}删除（仅删除数据权限内可见的行），返回受影响行数</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);
}
""";

    /// <summary>Query 定义模板（读侧实现位于模块 ReadModels）</summary>
    public const string QueryModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/ReadModels/{{Model.ClassName}}QueryHandlers.cs。
using Mediator;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Dtos;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.Application;

/// <summary>分页查询（对应 GET /{{Model.ModuleName}}/{{Model.BusinessName}}/list）</summary>
public sealed record Get{{Model.ClassName}}PageQuery(PageQuery Page{{#each Model.QueryColumns}}, {{this.CsTypeNonNull}}? {{this.FieldName}}{{/each}})
    : IQuery<PageResult<{{Model.ClassName}}Vo>>;

/// <summary>单条详情（对应 GET /{{Model.ModuleName}}/{{Model.BusinessName}}/{id}）</summary>
public sealed record Get{{Model.ClassName}}Query(long Id) : IQuery<{{Model.ClassName}}Vo?>;
""";

    /// <summary>Command + Handler 模板（写侧经聚合工厂/行为方法，经仓储端口持久化）</summary>
    public const string CommandModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
using Mediator;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Dtos;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Application.Ports;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Domain;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.Application;

/// <summary>新增（对应 POST /{{Model.ModuleName}}/{{Model.BusinessName}}；自动填充 create_*/update_*、雪花主键）</summary>
public sealed record Add{{Model.ClassName}}Command({{Model.ClassName}}Bo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改（对应 PUT /{{Model.ModuleName}}/{{Model.BusinessName}}）</summary>
public sealed record Update{{Model.ClassName}}Command({{Model.ClassName}}Bo Body) : ICommand<long?>, ITransactionalCommand;

/// <summary>删除（对应 DELETE /{{Model.ModuleName}}/{{Model.BusinessName}}/{ids}）</summary>
public sealed record Delete{{Model.ClassName}}Command(long[] Ids) : ICommand<int>, ITransactionalCommand;

/// <summary>新增 Handler</summary>
public sealed class Add{{Model.ClassName}}CommandHandler(I{{Model.ClassName}}Repository repository)
    : ICommandHandler<Add{{Model.ClassName}}Command, long>
{
    public async ValueTask<long> Handle(Add{{Model.ClassName}}Command command, CancellationToken cancellationToken)
    {
        var bo = command.Body;
        var entity = {{Model.ClassName}}.Create({{#each Model.FormFields}}bo.{{this.FieldName}}{{#unless @last}}, {{/unless}}{{/each}});
        await repository.AddAsync(entity, cancellationToken);
        return entity.{{Model.PkColumn.FieldName}}!.Value;
    }
}

/// <summary>修改 Handler（加载聚合 → 行为方法 → 乐观锁保存）</summary>
public sealed class Update{{Model.ClassName}}CommandHandler(I{{Model.ClassName}}Repository repository)
    : ICommandHandler<Update{{Model.ClassName}}Command, long?>
{
    public async ValueTask<long?> Handle(Update{{Model.ClassName}}Command command, CancellationToken cancellationToken)
    {
        var bo = command.Body;
        if (bo.{{Model.PkColumn.FieldName}} is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        entity.UpdateDetails({{#each Model.FormFields}}bo.{{this.FieldName}}{{#unless @last}}, {{/unless}}{{/each}});

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return id;
    }
}

/// <summary>删除 Handler（批量{{#if Model.HasDelFlag}}逻辑{{/if}}{{#unless Model.HasDelFlag}}物理{{/unless}}删除）</summary>
public sealed class Delete{{Model.ClassName}}CommandHandler(I{{Model.ClassName}}Repository repository)
    : ICommandHandler<Delete{{Model.ClassName}}Command, int>
{
    public async ValueTask<int> Handle(Delete{{Model.ClassName}}Command command, CancellationToken cancellationToken)
        => command.Ids.Length == 0 ? 0 : await repository.DeleteAsync(command.Ids, cancellationToken);
}
""";

    /// <summary>仓储实现模板（Scoped IFreeSql 自动随当前工作单元事务；事件登记经 AggregateEvents 环境注册表）</summary>
    public const string RepositoryModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
// 接入：在 {{Model.ModuleNamePascal}}Module.AddMudAdmin{{Model.ModuleNamePascal}}Module 注册对应端口（Module 模板已含）。
using FreeSql;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Application.Ports;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Domain;
using MudAdmin.SharedKernel.Domain;
{{#if Model.HasDeptAndUser}}
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
{{/if}}

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.Persistence;

/// <summary>
/// {{Model.FunctionName}}仓储实现。
/// 三条硬约束：1) 事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递，
/// 事件登记经 AggregateEvents.MarkSaved（环境注册表，零工作单元注入）；
/// 2) 写操作前按数据权限过滤（防 IDOR）；
/// 3) 更新{{#if Model.HasVersion}}使用 Version 乐观锁 CAS{{/if}}{{#unless Model.HasVersion}}按主键{{/unless}}。
/// </summary>
public sealed class {{Model.ClassName}}Repository(
    IFreeSql fsql{{#if Model.HasDeptAndUser}},
    ICurrentUser currentUser,
    IDataScopeService dataScope{{/if}}) : I{{Model.ClassName}}Repository
{
{{#if Model.HasDeptAndUser}}
    private const string PermissionKey = "{{Model.PermissionPrefix}}:list";

{{/if}}
    public async Task<{{Model.ClassName}}?> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        var select = ScopedSelect().Where(a => a.{{Model.PkColumn.FieldName}} == id);
{{#if Model.HasDeptAndUser}}
        select = await ApplyPermissionsAsync(select, cancellationToken);
{{/if}}
        return await select.FirstAsync(cancellationToken);
    }

    public async Task AddAsync({{Model.ClassName}} entity, CancellationToken cancellationToken = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(cancellationToken);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync({{Model.ClassName}} entity, CancellationToken cancellationToken = default)
    {
{{#if Model.HasDeptAndUser}}
        if (!await IsVisibleAsync(entity.{{Model.PkColumn.FieldName}}!.Value, cancellationToken))
        {
            return false;
        }

{{/if}}
        var update = Update();
{{#each Model.Columns}}
{{#unless this.IsAudit}}
{{#unless this.IsPrimaryKey}}
{{#unless this.IsVersion}}
        update.Set(a => a.{{this.FieldName}}, entity.{{this.FieldName}});
{{/unless}}
{{/unless}}
{{/unless}}
{{/each}}
{{#if Model.HasVersion}}
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        update.Set(a => a.Version, nextVersion)
            .Where(a => a.{{Model.PkColumn.FieldName}} == entity.{{Model.PkColumn.FieldName}} && a.Version == currentVersion);
        var affected = await update.ExecuteAffrowsAsync(cancellationToken);
        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
{{/if}}
{{#unless Model.HasVersion}}
        update.Where(a => a.{{Model.PkColumn.FieldName}} == entity.{{Model.PkColumn.FieldName}});
        var affected = await update.ExecuteAffrowsAsync(cancellationToken);
        if (affected == 0)
        {
            return false;
        }

{{/unless}}
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

{{#if Model.HasDeptAndUser}}
        // 只删除数据权限内可见的行（不可见行静默跳过，避免泄露存在性）
        var select = ScopedSelect().Where(a => idArray.Contains(a.{{Model.PkColumn.FieldName}}!.Value));
        select = await ApplyPermissionsAsync(select, cancellationToken);
        var visibleIds = (await select.ToListAsync(a => a.{{Model.PkColumn.FieldName}}, cancellationToken)).ToArray();
        if (visibleIds.Length == 0)
        {
            return 0;
        }

{{/if}}
{{#if Model.HasDelFlag}}
        return await Update()
            .Set(a => a.DelFlag, "1")
{{#if Model.HasDeptAndUser}}
            .Where(a => visibleIds.Contains(a.{{Model.PkColumn.FieldName}}))
{{/if}}
{{#unless Model.HasDeptAndUser}}
            .Where(a => idArray.Contains(a.{{Model.PkColumn.FieldName}}!.Value))
{{/unless}}
            .ExecuteAffrowsAsync(cancellationToken);
{{/if}}
{{#unless Model.HasDelFlag}}
        return await Delete()
{{#if Model.HasDeptAndUser}}
            .Where(a => visibleIds.Contains(a.{{Model.PkColumn.FieldName}}))
{{/if}}
{{#unless Model.HasDeptAndUser}}
            .Where(a => idArray.Contains(a.{{Model.PkColumn.FieldName}}!.Value))
{{/unless}}
            .ExecuteAffrowsAsync(cancellationToken);
{{/unless}}
    }

{{#if Model.HasDeptAndUser}}
    private async Task<bool> IsVisibleAsync(long id, CancellationToken cancellationToken)
    {
        var select = ScopedSelect().Where(a => a.{{Model.PkColumn.FieldName}} == id);
        select = await ApplyPermissionsAsync(select, cancellationToken);
        return await select.AnyAsync(cancellationToken);
    }

    private Task<ISelect<{{Model.ClassName}}>> ApplyPermissionsAsync(ISelect<{{Model.ClassName}}> select, CancellationToken cancellationToken)
        => select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.UserId, PermissionKey, cancellationToken);

{{/if}}
    private IInsert<{{Model.ClassName}}> Insert({{Model.ClassName}} entity)
        => fsql.Insert(entity);

    private IUpdate<{{Model.ClassName}}> Update()
        => fsql.Update<{{Model.ClassName}}>();

    private IDelete<{{Model.ClassName}}> Delete()
        => fsql.Delete<{{Model.ClassName}}>();

    private ISelect<{{Model.ClassName}}> ScopedSelect()
        => fsql.Select<{{Model.ClassName}}>();
}
""";

    /// <summary>实体映射贡献者模板（IEntityMappingContributor；经模块程序集清单扫描自动生效，统一自检）</summary>
    public const string MappingModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
// 接入：本文件随模块产物落入 Persistence/，ConfigureEntityMappings(fsql, coreMappingAssembly, moduleAssemblies)
// 自动扫描 IEntityMappingContributor 实现并执行，无需手工注册；表名/列名以源库为准，
// 主键为应用侧雪花 ID，IsIdentity(false)。
using FreeSql;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Domain;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.Persistence;

/// <summary>{{Model.FunctionName}}实体映射（显式声明表/列/主键）</summary>
public sealed class {{Model.ModuleNamePascal}}EntityMappings : IEntityMappingContributor
{
    public void Configure(IFreeSql fsql)
    {
        EntityMappings.Map<{{Model.ClassName}}>(fsql, "{{Model.TableName}}", ["DomainEvents"], a =>
        {
{{#each Model.Columns}}            a.Property(p => p.{{this.FieldName}}).Name("{{this.ColumnName}}"){{#if this.IsPrimaryKey}}.IsPrimary(true).IsIdentity(false).IsNullable(false){{/if}}{{#unless this.IsPrimaryKey}}.IsNullable({{#if this.IsRequired}}false{{/if}}{{#unless this.IsRequired}}true{{/unless}}){{/unless}}{{#if this.IsString}}.StringLength({{this.StringLength}}){{/if}}.Position({{@index}});
{{/each}}        });
    }
}
""";

    /// <summary>读侧 QueryHandler 模板（FreeSql ISelect→DTO 直出；数据权限按表结构分支）</summary>
    public const string QueryHandlerModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
using FreeSql;
using Mediator;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Dtos;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Application;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Domain;
using MudAdmin.SharedKernel.Domain;
{{#if Model.HasDeptAndUser}}
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
{{/if}}
using MudAdmin.Infrastructure.Abstractions.ReadModels;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.ReadModels;

/// <summary>分页查询 Handler</summary>
public sealed class Get{{Model.ClassName}}PageQueryHandler(IFreeSql fsql{{#if Model.HasDeptAndUser}}, ICurrentUser currentUser, IDataScopeService dataScope{{/if}})
    : IQueryHandler<Get{{Model.ClassName}}PageQuery, PageResult<{{Model.ClassName}}Vo>>
{
    public async ValueTask<PageResult<{{Model.ClassName}}Vo>> Handle(Get{{Model.ClassName}}PageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<{{Model.ClassName}}>()
{{#each Model.QueryColumns}}
            .WhereIf(query.{{this.FieldName}} is not null, a => a.{{this.FieldName}} == query.{{this.FieldName}}){{#unless @last}}{{/unless}}
{{/each}};

{{#if Model.HasDeptAndUser}}
        // 数据权限：按 dept_id/user_id 过滤（与源端 @DataPermission 一致）
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.UserId, "{{Model.PermissionPrefix}}:list", cancellationToken);

{{/if}}
        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        // 排序字段按实体元数据白名单校验（防非法列名/拼写错误）
        foreach (var order in OrderByMapper.Map<{{Model.ClassName}}>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new {{Model.ClassName}}Vo
            {
{{#each Model.Columns}}
                {{this.FieldName}} = a.{{this.FieldName}}{{#if this.IsAudit}}{{#if this.IsString}} ?? string.Empty{{/if}}{{/if}},
{{/each}}
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>单条详情 Handler（逻辑删除行由全局过滤器排除）</summary>
public sealed class Get{{Model.ClassName}}QueryHandler(IFreeSql fsql) : IQueryHandler<Get{{Model.ClassName}}Query, {{Model.ClassName}}Vo?>
{
    public async ValueTask<{{Model.ClassName}}Vo?> Handle(Get{{Model.ClassName}}Query query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<{{Model.ClassName}}>()
            .Where(a => a.{{Model.PkColumn.FieldName}} == query.Id)
            .FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        return new {{Model.ClassName}}Vo
        {
{{#each Model.Columns}}
            {{this.FieldName}} = entity.{{this.FieldName}}{{#if this.IsAudit}}{{#if this.IsString}} ?? string.Empty{{/if}}{{/if}},
{{/each}}
        };
    }
}
""";

    /// <summary>控制器模板（薄壳：权限码 + R 包装；显式返回 R&lt;T&gt; 与 OpenAPI 一致）</summary>
    public const string ControllerModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Dtos;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Web;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Application;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}}.Controllers;

/// <summary>{{Model.FunctionName}}控制器（路由 {{Model.ModuleName}}/{{Model.BusinessName}}）</summary>
[ApiController]
[OperLog("{{Model.FunctionName}}")]
[Route("{{Model.ModuleName}}/{{Model.BusinessName}}")]
[Authorize]
public sealed class {{Model.ClassName}}Controller(IMediator mediator) : ControllerBase
{
    /// <summary>分页列表（GET /{{Model.ModuleName}}/{{Model.BusinessName}}/list）</summary>
    [HttpGet("list")]
    [RequirePermission("{{Model.PermissionPrefix}}:list")]
    public async Task<R<PageResult<{{Model.ClassName}}Vo>>> List([FromQuery] PageQuery page{{#each Model.QueryColumns}}, [FromQuery] {{this.CsTypeNonNull}}? {{this.FieldNameLower}}{{/each}},
        CancellationToken cancellationToken)
        => R.Ok(await mediator.Send(new Get{{Model.ClassName}}PageQuery(page{{#each Model.QueryColumns}}, {{this.FieldNameLower}}{{/each}}), cancellationToken));

    /// <summary>详情（GET /{{Model.ModuleName}}/{{Model.BusinessName}}/{id}）</summary>
    [HttpGet("{id:long}")]
    [RequirePermission("{{Model.PermissionPrefix}}:query")]
    public async Task<R<{{Model.ClassName}}Vo?>> Get(long id, CancellationToken cancellationToken)
        => R.Ok(await mediator.Send(new Get{{Model.ClassName}}Query(id), cancellationToken));

    /// <summary>新增（POST /{{Model.ModuleName}}/{{Model.BusinessName}}）</summary>
    [HttpPost]
    [RequirePermission("{{Model.PermissionPrefix}}:add")]
    public async Task<R<long>> Add([FromBody] {{Model.ClassName}}Bo body, CancellationToken cancellationToken)
        => R.Ok(await mediator.Send(new Add{{Model.ClassName}}Command(body), cancellationToken));

    /// <summary>修改（PUT /{{Model.ModuleName}}/{{Model.BusinessName}}）</summary>
    [HttpPut]
    [RequirePermission("{{Model.PermissionPrefix}}:edit")]
    public async Task<R<long?>> Update([FromBody] {{Model.ClassName}}Bo body, CancellationToken cancellationToken)
        => R.Ok(await mediator.Send(new Update{{Model.ClassName}}Command(body), cancellationToken));

    /// <summary>删除（DELETE /{{Model.ModuleName}}/{{Model.BusinessName}}/{ids}）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("{{Model.PermissionPrefix}}:remove")]
    public async Task<R<int>> Delete([FromRoute] string ids, CancellationToken cancellationToken)
    {
        var parsed = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        return R.Ok(await mediator.Send(new Delete{{Model.ClassName}}Command(parsed), cancellationToken));
    }
}
""";

    /// <summary>模块项目文件模板（模块范式：仅引用 SharedKernel/Contracts/Infrastructure.Abstractions，docs §5）</summary>
    public const string ProjectModel = """
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <RootNamespace>MudAdmin.Modules.{{Model.ModuleNamePascal}}</RootNamespace>
  </PropertyGroup>

  <!-- 模块范式（docs/module-refactor-plan.md §5）：禁止引用 MudAdmin.Domain/MudAdmin.Application/宿主/其他模块。
       裁剪 = 删除宿主对本项目的 ProjectReference + 删除 AddMudAdmin{{Model.ModuleNamePascal}}Module() 装配行。 -->
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="../../framework/MudAdmin.SharedKernel/MudAdmin.SharedKernel.csproj" />
    <ProjectReference Include="../../framework/MudAdmin.Api.Contracts/MudAdmin.Api.Contracts.csproj" />
    <ProjectReference Include="../../framework/MudAdmin.Infrastructure.Abstractions/MudAdmin.Infrastructure.Abstractions.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Mediator.Abstractions" />
    <PackageReference Include="FluentValidation" />
  </ItemGroup>

</Project>
""";

    /// <summary>模块装配扩展模板（宿主接线：清单加一项 + 一行 AddMudAdmin{Module}Module()）</summary>
    public const string ModuleModel = """
// 生成时间：{{Model.DateTime}}；生成人：{{Model.Author}}
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Application.Ports;
using MudAdmin.Modules.{{Model.ModuleNamePascal}}.Persistence;

namespace MudAdmin.Modules.{{Model.ModuleNamePascal}};

/// <summary>
/// {{Model.FunctionName}}模块装配入口（模块范式，docs/module-refactor-plan.md §5）：
/// 宿主接线两步——ModuleAssemblies 清单加入 <see cref="Assembly"/>（映射/调度/ApplicationPart 共用），
/// 再调用 <see cref="AddMudAdmin{{Model.ModuleNamePascal}}Module"/> 注册模块私有服务。
/// 实体映射经 {{Model.ModuleNamePascal}}EntityMappings（IEntityMappingContributor）由清单扫描自动生效；
/// Command/Query Handler 由宿主 Mediator 源生成器扫描本程序集注册。
/// </summary>
public static class {{Model.ModuleNamePascal}}Module
{
    public static Assembly Assembly => typeof({{Model.ModuleNamePascal}}Module).Assembly;

    public static IServiceCollection AddMudAdmin{{Model.ModuleNamePascal}}Module(this IServiceCollection services)
    {
        services.AddScoped<I{{Model.ClassName}}Repository, {{Model.ClassName}}Repository>();
        return services;
    }
}
""";

    /// <summary>前端 API 模板（Vue3 + TS，与 plus-ui 调用约定对齐）</summary>
    public const string ApiModel = """
// {{Model.FunctionName}} 接口（生成时间：{{Model.DateTime}}）
// 使用 axios 封装函数，request 为项目统一请求实例；若项目无统一封装请替换为 axios 直接调用。
import request from '@/utils/request'
import { {{Model.ClassName}}Bo, {{Model.ClassName}}Query, {{Model.ClassName}}Vo } from './types'

// 查询{{Model.FunctionName}}列表
export function list{{Model.ClassName}}(query: {{Model.ClassName}}Query) {
  return request<PageResult<{{Model.ClassName}}Vo>>({
    url: '/{{Model.ModuleName}}/{{Model.BusinessName}}/list',
    method: 'get',
    params: query
  })
}

// 查询{{Model.FunctionName}}详情
export function get{{Model.ClassName}}({{Model.PkColumn.FieldNameLower}}: number | string) {
  return request<{{Model.ClassName}}Vo>({
    url: `/{{Model.ModuleName}}/{{Model.BusinessName}}/${ {{Model.PkColumn.FieldNameLower}}}`,
    method: 'get'
  })
}

// 新增{{Model.FunctionName}}
export function add{{Model.ClassName}}(data: {{Model.ClassName}}Bo) {
  return request<number>({
    url: '/{{Model.ModuleName}}/{{Model.BusinessName}}',
    method: 'post',
    data: data
  })
}

// 修改{{Model.FunctionName}}
export function update{{Model.ClassName}}(data: {{Model.ClassName}}Bo) {
  return request<number>({
    url: '/{{Model.ModuleName}}/{{Model.BusinessName}}',
    method: 'put',
    data: data
  })
}

// 删除{{Model.FunctionName}}
export function del{{Model.ClassName}}({{Model.PkColumn.FieldNameLower}}s: Array<number | string>) {
  return request<number>({
    url: `/{{Model.ModuleName}}/{{Model.BusinessName}}/${ {{Model.PkColumn.FieldNameLower}}s.join(',')}`,
    method: 'delete'
  })
}
""";

    /// <summary>前端类型模板（Vo/Bo/Query 接口）</summary>
    public const string TypesModel = """
// {{Model.FunctionName}} 类型定义（生成时间：{{Model.DateTime}}）
// 大数字（long/雪花 ID）在接口层为 string，与后端 Long→String 契约一致。

export interface {{Model.ClassName}}Vo {
{{#each Model.Columns}}
  /** {{this.Comment}} */
  {{this.FieldNameLower}}{{#if this.IsRequired}}: {{this.TsType}}{{/if}}{{#unless this.IsRequired}}?: {{this.TsType}}{{/unless}}
{{/each}}
}

export interface {{Model.ClassName}}Bo {
{{#each Model.FormColumns}}
{{#unless this.IsAudit}}
  /** {{this.Comment}} */
  {{this.FieldNameLower}}{{#if this.IsRequired}}: {{this.TsType}}{{/if}}{{#unless this.IsRequired}}?: {{this.TsType}}{{/unless}}
{{/unless}}
{{/each}}
}

export interface {{Model.ClassName}}Query {
{{#each Model.QueryColumns}}
  /** {{this.Comment}} */
  {{this.FieldNameLower}}?: {{this.TsType}}
{{/each}}
  pageNum?: number
  pageSize?: number
  orderByColumn?: string
  isAsc?: string
}
""";

    /// <summary>前端列表页模板（Element Plus；搜索区 + 表格 + 分页 + 新增/编辑/删除）</summary>
    public const string IndexVueModel = """
<template>
  <div class="app-container">
    <el-form :model="queryParams" ref="queryRef" :inline="true" v-show="showSearch">
{{#each Model.QueryColumns}}
      <el-form-item label="{{this.Comment}}" prop="{{this.FieldNameLower}}">
{{#if this.IsDateTime}}
        <el-date-picker v-model="queryParams.{{this.FieldNameLower}}" type="date" value-format="YYYY-MM-DD"
          placeholder="请选择{{this.Comment}}" />
{{else}}
        <el-input v-model="queryParams.{{this.FieldNameLower}}" placeholder="请输入{{this.Comment}}" clearable
          style="width: 200px" @keyup.enter="handleQuery" />
{{/if}}
      </el-form-item>
{{/each}}
      <el-form-item>
        <el-button type="primary" icon="Search" @click="handleQuery">搜索</el-button>
        <el-button icon="Refresh" @click="resetQuery">重置</el-button>
      </el-form-item>
    </el-form>

    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5">
        <el-button type="primary" plain icon="Plus" @click="handleAdd"
          v-hasPermi="['{{Model.PermissionPrefix}}:add']">新增</el-button>
      </el-col>
      <el-col :span="1.5">
        <el-button type="success" plain icon="Edit" :disabled="single" @click="handleUpdate"
          v-hasPermi="['{{Model.PermissionPrefix}}:edit']">修改</el-button>
      </el-col>
      <el-col :span="1.5">
        <el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete"
          v-hasPermi="['{{Model.PermissionPrefix}}:remove']">删除</el-button>
      </el-col>
    </el-row>

    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
{{#each Model.ListColumns}}
      <el-table-column label="{{this.Comment}}" align="center" prop="{{this.FieldNameLower}}" />
{{/each}}
      <el-table-column label="操作" align="center" class-name="operation-col">
        <template #default="scope">
          <el-button link type="primary" icon="Edit" @click="handleUpdate(scope.row)"
            v-hasPermi="['{{Model.PermissionPrefix}}:edit']">修改</el-button>
          <el-button link type="primary" icon="Delete" @click="handleDelete(scope.row)"
            v-hasPermi="['{{Model.PermissionPrefix}}:remove']">删除</el-button>
        </template>
      </el-table-column>
    </el-table>

    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum"
      v-model:limit="queryParams.pageSize" @pagination="getList" />

    <el-dialog :title="title" v-model="open" width="600px" append-to-body>
      <{{Model.BusinessName}}-form ref="formRef" :{{Model.BusinessName}}="current" @ok="handleOk" @cancel="handleCancel" />
    </el-dialog>
  </div>
</template>

<script setup lang="ts">
import { ref, reactive } from 'vue'
import { list{{Model.ClassName}}, del{{Model.ClassName}} } from '@/api/{{Model.ModuleName}}/{{Model.BusinessName}}'
import {{Model.BusinessName}}Form from './form.vue'
import type { {{Model.ClassName}}Vo, {{Model.ClassName}}Query } from '@/api/{{Model.ModuleName}}/{{Model.BusinessName}}/types'
import type { FormInstance } from 'element-plus'

const loading = ref(false)
const showSearch = ref(true)
const total = ref(0)
const list = ref<{{Model.ClassName}}Vo[]>([])
const ids = ref<Array<number | string>>([])
const single = ref(true)
const multiple = ref(true)
const open = ref(false)
const title = ref('')
const current = ref<{{Model.ClassName}}Vo | null>(null)
const queryRef = ref<FormInstance>()
const formRef = ref()

const queryParams = reactive<{{Model.ClassName}}Query>({
{{#each Model.QueryColumns}}
  {{this.FieldNameLower}}: undefined,
{{/each}}
  pageNum: 1,
  pageSize: 10
})

async function getList() {
  loading.value = true
  try {
    const res = await list{{Model.ClassName}}(queryParams)
    list.value = res.rows ?? []
    total.value = res.total ?? 0
  } finally {
    loading.value = false
  }
}

function handleQuery() {
  queryParams.pageNum = 1
  getList()
}

function resetQuery() {
  queryRef.value?.resetFields()
  handleQuery()
}

function handleSelectionChange(selection: {{Model.ClassName}}Vo[]) {
  ids.value = selection.map(item => item.{{Model.PkColumn.FieldNameLower}})
  single.value = selection.length !== 1
  multiple.value = selection.length === 0
}

function handleAdd() {
  current.value = null
  title.value = '新增{{Model.FunctionName}}'
  open.value = true
}

function handleUpdate(row?: {{Model.ClassName}}Vo) {
  current.value = row ?? null
  title.value = '修改{{Model.FunctionName}}'
  open.value = true
}

function handleOk() {
  open.value = false
  getList()
}

function handleCancel() {
  open.value = false
}

async function handleDelete(row?: {{Model.ClassName}}Vo) {
  const delIds = row ? [row.{{Model.PkColumn.FieldNameLower}}] : ids.value
  if (delIds.length === 0) return
  await del{{Model.ClassName}}(delIds)
  getList()
}

getList()
</script>
""";

    /// <summary>前端表单页模板（新增/修改对话框表单）</summary>
    public const string FormVueModel = """
<template>
  <el-form ref="formRef" :model="form" :rules="rules" label-width="110px">
{{#each Model.FormColumns}}
{{#unless this.IsAudit}}
{{#unless this.IsPrimaryKey}}
    <el-form-item label="{{this.Comment}}" prop="{{this.FieldNameLower}}">
{{#if this.HtmlTypeIsDatetime}}
      <el-date-picker v-model="form.{{this.FieldNameLower}}" type="datetime" value-format="YYYY-MM-DD HH:mm:ss"
        placeholder="请选择{{this.Comment}}" />
{{else if this.HtmlTypeIsTextarea}}
      <el-input v-model="form.{{this.FieldNameLower}}" type="textarea" placeholder="请输入{{this.Comment}}" />
{{else if this.HtmlTypeIsNumber}}
      <el-input-number v-model="form.{{this.FieldNameLower}}" :controls="false" controls-position="right"
        placeholder="请输入{{this.Comment}}" style="width: 100%" />
{{else}}
      <el-input v-model="form.{{this.FieldNameLower}}" placeholder="请输入{{this.Comment}}" />
{{/if}}
    </el-form-item>
{{/unless}}
{{/unless}}
{{/each}}
  </el-form>
  <div slot="footer" class="dialog-footer" style="text-align: right; padding-top: 12px">
    <el-button type="primary" :loading="submitting" @click="submitForm">确 定</el-button>
    <el-button @click="emit('cancel')">取 消</el-button>
  </div>
</template>

<script setup lang="ts">
import { ref, reactive, watch } from 'vue'
import { add{{Model.ClassName}}, update{{Model.ClassName}}, get{{Model.ClassName}} } from '@/api/{{Model.ModuleName}}/{{Model.BusinessName}}'
import type { {{Model.ClassName}}Bo, {{Model.ClassName}}Vo } from '@/api/{{Model.ModuleName}}/{{Model.BusinessName}}/types'
import type { FormInstance, FormRules } from 'element-plus'

const props = defineProps<{ {{Model.BusinessName}}: {{Model.ClassName}}Vo | null }>()
const emit = defineEmits<{ (e: 'ok'): void; (e: 'cancel'): void }>()

const formRef = ref<FormInstance>()
const submitting = ref(false)
const isEdit = ref(false)
const form = reactive<{{Model.ClassName}}Bo>({
{{#each Model.FormColumns}}
{{#unless this.IsAudit}}
  {{this.FieldNameLower}}: undefined,
{{/unless}}
{{/each}}
})

const rules: FormRules = {
{{#each Model.FormColumns}}
{{#if this.IsRequired}}
{{#unless this.IsAudit}}
  {{this.FieldNameLower}}: [{ required: true, message: '{{this.Comment}}不能为空', trigger: 'blur' }],
{{/unless}}
{{/if}}
{{/each}}
}

watch(() => props.{{Model.BusinessName}}, async (value) => {
  if (value) {
    isEdit.value = true
    const detail = await get{{Model.ClassName}}(value.{{Model.PkColumn.FieldNameLower}})
    Object.assign(form, detail)
  } else {
    isEdit.value = false
    formRef.value?.resetFields()
  }
}, { immediate: true })

async function submitForm() {
  await formRef.value?.validate()
  submitting.value = true
  try {
    if (isEdit.value) {
      await update{{Model.ClassName}}(form)
    } else {
      await add{{Model.ClassName}}(form)
    }
    emit('ok')
  } finally {
    submitting.value = false
  }
}
</script>
""";

    /// <summary>菜单 SQL 模板（MudAdmin 标准 5 条 + 父菜单）</summary>
    public const string SqlModel = """
-- ----------------------------
-- {{Model.FunctionName}} 菜单 SQL（生成时间：{{Model.DateTime}}；请按实际菜单确认上级菜单与图标）
-- 父菜单
-- ----------------------------
INSERT INTO sys_menu(menu_name, parent_id, order_num, path, component, is_frame, is_cache,
    menu_type, visible, status, perms, icon, create_by, create_time, remark)
VALUES ('{{Model.FunctionName}}', {{Model.ParentMenuId}}, 1, '{{Model.BusinessName}}',
    '{{Model.ModuleName}}/{{Model.BusinessName}}/index', 1, 0, 'C', '0', '0',
    '{{Model.PermissionPrefix}}:list', '#', 'admin', now(), '{{Model.FunctionName}}菜单');

-- 按钮权限：{{Model.BusinessName}} 查询/新增/修改/删除
INSERT INTO sys_menu(menu_name, parent_id, order_num, path, component, is_frame, is_cache,
    menu_type, visible, status, perms, icon, create_by, create_time, remark)
VALUES ('{{Model.FunctionName}}查询', LAST_INSERT_ID(), 1, '', '', 1, 0, 'F', '0', '0',
    '{{Model.PermissionPrefix}}:query', '#', 'admin', now(), '');

INSERT INTO sys_menu(menu_name, parent_id, order_num, path, component, is_frame, is_cache,
    menu_type, visible, status, perms, icon, create_by, create_time, remark)
VALUES ('{{Model.FunctionName}}新增', LAST_INSERT_ID(), 2, '', '', 1, 0, 'F', '0', '0',
    '{{Model.PermissionPrefix}}:add', '#', 'admin', now(), '');

INSERT INTO sys_menu(menu_name, parent_id, order_num, path, component, is_frame, is_cache,
    menu_type, visible, status, perms, icon, create_by, create_time, remark)
VALUES ('{{Model.FunctionName}}修改', LAST_INSERT_ID(), 3, '', '', 1, 0, 'F', '0', '0',
    '{{Model.PermissionPrefix}}:edit', '#', 'admin', now(), '');

INSERT INTO sys_menu(menu_name, parent_id, order_num, path, component, is_frame, is_cache,
    menu_type, visible, status, perms, icon, create_by, create_time, remark)
VALUES ('{{Model.FunctionName}}删除', LAST_INSERT_ID(), 4, '', '', 1, 0, 'F', '0', '0',
    '{{Model.PermissionPrefix}}:remove', '#', 'admin', now(), '');
""";
}