using System.Text.RegularExpressions;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 参与人守卫的 SQL 形状回归：FreeSql 用 lambda 参数名作为子查询表别名，
/// 参数名一旦落在数据库保留字上（user/read/row 等），别名不带引号，
/// PostgreSQL 会直接抛 42601 语法错误（线上 /workflow/task/pageByTaskWait 即此因）。
/// </summary>
public sealed class WorkflowParticipantGuardSqlTests
{
    /// <summary>各受支持方言的保留字里最容易被子查询参数名撞上的几个</summary>
    private static readonly Regex ReservedAlias = new(
        @"FROM\s+""[^""]*""\s+(?:user|read|row|order|group|desc|asc|limit|offset|index|key|value|option|session|level|size|mode|number|comment|access|current|check|default)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser? LoginUser { get; set; } = new() { UserId = 7 };
    }

    private static IFreeSql BuildPostgreSql()
    {
        var fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.PostgreSQL,
                "Host=127.0.0.1;Port=5432;Database=unused;Username=unused;Password=unused")
            .UseAutoSyncStructure(false)
            .Build();
        new WorkflowEntityMappings().Apply(fsql);
        return fsql;
    }

    [Fact]
    public void 参与人条件_PostgreSQL方言的别名不使用保留字()
    {
        using var fsql = BuildPostgreSql();

        var sql = WorkflowParticipantGuard
            .ApplyParticipant(fsql.Select<FlowInstance>(), fsql, new FakeCurrentUser())
            .ToSql();

        // 守住前提：守卫确实把办理人子查询下推了，而不是被 IsAdmin/未登录短路
        Assert.Contains("flow_task_user", sql);
        Assert.Contains("flow_his_task", sql);
        Assert.Contains("flow_cc", sql);
        Assert.DoesNotMatch(ReservedAlias, sql);
    }
}
