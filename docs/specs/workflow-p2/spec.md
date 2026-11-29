# Spec：工作流 P2 全量能力（抄送人 / 办理人 / 自动化 / 模拟运行 / 字段权限 / 版本对比）

> 2026-11-29 替代说明：本文既有抄送、办理人、自动化、模拟、字段权限与版本对比能力继续有效；「不实现表单设计器」「无表单字段模型」边界已被 `docs/workflow-form-process-integration-plan.md` v2.0 替代。后续 Schema 驱动模拟、字段驱动办理人和版本差异按该文档实施。

> 状态：已实施（T01–T14 完成，真实 E2E 通过）
> 定位：工作流 P2 能力的最终设计规格
> 前置 Spec：`docs/specs/workflow-designer-ux/spec.md`（P0/P1 已完成；本文替代其「P2 仅占位」边界）
> 交付口径：P2 全量（P2-01～P2-06）+ 真实端到端联调；不新增在线表单设计器、不新增可视化连接器市场。

---

## 1. 目标

把设计器里已被禁用占位的四类能力真正接通到运行时，并补齐两项设计态能力：

| 编号 | 能力 | 结果 |
|---|---|---|
| P2-01 | 抄送人节点 | 设计期配置抄送人，流转经过该节点时自动写入 `flow_user.type=4` 并推送站内消息，不产生待办 |
| P2-02 | 办理人节点（只填单） | 产生真实待办，办理人只能提交表单前进，不能通过/退回跳过 |
| P2-03 | 自动化/连接器 | 经过节点时按配置执行 HTTP / 设置变量 / 发消息三类动作，成功后自动前进 |
| P2-04 | 设计态模拟运行 | 只读 dry-run：按输入变量推演路径、命中分支与各节点办理人 |
| P2-05 | 字段级表单权限 | 节点配置字段级 `隐藏/只读/可编辑`，随任务表单加载接口下发 |
| P2-06 | 版本对比 | 当前文档与历史版本的结构化只读 diff，不支持合并 |

验收口径：前端可完成「插入 → 配置 → 保存 → 模拟 → 发布」；后端可完成「发起 → 抄送落库 → 办理人提交 → 自动化执行 → 结束」；版本对比可定位节点/条件差异。

---

## 2. 不可变约束

### 2.1 既有契约红线（继续保持不变）

- `DefJson / NodeJson / SkipJson` 字段名、`nodeType 0-5`、`permissionFlag`（`@@`、`${initiator}`、`role:/dept:/post:`、`#{@bean...}`）、`nodeRatio`、`skipCondition`、`anyNodeSkip`。
- `flow_task` / `flow_his_task` / `flow_user` 表结构不新增列；节点种类与扩展配置统一放 `node.ext`。
- 已发布定义只读；已产生实例的版本禁止原地编辑，只能复制新版本。

### 2.2 P2 新增约束

- 节点种类标记固定为 `node.ext` 中的 `{ code: "NodeKindEnum", value: "cc" | "recipient" | "automation" }`；**缺省 = 审批人**，保证旧定义零迁移。
- 自动化不引入脚本引擎：只允许 `http`、`variable`、`message` 三种动作；`http` 仅支持 `GET/POST/PUT/DELETE`，超时 10s，禁止访问回环/内网地址段（`127.0.0.0/8`、`10.0.0.0/8`、`172.16.0.0/12`、`192.168.0.0/16`、`169.254.0.0/16`、`::1`、`fc00::/7`、`fe80::/10`）。
- 字段权限不新增表：节点 `ext.FormFieldPermissionEnum` 存 JSON 对象 `{ "字段键": "hidden|readonly|editable" }`，随任务表单接口下发；不实现表单设计器。
- 版本对比只读，不做合并、不做回滚写入；回滚仍走既有「复制版本」。

---

## 3. 后端设计

### 3.1 节点种类解析（新增）

**文件**：`backend/modules/RuoYi.Modules.Workflow/Application/WorkflowNodeKindConfig.cs`（新增）

```csharp
public static class WorkflowNodeKindConstants
{
    public const string EXT_CODE = "NodeKindEnum";
    public const string APPROVAL = "approval";
    public const string CC = "cc";
    public const string RECIPIENT = "recipient";
    public const string AUTOMATION = "automation";
}

public sealed record WorkflowNodeKindConfig(string Kind)
{
    public bool IsCc => Kind == WorkflowNodeKindConstants.CC;
    public bool IsRecipient => Kind == WorkflowNodeKindConstants.RECIPIENT;
    public bool IsAutomation => Kind == WorkflowNodeKindConstants.AUTOMATION;
    public bool IsApproval => Kind == WorkflowNodeKindConstants.APPROVAL;

    public static WorkflowNodeKindConfig Parse(FlowNode node);
}
```

- 复用 `WorkflowNodeEventConfig.ReadExt(node.Ext)`，大小写不敏感；空值/未知值归一为 `approval`。
- 未知值不报错（保证前向兼容），但模拟运行会把它按审批人处理并在结果里标注。

### 3.2 引擎流转：穿透节点

**文件**：`Application/WarmFlowEngine.cs`（修改）

新增私有方法：

```csharp
/// 把 cc/automation 节点就地执行并继续向后解析，返回真正需要阻塞的节点（审批人/办理人/事件/结束）。
private async Task<IReadOnlyList<FlowNode>> ResolveBlockingNodesAsync(
    FlowDefinition definition, FlowInstance instance, IReadOnlyList<FlowNode> nodes,
    IReadOnlyList<FlowSkip> skips, IReadOnlyList<FlowNode> candidates,
    IReadOnlyDictionary<string, object?> variables, string handler, CancellationToken ct)
```

算法：

1. 以 `candidates` 为队列种子，`visited` 防环（最多 200 个节点，超限抛「流程存在环路」）。
2. 节点 `IsCc`：调用新增 `AddNodeCopyRecordsAsync`，然后沿 `PASS` 解析后继（`WorkflowPath.ResolveNextNode` + `ExpandGateway`）入队。
3. 节点 `IsAutomation`：调用 `WorkflowAutomationExecutor.ExecuteAsync`，然后同 2 入队。
4. 其它节点（含结束、事件、审批、办理人）直接加入结果。

接入点：

- `CompleteAsync`（约 231 行后）：`completion.NextNodes` 仅在 `!reject` 时穿透；`targetNode` 改为穿透后第一个阻塞节点；后续 `betweenNodes`、实例当前节点、监听器上下文统一使用穿透结果。
- `AdvanceAfterAutoPassAsync`（约 1021 行后）：`nextNodes` 穿透后再计算 `betweenNodes` / 结束。
- `StartAsync` 不穿透（首个节点是申请人，必须人工发起）。

### 3.3 抄送落库

**文件**：`Application/WarmFlowEngine.cs`（新增私有方法，复用 `AddCopyRecordsAsync` 的写法）

```csharp
private async Task AddNodeCopyRecordsAsync(FlowDefinition definition, FlowInstance instance,
    FlowNode node, IReadOnlyDictionary<string, object?> variables, CancellationToken ct)
```

- 解析 `node.PermissionFlag`；为空或解析失败时**跳过抄送但不阻断流程**（记录 warning 日志）。
- 写 `FlowHisTask`：`TaskId = 0`、`NodeCode/NodeName/NodeType` 取节点、`SkipType = NONE`、`FlowStatus = copy`、`Message = 【抄送给】张三、李四`、`Collaborator = 逗号分隔 id`。
- 写 `FlowUser(Type = "4", Associated = copyHis.Id)`。
- 复用 `IMessageService.PublishMessageAsync` 推送，跳转 `WorkflowConstants.TASK_COPY_PATH`。
- 「我的抄送」查询已按 `flow_user.type=4 + processed_by` 关联 `flow_his_task`，无需改查询。

### 3.4 办理人节点语义

- 仍生成 `flow_task`（阻塞），办结复用 `CompleteAsync` 的 PASS 路径。
- `CompleteAsync` 前置校验：当前节点 `IsRecipient` 且 `SkipType == REJECT` → 抛 `DomainException("办理人节点只能提交，不能退回或驳回")`。
- `FlowTaskVo` 新增 `NodeKind`（string?），任务详情接口按节点 ext 回填；列表接口保持为空（不额外 join）。
- 发布前校验 `FlowDefinitionRules.FindNodesMissingAssignee` 排除 `automation` 节点（无需办理人）。

### 3.5 自动化/连接器

**新增文件**：
- `Application/WorkflowAutomationConfig.cs`：解析 `ext.AutomationEnum`（JSON 数组字符串）。
- `Application/WorkflowAutomationExecutor.cs`：执行动作。

配置契约：

```json
[
  { "type": "http", "method": "POST", "url": "https://example.com/hook",
    "headers": { "X-Token": "..." }, "body": "{\"id\":\"${businessId}\"}" },
  { "type": "variable", "key": "auditResult", "value": "auto" },
  { "type": "message", "userIds": "1,2", "content": "流程已进入自动化节点" }
]
```

执行语义：

- `http`：`IHttpClientFactory` 创建客户端，`AllowAutoRedirect=false`；请求前做 Scheme/私网地址校验；非 2xx 抛 `DomainException($"[{节点名}]自动化 HTTP 调用失败：{status}")`。
- `variable`：写回 `variables[key]`（随后由引擎持久化到 `flow_instance.variable`）。
- `message`：`IMessageService.PublishMessageAsync`，接收人解析失败则跳过该动作。
- 任一动作失败即抛错回滚（fail-fast），不做静默降级。
- `WorkflowModule.cs` 注册 `services.AddHttpClient()`；执行器 Scoped。

### 3.6 设计态模拟运行

**新增**：`Application/WorkflowSimulationQueries.cs` + `Dtos/WorkflowP2Dtos.cs`

接口：`POST /workflow/definition/{id}/simulate`（权限 `workflow:definition:query`）

请求：

```json
{ "variables": { "amount": 1200, "leaveDays": 3 } }
```

响应：

```json
{
  "success": true,
  "message": null,
  "steps": [
    { "nodeCode": "apply", "nodeName": "发起人", "nodeKind": "approval", "action": "apply",
      "approvers": [{ "userId": 1, "nickName": "管理员" }], "condition": null, "warning": null },
    { "nodeCode": "gw1", "nodeName": "条件分支开始", "nodeKind": "approval", "action": "branch",
      "condition": "spel@@#{#amount > 1000}", "approvers": [], "warning": null },
    { "nodeCode": "cc1", "nodeName": "抄送财务", "nodeKind": "cc", "action": "cc",
      "approvers": [{ "userId": 2, "nickName": "财务" }], "condition": null, "warning": null },
    { "nodeCode": "end", "nodeName": "结束", "nodeKind": "approval", "action": "end",
      "approvers": [], "condition": null, "warning": null }
  ]
}
```

实现：

1. 读取定义、节点、跳转；从开始节点 → 申请人 → PASS 后继开始遍历。
2. 网关按 `WorkflowPath.ExpandGateway` 展开；每个命中分支输出一条 `branch` 步骤（含条件原文）。
3. 节点种类映射：`cc` → 解析抄送人；`recipient/approval` → `WorkflowAssigneeService.ResolveAsync`；`automation` → 不解析人，输出动作条数。
4. 办理人解析失败不中断模拟：写 `warning`，`approvers` 为空，继续沿 PASS 走。
5. 命中结束节点即停止；`visited` 防环；最大 200 步。
6. 只读：不写实例/任务/用户/事件表。

### 3.7 字段级表单权限

**文件**：
- `Dtos/WarmFlowDesignerDtos.cs`：`FlowExecuteVo` 增加 `NodeKind`、`FieldPermissions`。
- `ReadModels/WarmFlowDesignerQueryHandlers.cs`：`GetTaskFormQueryHandler` / `GetHisTaskFormQueryHandler` 读取节点 `ext.FormFieldPermissionEnum` 并反序列化为 `IReadOnlyDictionary<string,string>`。

规则：

- 值只接受 `hidden | readonly | editable`，非法值归一为 `editable`。
- 未配置返回空对象，前端按可编辑处理。
- 历史任务按 `flow_his_task.NodeCode` 回查节点；节点已删除时返回空。

### 3.8 种子与权限

- 不新增菜单/字典；模拟运行复用 `workflow:definition:query`，自动化无独立权限点。
- 若 `ContractTests` 权限目录基线因新增端点需要更新，按仓库既有 `tools/contract-gate.ps1 -UpdateBaseline` 流程审查后提交。

---

## 4. 前端设计

### 4.1 模型与序列化

| 文件 | 变更 |
|---|---|
| `mimic/model/types.ts` | 新增 `NodeKind = 'approval' \| 'cc' \| 'recipient' \| 'automation'`；`ApprovalStep` 增加 `nodeKind?: NodeKind`、`automation?: AutomationAction[]`；`InsertKind` 增加三类；新增 `createNodeStep(kind)` |
| `mimic/model/parse.ts` | 读取 `ext.NodeKindEnum` → `nodeKind`；读取 `ext.AutomationEnum` → `automation`（JSON 解析失败时保留原串并给 warning） |
| `mimic/model/serialize.ts` | 非审批节点写 `NodeKindEnum`；`automation` 写 `AutomationEnum`（`JSON.stringify`，不是 `[object Object]`）；空动作列表不写 |
| `mimic/model/validate.ts` | `cc` 必须配置抄送人；`recipient` 必须配置办理人；`automation` 至少一个动作；`automation` 的 `http.url` 必填且以 `http(s)://` 开头 |
| `mimic/model/summary.ts` | 新增节点种类标签与摘要（抄送 N 人 / 办理人 N 人 / N 个自动化动作） |

`AutomationAction`：

```ts
type AutomationAction =
  | { type: 'http'; method: 'GET' | 'POST' | 'PUT' | 'DELETE'; url: string; headers?: Record<string, string>; body?: string }
  | { type: 'variable'; key: string; value: string }
  | { type: 'message'; userIds: string; content: string };
```

### 4.2 插入与卡片

| 文件 | 变更 |
|---|---|
| `mimic/components/NodePalette.vue` | 启用「抄送人 / 办理人 / 自动化」；「连接器」并入自动化（同一 kind，提示“HTTP 连接器”）；最近使用白名单扩展 |
| `mimic/components/ApprovalCard.vue` | 按 `nodeKind` 切换标题/类型色/badge/空态文案；`cc` 空态“＋ 请选择抄送人”；`recipient` 空态“＋ 请选择办理人”；`automation` 显示动作数、无选人入口 |
| `mimic/components/NodeCardShell.vue` | 复用现有 `tone`：`cc` 蓝、`automation` 紫；无结构变更 |

### 4.3 属性面板

新增 `mimic/panels/NodeKindPanel.vue`（cc / recipient / automation 共用壳）：

- Header：类型名 + 节点名可编辑 + 错误数。
- 抄送人：`PersonRuleMenu` + 已选标签 + 人员选择器。
- 办理人：同上，并提示“只填单，不可审批”。
- 自动化：
  - 动作列表（新增/删除/上移/下移）。
  - `http`：方法 Select、URL、Headers 键值、Body 文本域。
  - `variable`：key、value。
  - `message`：接收人 id 串、内容。
- 高级：节点编码、表单路径、监听器、扩展属性（复用现有字段逻辑）。
- 固定 Footer：删除节点（确认）+ 完成。

`ApprovalNodePanel.vue` 增加「字段权限」折叠区（仅 `formCustom=Y` 或定义级表单启用时显示）：

- 行：字段键（Input）+ 权限（Select：可编辑/只读/隐藏）+ 删除。
- 写回 `ext.FormFieldPermissionEnum = JSON.stringify(map)`；空 map 删除该键。

`MimicDesigner.vue`：

- `panelComponent`：`step.nodeKind` 非 approval 时返回 `NodeKindPanel`，否则 `ApprovalNodePanel`。
- `insert`：支持 `cc/recipient/automation`。
- `regenerateStep`：复制时保留 `nodeKind` / `automation`。

### 4.4 模拟运行

- `api/workflow/definition/index.ts`：新增 `workflowDefinitionSimulate(id, variables)`。
- 新增 `mimic/components/SimulateDrawer.vue`：左侧变量键值编辑（预填条件中出现的变量）+“运行”，右侧步骤时间线（类型色、办理人姓名、命中条件、warning）。
- `DesignerHeader.vue` 增加“模拟”入口（桌面直接显示，移动端进 `⋯`）；`MimicDesigner.vue` 负责打开 Drawer 并传当前 `definitionId`；未保存时提示先保存。

### 4.5 版本对比

- 新增 `mimic/components/VersionDiffDrawer.vue`：props `base: FlowDocument`、`target: FlowDocument`、`targetLabel`；输出：
  - 流程属性变化（名称/分类/表单/监听器）。
  - 节点新增/删除/修改（名称、种类、办理人、协作方式、票签、驳回、表单、自动化动作数）。
  - 分支条件新增/删除/修改、顺序变化。
  - 只读，无合并按钮。
- `VersionSelect.vue` 每行增加“对比”按钮，emit `compare(id)`。
- `MimicDesigner.vue`：`handleVersionCompare(id)` → `queryDefById` → `parseDefinition` → 打开 `VersionDiffDrawer`；解析失败提示。

### 4.6 能力说明收口

- `designer-capability-dialog.vue`：移除“抄送/办理人/自动化/模拟运行/字段权限/版本对比待立项”文案，改为当前能力边界（自动化仅三类动作、字段权限无表单设计器、版本对比不支持合并）。

---

## 5. 关键决策

| # | 决策 | 理由 |
|---|---|---|
| D1 | 节点种类放 `ext.NodeKindEnum`，不新增 `nodeType` | `nodeType 0-5` 是契约红线；ext 已支持事件/变量/按钮权限 |
| D2 | 抄送/自动化节点“穿透”，不生成待办 | 与钉钉一致；避免伪待办污染待办列表 |
| D3 | 抄送解析失败不阻断流程 | 抄送是通知性能力，不能阻塞主流程 |
| D4 | 自动化 fail-fast | 配置错误必须暴露，避免静默跳过业务动作 |
| D5 | 模拟运行只读、复用运行时路径解析 | 保证“模拟=真实”的一致性 |
| D6 | 字段权限用 JSON 元数据而非新表 | 无在线表单设计器，先建立前后端契约 |
| D7 | 版本对比纯前端 | 后端已有版本详情，避免新增 diff 接口 |

---

## 6. 验证

### 6.1 后端门禁

```powershell
cd backend
dotnet build RuoYi.Net.slnx
dotnet test tests/RuoYi.ArchTests
dotnet test tests/RuoYi.ContractTests
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
dotnet test tests/RuoYi.Modules.Workflow.Tests
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests|FullyQualifiedName~AuthenticationExtensionsTests|FullyQualifiedName~CurrentUserScopeMiddlewareTests|FullyQualifiedName~SensitivePipelineTests|FullyQualifiedName~RepeatSubmitMiddlewareTests|FullyQualifiedName~DateTimePipelineTests|FullyQualifiedName~OperLogMiddlewareTests|FullyQualifiedName~WebPipelineTests|FullyQualifiedName~ForwardedHeadersTests|FullyQualifiedName~ClientIdCheckMiddlewareTests"
```

新增后端单测（`tests/RuoYi.Modules.Workflow.Tests`）：

- `WorkflowNodeKindConfigTests`：空 ext / cc / recipient / automation / 未知值。
- `WorkflowAutomationConfigTests`：三类动作解析、非法 JSON、私网地址拒绝。
- `WorkflowSimulationTests`：条件命中分支、抄送穿透、办理人解析失败降级为 warning、防环。

### 6.2 前端门禁

```powershell
cd frontend/admin
pnpm typecheck
pnpm test:unit
pnpm build
pnpm eslint <本次改动文件>
```

新增/更新单测：

- `model/__tests__/node-kind.test.ts`：ext 往返（parse→serialize 幂等）、automation JSON 不被逗号拆分破坏。
- `model/__tests__/version-diff.test.ts`：新增/删除/修改/条件变更。
- `components/__tests__/node-palette.test.ts`：四类节点可插入。

### 6.3 真实 E2E

环境：`dotnet run --project hosts/RuoYi.AppHost`（或本机 MySQL/Redis）；`frontend/admin` 的 `/dev-api` 指向 `http://127.0.0.1:5000`。

脚本化验收（登录 admin）：

1. 新建流程 → 设计器：审批人（部门负责人）→ 抄送人（指定成员）→ 办理人（指定成员）→ 条件分支（金额 > 1000 / 其他）→ 自动化（`variable` 动作）→ 结束。
2. 模拟运行：`amount=1200` 命中高额分支，步骤含抄送人与办理人姓名。
3. 保存 → 发布；列表可见已发布；复制为新版本，版本对比显示节点/条件差异。
4. 发起（TestLeave 或 `/workflow/task/startWorkFlow`）→ 审批通过 → 验证：
   - 抄送人“我的抄送”出现记录（`flow_user.type=4`）；
   - 办理人待办可由指定用户提交，提交后流程前进；
   - 自动化 `variable` 写入实例变量（`GET /workflow/instance/...` 可见）；
   - `execute/load/{taskId}` 返回 `fieldPermissions`。
5. 刷新页面，草稿/版本/问题抽屉无回归。

---

## 7. 非目标

- 不新增在线表单设计器与表单字段模型管理；字段权限按“键值元数据”落地。
- 不做可视化连接器市场、不做自定义脚本、不做定时自动化编排。
- 不做版本合并/回滚写入。
- 不改 `flow_task` / `flow_his_task` / `flow_user` 表结构。

---

## 8. 交付物

1. 后端：节点种类配置、引擎穿透、抄送落库、办理人约束、自动化执行器、模拟运行接口、字段权限下发。
2. 前端：四类节点插入/卡片/面板、模拟运行抽屉、版本对比抽屉、字段权限编辑。
3. 测试：后端 3 组单测 + 前端 3 组单测。
4. 文档：本 Spec。
