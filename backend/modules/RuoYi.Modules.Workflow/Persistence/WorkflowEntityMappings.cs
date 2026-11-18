using RuoYi.Infrastructure.Persistence.EntityMappings;
using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Persistence;

/// <summary>
/// 工作流模块实体映射贡献者（经模块程序集清单扫描执行，统一 Validate 自检）。
/// 列定义与源脚本 script/sql/ry_workflow.sql 逐一对应；tenant_id 列在源 6.X 保留但本重写不启用多租户，
/// 故实体不含该属性（列不参与读写，插入走数据库默认 NULL）。
/// </summary>
public sealed class WorkflowEntityMappings : IEntityMappingContributor
{
    public void Configure(IFreeSql fsql)
    {
        EntityMappings.Map<FlowCategory>(fsql, "flow_category", ["DomainEvents"], a =>
        {
            a.Property(p => p.CategoryId).Name("category_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ParentId).Name("parent_id").IsNullable(false).Position(2);
            a.Property(p => p.Ancestors).Name("ancestors").IsNullable(true).StringLength(500).Position(3);
            a.Property(p => p.CategoryName).Name("category_name").IsNullable(false).StringLength(30).Position(4);
            a.Property(p => p.OrderNum).Name("order_num").IsNullable(false).Position(5);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(6);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);

            a.Index("idx_flow_category_parent_id", "parent_id");
        });

        EntityMappings.Map<FlowSpel>(fsql, "flow_spel", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ComponentName).Name("component_name").IsNullable(true).StringLength(255).Position(2);
            a.Property(p => p.MethodName).Name("method_name").IsNullable(true).StringLength(255).Position(3);
            a.Property(p => p.MethodParams).Name("method_params").IsNullable(true).StringLength(255).Position(4);
            a.Property(p => p.ViewSpel).Name("view_spel").IsNullable(true).StringLength(255).Position(5);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(255).Position(6);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(7);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);
        });

        // 流程定义：本切片只承载"分类占用校验"，读写端点在定义切片落地
        EntityMappings.Map<FlowDefinition>(fsql, "flow_definition", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.FlowCode).Name("flow_code").IsNullable(false).StringLength(40).Position(2);
            a.Property(p => p.FlowName).Name("flow_name").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.ModelValue).Name("model_value").IsNullable(false).StringLength(40).Position(4);
            a.Property(p => p.Category).Name("category").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.Version).Name("version").IsNullable(false).StringLength(20).Position(6);
            a.Property(p => p.IsPublish).Name("is_publish").IsNullable(false).Position(7);
            a.Property(p => p.FormCustom).Name("form_custom").IsNullable(true).StringLength(1).Position(8);
            a.Property(p => p.FormPath).Name("form_path").IsNullable(true).StringLength(100).Position(9);
            a.Property(p => p.ActivityStatus).Name("activity_status").IsNullable(false).Position(10);
            a.Property(p => p.ListenerType).Name("listener_type").IsNullable(true).StringLength(100).Position(11);
            a.Property(p => p.ListenerPath).Name("listener_path").IsNullable(true).StringLength(400).Position(12);
            a.Property(p => p.Ext).Name("ext").IsNullable(true).StringLength(500).Position(13);
            a.Property(p => p.DefConfig).Name("def_config").IsNullable(true).StringLength(-1).Position(14);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(15);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(16);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(17);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(18);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(19);

            a.Index("idx_flow_definition_category", "category");
            a.Index("idx_flow_definition_code", "flow_code");
        });
    }
}
