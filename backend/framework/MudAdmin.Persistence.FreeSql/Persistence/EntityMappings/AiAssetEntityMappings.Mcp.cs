using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

public sealed partial class AiAssetEntityMappings
{
    private static void ConfigureMcpAssets(IFreeSql fsql)
    {
        Map<SysAiMcpServer>(fsql, "sys_ai_mcp_server", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(SysAiMcpServer.MaxNameLength).Position(2);
            a.Property(p => p.Endpoint).Name("endpoint").IsNullable(false).StringLength(SysAiMcpServer.MaxEndpointLength).Position(3);
            // 加密后的请求头 JSON 是大文本：用 LOB（StringLength(-1) → MySQL longtext 等），
            // 避免 utf8mb4 下 varchar(16000) 单列即占 64000 字节、连同其它宽列触发
            // MySQL “Row size too large … 65535” 建表失败（LOB 不计入行大小上限）。
            a.Property(p => p.HeadersJson).Name("headers_json").IsNullable(true)
                .StringLength(-1).Position(4);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(-1).Position(5);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(6);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(12);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(13);
            a.Property(p => p.TransportType).Name("transport_type").IsNullable(false)
                .StringLength(SysAiMcpServer.MaxTransportTypeLength).Position(14);
            a.Property(p => p.Command).Name("command").IsNullable(true)
                .StringLength(SysAiMcpServer.MaxCommandLength).Position(15);
            // 启动参数 / 环境变量同为 JSON 大文本，统一走 LOB（明文长度仍由领域层 MaxArgumentsJsonLength /
            // MaxEnvironmentJsonLength 校验），彻底规避 MySQL 单行 65535 字节限制。
            a.Property(p => p.ArgumentsJson).Name("arguments_json").IsNullable(true)
                .StringLength(-1).Position(16);
            a.Property(p => p.EnvironmentJson).Name("environment_json").IsNullable(true)
                .StringLength(-1).Position(17);
            // 启用工具 JSON 数组：明文但可能到 8000 字符，统一走 LOB 规避 MySQL 单行上限
            a.Property(p => p.EnabledToolsJson).Name("enabled_tools_json").IsNullable(true)
                .StringLength(-1).Position(18);
            a.Index("uk_sys_ai_mcp_server_name", "name", true);
            a.Index("idx_sys_ai_mcp_server_status", "status");
        });

        Map<SysAiAgentMcpRef>(fsql, "sys_ai_agent_mcp_ref", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsNullable(false).Position(2);
            a.Property(p => p.McpServerId).Name("mcp_server_id").IsNullable(false).Position(3);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(4);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(5);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(6);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(7);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(8);
            a.Index("uk_sys_ai_agent_mcp_ref_version_server", "agent_version_id,mcp_server_id", true);
            a.Index("idx_sys_ai_agent_mcp_ref_server", "mcp_server_id");
        });
    }
}
