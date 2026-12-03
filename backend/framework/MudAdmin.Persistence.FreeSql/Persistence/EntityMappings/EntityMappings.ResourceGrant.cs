using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>统一资源授权表（sys_resource_grant）映射：共享内核表，物理删除、无 del_flag。</summary>
public sealed class ResourceGrantEntityMappings : FreeSqlEntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        Map<ResourceGrant>(fsql, "sys_resource_grant", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ResourceType).Name("resource_type").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.ResourceId).Name("resource_id").IsNullable(false).Position(3);
            a.Property(p => p.SubjectType).Name("subject_type").IsNullable(false).Position(4);
            a.Property(p => p.SubjectId).Name("subject_id").IsNullable(false).Position(5);
            a.Property(p => p.Actions).Name("actions").IsNullable(false).Position(6);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);

            a.Index("uk_resource_grant_subject", "resource_type,resource_id,subject_type,subject_id", true);
            a.Index("idx_resource_grant_subject", "resource_type,subject_type,subject_id");
        });
    }
}
