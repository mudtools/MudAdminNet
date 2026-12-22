using System.Globalization;
using System.Net.Http.Headers;

using FreeSql;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.IntegrationTests.Testing;

/// <summary>
/// 工作流端到端宿主：真实组合根（Program.cs）+ **SQLite 临时库**（CodeFirst 自动建表）+ **本机 Redis**
/// （会话/防重/锁走真实 Redis 端口，不替身）。仅摘除后台轮询类 HostedService，
/// 避免测试依赖 MySQL/RabbitMQ/Quartz 存储。
/// </summary>
public sealed class WorkflowE2EHostFactory : WebApplicationFactory<Program>
{
    /// <summary>客户端标识（仅做请求头与 token claim 的一致性校验，不要求已登记）</summary>
    public const string ClientId = "e5cd7e4891bf95d1d19206ce24a7b32e";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_e2e_{Guid.NewGuid():N}.db");

    /// <summary>SQLite 库文件路径（诊断用）</summary>
    public string DatabasePath => _dbPath;

    private readonly Lock _schemaGate = new();
    private bool _schemaReady;

    /// <summary>
    /// 绕过请求事务环境的原始 FreeSql（种子/断言用）。
    /// 首次访问时一次性建表：SQLite 单写者，若交给 FreeSql 的 AutoSyncStructure 在请求事务里
    /// 按需建表，会与业务写事务争锁（实测 database is locked）。
    /// </summary>
    public IFreeSql Raw
    {
        get
        {
            var raw = Services.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
            EnsureSchema(raw);
            return raw;
        }
    }

    private void EnsureSchema(IFreeSql raw)
    {
        if (_schemaReady)
        {
            return;
        }

        lock (_schemaGate)
        {
            if (_schemaReady)
            {
                return;
            }

            raw.CodeFirst.SyncStructure(FreeSqlEntityMappings.ConfiguredTypes.ToArray());
            SeedClient(raw);
            SeedLeaveBillCodeRule(raw);
            _schemaReady = true;
        }
    }

    /// <summary>
    /// 登录客户端策略校验（ClientIdCheckMiddleware）要求 sys_client 存在登记行，
    /// 否则所有带 token 的请求都会以“客户端不存在或已停用”被拒。端到端库为空白库，需显式补登。
    /// </summary>
    private static void SeedClient(IFreeSql raw)
    {
        if (raw.Select<SysClient>().Where(client => client.ClientId == ClientId).Any())
        {
            return;
        }

        raw.Insert(new SysClient
        {
            Id = 990_000_000_001L,
            ClientId = ClientId,
            ClientKey = ClientId,
            ClientSecret = "e2e-secret",
            GrantType = "password",
            DeviceType = "pc",
            AccessPath = SysClient.AccessPathAll,
            Status = SystemConstants.Normal,
            Domain = SysMenuDomains.Admin,
            DelFlag = "0",
            CreateBy = SystemConstants.SuperAdminUserId,
            CreateTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        }).ExecuteAffrows();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // 数据库：SQLite 临时文件 + 自动建表（表结构以显式实体映射为准）
        builder.UseSetting("FreeSql:Provider", "sqlite");
        builder.UseSetting("FreeSql:ConnectionString", $"Data Source={_dbPath}");
        // 关闭运行期按需建表：表由 Raw 首次访问时一次性同步（见 EnsureSchema），避免请求事务内 DDL 抢锁
        builder.UseSetting("FreeSql:AutoSyncStructure", "false");
        // 字段加密 AOP 关闭：端到端用例不校验密文往返，避免额外密钥配置
        builder.UseSetting("Encryption:Enabled", "false");
        // 缓存：本机真实 Redis（会话/防重/幂等不做替身）。
        // 仓库 appsettings 按"首次安装向导写入"策略不预置连接串，这里必须显式给，
        // 否则连接串为空会在首个请求时抛"尚未配置缓存连接"（与 TranslationSqliteTests 同口径）。
        builder.UseSetting("Redis:Configuration",
            Environment.GetEnvironmentVariable("MUDADMIN_TEST_REDIS")
            ?? "127.0.0.1:6379,password=letmein,defaultDatabase=0");
        builder.UseSetting("Redis:Database", "0");
        // 后台轮询/推送/调度/安装状态初始化一律关闭，只保留请求管道
        builder.UseSetting("Outbox:RelayEnabled", "false");
        builder.UseSetting("Mqtt:Enabled", "false");
        builder.UseSetting("Message:Enabled", "false");
        builder.UseSetting("Seeds:AutoSync", "false");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPubSubBus>();
            services.AddSingleton<IPubSubBus, NoopPubSubBus>();

            // 逐个摘除后台服务（不能 RemoveAll<IHostedService>：TestServer 本身也以 IHostedService 注册）
            var backgroundTypes = new HashSet<string>(StringComparer.Ordinal)
            {
                "DomainEventOutboxRelay",
                "MqttConnection",
                "SseSessionManager",
                "InstallStateInitializer",
                "ModuleSeedSyncHostedService",
                "JobSchedulerBootstrap",
                "QuartzHostedService",
                "SchedulingInstanceHeartbeat",
                "BroadcastSubscriptionService",
                "RabbitMqBroadcastRouter",
            };
            foreach (var descriptor in services
                         .Where(d => d.ServiceType == typeof(IHostedService))
                         .Where(d => d.ImplementationType is { } type && backgroundTypes.Contains(type.Name))
                         .ToList())
            {
                services.Remove(descriptor);
            }
        });
    }

    /// <summary>为指定登录用户签发 access token 并写入真实 Redis 会话（与登录端点同链路）</summary>
    public async Task<HttpClient> CreateClientForAsync(LoginUser user)
    {
        _ = Raw; // 首个请求前完成建表，避免请求内触发 DDL
        using var scope = Services.CreateScope();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var token = await tokenService.CreateAccessTokenAsync(user, ClientId, 3600);
        user.Token = token;
        await tokenService.SaveSessionAsync(token, user, TimeSpan.FromHours(1));

        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add(TokenConstants.ClientId, ClientId);
        return client;
    }

    /// <summary>按权限码构造登录用户（超管判定见 <see cref="LoginUser.IsSuperAdmin"/>）</summary>
    public static LoginUser NewUser(long userId, long deptId, params string[] permissions)
    {
        var user = new LoginUser
        {
            UserId = userId,
            DeptId = deptId,
            UserType = "sys_user",
            Username = $"u{userId}",
            Nickname = $"用户{userId}",
            ClientKey = ClientId,
        };
        foreach (var permission in permissions)
        {
            user.MenuPermission.Add(permission);
        }

        return user;
    }

    private static void SeedLeaveBillCodeRule(IFreeSql raw)
    {
        const long ruleId = 880_001;
        const string ruleCode = "LEAVE_APPLY";
        if (raw.Select<SysBillRule>().Where(rule => rule.RuleCode == ruleCode).Count() > 0)
        {
            return;
        }

        var rule = SysBillRule.Create(ruleCode, "请假申请编号", "workflow",
        [
            new BillCodeSegment { Kind = "literal", Value = "LEAVE-" },
            new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "daily" }
        ], SystemConstants.Yes, null, SystemConstants.Normal, 0, "端到端测试种子");
        rule.Id = ruleId;
        rule.Version = 1;
        raw.Insert(rule).ExecuteAffrows();
        raw.Insert(new SysBillRuleSequence
        {
            Id = 880_002,
            RuleId = ruleId,
            CurrentValue = 0,
            CurrentPeriod = "20000101",
        }).ExecuteAffrows();
    }

    /// <summary>写入演示请假流程：start → apply(发起人) → review(审批人) → end</summary>
    public void SeedDemoLeaveDefinition(long definitionId, long approverId, string flowCode = "demo_leave",
        string? formPath = null)
    {
        var raw = Raw;
        raw.Insert(new FlowDefinition
        {
            Id = definitionId,
            FlowCode = flowCode,
            FlowName = "请假流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
        }).ExecuteAffrows();

        var nodeBase = definitionId * 100;
        raw.Insert(new List<FlowNode>
        {
            new() { Id = nodeBase + 1, DefinitionId = definitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                Id = nodeBase + 2, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply",
                NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0",
                FormBinding = formPath is null
                    ? null
                    : WorkflowFormBinding.Business(formPath).ToStorageJson()
            },
            new() { Id = nodeBase + 3, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "review", NodeName = "主管审批", PermissionFlag = approverId.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = nodeBase + 4, DefinitionId = definitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" },
        }).ExecuteAffrows();

        raw.Insert(new List<FlowSkip>
        {
            new() { Id = nodeBase + 11, DefinitionId = definitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = nodeBase + 12, DefinitionId = definitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "review", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = nodeBase + 13, DefinitionId = definitionId, NowNodeCode = "review", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
        }).ExecuteAffrows();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库被占用时忽略：不影响用例结论
        }
    }

    /// <summary>无副作用的发布/订阅总线替身（避免启动期连 Redis 订阅通道）</summary>
    private sealed class NoopPubSubBus : IPubSubBus
    {
        public Task PublishAsync(string channel, string payload, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
