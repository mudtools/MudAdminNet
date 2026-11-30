using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 工作流模块实体映射贡献者（经模块程序集清单扫描执行，统一 Validate 自检）。
/// 列定义与源脚本 script/sql/ry_workflow.sql 逐一对应；tenant_id 列在源 6.X 保留但本重写不启用多租户，
/// 故实体不含该属性（列不参与读写，插入走数据库默认 NULL）。
/// </summary>
public sealed partial class WorkflowEntityMappings : IEntityMappingContributor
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

        ConfigureStartScopeMappings(fsql);

        // 表单分类：与流程分类同构的表单库分组，表单经 flow_form.category_id 归属
        EntityMappings.Map<FlowFormCategory>(fsql, "flow_form_category", ["DomainEvents"], a =>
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

            a.Index("idx_flow_form_category_parent_id", "parent_id");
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

        // 流程表单表头：warm-flow 扩展表（上游 SQL 标注开发中），表结构由本映射经 CodeFirst 自动同步创建。
        // 一表一义：表头只承载编码/名称/分类/类型与生命周期，结构与版本在 flow_form_version。
        EntityMappings.Map<FlowForm>(fsql, "flow_form", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.FormCode).Name("form_code").IsNullable(false).StringLength(40).Position(2);
            a.Property(p => p.FormName).Name("form_name").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.IsPublish).Name("is_publish").IsNullable(false).Position(4);
            a.Property(p => p.FormType).Name("form_type").IsNullable(false).Position(5);
            a.Property(p => p.FormPath).Name("form_path").IsNullable(true).StringLength(100).Position(6);
            a.Property(p => p.CurrentVersionId).Name("current_version_id").IsNullable(true).Position(7);
            a.Property(p => p.Ext).Name("ext").IsNullable(true).StringLength(400).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CategoryId).Name("category_id").IsNullable(true).Position(15);

            a.Index("idx_flow_form_code", "form_code");
            a.Index("idx_flow_form_publish", "is_publish");
            a.Index("idx_flow_form_category", "category_id");
            // form_code 唯一索引由 Infrastructure/Install/UniqueIndexInstaller 启动时安装，
            // FreeSql FluentApi 不支持唯一索引声明
        });

        // 表单版本：同一表头下版本号递增；发布后不可变，历史单据按固化的 form_version_id 渲染
        EntityMappings.Map<FlowFormVersionRecord>(fsql, "flow_form_version", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.FormId).Name("form_id").IsNullable(false).Position(2);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(3);
            a.Property(p => p.FormContent).Name("form_content").IsNullable(true).StringLength(-1).Position(4);
            a.Property(p => p.IsPublish).Name("is_publish").IsNullable(false).Position(5);
            a.Property(p => p.ChangeLog).Name("change_log").IsNullable(true).StringLength(500).Position(6);
            a.Property(p => p.PublishedAt).Name("published_at").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(12);

            a.Index("idx_flow_form_version_form", "form_id");
            // (form_id, version) 唯一索引由 Infrastructure/Install/UniqueIndexInstaller 启动时安装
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
            a.Property(p => p.DesignRevision).Name("design_revision").IsNullable(false).Position(8);
            a.Property(p => p.ActivityStatus).Name("activity_status").IsNullable(false).Position(9);
            a.Property(p => p.ListenerType).Name("listener_type").IsNullable(true).StringLength(100).Position(10);
            a.Property(p => p.ListenerPath).Name("listener_path").IsNullable(true).StringLength(400).Position(11);
            a.Property(p => p.Ext).Name("ext").IsNullable(true).StringLength(500).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(16);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(17);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(18);
            a.Property(p => p.Icon).Name("icon").IsNullable(true).StringLength(40).Position(19);
            a.Property(p => p.Color).Name("color").IsNullable(true).StringLength(7).Position(20);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(500).Position(21);

            a.Index("idx_flow_definition_category", "category");
            a.Index("idx_flow_definition_code", "flow_code");
        });

        EntityMappings.Map<FlowNode>(fsql, "flow_node", ["DomainEvents", "DisplayName"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.NodeType).Name("node_type").IsNullable(false).Position(2);
            a.Property(p => p.DefinitionId).Name("definition_id").IsNullable(false).Position(3);
            a.Property(p => p.NodeCode).Name("node_code").IsNullable(false).StringLength(100).Position(4);
            a.Property(p => p.NodeName).Name("node_name").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.PermissionFlag).Name("permission_flag").IsNullable(true).StringLength(200).Position(6);
            a.Property(p => p.NodeRatio).Name("node_ratio").IsNullable(true).StringLength(200).Position(7);
            a.Property(p => p.Coordinate).Name("coordinate").IsNullable(true).StringLength(100).Position(8);
            a.Property(p => p.AnyNodeSkip).Name("any_node_skip").IsNullable(true).StringLength(100).Position(9);
            a.Property(p => p.ListenerType).Name("listener_type").IsNullable(true).StringLength(100).Position(10);
            a.Property(p => p.ListenerPath).Name("listener_path").IsNullable(true).StringLength(400).Position(11);
            a.Property(p => p.FormBinding).Name("form_binding").IsNullable(true).StringLength(500).Position(12);
            a.Property(p => p.Ext).Name("ext").IsNullable(true).StringLength(-1).Position(13);
            a.Property(p => p.EventType).Name("event_type").IsNullable(true).StringLength(40).Position(14);
            a.Property(p => p.EventName).Name("event_name").IsNullable(true).StringLength(100).Position(15);
            a.Property(p => p.AttachedToNodeCode).Name("attached_to_node_code").IsNullable(true).StringLength(100).Position(16);
            a.Property(p => p.Interrupting).Name("interrupting").IsNullable(true).StringLength(1).Position(17);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(18);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(21);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(22);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(23);

            a.Index("idx_flow_node_definition", "definition_id");
            a.Index("idx_flow_node_code", "node_code");
        });

        EntityMappings.Map<FlowEventWait>(fsql, "flow_event_wait", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DefinitionId).Name("definition_id").IsNullable(true).Position(2);
            a.Property(p => p.InstanceId).Name("instance_id").IsNullable(true).Position(3);
            a.Property(p => p.NodeCode).Name("node_code").IsNullable(true).StringLength(100).Position(4);
            a.Property(p => p.EventType).Name("event_type").IsNullable(false).StringLength(40).Position(5);
            a.Property(p => p.EventName).Name("event_name").IsNullable(true).StringLength(100).Position(6);
            a.Property(p => p.AttachedTaskId).Name("attached_task_id").IsNullable(true).Position(7);
            a.Property(p => p.TriggerType).Name("trigger_type").IsNullable(true).StringLength(40).Position(8);
            a.Property(p => p.TriggerInterval).Name("trigger_interval").IsNullable(true).StringLength(100).Position(9);
            a.Property(p => p.NextTriggerAt).Name("next_trigger_at").IsNullable(true).Position(10);
            a.Property(p => p.Timezone).Name("timezone").IsNullable(true).StringLength(40).Position(11);
            a.Property(p => p.RepeatCount).Name("repeat_count").IsNullable(true).Position(12);
            a.Property(p => p.MaxRepeatCount).Name("max_repeat_count").IsNullable(true).Position(13);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(20).Position(14);
            a.Property(p => p.RetryCount).Name("retry_count").IsNullable(true).Position(15);
            a.Property(p => p.MaxRetryCount).Name("max_retry_count").IsNullable(true).Position(16);
            a.Property(p => p.RetryAt).Name("retry_at").IsNullable(true).Position(17);
            a.Property(p => p.LockOwner).Name("lock_owner").IsNullable(true).StringLength(64).Position(18);
            a.Property(p => p.LockUntil).Name("lock_until").IsNullable(true).Position(19);
            a.Property(p => p.Version).Name("version").IsNullable(true).Position(20);
            a.Property(p => p.Payload).Name("payload").IsNullable(true).StringLength(-1).Position(21);
            a.Property(p => p.LastError).Name("last_error").IsNullable(true).StringLength(500).Position(22);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(23);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(24);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(25);

            a.Index("idx_flow_event_wait_status_next", "status");
            a.Index("idx_flow_event_wait_instance", "instance_id");
            // 到期扫描 + 过期租约回收按 (status, lock_until) 过滤，单列 status 选择性不足
            a.Index("idx_flow_event_wait_status_lock", "status,lock_until");
        });

        // 流程令牌：一个节点一条令牌，分裂派生分支令牌、汇聚点等待令牌按 join_group 归组；
        // (instance_id, join_group, branch_key) 唯一索引由 UniqueIndexInstaller 安装
        EntityMappings.Map<FlowToken>(fsql, "flow_token", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.InstanceId).Name("instance_id").IsNullable(false).Position(2);
            a.Property(p => p.NodeCode).Name("node_code").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.NodeType).Name("node_type").IsNullable(false).Position(4);
            a.Property(p => p.NodeKind).Name("node_kind").IsNullable(false).StringLength(32).Position(5);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(20).Position(6);
            a.Property(p => p.ParentTokenId).Name("parent_token_id").IsNullable(true).Position(7);
            a.Property(p => p.BranchKey).Name("branch_key").IsNullable(true).StringLength(255).Position(8);
            a.Property(p => p.JoinGroup).Name("join_group").IsNullable(true).StringLength(100).Position(9);
            a.Property(p => p.JoinExpect).Name("join_expect").IsNullable(false).Position(10);
            a.Property(p => p.JoinArrived).Name("join_arrived").IsNullable(false).Position(11);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(16);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(17);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(18);

            a.Index("idx_flow_token_instance_status", "instance_id,status");
            a.Index("idx_flow_token_instance_node", "instance_id,node_code");
        });

        EntityMappings.Map<FlowSkip>(fsql, "flow_skip", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DefinitionId).Name("definition_id").IsNullable(false).Position(2);
            a.Property(p => p.NowNodeCode).Name("now_node_code").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.NowNodeType).Name("now_node_type").IsNullable(true).Position(4);
            a.Property(p => p.NextNodeCode).Name("next_node_code").IsNullable(false).StringLength(100).Position(5);
            a.Property(p => p.NextNodeType).Name("next_node_type").IsNullable(true).Position(6);
            a.Property(p => p.SkipName).Name("skip_name").IsNullable(true).StringLength(100).Position(7);
            a.Property(p => p.SkipType).Name("skip_type").IsNullable(true).StringLength(40).Position(8);
            a.Property(p => p.SkipCondition).Name("skip_condition").IsNullable(true).StringLength(4000).Position(9);
            a.Property(p => p.Coordinate).Name("coordinate").IsNullable(true).StringLength(100).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(16);

            a.Index("idx_flow_skip_definition", "definition_id");
        });

        EntityMappings.Map<FlowInstance>(fsql, "flow_instance", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DefinitionId).Name("definition_id").IsNullable(false).Position(2);
            a.Property(p => p.DefinitionVersion).Name("definition_version").IsNullable(true).StringLength(20).Position(3);
            a.Property(p => p.BusinessId).Name("business_id").IsNullable(false).StringLength(64).Position(4);
            a.Property(p => p.BusinessCode).Name("business_code").IsNullable(true).StringLength(255).Position(5);
            a.Property(p => p.BusinessTitle).Name("business_title").IsNullable(true).StringLength(1000).Position(6);
            a.Property(p => p.ActiveBusinessKey).Name("active_business_key").IsNullable(true).StringLength(64).Position(7);
            a.Property(p => p.NodeType).Name("node_type").IsNullable(false).Position(8);
            a.Property(p => p.NodeCode).Name("node_code").IsNullable(false).StringLength(100).Position(9);
            a.Property(p => p.NodeName).Name("node_name").IsNullable(true).StringLength(100).Position(10);
            a.Property(p => p.Variable).Name("variable").IsNullable(true).StringLength(-1).Position(11);
            a.Property(p => p.FlowStatus).Name("flow_status").IsNullable(false).StringLength(20).Position(12);
            a.Property(p => p.ActivityStatus).Name("activity_status").IsNullable(false).Position(13);
            a.Property(p => p.FormBinding).Name("form_binding").IsNullable(true).StringLength(500).Position(14);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(15);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(16);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(17);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(18);
            a.Property(p => p.Ext).Name("ext").IsNullable(true).StringLength(500).Position(19);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(20);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(21);
            a.Property(p => p.ParentInstanceId).Name("parent_instance_id").IsNullable(true).Position(22);
            a.Property(p => p.ParentTokenId).Name("parent_token_id").IsNullable(true).Position(23);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(24);

            a.Index("idx_flow_instance_definition", "definition_id");
            a.Index("idx_flow_instance_business", "business_id");
            a.Index("idx_flow_instance_parent", "parent_instance_id");
            // 发起中心「常用流程」按当前用户 + 90 天窗口聚合
            a.Index("idx_flow_instance_creator_time", "create_by,create_time");
        });

        EntityMappings.Map<FlowHisTask>(fsql, "flow_his_task", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DefinitionId).Name("definition_id").IsNullable(false).Position(2);
            a.Property(p => p.InstanceId).Name("instance_id").IsNullable(false).Position(3);
            a.Property(p => p.TaskId).Name("task_id").IsNullable(false).Position(4);
            a.Property(p => p.NodeCode).Name("node_code").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.NodeName).Name("node_name").IsNullable(true).StringLength(100).Position(6);
            a.Property(p => p.NodeType).Name("node_type").IsNullable(true).Position(7);
            a.Property(p => p.TargetNodeCode).Name("target_node_code").IsNullable(true).StringLength(200).Position(8);
            a.Property(p => p.TargetNodeName).Name("target_node_name").IsNullable(true).StringLength(200).Position(9);
            a.Property(p => p.Approver).Name("approver").IsNullable(true).StringLength(40).Position(10);
            a.Property(p => p.CooperateType).Name("cooperate_type").IsNullable(false).StringLength(20).Position(11);
            a.Property(p => p.Collaborator).Name("collaborator").IsNullable(true).StringLength(500).Position(12);
            a.Property(p => p.SkipType).Name("skip_type").IsNullable(false).StringLength(10).Position(13);
            a.Property(p => p.FlowStatus).Name("flow_status").IsNullable(false).StringLength(20).Position(14);
            a.Property(p => p.FormBinding).Name("form_binding").IsNullable(true).StringLength(500).Position(15);
            a.Property(p => p.Message).Name("message").IsNullable(true).StringLength(500).Position(16);
            a.Property(p => p.Variable).Name("variable").IsNullable(true).StringLength(-1).Position(17);
            a.Property(p => p.Ext).Name("ext").IsNullable(true).StringLength(-1).Position(18);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(21);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(22);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(23);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(24);
            a.Property(p => p.ApproverSnapshot).Name("approver_snapshot").IsNullable(true).StringLength(-1).Position(25);

            a.Index("idx_flow_his_task_instance", "instance_id");
        });

        EntityMappings.Map<FlowTask>(fsql, "flow_task", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DefinitionId).Name("definition_id").IsNullable(false).Position(2);
            a.Property(p => p.InstanceId).Name("instance_id").IsNullable(false).Position(3);
            a.Property(p => p.NodeCode).Name("node_code").IsNullable(false).StringLength(100).Position(4);
            a.Property(p => p.NodeName).Name("node_name").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.NodeType).Name("node_type").IsNullable(false).Position(6);
            a.Property(p => p.FlowStatus).Name("flow_status").IsNullable(false).StringLength(20).Position(7);
            a.Property(p => p.FormBinding).Name("form_binding").IsNullable(true).StringLength(500).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.PendingHandlers).Name("pending_handlers").IsNullable(true).StringLength(500).Position(15);
            a.Property(p => p.ApproverSnapshot).Name("approver_snapshot").IsNullable(true).StringLength(-1).Position(16);
            a.Property(p => p.ClaimedBy).Name("claimed_by").IsNullable(true).Position(17);
            a.Property(p => p.TokenId).Name("token_id").IsNullable(true).Position(18);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(19);

            a.Index("idx_flow_task_instance", "instance_id");
            // 按 (instance_id, node_code) 定位节点待办（事件唤醒、汇聚判定）
            a.Index("idx_flow_task_instance_node", "instance_id,node_code");
        });

        MapFlowTaskWriteReceipt(fsql);

        EntityMappings.Map<FlowTaskUser>(fsql, "flow_task_user", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Type).Name("type").IsNullable(false).StringLength(16).Position(2);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(3);
            a.Property(p => p.TaskId).Name("task_id").IsNullable(false).Position(4);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(5);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(6);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(7);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(8);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);

            a.Index("idx_flow_task_user_user", "user_id");
            a.Index("idx_flow_task_user_task", "task_id");
        });

        // 抄送接收人（不再复用任务人表）：已读状态与列表口径的唯一真源
        EntityMappings.Map<FlowCc>(fsql, "flow_cc", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.InstanceId).Name("instance_id").IsNullable(false).Position(2);
            a.Property(p => p.HisTaskId).Name("his_task_id").IsNullable(false).Position(3);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(4);
            a.Property(p => p.ReadStatus).Name("read_status").IsNullable(false).StringLength(16).Position(5);
            a.Property(p => p.ReadAt).Name("read_at").IsNullable(true).Position(6);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(11);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(12);

            a.Index("idx_flow_cc_user", "user_id,read_status");
            a.Index("idx_flow_cc_instance", "instance_id");
        });

        // 单据投影：只服务按表单查询/导出（状态 join 实例派生；历史复用 flow_his_task.variable）
        EntityMappings.Map<FlowFormData>(fsql, "flow_form_data", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.FormId).Name("form_id").IsNullable(false).Position(2);
            a.Property(p => p.FormVersionId).Name("form_version_id").IsNullable(false).Position(3);
            a.Property(p => p.DefinitionId).Name("definition_id").IsNullable(false).Position(4);
            a.Property(p => p.InstanceId).Name("instance_id").IsNullable(false).Position(5);
            a.Property(p => p.BusinessId).Name("business_id").IsNullable(false).StringLength(64).Position(6);
            a.Property(p => p.BusinessTitle).Name("business_title").IsNullable(true).StringLength(1000).Position(7);
            a.Property(p => p.Data).Name("data").IsNullable(true).StringLength(-1).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(14);

            a.Index("idx_flow_form_data_form_time", "form_id,create_time");
            a.Index("idx_flow_form_data_creator", "create_by,create_time");
            // 一个实例至多一张单据：唯一索引由 Infrastructure/Install/UniqueIndexInstaller 安装
            // （FreeSql FluentApi 不支持唯一索引声明）
        });

        EntityMappings.Map<TestLeave>(fsql, "test_leave", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ApplyCode).Name("apply_code").IsNullable(false).StringLength(50).Position(2);
            a.Property(p => p.LeaveType).Name("leave_type").IsNullable(false).StringLength(255).Position(3);
            a.Property(p => p.StartDate).Name("start_date").IsNullable(false).Position(4);
            a.Property(p => p.EndDate).Name("end_date").IsNullable(false).Position(5);
            a.Property(p => p.LeaveDays).Name("leave_days").IsNullable(false).Position(6);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(255).Position(7);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(255).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);

            a.Index("idx_test_leave_status", "status");
        });

        // 触发器：code 唯一（含 del_flag 的复合唯一索引由 UniqueIndexInstaller 安装）；
        // TIMER 扫描按 (source_type, enabled, next_fire_at) 过滤，EVENT 匹配按 (source_type, event_key) 过滤
        EntityMappings.Map<FlowTrigger>(fsql, "flow_trigger", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Code).Name("code").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.SourceType).Name("source_type").IsNullable(false).StringLength(20).Position(4);
            a.Property(p => p.EventKey).Name("event_key").IsNullable(true).StringLength(200).Position(5);
            a.Property(p => p.Filter).Name("filter").IsNullable(true).StringLength(-1).Position(6);
            a.Property(p => p.DefinitionId).Name("definition_id").IsNullable(false).Position(7);
            a.Property(p => p.VersionPolicy).Name("version_policy").IsNullable(false).StringLength(10).Position(8);
            a.Property(p => p.DefinitionVersion).Name("definition_version").IsNullable(true).StringLength(20).Position(9);
            a.Property(p => p.InputMapping).Name("input_mapping").IsNullable(true).StringLength(-1).Position(10);
            a.Property(p => p.DedupeKey).Name("dedupe_key").IsNullable(true).StringLength(200).Position(11);
            a.Property(p => p.WebhookSecret).Name("webhook_secret").IsNullable(true).StringLength(1000).Position(12);
            a.Property(p => p.TimerCron).Name("timer_cron").IsNullable(true).StringLength(100).Position(13);
            a.Property(p => p.TimerTimezone).Name("timer_timezone").IsNullable(true).StringLength(64).Position(14);
            a.Property(p => p.NextFireAt).Name("next_fire_at").IsNullable(true).Position(15);
            a.Property(p => p.Enabled).Name("enabled").IsNullable(false).Position(16);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(255).Position(17);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(18);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(19);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(20);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(21);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(22);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(23);

            a.Index("idx_flow_trigger_source_event", "source_type,event_key");
            a.Index("idx_flow_trigger_timer", "source_type,enabled,next_fire_at");
            // code 唯一索引由 UniqueIndexInstaller 安装（FreeSql FluentApi 不支持唯一索引声明）
        });

        // 触发器执行记录：追加型轨迹，不继承审计基类；90 天保留由清理作业负责
        EntityMappings.Map<FlowTriggerRecord>(fsql, "flow_trigger_record", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.TriggerId).Name("trigger_id").IsNullable(false).Position(2);
            a.Property(p => p.SourceType).Name("source_type").IsNullable(false).StringLength(20).Position(3);
            a.Property(p => p.DedupeKey).Name("dedupe_key").IsNullable(false).StringLength(200).Position(4);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(20).Position(5);
            a.Property(p => p.Payload).Name("payload").IsNullable(true).StringLength(-1).Position(6);
            a.Property(p => p.InstanceId).Name("instance_id").IsNullable(true).Position(7);
            a.Property(p => p.Error).Name("error").IsNullable(true).StringLength(2000).Position(8);
            a.Property(p => p.RetryCount).Name("retry_count").IsNullable(false).Position(9);
            a.Property(p => p.NextRetryAt).Name("next_retry_at").IsNullable(true).Position(10);
            a.Property(p => p.Context).Name("context").IsNullable(true).StringLength(-1).Position(11);
            a.Property(p => p.LockOwner).Name("lock_owner").IsNullable(true).StringLength(200).Position(12);
            a.Property(p => p.LockUntil).Name("lock_until").IsNullable(true).Position(13);
            a.Property(p => p.LastAttemptAt).Name("last_attempt_at").IsNullable(true).Position(14);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(false).Position(15);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(false).Position(16);

            a.Index("idx_flow_trigger_record_trigger_time", "trigger_id,create_time");
            a.Index("idx_flow_trigger_record_retry", "status,next_retry_at,lock_until");
            // (trigger_id, dedupe_key) 唯一索引由 UniqueIndexInstaller 安装
        });

        // EVENT 持久化投递：观察通知先落快照再执行，原发件箱清理后仍可独立恢复
        EntityMappings.Map<FlowTriggerDelivery>(fsql, "flow_trigger_delivery", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.OutboxId).Name("outbox_id").IsNullable(false).Position(2);
            a.Property(p => p.TriggerId).Name("trigger_id").IsNullable(false).Position(3);
            a.Property(p => p.EventName).Name("event_name").IsNullable(false).StringLength(200).Position(4);
            a.Property(p => p.EventType).Name("event_type").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.Payload).Name("payload").IsNullable(false).StringLength(-1).Position(6);
            a.Property(p => p.OccurredAt).Name("occurred_at").IsNullable(false).Position(7);
            a.Property(p => p.DedupeKey).Name("dedupe_key").IsNullable(false).StringLength(200).Position(8);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(20).Position(9);
            a.Property(p => p.RecordId).Name("record_id").IsNullable(true).Position(10);
            a.Property(p => p.RetryCount).Name("retry_count").IsNullable(false).Position(11);
            a.Property(p => p.NextRetryAt).Name("next_retry_at").IsNullable(true).Position(12);
            a.Property(p => p.LockOwner).Name("lock_owner").IsNullable(true).StringLength(200).Position(13);
            a.Property(p => p.LockUntil).Name("lock_until").IsNullable(true).Position(14);
            a.Property(p => p.LastError).Name("last_error").IsNullable(true).StringLength(2000).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(false).Position(16);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(false).Position(17);

            a.Index("idx_flow_trigger_delivery_due", "status,next_retry_at,lock_until");
            a.Index("idx_flow_trigger_delivery_trigger", "trigger_id");
            // (outbox_id, trigger_id) 唯一索引由 UniqueIndexInstaller 安装
        });

        // 连接器：出站 HTTP 调用的受控配置；code 唯一索引由 UniqueIndexInstaller 安装
        EntityMappings.Map<FlowConnector>(fsql, "flow_connector", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Code).Name("code").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.BaseUrl).Name("base_url").IsNullable(false).StringLength(500).Position(4);
            a.Property(p => p.Method).Name("method").IsNullable(false).StringLength(10).Position(5);
            a.Property(p => p.Headers).Name("headers").IsNullable(true).StringLength(-1).Position(6);
            a.Property(p => p.TimeoutMs).Name("timeout_ms").IsNullable(false).Position(7);
            a.Property(p => p.RetryCount).Name("retry_count").IsNullable(false).Position(8);
            a.Property(p => p.CredentialType).Name("credential_type").IsNullable(false).StringLength(20).Position(9);
            a.Property(p => p.CredentialSecret).Name("credential_secret").IsNullable(true).StringLength(1000).Position(10);
            a.Property(p => p.Signature).Name("signature").IsNullable(true).StringLength(-1).Position(11);
            a.Property(p => p.Enabled).Name("enabled").IsNullable(false).Position(12);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(255).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(16);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(17);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(18);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(19);
        });

        // 打印模板：绑定表单版本，模板文件在 sys_oss；字段映射 JSON 保存占位符 → 数据路径
        EntityMappings.Map<FlowPrintTemplate>(fsql, "flow_print_template", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(100).Position(2);
            a.Property(p => p.FormId).Name("form_id").IsNullable(false).Position(3);
            a.Property(p => p.FormVersionId).Name("form_version_id").IsNullable(false).Position(4);
            a.Property(p => p.Engine).Name("engine").IsNullable(false).StringLength(10).Position(5);
            a.Property(p => p.TemplateOssId).Name("template_oss_id").IsNullable(false).Position(6);
            a.Property(p => p.FieldMapping).Name("field_mapping").IsNullable(false).StringLength(-1).Position(7);
            a.Property(p => p.Enabled).Name("enabled").IsNullable(false).Position(8);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(255).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);

            a.Index("idx_flow_print_template_form", "form_id,form_version_id");
        });

        // 委托写入互斥表：每个委托人一行，事务内先 Upsert 再排他读取。
        EntityMappings.Map<FlowDelegateLock>(fsql, "flow_delegate_lock", [], a =>
        {
            a.Property(p => p.DelegatorId).Name("delegator_id").IsPrimary(true).IsNullable(false).Position(1);
        });

        // 委托代理：有效期内按范围把委托人的待办转给代理人
        EntityMappings.Map<FlowDelegation>(fsql, "flow_delegate", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DelegatorId).Name("delegator_id").IsNullable(false).Position(2);
            a.Property(p => p.DelegateId).Name("delegate_id").IsNullable(false).Position(3);
            a.Property(p => p.ScopeType).Name("scope_type").IsNullable(false).StringLength(16).Position(4);
            a.Property(p => p.ScopeId).Name("scope_id").IsNullable(true).Position(5);
            a.Property(p => p.StartAt).Name("start_at").IsNullable(false).Position(6);
            a.Property(p => p.EndAt).Name("end_at").IsNullable(false).Position(7);
            a.Property(p => p.Enabled).Name("enabled").IsNullable(false).Position(8);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(200).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);

            a.Index("idx_flow_delegate_delegator", "delegator_id,start_at,end_at");
            a.Index("idx_flow_delegate_delegate", "delegate_id");
        });
    }
}
