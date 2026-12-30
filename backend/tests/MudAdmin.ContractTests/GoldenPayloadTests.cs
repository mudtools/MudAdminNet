using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos;
using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.ContractTests;

/// <summary>黄金报文样本行（验证大数→字符串、日期格式、null 省略）</summary>
public sealed class GoldenRow
{
    public long Id { get; set; }

    public string? Name { get; set; }

    public DateTime? CreateTime { get; set; }

    public string? Remark { get; set; }
}

/// <summary>
/// 黄金报文快照（对应 docs/需求说明-01-系统基础设施.md 行为层与 Verify 快照语义）：
/// 用真实 MVC JSON 管线序列化代表性返回体，与基线逐字段比对——
/// 覆盖 R&lt;T&gt; 包装、PageResult 分页体、LoginVo snake_case、大数与日期格式、null 省略。
/// 更新基线：设置 MUDADMIN_CONTRACT_UPDATE=1 后运行，审查 diff 再提交。
/// </summary>
public sealed class GoldenPayloadTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    private const string BaselineFile = "golden-payloads.json";

    private static readonly string[] KnowledgeIdsBase = ["1761400000000001661"];
    private static readonly string[] KnowledgeIdsTarget = ["1761400000000001662"];
    private static readonly string[] LeaveDaysOperators = ["eq", "ne", "gt", "ge", "lt", "le"];

    private JsonSerializerOptions JsonOptions()
        => factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;

    private static Dictionary<string, object?> BuildSamples()
    {
        var row = new GoldenRow
        {
            Id = 1700000000000000001L,
            Name = "示例",
            CreateTime = new DateTime(2026, 11, 19, 10, 30, 5),
            Remark = null,
        };

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["r-ok"] = R.Ok<object?>(new { userId = 1L, deptId = 100L, nickName = "MudAdmin", admin = true }),
            ["r-fail"] = R.Fail(HttpStatus.Error, "操作失败"),
            ["page"] = PageResult.Build([row], 42),
            ["login"] = new LoginVo
            {
                AccessToken = "access-token",
                RefreshToken = "refresh-token",
                ExpireIn = 2592000,
                RefreshExpireIn = 2592000,
                ClientId = "e5cd7e4891bf95d1d19206ce24a7b32e",
                Scope = "all",
                Openid = "openid-1",
            },
            ["user-info"] = new UserInfoVo
            {
                User = new { userId = 1L, userName = "admin", nickName = "MudAdmin" },
                Roles = ["admin"],
                Permissions = ["*:*:*"],
            },
            ["bill-rule"] = new SysBillRuleVo
            {
                Id = 1761400000000000001L,
                RuleCode = "TEST_LEAVE",
                RuleName = "请假单",
                Category = "business",
                Segments =
                [
                    new BillCodeSegment { Kind = "literal", Value = "QJ-" },
                    new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "daily" },
                ],
                UniqueFlag = "Y",
                Status = "0",
                Sort = 1,
                Example = "QJ-0001",
                CreateTime = new DateTime(2026, 11, 24, 2, 0, 0),
            },
            ["bill-rule-sequence"] = new SysBillRuleSequenceVo
            {
                RuleId = 1761400000000000001L,
                RuleCode = "TEST_LEAVE",
                RuleName = "请假单",
                SerialWidth = 4,
                Start = 1,
                Step = 1,
                CurrentValue = 12,
                CurrentPeriod = "20261124",
                MaxSerial = 9999,
                LastIssuedTime = new DateTime(2026, 11, 24, 2, 5, 0),
            },
            ["bill-code-preview"] = new BillCodePreviewVo
            {
                Code = "QJ-[deptCode]-0013",
                RuleCode = "TEST_LEAVE",
                Period = "20261124",
                Serial = 13,
                MissingVariables = ["deptCode"],
            },
            ["workflow-designer-save-none"] = new DesignerSaveBo
            {
                ExpectedRevision = "3",
                Definition = new DefJson { FlowCode = "leave", FlowName = "请假", NodeList = [] },
                Form = new DesignerSaveFormBo { Mode = "none" },
            },
            ["workflow-designer-save-online"] = new DesignerSaveBo
            {
                ExpectedRevision = "3",
                Definition = new DefJson
                {
                    FlowCode = "leave",
                    FlowName = "请假",
                    FormBinding = new WorkflowFormBindingDto { Kind = "ONLINE", FormId = "7001", FormVersionId = "7101" },
                    NodeList = [],
                },
                Form = new DesignerSaveFormBo
                {
                    Mode = "online",
                    FormId = "7001",
                    FormVersionId = "7101",
                    Schema = "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[]}",
                },
            },
            ["workflow-designer-save-business"] = new DesignerSaveBo
            {
                ExpectedRevision = "3",
                Definition = new DefJson
                {
                    FlowCode = "leave",
                    FlowName = "请假",
                    FormBinding = new WorkflowFormBindingDto { Kind = "BUSINESS", Route = "/workflow/leave/start" },
                    NodeList = [],
                },
                Form = new DesignerSaveFormBo
                {
                    Mode = "business",
                    Route = "/workflow/leave/start",
                    // 编辑态输入：不含 route，落库时由后端按绑定注入。
                    Descriptor = JsonSerializer.SerializeToElement(new
                    {
                        schemaVersion = 1,
                        engine = "business-descriptor",
                        fields = new object[]
                        {
                            new
                            {
                                field = "leaveDays", path = "leaveDays", title = "请假天数",
                                controlType = "inputNumber", valueType = "number", valueShape = "scalar",
                                allowedOperators = LeaveDaysOperators,
                                conditionable = true, permissionable = true, serverOwned = false,
                            },
                        },
                    }),
                },
            },
            ["ai-agent-compare"] = R.Ok(new SysAiAgentVersionCompareResult(
                1700000000000000001L,
                1,
                "base-hash",
                1700000000000000002L,
                2,
                "target-hash",
                [
                    new SysAiAgentConfigDiff("$.parameters.temperature", "changed",
                        JsonSerializer.SerializeToElement(0.2),
                        JsonSerializer.SerializeToElement(0.7)),
                    new SysAiAgentConfigDiff("$.knowledge.ids", "changed",
                        JsonSerializer.SerializeToElement(KnowledgeIdsBase),
                        JsonSerializer.SerializeToElement(KnowledgeIdsTarget))
                ])),
            // 交互运行 SSE 控制帧负载（AiChatController 下发 data）：run / input_accepted / stopped / end，
            // 事件名为 SSE event 字段；此处锁定 data 序列化形态，防止重构中悄悄改字段名。
            ["sse-run"] = new { runId = 1700000000000000001L, sessionId = (string?)null },
            ["sse-input_accepted"] = new { runId = 1700000000000000001L, status = AiChatRunStatuses.Running, appendedCount = 2 },
            ["sse-stopped"] = new { runId = 1700000000000000001L, status = AiChatRunStatuses.Stopped },
            ["sse-end"] = new { runId = 1700000000000000001L, status = AiChatRunStatuses.Completed },
        };
    }

    [Fact]
    public void 黄金报文应与基线一致()
    {
        var options = JsonOptions();
        var samples = BuildSamples()
            .ToDictionary(pair => pair.Key,
                pair => (JsonNode?)JsonNode.Parse(JsonSerializer.Serialize(pair.Value, options)),
                StringComparer.Ordinal);

        if (OpenApiSurface.UpdateMode)
        {
            OpenApiSurface.WriteBaseline(BaselineFile, new JsonObject(samples));
            return;
        }

        var baseline = OpenApiSurface.TryReadBaseline(BaselineFile);
        if (baseline is null)
        {
            OpenApiSurface.WriteBaseline(BaselineFile, new JsonObject(samples));
            Assert.Fail($"基线缺失，已生成 Baselines/{BaselineFile}；请审查内容后提交，再执行门禁。");
        }

        var failures = new List<string>();
        foreach (var (name, actual) in samples)
        {
            var expected = baseline![name];
            if (expected is null)
            {
                failures.Add($"缺少基线样本：{name}");
                continue;
            }

            if (!JsonNode.DeepEquals(expected, actual))
            {
                failures.Add($"{name} 报文变更：\n    期望 {expected.ToJsonString()}\n    实际 {actual?.ToJsonString()}");
            }
        }

        Assert.True(failures.Count == 0, "黄金报文契约出现变更：\n  " + string.Join("\n  ", failures));
    }

    /// <summary>
    /// 大数转字符串与日期格式是契约硬约束，单独断言防止被基线「一起重生」放过。
    /// 日期实际契约为 ISO 8601（浮空值无后缀、Utc 带 Z），与 DateTimePipelineTests/JsonPipelineTests 一致；
    /// 「yyyy-MM-dd HH:mm:ss」的格式差异以日期时间约定小节为准。
    /// </summary>
    [Fact]
    public void 大数与日期格式应符合契约()
    {
        var options = JsonOptions();
        var json = JsonSerializer.Serialize(
            new GoldenRow { Id = 1700000000000000001L, Name = "a", CreateTime = new DateTime(2026, 11, 19, 10, 30, 5) },
            options);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("1700000000000000001", document.RootElement.GetProperty("id").GetString());
        // ISO 8601：Kind=Unspecified（日历/浮空值）输出无偏移的 ISO 串，不再使用源端空格格式
        Assert.Equal("2026-11-19T10:30:05.000", document.RootElement.GetProperty("createTime").GetString());
        // 全局忽略 null：Remark 不出现
        Assert.False(document.RootElement.TryGetProperty("remark", out _));
    }

    [Fact]
    public void LoginVo应为snake_case契约()
    {
        var json = JsonSerializer.Serialize(new LoginVo { AccessToken = "a" }, JsonOptions());
        using var document = JsonDocument.Parse(json);
        Assert.True(document.RootElement.TryGetProperty("access_token", out _));
        Assert.False(document.RootElement.TryGetProperty("accessToken", out _));
    }
}
