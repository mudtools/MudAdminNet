using System.Globalization;
using System.Text;
using System.Text.Json;

using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.IntegrationTests.Testing;
namespace MudAdmin.IntegrationTests.Workflow;

/// <summary>
/// 工作流三端「发起 / 填报 / 流转」PRD 验收端到端（SQLite 临时库 + 本机 Redis + 真实请求管道）：
/// 覆盖发起幂等（在线表单 / 业务表单）、同键异载荷冲突、办理回执重放与乐观版本 CAS、
/// 审批在线表单编辑回填、服务端联动隐藏字段剥离、失败回执回滚。
/// 需要本机 Redis；无 Redis 的环境用 <c>--filter "Requires!=Redis"</c> 排除本类。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class WorkflowPrdEndToEndTests(WorkflowE2EHostFactory factory)
    : IClassFixture<WorkflowE2EHostFactory>
{
    private const long InitiatorId = 200;
    private const long ManagerId = 201;
    private const long SecondHandlerId = 211;
    private const long OnlineDefinitionId = 7001;
    private const long OnlineFormId = 9001;
    private const long OnlineVersionId = 9002;
    private const string OnlineFlowName = "在线表单流程";
    private const long BusinessDefinitionId = 7002;
    private const string BusinessFlowCode = "demo_leave_prd";
    private const long CasDefinitionId = 7003;
    private const string CasFlowCode = "demo_leave_cas";

    private const string OnlineFormRule =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":[" +
        "{\"type\":\"select\",\"field\":\"kind\",\"title\":\"类型\",\"control\":[{\"value\":\"show\",\"rule\":[\"secret\"]}]}," +
        "{\"type\":\"input\",\"field\":\"reason\",\"title\":\"事由\"}," +
        "{\"type\":\"inputNumber\",\"field\":\"days\",\"title\":\"天数\"}," +
        "{\"type\":\"input\",\"field\":\"secret\",\"title\":\"密级说明\"}]," +
        "\"option\":{}}";

    private static readonly string[] InitiatorPermissions =
    [
        "workflow:task:start", "workflow:task:list", "workflow:task:edit",
        "workflow:instance:list", "workflow:instance:query",
    ];

    private static readonly string[] HandlerPermissions =
    [
        "workflow:task:list", "workflow:task:edit",
        "workflow:instance:list", "workflow:instance:query",
    ];

    // ---------- ① 在线表单发起：同键重试只产生一个实例 ----------

    [Fact(DisplayName = "PRD-01 在线表单发起同键重试：单实例且返回同一实例号与待办")]
    public async Task PRD01_OnlineFormStart_SameKeyReplay()
    {
        EnsureOnlineSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));

        var title = $"在线发起幂等-{Guid.NewGuid():N}";
        var formData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 };
        var key = $"prd-online-{Guid.NewGuid():N}";

        var first = await StartOnlineAsync(initiator, title, formData, key);
        AssertOk(first, "首次在线发起");
        var instanceId = ReadLong(Data(first).GetProperty("processInstanceId"));
        var taskId = ReadLong(Data(first).GetProperty("taskId"));
        Assert.True(instanceId > 0);
        Assert.True(taskId > 0);

        var second = await StartOnlineAsync(initiator, title, formData, key);
        AssertOk(second, "同键重试发起");
        Assert.Equal(instanceId, ReadLong(Data(second).GetProperty("processInstanceId")));
        Assert.Equal(taskId, ReadLong(Data(second).GetProperty("taskId")));

        Assert.Equal(1, factory.Raw.Select<FlowInstance>()
            .Where(item => item.BusinessTitle == title).Count());
        var receipt = factory.Raw.Select<FlowStartWriteReceipt>()
            .Where(item => item.UserId == InitiatorId && item.IdempotencyKey == key).First();
        Assert.Equal(FlowStartWriteReceiptStatus.Completed, receipt.Status);
        Assert.Equal("formStart", receipt.Operation);
        Assert.Contains(instanceId.ToString(CultureInfo.InvariantCulture), receipt.ResultJson);
    }

    // ---------- ② 在线表单发起：同键不同载荷冲突 ----------

    [Fact(DisplayName = "PRD-02 在线表单发起同键不同载荷：409 幂等键复用且不新增实例")]
    public async Task PRD02_OnlineFormStart_SameKeyDifferentPayload()
    {
        EnsureOnlineSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));

        var key = $"prd-online-conflict-{Guid.NewGuid():N}";
        var first = await StartOnlineAsync(initiator, "发起冲突基准", new Dictionary<string, object?>
        {
            ["reason"] = "事假", ["days"] = 2,
        }, key);
        AssertOk(first, "首次在线发起");

        var reused = await StartOnlineAsync(initiator, "发起冲突改动", new Dictionary<string, object?>
        {
            ["reason"] = "病假", ["days"] = 3,
        }, key);
        Assert.Equal(409, Code(reused));
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", ErrorCode(reused));

        Assert.False(factory.Raw.Select<FlowInstance>()
            .Where(item => item.BusinessTitle == "发起冲突改动").Any());
    }

    // ---------- ③ 业务表单发起：同键重试幂等 ----------

    [Fact(DisplayName = "PRD-03 业务表单发起同键重试：单实例且回执记录 taskStart")]
    public async Task PRD03_TaskStart_SameKeyReplay()
    {
        EnsureLeaveSeed(BusinessDefinitionId, BusinessFlowCode, ManagerId.ToString(CultureInfo.InvariantCulture));
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));
        var businessId = $"biz-prd-{Guid.NewGuid():N}";
        var key = $"prd-task-start-{Guid.NewGuid():N}";
        var body = new
        {
            flowCode = BusinessFlowCode,
            expectedRevision = Revision(BusinessDefinitionId),
            businessId,
            businessTitle = "业务表单发起幂等",
            variables = new Dictionary<string, object?> { ["leaveDays"] = 1 },
        };

        var first = await PostJson(initiator, "/workflow/task/startWorkFlow", body,
            ("Idempotency-Key", key));
        AssertOk(first, "首次业务发起");
        var instanceId = ReadLong(Data(first).GetProperty("processInstanceId"));
        var taskId = ReadLong(Data(first).GetProperty("taskId"));

        var second = await PostJson(initiator, "/workflow/task/startWorkFlow", body,
            ("Idempotency-Key", key));
        AssertOk(second, "同键重试业务发起");
        Assert.Equal(instanceId, ReadLong(Data(second).GetProperty("processInstanceId")));
        Assert.Equal(taskId, ReadLong(Data(second).GetProperty("taskId")));

        Assert.Single(factory.Raw.Select<FlowInstance>()
            .Where(item => item.BusinessId == businessId).ToList());
        var receipt = factory.Raw.Select<FlowStartWriteReceipt>()
            .Where(item => item.UserId == InitiatorId && item.IdempotencyKey == key).First();
        Assert.Equal(FlowStartWriteReceiptStatus.Completed, receipt.Status);
        Assert.Equal("taskStart", receipt.Operation);
    }

    // ---------- ④ 审批在线表单：编辑后提交并读回编辑值 ----------

    [Fact(DisplayName = "PRD-04 审批在线表单编辑提交：实例读到审批人修改后的值")]
    public async Task PRD04_ApprovalFormEdit_PersistsAndReadsBack()
    {
        EnsureOnlineSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));
        var manager = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(ManagerId, 500, HandlerPermissions));

        var started = await StartOnlineAsync(initiator, $"审批编辑-{Guid.NewGuid():N}",
            new Dictionary<string, object?> { ["reason"] = "初始申请", ["days"] = 1 },
            $"prd-online-edit-{Guid.NewGuid():N}");
        AssertOk(started, "在线发起");
        var instanceId = ReadLong(Data(started).GetProperty("processInstanceId"));
        var approveTaskId = ReadLong(Data(started).GetProperty("taskId"));

        var detail = await GetR(manager, $"/workflow/task/getTask/{approveTaskId}");
        AssertOk(detail, "读取审批任务详情");
        var version = ReadTaskVersion(Data(detail));

        var handle = await PostJson(manager,
            $"/workflow/designer/execute/handle?taskId={approveTaskId}&skipType=PASS",
            new
            {
                formData = new Dictionary<string, object?>
                {
                    ["kind"] = "hide", ["reason"] = "审批改", ["days"] = 5, ["secret"] = "审批密级",
                },
            },
            ("X-Expected-Version", version.ToString(CultureInfo.InvariantCulture)),
            ("Idempotency-Key", $"prd-handle-{Guid.NewGuid():N}"));
        AssertOk(handle, "审批提交编辑后的表单");

        var instance = await GetR(manager, $"/workflow/designer/execute/instance/{instanceId}");
        AssertOk(instance, "读取实例表单");
        var formData = Data(instance).GetProperty("data");
        Assert.Equal("审批改", formData.GetProperty("reason").GetString());
        Assert.Equal(5, formData.GetProperty("days").GetInt32());
        Assert.False(formData.TryGetProperty("secret", out _), "办理链路同样要剥离联动隐藏字段");
        Assert.Equal(WorkflowStatus.Finish, InstanceStatus(instanceId));
    }

    // ---------- ⑤ 办理重复提交：同键回执重放，不重复推进 ----------

    [Fact(DisplayName = "PRD-05 办理同键重复提交：回执重放且不产生重复历史/待办")]
    public async Task PRD05_CompleteTask_SameKeyReplay()
    {
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));

        var started = await StartBusinessAsync(initiator, "办理重放基准");
        var instanceId = ReadLong(Data(started).GetProperty("processInstanceId"));
        var applyTaskId = ReadLong(Data(started).GetProperty("taskId"));
        var version = await TaskVersionAsync(initiator, applyTaskId);
        var key = $"prd-complete-{Guid.NewGuid():N}";

        var first = await CompleteAsync(initiator, applyTaskId, version, key, "提交申请");
        AssertOk(first, "首次办理申请节点");
        Assert.True(Data(first).GetBoolean());

        var second = await CompleteAsync(initiator, applyTaskId, version, key, "提交申请");
        AssertOk(second, "同键重复办理申请节点");
        Assert.True(Data(second).GetBoolean());

        Assert.Single(factory.Raw.Select<FlowHisTask>()
            .Where(item => item.InstanceId == instanceId && item.NodeCode == "apply").ToList());
        Assert.Single(factory.Raw.Select<FlowTask>()
            .Where(item => item.InstanceId == instanceId && item.NodeCode == "review").ToList());
        Assert.Equal(WorkflowStatus.Waiting, InstanceStatus(instanceId));
    }

    // ---------- ⑥ 并发办理：后到者被乐观版本拒绝 ----------

    [Fact(DisplayName = "PRD-06 两名办理人先后办理同一任务：后到者收到任务已被其他操作变更")]
    public async Task PRD06_ConcurrentComplete_StaleVersionRejected()
    {
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));
        var firstHandler = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(ManagerId, 500, HandlerPermissions));
        var secondHandler = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(SecondHandlerId, 500, HandlerPermissions));

        var started = await StartBusinessAsync(initiator, "并发办理基准", CasFlowCode, CasDefinitionId,
            $"{ManagerId},{SecondHandlerId}");
        var instanceId = ReadLong(Data(started).GetProperty("processInstanceId"));
        var applyTaskId = ReadLong(Data(started).GetProperty("taskId"));
        var applyVersion = await TaskVersionAsync(initiator, applyTaskId);

        var applyDone = await CompleteAsync(initiator, applyTaskId, applyVersion,
            $"prd-cas-apply-{Guid.NewGuid():N}", "提交申请");
        AssertOk(applyDone, "申请人完成申请节点");

        var reviewTask = factory.Raw.Select<FlowTask>()
            .Where(item => item.InstanceId == instanceId && item.NodeCode == "review").First();
        var reviewVersion = await TaskVersionAsync(firstHandler, reviewTask.Id);
        Assert.Equal(reviewVersion, await TaskVersionAsync(secondHandler, reviewTask.Id));

        var passed = await CompleteAsync(firstHandler, reviewTask.Id, reviewVersion,
            $"prd-cas-first-{Guid.NewGuid():N}", "先到的办理人通过");
        AssertOk(passed, "先到的办理人通过");

        var stale = await CompleteAsync(secondHandler, reviewTask.Id, reviewVersion,
            $"prd-cas-second-{Guid.NewGuid():N}", "后到的办理人通过");
        Assert.Equal(601, Code(stale));
        Assert.Equal(ErrorCodes.TaskStale, ErrorCode(stale));

        Assert.Equal(WorkflowStatus.Finish, InstanceStatus(instanceId));
        Assert.Single(factory.Raw.Select<FlowHisTask>()
            .Where(item => item.InstanceId == instanceId && item.NodeCode == "review").ToList());
    }

    // ---------- ⑦ 发起失败：回执随事务回滚，同键修正后可再次发起 ----------

    [Fact(DisplayName = "PRD-07 发起修订号失配失败：不留回执，修正后同键可再发起")]
    public async Task PRD07_StartFailure_RollsBackReceipt()
    {
        EnsureOnlineSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));
        var title = $"失败回滚-{Guid.NewGuid():N}";
        var key = $"prd-online-fail-{Guid.NewGuid():N}";

        var failed = await PostJson(initiator, "/workflow/form/start", new
        {
            definitionId = OnlineDefinitionId,
            expectedRevision = "999999",
            businessTitle = title,
            formData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 1 },
        }, ("Idempotency-Key", key));
        Assert.NotEqual(200, Code(failed));
        Assert.False(factory.Raw.Select<FlowStartWriteReceipt>()
            .Where(item => item.IdempotencyKey == key).Any());
        Assert.False(factory.Raw.Select<FlowInstance>()
            .Where(item => item.BusinessTitle == title).Any());

        var retry = await StartOnlineAsync(initiator, title,
            new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 1 }, key);
        AssertOk(retry, "同键修正修订号后重新发起");
        Assert.True(ReadLong(Data(retry).GetProperty("processInstanceId")) > 0);
    }

    // ---------- ⑧ 无键发起：保留 Redis 弱防重 ----------

    [Fact(DisplayName = "PRD-08 在线表单发起无幂等键：同请求体窗口内仍被弱防重拦截")]
    public async Task PRD08_OnlineFormStart_NoKeyWeakDedup()
    {
        EnsureOnlineSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));
        var title = $"弱防重-{Guid.NewGuid():N}";
        var body = new
        {
            definitionId = OnlineDefinitionId,
            expectedRevision = Revision(OnlineDefinitionId),
            businessTitle = title,
            formData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 1 },
        };

        var first = await PostJson(initiator, "/workflow/form/start", body);
        AssertOk(first, "首次无键发起");

        var second = await PostJson(initiator, "/workflow/form/start", body);
        Assert.NotEqual(200, Code(second));
        Assert.Single(factory.Raw.Select<FlowInstance>()
            .Where(item => item.BusinessTitle == title).ToList());
    }

    // ---------- ⑨ 服务端兜底：联动隐藏字段不入库、可见时保留 ----------

    [Fact(DisplayName = "PRD-09 联动隐藏字段服务端剥离：隐藏不入库，显示则保留")]
    public async Task PRD09_DeclarativeHiddenField_StrippedServerSide()
    {
        EnsureOnlineSeed();
        var initiator = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(InitiatorId, 500, InitiatorPermissions));

        var hidden = await StartOnlineAsync(initiator, $"隐藏剥离-{Guid.NewGuid():N}",
            new Dictionary<string, object?>
            {
                ["kind"] = "hide", ["reason"] = "隐藏场景", ["days"] = 1, ["secret"] = "不应落库",
            }, $"prd-hidden-{Guid.NewGuid():N}");
        AssertOk(hidden, "隐藏场景发起");
        var hiddenData = InstanceFormData(ReadLong(Data(hidden).GetProperty("processInstanceId")));
        Assert.Equal("隐藏场景", hiddenData.GetProperty("reason").GetString());
        Assert.False(hiddenData.TryGetProperty("secret", out _), "联动隐藏字段不应写入实例变量");

        var visible = await StartOnlineAsync(initiator, $"显示保留-{Guid.NewGuid():N}",
            new Dictionary<string, object?>
            {
                ["kind"] = "show", ["reason"] = "显示场景", ["days"] = 2, ["secret"] = "允许落库",
            }, $"prd-visible-{Guid.NewGuid():N}");
        AssertOk(visible, "显示场景发起");
        var visibleData = InstanceFormData(ReadLong(Data(visible).GetProperty("processInstanceId")));
        Assert.Equal("允许落库", visibleData.GetProperty("secret").GetString());
    }

    // ---------- 种子 ----------

    /// <summary>在线表单流程：start → apply(在线表单) → approve(主管) → end，对全员开放发起。</summary>
    private void EnsureOnlineSeed()
    {
        var raw = factory.Raw;
        if (raw.Select<FlowDefinition>().Where(item => item.Id == OnlineDefinitionId).Any())
        {
            return;
        }

        raw.Insert(new FlowDefinition
        {
            Id = OnlineDefinitionId,
            FlowCode = "demo_online_form",
            FlowName = OnlineFlowName,
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 7101, DefinitionId = OnlineDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                Id = 7102, DefinitionId = OnlineDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply",
                NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0",
                FormBinding = WorkflowFormBinding.Online(OnlineFormId, OnlineVersionId).ToStorageJson(),
            },
            new()
            {
                Id = 7103, DefinitionId = OnlineDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "approve",
                NodeName = "主管审批", PermissionFlag = ManagerId.ToString(CultureInfo.InvariantCulture), NodeRatio = "0",
            },
            new() { Id = 7104, DefinitionId = OnlineDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" },
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 7111, DefinitionId = OnlineDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7112, DefinitionId = OnlineDefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "approve", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7113, DefinitionId = OnlineDefinitionId, NowNodeCode = "approve", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
        }).ExecuteAffrows();
        raw.Insert(new ResourceGrant
        {
            Id = 7120,
            ResourceType = WorkflowResourceAccess.DefinitionType,
            ResourceId = OnlineDefinitionId,
            SubjectType = ResourceGrantSubjects.Everyone,
            SubjectId = 0,
            Actions = WorkflowResourceAccess.StartBit,
            CreateBy = SystemConstants.SuperAdminUserId,
            CreateTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        }).ExecuteAffrows();

        raw.Insert(new FlowForm
        {
            Id = OnlineFormId,
            FormCode = "f_prd_online",
            FormName = "在线表单",
            IsPublish = FlowForm.Published,
            FormType = FlowForm.TypeInternal,
            CurrentVersionId = OnlineVersionId,
            DelFlag = "0",
        }).ExecuteAffrows();
        raw.Insert(new FlowFormVersionRecord
        {
            Id = OnlineVersionId,
            FormId = OnlineFormId,
            Version = 1,
            FormContent = OnlineFormRule,
            IsPublish = FlowFormVersionRecord.Published,
            PublishedAt = DateTime.UtcNow,
        }).ExecuteAffrows();
    }

    /// <summary>业务请假流程：start → apply(${initiator}) → review(指定办理人) → end。</summary>
    private void EnsureLeaveSeed(long definitionId, string flowCode, string approverFlags)
    {
        var raw = factory.Raw;
        if (raw.Select<FlowDefinition>().Where(item => item.Id == definitionId).Any())
        {
            return;
        }

        factory.SeedDemoLeaveDefinition(definitionId, 0, flowCode, "/workflow/leave", approverFlags);
    }

    // ---------- 请求辅助 ----------

    private async Task<JsonElement> StartOnlineAsync(HttpClient client, string title,
        Dictionary<string, object?> formData, string key)
        => await PostJson(client, "/workflow/form/start", new
        {
            definitionId = OnlineDefinitionId,
            expectedRevision = Revision(OnlineDefinitionId),
            businessTitle = title,
            formData,
        }, ("Idempotency-Key", key));

    private async Task<JsonElement> StartBusinessAsync(HttpClient client, string title,
        string flowCode = BusinessFlowCode, long definitionId = BusinessDefinitionId,
        string? approverFlags = null)
    {
        EnsureLeaveSeed(definitionId, flowCode, approverFlags ?? ManagerId.ToString(CultureInfo.InvariantCulture));
        return await PostJson(client, "/workflow/task/startWorkFlow", new
        {
            flowCode,
            expectedRevision = Revision(definitionId),
            businessId = $"biz-{Guid.NewGuid():N}",
            businessTitle = title,
        });
    }

    private static async Task<JsonElement> CompleteAsync(HttpClient client, long taskId, int version, string key,
        string message)
        => await PostJson(client, "/workflow/task/completeTask", new
        {
            taskId,
            skipType = "PASS",
            message,
        },
            ("X-Expected-Version", version.ToString(CultureInfo.InvariantCulture)),
            ("Idempotency-Key", key));

    private static async Task<int> TaskVersionAsync(HttpClient client, long taskId)
    {
        var detail = await GetR(client, $"/workflow/task/getTask/{taskId}");
        AssertOk(detail, "读取任务详情");
        return ReadTaskVersion(Data(detail));
    }

    private string Revision(long definitionId)
        => factory.Raw.Select<FlowDefinition>().Where(item => item.Id == definitionId).First()
            .DesignRevision.ToString(CultureInfo.InvariantCulture);

    private string InstanceStatus(long instanceId)
        => factory.Raw.Select<FlowInstance>().Where(item => item.Id == instanceId).First().FlowStatus;

    private JsonElement InstanceFormData(long instanceId)
    {
        var variable = factory.Raw.Select<FlowInstance>().Where(item => item.Id == instanceId).First().Variable
                       ?? "{}";
        using var document = JsonDocument.Parse(variable);
        return document.RootElement.GetProperty("formData").Clone();
    }

    private static int ReadTaskVersion(JsonElement task)
    {
        var value = task.GetProperty("taskVersion");
        return value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? 1 : value.GetInt32();
    }

    private static async Task<JsonElement> GetR(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        return await ReadBodyAsync(response);
    }

    private static async Task<JsonElement> PostJson(HttpClient client, string url, object? body,
        params (string Name, string Value)[] headers)
    {
        using var content = new StringContent(
            body is null ? "{}" : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        using var response = await client.SendAsync(request);
        return await ReadBodyAsync(response);
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static int Code(JsonElement root) => root.GetProperty("code").GetInt32();

    private static string ErrorCode(JsonElement root)
        => root.TryGetProperty("errorCode", out var value) ? value.GetString() ?? string.Empty : string.Empty;

    private static string Msg(JsonElement root)
        => root.TryGetProperty("msg", out var msg) ? msg.GetString() ?? string.Empty : string.Empty;

    private static void AssertOk(JsonElement root, string step)
        => Assert.True(Code(root) == 200, $"{step} 失败：code={Code(root)}, msg={Msg(root)}");

    private static JsonElement Data(JsonElement root) => root.GetProperty("data");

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
