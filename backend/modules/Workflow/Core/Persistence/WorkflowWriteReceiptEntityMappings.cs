using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

public sealed partial class WorkflowEntityMappings
{
    private static void MapWriteReceipts(IEntityMappingContext mappings)
    {
        MapFlowTaskWriteReceipt(mappings);
        MapFlowStartWriteReceipt(mappings);
    }

    private static void MapFlowTaskWriteReceipt(IEntityMappingContext mappings)
    {
        mappings.Map<FlowTaskWriteReceipt>("flow_task_write_receipt", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(2);
            a.Property(p => p.IdempotencyKey).Name("idempotency_key").IsNullable(false).StringLength(128).Position(3);
            a.Property(p => p.RequestFingerprint).Name("request_fingerprint").IsNullable(false).StringLength(64).Position(4);
            a.Property(p => p.TaskId).Name("task_id").IsNullable(false).Position(5);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(20).Position(6);
            a.Property(p => p.ResultType).Name("result_type").IsNullable(true).StringLength(16).Position(7);
            a.Property(p => p.ResultJson).Name("result_json").IsNullable(true).StringLength(-1).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);

            a.Index("idx_flow_task_write_receipt_user_time", "user_id,create_time");
            // (user_id, idempotency_key) 唯一索引由 UniqueIndexInstaller 安装，缺失时拒绝启动
        });
    }

    private static void MapFlowStartWriteReceipt(IEntityMappingContext mappings)
    {
        mappings.Map<FlowStartWriteReceipt>("flow_start_write_receipt", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(2);
            a.Property(p => p.IdempotencyKey).Name("idempotency_key").IsNullable(false).StringLength(128).Position(3);
            a.Property(p => p.RequestFingerprint).Name("request_fingerprint").IsNullable(false).StringLength(64).Position(4);
            a.Property(p => p.Operation).Name("operation").IsNullable(false).StringLength(32).Position(5);
            a.Property(p => p.ScopeKey).Name("scope_key").IsNullable(false).StringLength(128).Position(6);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(20).Position(7);
            a.Property(p => p.ResultType).Name("result_type").IsNullable(true).StringLength(16).Position(8);
            a.Property(p => p.ResultJson).Name("result_json").IsNullable(true).StringLength(-1).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);

            a.Index("idx_flow_start_write_receipt_user_time", "user_id,create_time");
            // (user_id, idempotency_key) 唯一索引由 UniqueIndexInstaller 安装，缺失时拒绝启动
        });
    }
}