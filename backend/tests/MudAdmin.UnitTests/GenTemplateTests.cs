using MudAdmin.Application.Tool;
using MudAdmin.Application.Tool.Templates;
using MudAdmin.Domain.Tool;
using MudAdmin.Persistence.FreeSql.ReadModels.Tool;

namespace MudAdmin.UnitTests;

/// <summary>代码生成模板测试（占位符/循环/条件渲染 + 实体产物内容 + 契约辅助）。</summary>
public class GenTemplateTests
{
    private sealed class LoopModel
    {
        public string Name { get; set; } = "demo";

        public List<LoopItem> Items { get; set; } = [];
    }

    private sealed class LoopItem
    {
        public string Field { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;
    }

    [Fact]
    public void 占位符与循环应正确渲染()
    {
        var model = new LoopModel
        {
            Name = "用户",
            Items =
            [
                new LoopItem { Field = "Name", Type = "string" },
                new LoopItem { Field = "Age", Type = "int?" }
            ]
        };

        var result = PlaceholderTemplateRenderer.Render(
            "// {{Name}}\n{{#each Items}}public {{this.Type}} {{this.Field}};\n{{/each}}", model);

        Assert.Contains("// 用户", result);
        Assert.Contains("public string Name;", result);
        Assert.Contains("public int? Age;", result);
    }

    [Fact]
    public void 未知占位符应渲染为空()
    {
        Assert.Equal("[]", PlaceholderTemplateRenderer.Render("[{{Model.NotExists}}]", new { Model = new { } }));
    }

    /// <summary>条件块（if/unless）与嵌套在循环体内的 unless 应正确解析（{{#unless this.X}} 指向当前元素）</summary>
    [Fact]
    public void 条件块应支持if与unless嵌套渲染()
    {
        var model = new
        {
            Flag = true,
            Empty = "",
            Items = new[] { new { X = 1 }, new { X = 0 } }
        };
        var template = "{{#if Flag}}Y{{/if}}|{{#unless Flag}}N{{/unless}}|{{#if Empty}}E{{/if}}"
                       + "|{{#each Items}}{{#unless this.X}}Z{{/unless}}{{/each}}";

        Assert.Equal("Y|||Z", PlaceholderTemplateRenderer.Render(template, model));
    }

    /// <summary>模板库应覆盖模块范式全切片（Domain/Dtos/Application/Persistence/ReadModels/Controllers + csproj/装配）与前端、菜单 SQL</summary>
    [Fact]
    public void 模板库应覆盖模块范式与前端产物路径()
    {
        var keys = GenTemplates.All.Keys.ToList();

        Assert.Equal(16, keys.Count);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Domain/{{Model.ClassName}}.cs", keys);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Dtos/{{Model.ClassName}}Dtos.cs", keys);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Application/Ports/I{{Model.ClassName}}Repository.cs", keys);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Persistence/{{Model.ClassName}}Repository.cs", keys);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Persistence/{{Model.ModuleNamePascal}}EntityMappings.cs", keys);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/ReadModels/{{Model.ClassName}}QueryHandlers.cs", keys);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/Controllers/{{Model.ClassName}}Controller.cs", keys);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/MudAdmin.Modules.{{Model.ModuleNamePascal}}.csproj", keys);
        Assert.Contains("modules/MudAdmin.Modules.{{Model.ModuleNamePascal}}/{{Model.ModuleNamePascal}}Module.cs", keys);
        Assert.Contains(keys, k => k.StartsWith("frontend/src/views/", StringComparison.Ordinal));
        Assert.Contains(keys, k => k.StartsWith("sql/", StringComparison.Ordinal));
        Assert.DoesNotContain(keys, k => k.StartsWith("MudAdmin.", StringComparison.Ordinal));
    }

    /// <summary>全模板渲染：产物路径按模型展开、覆盖模块全切片 + 前端 + SQL 共 16 份</summary>
    [Fact]
    public void 全模板渲染应生成16份产物且路径按模型展开()
    {
        var table = GenTable.FromDbTable("sys_user_role", "用户角色关联", "admin");
        table.SetColumns([GenTableColumn.FromDbColumn("id", "主键", "bigint", true, true, true, 1)]);

        var rendered = new GenCodeRenderer().RenderAll(table);

        Assert.Equal(16, rendered.Count);
        Assert.Contains("modules/MudAdmin.Modules.System/Domain/UserRole.cs", rendered.Keys);
        Assert.Contains("modules/MudAdmin.Modules.System/Application/UserRoleQueries.cs", rendered.Keys);
        Assert.Contains("modules/MudAdmin.Modules.System/ReadModels/UserRoleQueryHandlers.cs", rendered.Keys);
        Assert.Contains("modules/MudAdmin.Modules.System/Controllers/UserRoleController.cs", rendered.Keys);
        Assert.Contains("modules/MudAdmin.Modules.System/MudAdmin.Modules.System.csproj", rendered.Keys);
        Assert.Contains("modules/MudAdmin.Modules.System/SystemModule.cs", rendered.Keys);
        Assert.Contains("frontend/src/api/system/userRole/index.ts", rendered.Keys);
        Assert.Contains("frontend/src/views/system/userRole/index.vue", rendered.Keys);
        Assert.Contains("sql/userRoleMenu.sql", rendered.Keys);
    }

    [Fact]
    public void 实体模板应输出类名与全部业务列()
    {
        var table = GenTable.FromDbTable("biz_order", "订单", "admin");
        table.SetColumns(
        [
            GenTableColumn.FromDbColumn("order_id", "订单ID", "bigint", true, true, true, 1),
            GenTableColumn.FromDbColumn("order_no", "订单号", "varchar(64)", false, false, true, 2),
            GenTableColumn.FromDbColumn("create_time", "创建时间", "datetime", false, false, false, 3)
        ]);

        var rendered = new GenCodeRenderer().RenderAll(table);
        Assert.Equal(16, rendered.Count);
        var entity = rendered["modules/MudAdmin.Modules.System/Domain/Order.cs"];

        Assert.Contains("class Order", entity);
        Assert.Contains("public long? OrderId", entity);
        Assert.Contains("public string OrderNo", entity);
        Assert.Contains("namespace MudAdmin.Modules.System.Domain;", entity);
        Assert.Contains("/// <summary>订单号</summary>", entity);
    }

    /// <summary>del_flag → 逻辑删除基类；审计列不重复声明（模板内被 if/unless 排除）</summary>
    [Fact]
    public void 含del_flag时应选逻辑删除基类且审计列不落实体()
    {
        var table = GenTable.FromDbTable("biz_order", "订单", "admin");
        table.SetColumns(
        [
            GenTableColumn.FromDbColumn("order_id", "订单ID", "bigint", true, true, true, 1),
            GenTableColumn.FromDbColumn("order_no", "订单号", "varchar(64)", false, false, true, 2),
            GenTableColumn.FromDbColumn("create_time", "创建时间", "datetime", false, false, false, 3),
            GenTableColumn.FromDbColumn("update_by", "更新者", "bigint", false, false, false, 4),
            GenTableColumn.FromDbColumn("del_flag", "删除标志", "char(1)", false, false, false, 5)
        ]);

        var renderer = new GenCodeRenderer();
        var model = renderer.ToModel(table);
        var entity = renderer.RenderAll(table)["modules/MudAdmin.Modules.System/Domain/Order.cs"];

        Assert.True(model.HasDelFlag);
        Assert.Equal("LogicalDeleteEntity", model.EntityBaseClass);
        Assert.Contains("public class Order : LogicalDeleteEntity, IAggregateRoot", entity);
        Assert.DoesNotContain("CreateTime", entity);
        Assert.DoesNotContain("UpdateBy", entity);
        Assert.DoesNotContain("DelFlag", entity);
    }

    /// <summary>派生上下文：控件开关/字典/查询区间按列类型与字典配置推导</summary>
    [Fact]
    public void 模板上下文应依列派生控件字典与查询区间()
    {
        var table = GenTable.FromDbTable("biz_order", "订单", "admin");
        var status = GenTableColumn.FromDbColumn("status", "订单状态", "varchar(1)", false, false, true, 3);
        status.DictType = "order_status";
        table.SetColumns(
        [
            GenTableColumn.FromDbColumn("order_id", "订单ID", "bigint", true, true, true, 1),
            GenTableColumn.FromDbColumn("order_no", "订单号", "varchar(64)", false, false, true, 2),
            status,
            GenTableColumn.FromDbColumn("order_type", "订单类型", "varchar(32)", false, false, true, 4),
            GenTableColumn.FromDbColumn("paid_at", "支付时间", "datetime", false, false, false, 5)
        ]);

        var model = new GenCodeRenderer().ToModel(table);

        // status→radio→字典；order_type→select；paid_at→datetime+BETWEEN（query 列）
        Assert.True(model.NeedDict);
        Assert.True(model.NeedRadio);
        Assert.True(model.NeedSelect);
        Assert.True(model.NeedDatetime);
        Assert.True(model.HasBetween);
        Assert.Contains("'order_status'", model.Dicts);
        Assert.Equal("radio", status.HtmlType);
    }

    [Fact]
    public void 表名应推导业务名与类名()
    {
        var table = GenTable.FromDbTable("sys_user_role", "用户角色关联", "admin");

        Assert.Equal("userRole", table.BusinessName);
        Assert.Equal("UserRole", table.ClassName);
        Assert.True(table.IsCrud);
    }

    /// <summary>循环变量 @index/@last：参数列表尾逗号守卫依赖 @last 正确求值</summary>
    [Fact]
    public void 循环应支持index与last变量()
    {
        var model = new { Items = new[] { new { Name = "a" }, new { Name = "b" } } };

        var result = PlaceholderTemplateRenderer.Render(
            "{{#each Items}}{{@index}}:{{this.Name}}{{#unless @last}},{{/unless}}{{/each}}", model);

        Assert.Equal("0:a,1:b", result);
    }

    /// <summary>审计列被手工标为插入列且排在末位时，工厂参数列表仍不得出现尾逗号（FormFields 去审计列）</summary>
    [Fact]
    public void 实体工厂参数列表不应有尾逗号()
    {
        var table = GenTable.FromDbTable("biz_order", "订单", "admin");
        var createTime = GenTableColumn.FromDbColumn("create_time", "创建时间", "datetime", false, false, false, 4);
        createTime.IsInsert = "1";
        table.SetColumns(
        [
            GenTableColumn.FromDbColumn("order_id", "订单ID", "bigint", true, true, true, 1),
            GenTableColumn.FromDbColumn("order_no", "订单号", "varchar(64)", false, false, true, 2),
            GenTableColumn.FromDbColumn("remark", "备注", "varchar(500)", false, false, false, 3),
            createTime
        ]);

        var entity = new GenCodeRenderer().RenderAll(table)["modules/MudAdmin.Modules.System/Domain/Order.cs"];

        Assert.Contains("Create(string orderNo, string remark)", entity);
        Assert.Contains("UpdateDetails(string orderNo, string remark)", entity);
        Assert.DoesNotContain(", )", entity);
    }

    /// <summary>映射产物应为贡献者形态（IEntityMappingContributor + EntityMappings.Map，字符串列按列类型声明长度）</summary>
    [Fact]
    public void 映射产物应为贡献者形态()
    {
        var table = GenTable.FromDbTable("biz_order", "订单", "admin");
        table.SetColumns(
        [
            GenTableColumn.FromDbColumn("order_id", "订单ID", "bigint", true, true, true, 1),
            GenTableColumn.FromDbColumn("order_no", "订单号", "varchar(64)", false, false, true, 2)
        ]);

        var mapping = new GenCodeRenderer().RenderAll(
            table)["modules/MudAdmin.Modules.System/Persistence/SystemEntityMappings.cs"];

        Assert.Contains("class SystemEntityMappings : IEntityMappingContributor", mapping);
        Assert.Contains("EntityMappings.Map<Order>(fsql, \"biz_order\", [\"DomainEvents\"]", mapping);
        Assert.Contains(".Name(\"order_no\").IsNullable(false).StringLength(64)", mapping);
        Assert.Contains(".IsPrimary(true).IsIdentity(false)", mapping);
        Assert.DoesNotContain("\"Columns\"", mapping);
    }

    /// <summary>模块装配产物：csproj 仅引用横切三件 + 装配扩展注册仓储端口（宿主 2 行接线即可运行）</summary>
    [Fact]
    public void 模块装配产物应含项目文件与装配扩展()
    {
        var table = GenTable.FromDbTable("sys_user_role", "用户角色关联", "admin");
        table.SetColumns([GenTableColumn.FromDbColumn("id", "主键", "bigint", true, true, true, 1)]);

        var rendered = new GenCodeRenderer().RenderAll(table);
        var csproj = rendered["modules/MudAdmin.Modules.System/MudAdmin.Modules.System.csproj"];
        var module = rendered["modules/MudAdmin.Modules.System/SystemModule.cs"];

        Assert.Contains("<FrameworkReference Include=\"Microsoft.AspNetCore.App\" />", csproj);
        Assert.Contains("MudAdmin.SharedKernel.csproj", csproj);
        Assert.Contains("MudAdmin.Api.Contracts.csproj", csproj);
        Assert.Contains("MudAdmin.Infrastructure.Abstractions.csproj", csproj);
        Assert.DoesNotContain("MudAdmin.Infrastructure.csproj", csproj);
        Assert.DoesNotContain("MudAdmin.Domain.csproj", csproj);
        Assert.Contains("public static class SystemModule", module);
        Assert.Contains("AddMudAdminSystemModule(this IServiceCollection services)", module);
        Assert.Contains("services.AddScoped<IUserRoleRepository, UserRoleRepository>();", module);
    }

    /// <summary>契约辅助：getDataNames 单数据源固定返回主库 master（源 DataBaseHelper.getDataSourceNameList）</summary>
    [Fact]
    public async Task 数据源名称Handler应返回主库master()
    {
        var handler = new GetGenDataNamesQueryHandler();

        var result = await handler.Handle(new GetGenDataNamesQuery(), CancellationToken.None);

        Assert.Equal(new[] { "master" }, result);
    }

    /// <summary>
    /// 产物编译契约（S7 落地演练回归）：Bo 含主键且不含 version；工厂/行为方法参数与调用点一致；
    /// Query 记录参数 Pascal 命名与 Handler 对齐；主键可空取值用 !.Value；version 不进通用 Set 循环。
    /// </summary>
    [Fact]
    public void 生成产物应满足编译契约()
    {
        var table = GenTable.FromDbTable("biz_order", "订单", "admin");
        table.SetColumns(
        [
            GenTableColumn.FromDbColumn("order_id", "主键", "bigint", true, false, true, 1),
            GenTableColumn.FromDbColumn("order_no", "订单号", "varchar(64)", false, false, true, 2),
            GenTableColumn.FromDbColumn("dept_id", "部门", "bigint", false, false, false, 3),
            GenTableColumn.FromDbColumn("user_id", "用户", "bigint", false, false, false, 4),
            GenTableColumn.FromDbColumn("version", "版本", "int", false, false, false, 5),
            GenTableColumn.FromDbColumn("del_flag", "删除标志", "char(1)", false, false, false, 6),
            GenTableColumn.FromDbColumn("create_by", "创建者", "bigint", false, false, false, 7),
            GenTableColumn.FromDbColumn("create_dept", "创建部门", "bigint", false, false, false, 8),
            GenTableColumn.FromDbColumn("create_time", "创建时间", "datetime", false, false, false, 9),
            GenTableColumn.FromDbColumn("update_by", "更新者", "bigint", false, false, false, 10),
            GenTableColumn.FromDbColumn("update_time", "更新时间", "datetime", false, false, false, 11)
        ]);

        var rendered = new GenCodeRenderer().RenderAll(table);
        var dtos = rendered["modules/MudAdmin.Modules.System/Dtos/OrderDtos.cs"];
        var commands = rendered["modules/MudAdmin.Modules.System/Application/OrderCommands.cs"];
        var queries = rendered["modules/MudAdmin.Modules.System/Application/OrderQueries.cs"];
        var repository = rendered["modules/MudAdmin.Modules.System/Persistence/OrderRepository.cs"];
        var entity = rendered["modules/MudAdmin.Modules.System/Domain/Order.cs"];

        var bo = dtos[(dtos.IndexOf("public class OrderBo", StringComparison.Ordinal))..];
        Assert.Contains("public long? OrderId { get; set; }", bo);
        Assert.DoesNotContain("Version", bo);

        Assert.Contains("Order.Create(bo.OrderNo, bo.DeptId, bo.UserId)", commands);
        Assert.Contains("entity.UpdateDetails(bo.OrderNo, bo.DeptId, bo.UserId)", commands);
        Assert.Contains("return entity.OrderId!.Value;", commands);

        Assert.Contains("long? DeptId", queries);
        Assert.Contains("long? Version", queries);

        Assert.Contains("public long? Version { get; set; }", entity);
        Assert.Contains("public string OrderNo { get; set; } = string.Empty;", entity);
        Assert.DoesNotContain("CancellationToken ct", repository + commands + queries);
        Assert.Contains("Create(string orderNo, long? deptId, long? userId)", entity);

        Assert.DoesNotContain("update.Set(a => a.Version, entity.Version)", repository);
        Assert.DoesNotContain("(int?)", repository);
        Assert.Contains("update.Set(a => a.Version, nextVersion)", repository);
        Assert.Contains("idArray.Contains(a.OrderId!.Value)", repository);
        Assert.Contains("IsVisibleAsync(entity.OrderId!.Value, cancellationToken)", repository);
    }
}