using RuoYi.Application.Tool;
using RuoYi.Application.Tool.Templates;
using RuoYi.Domain.Tool;
using RuoYi.Infrastructure.ReadModels.Tool;

namespace RuoYi.UnitTests;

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

    /// <summary>模板库应覆盖 DDD 全层（Domain/Contracts/Application/Infrastructure/Api）与前端、菜单 SQL 产物</summary>
    [Fact]
    public void 模板库应覆盖DDD全层与前端产物路径()
    {
        var keys = GenTemplates.All.Keys.ToList();

        Assert.Equal(14, keys.Count);
        Assert.Contains(keys, k => k == "RuoYi.Domain/{{Model.ModuleNamePascal}}/{{Model.ClassName}}.cs");
        Assert.Contains(keys, k => k.StartsWith("RuoYi.Application/", StringComparison.Ordinal));
        Assert.Contains(keys, k => k.StartsWith("RuoYi.Infrastructure/", StringComparison.Ordinal));
        Assert.Contains(keys, k => k.StartsWith("RuoYi.Api/Controllers/", StringComparison.Ordinal));
        Assert.Contains(keys, k => k.StartsWith("frontend/src/views/", StringComparison.Ordinal));
        Assert.Contains(keys, k => k.StartsWith("sql/", StringComparison.Ordinal));
    }

    /// <summary>全模板渲染：产物路径按模型展开、覆盖后端四层 + 前端 + SQL 共 14 份</summary>
    [Fact]
    public void 全模板渲染应生成14份产物且路径按模型展开()
    {
        var table = GenTable.FromDbTable("sys_user_role", "用户角色关联", "admin");
        table.SetColumns([GenTableColumn.FromDbColumn("id", "主键", "bigint", true, true, true, 1)]);

        var rendered = new GenCodeRenderer().RenderAll(table);

        Assert.Equal(14, rendered.Count);
        Assert.Contains("RuoYi.Domain/System/UserRole.cs", rendered.Keys);
        Assert.Contains("RuoYi.Application/System/UserRoleQueries.cs", rendered.Keys);
        Assert.Contains("RuoYi.Infrastructure/ReadModels/System/UserRoleQueryHandlers.cs", rendered.Keys);
        Assert.Contains("RuoYi.Api/Controllers/System/UserRoleController.cs", rendered.Keys);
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
        Assert.Equal(14, rendered.Count);
        var entity = rendered["RuoYi.Domain/System/Order.cs"];

        Assert.Contains("class Order", entity);
        Assert.Contains("public long? OrderId", entity);
        Assert.Contains("public string OrderNo", entity);
        Assert.Contains("namespace RuoYi.Domain.System;", entity);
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
        var entity = renderer.RenderAll(table)["RuoYi.Domain/System/Order.cs"];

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

    /// <summary>契约辅助：getDataNames 单数据源固定返回主库 master（源 DataBaseHelper.getDataSourceNameList）</summary>
    [Fact]
    public async Task 数据源名称Handler应返回主库master()
    {
        var handler = new GetGenDataNamesQueryHandler();

        var result = await handler.Handle(new GetGenDataNamesQuery(), CancellationToken.None);

        Assert.Equal(new[] { "master" }, result);
    }
}