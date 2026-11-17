using RuoYi.Application.Tool;
using RuoYi.Application.Tool.Templates;
using RuoYi.Domain.Tool;

namespace RuoYi.UnitTests;

/// <summary>代码生成模板测试（占位符/循环渲染 + 实体产物内容）。</summary>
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

    [Fact]
    public void 实体模板应输出类名与全部列()
    {
        var table = GenTable.FromDbTable("biz_order", "订单", "admin");
        table.SetColumns(
        [
            GenTableColumn.FromDbColumn("order_id", "订单ID", "bigint", true, true, true, 1),
            GenTableColumn.FromDbColumn("order_no", "订单号", "varchar(64)", false, false, true, 2),
            GenTableColumn.FromDbColumn("create_time", "创建时间", "datetime", false, false, false, 3)
        ]);

        var rendered = new GenCodeRenderer().RenderAll(table);
        Assert.Equal(4, rendered.Count);
        var entity = rendered["Domain/Order.cs"];

        Assert.Contains("class Order", entity);
        Assert.Contains("public long? OrderId", entity);
        Assert.Contains("public string OrderNo", entity);
        Assert.Contains("namespace RuoYi.Application.System;", entity);
        Assert.Contains("/// <summary>订单号</summary>", entity);
    }

    [Fact]
    public void 表名应推导业务名与类名()
    {
        var table = GenTable.FromDbTable("sys_user_role", "用户角色关联", "admin");

        Assert.Equal("userRole", table.BusinessName);
        Assert.Equal("UserRole", table.ClassName);
        Assert.True(table.IsCrud);
    }
}
