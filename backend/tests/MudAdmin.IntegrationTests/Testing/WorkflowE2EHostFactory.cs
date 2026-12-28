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
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.IntegrationTests.Testing;

/// <summary>
/// 工作流端到端宿主：真实组合根（Program.cs）+ **SQLite 临时库**（CodeFirst 自动建表）+ **本机 Redis**
/// （会话/防重/锁走真实 Redis 端口，不替身）。仅摘除后台轮询类 HostedService，
/// 避免测试依赖 MySQL/RabbitMQ/Quartz 存储。
/// </summary>
public class WorkflowE2EHostFactory : WebApplicationFactory<Program>
{
    /// <summary>客户端标识（仅做请求头与 token claim 的一致性校验，不要求已登记）</summary>
    public const string ClientId = "e5cd7e4891bf95d1d19206ce24a7b32e";

    /// <summary>本进程专属的 Redis 逻辑库（1..14），避免并行测试进程间防重键互扰</summary>
    private static readonly int RedisTestDatabase =
        1 + (int)(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0) % 14);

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

            raw.CodeFirst.SyncStructure(raw.ConfiguredTypes().ToArray());
            SeedClient(raw);
            SeedUsers(raw);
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
        // 库号按进程随机取 1..14：同一套用例在多 TFM / 多进程并行时若共用 db0，
        // 防重键（用户+路径+请求体）会互相拦截，出现与业务无关的失败。
        builder.UseSetting("Redis:Configuration",
            Environment.GetEnvironmentVariable("MUDADMIN_TEST_REDIS")
            ?? $"127.0.0.1:6379,password=letmein,defaultDatabase={RedisTestDatabase}");
        builder.UseSetting("Redis:Database", RedisTestDatabase.ToString(CultureInfo.InvariantCulture));
        // 后台轮询/推送/调度/安装状态初始化一律关闭，只保留请求管道
        builder.UseSetting("Outbox:Relay:Mode", "Disabled");
        builder.UseSetting("Mqtt:Enabled", "false");
        builder.UseSetting("Message:Enabled", "false");
        builder.UseSetting("Seeds:AutoSync", "false");
        // 派生宿主（如 AI 知识库端到端）可在此叠加模块专属配置，无需复制基础设置
        ConfigureExtraSettings(builder);

        builder.ConfigureTestServices(services =>
        {
            // 派生宿主的服务替换（如脚本化模型客户端）在基础摘除之前完成
            ConfigureExtraTestServices(services);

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

    /// <summary>叠加模块专属应用配置；基类不实现，派生宿主重写。</summary>
    protected virtual void ConfigureExtraSettings(IWebHostBuilder builder)
    {
    }

    /// <summary>叠加模块专属服务替换；基类不实现，派生宿主重写。</summary>
    protected virtual void ConfigureExtraTestServices(IServiceCollection services)
    {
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

    /// <summary>
    /// 端到端用例直接使用构造登录态（自签 token），sys_user 无对应行时
    /// WorkflowStartAuthorizer 的启用目录校验会把用户判为不存在，这里按用例使用的固定 id 补登。
    /// </summary>
    private static void SeedUsers(IFreeSql raw)
    {
        long[] userIds = [200, 201, 210, 211, 220, 221, 230, 231, 240, 250, 251];
        var existing = raw.Select<SysUser>().Where(user => userIds.Contains(user.UserId))
            .ToList(user => user.UserId);
        foreach (var userId in userIds.Except(existing))
        {
            raw.Insert(new SysUser
            {
                UserId = userId,
                UserName = $"u{userId}",
                NickName = $"用户{userId}",
            }).ExecuteAffrows();
        }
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
    /// <param name="approverPermissionFlag">审批节点办理人标识；缺省取 approverId（支持逗号分隔多人）</param>
    public void SeedDemoLeaveDefinition(long definitionId, long approverId, string flowCode = "demo_leave",
        string? formPath = null, string? approverPermissionFlag = null)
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
            new() { Id = nodeBase + 3, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "review", NodeName = "主管审批", PermissionFlag = approverPermissionFlag ?? approverId.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = nodeBase + 4, DefinitionId = definitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" },
        }).ExecuteAffrows();

        raw.Insert(new List<FlowSkip>
        {
            new() { Id = nodeBase + 11, DefinitionId = definitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = nodeBase + 12, DefinitionId = definitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "review", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = nodeBase + 13, DefinitionId = definitionId, NowNodeCode = "review", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
        }).ExecuteAffrows();

        // 示例流程对全员开放发起，与安装种子口径一致；
        // 未配置发起范围的流程按 AdminOnly 兜底，普通用户会被 WorkflowStartAuthorizer 拒绝。
        raw.Insert(new ResourceGrant
        {
            Id = nodeBase + 20,
            ResourceType = WorkflowResourceAccess.DefinitionType,
            ResourceId = definitionId,
            SubjectType = ResourceGrantSubjects.Everyone,
            SubjectId = 0,
            Actions = WorkflowResourceAccess.StartBit,
            CreateBy = SystemConstants.SuperAdminUserId,
            CreateTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        }).ExecuteAffrows();
    }

    public override async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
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
