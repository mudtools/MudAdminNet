using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Demo.Domain;

namespace MudAdmin.Modules.Demo.Persistence;

/// <summary>演示模块实体映射贡献者（test_demo / test_tree；经模块程序集清单扫描执行，统一自检）</summary>
public sealed class DemoEntityMappings : IEntityMappingContributor
{
    public void Configure(IFreeSql fsql)
    {
        EntityMappings.Map<TestDemo>(fsql, "test_demo", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DeptId).Name("dept_id").IsNullable(true).Position(2);
            a.Property(p => p.UserId).Name("user_id").IsNullable(true).Position(3);
            a.Property(p => p.OrderNum).Name("order_num").IsNullable(true).Position(4);
            a.Property(p => p.TestKey).Name("test_key").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.Value).Name("value").IsNullable(true).StringLength(500).Position(6);
            a.Property(p => p.Version).Name("version").IsNullable(true).Position(7);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(14);

            a.Index("idx_test_demo_key", "test_key");
        });

        EntityMappings.Map<TestTree>(fsql, "test_tree", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ParentId).Name("parent_id").IsNullable(false).Position(2);
            a.Property(p => p.TreeName).Name("tree_name").IsNullable(true).StringLength(100).Position(3);
            a.Property(p => p.OrderNum).Name("order_num").IsNullable(true).Position(4);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(5);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(6);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(7);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(8);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(9);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(10);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(11);

            a.Index("idx_test_tree_parent_id", "parent_id");
        });
    }
}