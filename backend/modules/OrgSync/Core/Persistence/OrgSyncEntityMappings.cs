using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.OrgSync.Domain;

namespace MudAdmin.Modules.OrgSync.Persistence;

/// <summary>组织同步模块实体映射贡献者（org_sync_source / binding / run / item_log）。</summary>
public sealed class OrgSyncEntityMappings : IEntityMappingContributor
{
    public void Configure(IEntityMappingContext mappings)
    {
        MapSource(mappings);
        MapBinding(mappings);
        MapRun(mappings);
        MapItemLog(mappings);
    }

    private static void MapSource(IEntityMappingContext mappings)
    {
        // IsEnabled 为 Enabled 标记的计算属性，必须显式忽略，否则 FreeSql 会当成列
        mappings.Map<OrgSyncSource>("org_sync_source", ["DomainEvents", "IsEnabled"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Source).Name("source").IsNullable(false)
                .StringLength(OrgSyncSource.MaxSourceLength).Position(2);
            a.Property(p => p.KeyName).Name("key_name").IsNullable(false)
                .StringLength(OrgSyncSource.MaxKeyNameLength).Position(3);
            a.Property(p => p.DisplayName).Name("display_name").IsNullable(false)
                .StringLength(OrgSyncSource.MaxDisplayNameLength).Position(4);
            a.Property(p => p.AppId).Name("app_id").IsNullable(false)
                .StringLength(OrgSyncSource.MaxCredentialLength).Position(5);
            a.Property(p => p.AppSecret).Name("app_secret").IsNullable(false)
                .StringLength(OrgSyncSource.MaxCredentialLength).Position(6);
            a.Property(p => p.Enabled).Name("enabled").IsNullable(false).StringLength(1).Position(7);
            a.Property(p => p.SyncDepts).Name("sync_depts").IsNullable(false).Position(8);
            a.Property(p => p.SyncUsers).Name("sync_users").IsNullable(false).Position(9);
            a.Property(p => p.ScopeConfig).Name("scope_config").IsNullable(true)
                .StringLength(OrgSyncSource.MaxScopeConfigLength).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(16);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(17);

            a.Index("uk_org_sync_source_source", "source", isUnique: true);
        });
    }

    private static void MapBinding(IEntityMappingContext mappings)
    {
        // IsBound 由 bind_status 推导，计算属性必须显式忽略
        mappings.Map<OrgSyncBinding>("org_sync_binding", ["DomainEvents", "IsBound"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Source).Name("source").IsNullable(false)
                .StringLength(OrgSyncBinding.MaxSourceLength).Position(2);
            a.Property(p => p.ExternalType).Name("external_type").IsNullable(false)
                .StringLength(OrgSyncBinding.MaxExternalTypeLength).Position(3);
            a.Property(p => p.ExternalId).Name("external_id").IsNullable(false)
                .StringLength(OrgSyncBinding.MaxExternalIdLength).Position(4);
            a.Property(p => p.UnionId).Name("union_id").IsNullable(true)
                .StringLength(OrgSyncBinding.MaxUnionIdLength).Position(5);
            a.Property(p => p.LocalId).Name("local_id").IsNullable(false).Position(6);
            a.Property(p => p.BindStatus).Name("bind_status").IsNullable(false).StringLength(1).Position(7);
            a.Property(p => p.LastSyncTime).Name("last_sync_time").IsNullable(true).Position(8);
            a.Property(p => p.Fingerprint).Name("fingerprint").IsNullable(true)
                .StringLength(OrgSyncBinding.MaxFingerprintLength).Position(9);
            a.Property(p => p.MissCount).Name("miss_count").IsNullable(false).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);

            a.Index("uk_org_sync_binding_source_type_ext", "source,external_type,external_id", isUnique: true);
            a.Index("idx_org_sync_binding_union_id", "source,union_id");
            a.Index("idx_org_sync_binding_local_id", "local_id");
        });
    }

    private static void MapRun(IEntityMappingContext mappings)
    {
        mappings.Map<OrgSyncRun>("org_sync_run", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.SourceId).Name("source_id").IsNullable(false).Position(2);
            a.Property(p => p.TriggerType).Name("trigger_type").IsNullable(false)
                .StringLength(OrgSyncRun.MaxTriggerTypeLength).Position(3);
            a.Property(p => p.DryRun).Name("dry_run").IsNullable(false).Position(4);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(5);
            a.Property(p => p.StartedAt).Name("started_at").IsNullable(true).Position(6);
            a.Property(p => p.FinishedAt).Name("finished_at").IsNullable(true).Position(7);
            a.Property(p => p.TotalCountsJson).Name("total_counts_json").IsNullable(true)
                .StringLength(OrgSyncRun.MaxCountsLength).Position(8);
            a.Property(p => p.ResultCountsJson).Name("result_counts_json").IsNullable(true)
                .StringLength(OrgSyncRun.MaxCountsLength).Position(9);
            a.Property(p => p.ErrorMessage).Name("error_message").IsNullable(true)
                .StringLength(OrgSyncRun.MaxErrorMessageLength).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);

            a.Index("idx_org_sync_run_source_id", "source_id,create_time");
        });
    }

    private static void MapItemLog(IEntityMappingContext mappings)
    {
        mappings.Map<OrgSyncItemLog>("org_sync_item_log", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RunId).Name("run_id").IsNullable(false).Position(2);
            a.Property(p => p.Phase).Name("phase").IsNullable(false)
                .StringLength(OrgSyncItemLog.MaxPhaseLength).Position(3);
            a.Property(p => p.Action).Name("action").IsNullable(false)
                .StringLength(OrgSyncItemLog.MaxActionLength).Position(4);
            a.Property(p => p.ObjectKey).Name("object_key").IsNullable(false)
                .StringLength(OrgSyncItemLog.MaxObjectKeyLength).Position(5);
            a.Property(p => p.SubjectId).Name("subject_id").IsNullable(true).Position(6);
            a.Property(p => p.SubjectName).Name("subject_name").IsNullable(true)
                .StringLength(OrgSyncItemLog.MaxSubjectNameLength).Position(7);
            a.Property(p => p.Message).Name("message").IsNullable(false)
                .StringLength(OrgSyncItemLog.MaxMessageLength).Position(8);
            a.Property(p => p.Result).Name("result").IsNullable(false)
                .StringLength(OrgSyncItemLog.MaxResultLength).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);

            a.Index("idx_org_sync_item_log_run_id", "run_id,create_time");
        });
    }
}
