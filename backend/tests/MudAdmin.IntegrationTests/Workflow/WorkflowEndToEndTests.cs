using System.Globalization;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Modules.Workflow.Domain;

using MudAdmin.IntegrationTests.Testing;
namespace MudAdmin.IntegrationTests.Workflow;

/// <summary>
/// 工作流端到端验证（SQLite 临时库 + 本机 Redis + 真实请求管道）：
/// 覆盖"登录态（Redis 会话）→ 权限码 → 控制器 → Mediator → 引擎 → 仓储 → SQLite"完整链条，
/// 重点回归工作流链路修复的 6 个关键点。
/// 需要本机 Redis（127.0.0.1:6379，appsettings 默认 password=letmein）：会话/防重/幂等均走真实端口。
/// 无 Redis 的环境用 <c>--filter "Requires!=Redis"</c> 排除本类。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class WorkflowEndToEndTests(WorkflowE2EHostFactory factory)
    : IClassFixture<WorkflowE2EHostFactory>
{
    private const long InitiatorId = 200;
    private const long ManagerId = 201;
    private const long DefinitionId = 1;
    private const string DemoFlowCode = "demo_leave";

    private static readonly string[] InitiatorPermissions =
    [
        "workflow:leave:add", "workflow:leave:list", "workflow:leave:query",
        "workflow:task:list", "workflow:task:edit",
        "workflow:instance:currentList", "workflow:instance:query",
    ];

    private static readonly string[] ManagerPermissions =
    [
        "workflow:task:list", "workflow:task:edit",
        "workflow:instance:currentList", "workflow:instance:query",
    ];

    // ---------- ① 全链路：提交 → 待办 → 详情→ 我发起的→ 审批完成 ----------

    [Fact(DisplayName = "E2E-01 请假提交到审批完成：待办按钮默认集、表单路径回退、currentTaskIds、实例结束")]
    public async Task E2E01_LeaveFlow_FullChain()
    {
        EnsureSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));
        var manager = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(ManagerId, 500, ManagerPermissions));

        // 1) 提交并起流程（后端缺省 flowCode = demo_leave，前端不再传流程；
        // 期望设计修订号与发起页一致，取自定义当前 DesignRevision）
        var submit = await PostJson(initiator, "/workflow/leave/submitAndFlowStart", new
        {
            expectedRevision = SeedDesignRevision(),
            leaveType = "年假",
            startDate = "2026-11-20",
            endDate = "2026-11-21",
            remark = "E2E 全链路",
        });
        AssertOk(submit, "提交请假单");
        var businessId = ReadLong(Data(submit).GetProperty("id"));
        Assert.True(businessId > 0);

        // 2) 申请节点（${initiator}）落待办到发起人：表单路径回退到流程定义（节点未配置 → definition.form_path）
        var applyTask = await FindTaskAsync(initiator, businessId, "apply");
        Assert.Equal("/workflow/leave", applyTask.GetProperty("formPath").GetString());

        // 3) 发起人办理申请节点 → 流转到 review
        var applyDone = await PostJson(initiator, "/workflow/task/completeTask", new
        {
            taskId = ReadLong(applyTask.GetProperty("id")),
            skipType = "PASS",
            message = "提交申请",
        });
        AssertOk(applyDone, "办理申请节点");

        // 4) 经理待办可见
        var task = await FindTaskAsync(manager, businessId, "review");
        var taskId = ReadLong(task.GetProperty("id"));

        // 5) 任务详情：节点未配置 ext.ButtonPermissionEnum → 回退默认集（驳回/抄送/终止/附件）
        var detail = await GetR(manager, $"/workflow/task/getTask/{taskId}");
        Assert.Equal(200, Code(detail));
        var buttons = Data(detail).GetProperty("buttonList").EnumerateArray()
            .Select(item => item.GetString()).ToList();
        Assert.Contains("back", buttons);
        Assert.Contains("copy", buttons);
        Assert.Contains("termination", buttons);
        Assert.Contains("file", buttons);

        // 6) 我发起的：运行态实例回填当前待办 id（催办入口依赖它）
        var current = await GetR(initiator, "/workflow/instance/pageByCurrent?pageNum=1&pageSize=10");
        Assert.Equal(200, Code(current));
        var instance = Data(current).GetProperty("rows").EnumerateArray()
            .First(row => SameBusinessId(row.GetProperty("businessId").GetString(), businessId));
        // 详情/轨迹类端点按完整业务标识（带前缀）寻址，这里用列表行里的原值
        var businessKey = instance.GetProperty("businessId").GetString()!;
        Assert.Equal(WorkflowStatus.Waiting, instance.GetProperty("flowStatus").GetString());
        var currentTaskIds = instance.GetProperty("currentTaskIds").EnumerateArray()
            .Select(ReadLong).ToList();
        Assert.Equal([taskId], currentTaskIds);

        // 5) 审批通过 → 实例结束
        var complete = await PostJson(manager, "/workflow/task/completeTask", new
        {
            taskId,
            skipType = "PASS",
            message = "同意",
        });
        AssertOk(complete, "审批通过");
        Assert.True(Data(complete).GetBoolean());

        var info = await GetR(initiator, $"/workflow/instance/getInfo/{Uri.EscapeDataString(businessKey)}");
        AssertOk(info, "查询实例详情");
        Assert.Equal(WorkflowStatus.Finish, Data(info).GetProperty("flowStatus").GetString());
    }

    // ---------- ② 催办：写侧链路（站内信经 IMessageService 落库） ----------

    [Fact(DisplayName = "E2E-02 申请人催办：返回通知人数并落站内信")]
    public async Task E2E02_UrgeTask_NotifiesAssignee()
    {
        EnsureSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));

        var businessId = await SubmitLeaveAsync(initiator, $"E2E 催办 {Guid.NewGuid():N}");
        await CompleteApplyAsync(initiator, businessId);
        var manager = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(ManagerId, 500, ManagerPermissions));
        var taskId = ReadLong((await FindTaskAsync(manager, businessId, "review")).GetProperty("id"));

        var urge = await PostJson(initiator, "/workflow/task/urgeTask", new
        {
            taskIdList = new[] { taskId },
            message = "请尽快审批",
        });
        Assert.Equal(200, Code(urge));
        Assert.True(Data(urge).GetInt32() >= 1, "催办应至少通知 1 人");

        // 站内信落库（sys_message.send_user_ids），验证 IMessageService 通道真实生效
        var managerIdText = ManagerId.ToString(CultureInfo.InvariantCulture);
        var messages = factory.Raw.Select<MudAdmin.Domain.System.SysMessage>()
            .Where(m => m.SendUserIds != null && m.SendUserIds.Contains(managerIdText))
            .Count();
        Assert.True(messages >= 1, "催办应写入经理的消息盒子");
    }

    // ---------- ③ 权限收敛：全部待办需要独立权限码 ----------

    [Fact(DisplayName = "E2E-03 全部待办/全部已办需 workflow:task:all，个人待办只需 workflow:task:list")]
    public async Task E2E03_AllTask_RequiresDedicatedPermission()
    {
        var normal = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(210, 500, "workflow:task:list"));

        var denied = await GetR(normal, "/workflow/task/pageByAllTaskWait?pageNum=1&pageSize=10");
        Assert.Equal(403, Code(denied));

        var own = await GetR(normal, "/workflow/task/pageByTaskWait?pageNum=1&pageSize=10");
        Assert.Equal(200, Code(own));

        var admin = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(211, 500, "workflow:task:list", "workflow:task:all"));
        var allowed = await GetR(admin, "/workflow/task/pageByAllTaskWait?pageNum=1&pageSize=10");
        Assert.Equal(200, Code(allowed));
    }

    // ---------- ④ 事件投递越权收紧 ----------

    [Fact(DisplayName = "E2E-04 事件投递/定时扫描需要专属权限码，不再对任意登录用户开放")]
    public async Task E2E04_EventEndpoints_RequireDedicatedPermission()
    {
        var normal = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(220, 500, "workflow:task:list"));

        var messageDenied = await PostJson(normal, "/workflow/event/message/leave.submitted", new { });
        Assert.Equal(403, Code(messageDenied));

        var scanDenied = await PostJson(normal, "/workflow/event/timer/scan?limit=5", null);
        Assert.Equal(403, Code(scanDenied));

        var integrator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(221, 500, "workflow:event:message", "workflow:event:scan"));
        // 有权限即进入业务校验（未命中实例/业务 id 时返回业务错误，而不是权限 403）
        var messageAllowed = await PostJson(integrator, "/workflow/event/message/leave.submitted", new { });
        Assert.NotEqual(403, Code(messageAllowed));
        var scanAllowed = await PostJson(integrator, "/workflow/event/timer/scan?limit=5", null);
        AssertOk(scanAllowed, "扫描定时事件");
    }

    // ---------- ⑤ 事件等待运维面 ----------

    [Fact(DisplayName = "E2E-05 事件等待列表/汇总/详情端点可用（运维页数据源）")]
    public async Task E2E05_EventWait_EndpointsAvailable()
    {
        var ops = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(230, 500,
                "workflow:eventWait:list", "workflow:eventWait:query"));

        var list = await GetR(ops, "/workflow/eventWait/list?pageNum=1&pageSize=10");
        Assert.Equal(200, Code(list));
        Assert.True(Data(list).TryGetProperty("rows", out _));

        var summary = await GetR(ops, "/workflow/eventWait/summary");
        Assert.Equal(200, Code(summary));

        // 未授权用户不可见
        var denied = await GetR(
            await factory.CreateClientForAsync(WorkflowE2EHostFactory.NewUser(231, 500, "workflow:task:list")),
            "/workflow/eventWait/list?pageNum=1&pageSize=10");
        Assert.Equal(403, Code(denied));
    }

    // ---------- ⑥ Redis 会话校验：登出后 token 立即失效 ----------

    [Fact(DisplayName = "E2E-06 Redis 会话校验：无会话 401、会话被吊销后立即 401")]
    public async Task E2E06_Session_MustExistInRedis()
    {
        // 未携带 token（本端约定：HTTP 200 + 业务码 401，与 403 同风格）
        var anonymous = factory.CreateClient();
        var unauthorized = await GetR(anonymous, "/workflow/task/pageByTaskWait?pageNum=1&pageSize=10");
        Assert.Equal(401, Code(unauthorized));

        // 有 token 且会话在 Redis → 通过
        var user = WorkflowE2EHostFactory.NewUser(240, 500, "workflow:task:list");
        var client = await factory.CreateClientForAsync(user);
        var ok = await GetR(client, "/workflow/task/pageByTaskWait?pageNum=1&pageSize=10");
        Assert.Equal(200, Code(ok));

        // 吊销会话（等价登出/踢人）→ 同一 token 立即失效
        using (var scope = factory.Services.CreateScope())
        {
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            await tokenService.RemoveSessionAsync(user.Token!);
        }

        var revoked = await GetR(client, "/workflow/task/pageByTaskWait?pageNum=1&pageSize=10");
        Assert.Equal(401, Code(revoked));
    }

    // ---------- ⑦ 防重复提交（Redis 固定窗口） ----------

    [Fact(DisplayName = "E2E-07 相同请求体连续提交被防重拦截（Redis 幂等）")]
    public async Task E2E07_RepeatSubmit_BlockedByRedis()
    {
        EnsureSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));

        var body = new
        {
            expectedRevision = SeedDesignRevision(),
            leaveType = "事假",
            startDate = "2026-11-22",
            endDate = "2026-11-22",
            remark = "E2E 防重",
        };

        var first = await PostJson(initiator, "/workflow/leave/submitAndFlowStart", body);
        Assert.Equal(200, Code(first));

        // 同用户 + 同路径 + 同参数在默认 5 秒窗口内 → 拒绝（业务码非 200）
        var second = await PostJson(initiator, "/workflow/leave/submitAndFlowStart", body);
        Assert.NotEqual(200, Code(second));
    }

    // ---------- ⑧ 任务元数据读端点与事件等待列表的权限归属 ----------

    [Fact(DisplayName = "E2E-08 任务元数据读端点需 workflow:task:list；事件等待列表不再挂在实例权限下")]
    public async Task E2E08_TaskMetaRead_RequiresTaskListPermission()
    {
        // 只有实例查看权限、没有任务权限：四个元数据读端点都必须 403（不再"仅需登录"）
        var instanceViewer = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(250, 500, "workflow:instance:list"));

        Assert.Equal(403, Code(await GetR(instanceViewer, "/workflow/task/getTask/1")));
        Assert.Equal(403, Code(await GetR(instanceViewer, "/workflow/task/currentTaskAllUser/1")));
        Assert.Equal(403, Code(await GetR(instanceViewer, "/workflow/task/getBackTaskNode/1/apply")));
        Assert.Equal(403, Code(await PostJson(instanceViewer, "/workflow/task/getNextNodeList",
            new { taskId = 1 })));

        // 事件等待记录统一由 workflow:eventWait:list 把关：实例查看权限读不到（唯一端点）
        Assert.Equal(403, Code(await GetR(instanceViewer,
            "/workflow/eventWait/list?pageNum=1&pageSize=10")));

        // 有任务权限时通过鉴权（任务不存在返回业务错误/空数据，不再是 403）
        var taskUser = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(251, 500, "workflow:task:list"));
        Assert.NotEqual(403, Code(await GetR(taskUser, "/workflow/task/getTask/1")));
    }

    // ---------- 辅助 ----------

    private void EnsureSeed()
    {
        var raw = factory.Raw;
        var definitions = raw.Select<FlowDefinition>().Where(d => d.FlowCode == DemoFlowCode).ToList();
        foreach (var definition in definitions.Where(d => d.Id != DefinitionId))
        {
            raw.Delete<FlowNode>().Where(node => node.DefinitionId == definition.Id).ExecuteAffrows();
            raw.Delete<FlowSkip>().Where(skip => skip.DefinitionId == definition.Id).ExecuteAffrows();
            raw.Delete<FlowDefinition>().Where(item => item.Id == definition.Id).ExecuteAffrows();
        }

        if (definitions.All(d => d.Id != DefinitionId))
        {
            factory.SeedDemoLeaveDefinition(DefinitionId, ManagerId, DemoFlowCode, "/workflow/leave");
        }
    }

    /// <summary>种子流程定义的当前设计修订号（发起页经 startContext.designRevision 取得，这里直读库对齐同值）</summary>
    private string SeedDesignRevision()
        => factory.Raw.Select<FlowDefinition>()
            .Where(d => d.FlowCode == DemoFlowCode)
            .First()
            .DesignRevision.ToString(CultureInfo.InvariantCulture);

    private async Task<long> SubmitLeaveAsync(HttpClient client, string remark)
    {
        var submit = await PostJson(client, "/workflow/leave/submitAndFlowStart", new
        {
            expectedRevision = SeedDesignRevision(),
            leaveType = "年假",
            startDate = "2026-11-20",
            endDate = "2026-11-21",
            remark,
        });
        AssertOk(submit, "提交请假单");
        return ReadLong(Data(submit).GetProperty("id"));
    }

    /// <summary>在指定用户的待办中按 businessId + nodeCode 定位任务</summary>
    private async Task<JsonElement> FindTaskAsync(HttpClient client, long businessId, string nodeCode)
    {
        var page = await GetR(client, "/workflow/task/pageByTaskWait?pageNum=1&pageSize=50");
        AssertOk(page, "查询待办");
        var rows = Data(page).GetProperty("rows").EnumerateArray().ToList();
        var task = rows.FirstOrDefault(row =>
            SameBusinessId(row.GetProperty("businessId").GetString(), businessId)
            && row.GetProperty("nodeCode").GetString() == nodeCode);
        Assert.True(task.ValueKind == JsonValueKind.Object,
            $"待办中未找到 businessId={businessId}/nodeCode={nodeCode}；现有待办：" +
            string.Join(", ", rows.Select(row =>
                $"{row.GetProperty("businessId").GetString()}@{row.GetProperty("nodeCode").GetString()}")) +
            $"；库内任务：{DumpTasks(businessId)}");
        return task;
    }

    /// <summary>任务/实例行的 businessId 可能是带业务前缀的完整标识（如 leave:123），按单据 id 归一比较</summary>
    private static bool SameBusinessId(string? raw, long businessId)
    {
        var key = businessId.ToString(CultureInfo.InvariantCulture);
        return raw == key
               || (raw is not null && raw.EndsWith(":" + key, StringComparison.Ordinal));
    }

    private string DumpTasks(long businessId)
    {
        var instanceIds = factory.Raw.Select<FlowInstance>().ToList()
            .Where(item => SameBusinessId(item.BusinessId, businessId))
            .Select(item => item.Id).ToArray();
        var tasks = factory.Raw.Select<FlowTask>().Where(item => instanceIds.Contains(item.InstanceId)).ToList();
        var taskIds = tasks.Select(item => item.Id).ToArray();
        var users = factory.Raw.Select<FlowTaskUser>().Where(item => taskIds.Contains(item.TaskId)).ToList();
        return string.Join(" | ", tasks.Select(task =>
            $"{task.Id}/{task.NodeCode}/type={task.NodeType}/status={task.FlowStatus}" +
            $"/users=[{string.Join(",", users.Where(user => user.TaskId == task.Id)
                .Select(user => $"{user.Type}:{user.UserId}"))}]"));
    }

    /// <summary>办理申请节点（${initiator}），把流程推进到 review</summary>
    private async Task CompleteApplyAsync(HttpClient initiator, long businessId)
    {
        var applyTask = await FindTaskAsync(initiator, businessId, "apply");
        var done = await PostJson(initiator, "/workflow/task/completeTask", new
        {
            taskId = ReadLong(applyTask.GetProperty("id")),
            skipType = "PASS",
            message = "提交申请",
        });
        AssertOk(done, "办理申请节点");
    }

    private static async Task<JsonElement> GetR(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        return await ReadBodyAsync(response);
    }

    private static async Task<JsonElement> PostJson(HttpClient client, string url, object? body)
    {
        using var content = new StringContent(
            body is null ? "{}" : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(url, content);
        return await ReadBodyAsync(response);
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static int Code(JsonElement root) => root.GetProperty("code").GetInt32();

    private static string Msg(JsonElement root)
        => root.TryGetProperty("msg", out var msg) ? msg.GetString() ?? string.Empty : string.Empty;

    /// <summary>断言业务码为 200，失败时把服务端 msg 带进断言消息</summary>
    private static void AssertOk(JsonElement root, string step)
        => Assert.True(Code(root) == 200, $"{step} 失败：code={Code(root)}, msg={Msg(root)}");

    private static JsonElement Data(JsonElement root) => root.GetProperty("data");

    /// <summary>大数（long 主键）经 JSON 管线序列化为字符串，两种形态都要能读</summary>
    private static long ReadLong(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            return element.GetInt64();
        }

        var value = element.GetString();
        Assert.NotNull(value);
        return long.Parse(value, CultureInfo.InvariantCulture);
    }
}
