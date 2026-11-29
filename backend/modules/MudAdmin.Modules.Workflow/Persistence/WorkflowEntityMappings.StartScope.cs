using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

public sealed partial class WorkflowEntityMappings
{
    private static void ConfigureStartScopeMappings(IFreeSql fsql)
    {
        EntityMappings.Map<FlowStartScope>(fsql, "flow_start_scope", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.TargetType).Name("target_type").IsNullable(false).Position(2);
            a.Property(p => p.TargetId).Name("target_id").IsNullable(false).Position(3);
            a.Property(p => p.SubjectType).Name("subject_type").IsNullable(false).Position(4);
            a.Property(p => p.SubjectId).Name("subject_id").IsNullable(false).Position(5);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(6);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(7);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(8);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(9);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(10);

            a.Index("idx_flow_start_scope_subject", "subject_type, subject_id");
        });

        EntityMappings.Map<FlowStartScopeLock>(fsql, "flow_start_scope_lock", [], a =>
        {
            a.Property(p => p.TargetType).Name("target_type").IsPrimary(true).IsNullable(false).Position(1);
            a.Property(p => p.TargetId).Name("target_id").IsPrimary(true).IsNullable(false).Position(2);
        });
    }
}
