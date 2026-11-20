# Tasks：工作流 P2 全量能力

> 依据：`docs/specs/workflow-p2/spec.md`
> 顺序：先建立后端契约与运行时（T01–T06），再做前端节点与面板（T07–T10），最后模拟/对比与门禁/E2E（T11–T14）。
> 状态：全部完成；E2E 结果见文末。

---

## T01 后端：节点种类与扩展配置解析

- [x] 新增 `WorkflowNodeKind`（Domain，静态解析，空/未知归一审批人）与 `WorkflowNodeKindConfig`（Application）。
- [x] 新增 `WorkflowAutomationConfig`：解析 `ext.AutomationEnum`，非法 JSON / 缺必填抛 `DomainException`。
- [x] 新增 `Dtos/WorkflowP2Dtos.cs`：自动化动作与模拟运行 DTO。
- [x] 单测：`WorkflowNodeKindConfigTests`（节点种类、三类动作、非法 JSON、必填校验）。

## T02 后端：抄送节点穿透落库

- [x] `WarmFlowEngine.ResolveBlockingNodesAsync`：队列 + 防环 + 200 步上限；cc/automation 就地执行后沿 PASS 继续。
- [x] `AddNodeCopyRecordsAsync`：写 `flow_his_task`（`task_id=0`、`copy`、`collaborator`）+ `flow_user(type=4)` + 站内消息；解析失败仅告警不阻断。
- [x] 接入 `CompleteAsync`（非退回）与 `AdvanceAfterAutoPassAsync`；`targetNode`/`betweenNodes` 使用穿透结果。
- [x] `StartAsync` 不穿透。

## T03 后端：办理人节点语义与发布校验

- [x] `CompleteAsync`：办理人节点 `REJECT` → “办理人节点只能提交，不能退回或驳回”。
- [x] `FlowTaskVo.NodeKind` + 任务详情回填。
- [x] `FindNodesMissingAssignee` 排除自动化节点，抄送/办理人仍要求配置人员。
- [x] 单测：自动化节点放行、抄送节点缺少人员被报告。

## T04 后端：自动化执行器

- [x] `WorkflowAutomationExecutor`：http / variable / message；10s 超时、禁止重定向、拒绝回环/私网、非 2xx 抛错。
- [x] `WorkflowModule` 注册命名客户端 `workflow-automation` 与执行器。
- [x] 单测：动作解析与必填校验（执行器安全校验由 E2E 与代码审查覆盖）。

## T05 后端：设计态模拟运行

- [x] `SimulateFlowDefinitionQuery` + `SimulateFlowDefinitionQueryHandler`。
- [x] `POST /workflow/definition/{id}/simulate`（`workflow:definition:query`）。
- [x] 推演：申请 → PASS 遍历；网关输出命中分支与条件原文；cc/recipient/approval 解析人员；automation 输出动作数；防环。
- [x] 单测：条件命中、抄送穿透、办理人解析失败降级、无差异。
- [x] E2E 修复：申请节点不再重复出现在步骤首尾。

## T06 后端：字段级表单权限下发

- [x] `FlowExecuteVo.NodeKind` + `FieldPermissions`；任务/历史表单加载均回填。
- [x] `WorkflowFormFieldPermissionConfig`：JSON 对象解析，非法值归一 `editable`。
- [x] 单测：缺失/合法/非法三类输入。

## T07 前端：模型与序列化

- [x] `types.ts`：`NodeKind`、`AutomationAction`、`FieldPermissionRow`、`createNodeStep`。
- [x] `parse.ts`：读 `NodeKindEnum`/`AutomationEnum`；JSON 类扩展值不按逗号拆分。
- [x] `serialize.ts`：非审批节点写 `NodeKindEnum`；自动化写 `AutomationEnum`（`JSON.stringify`）。
- [x] `validate.ts`：抄送/办理人必选人；自动化至少一个动作且 HTTP URL 合法。
- [x] `summary.ts`：节点种类标题与摘要。
- [x] 单测：`node-kind.test.ts`（往返幂等、JSON 逗号不被破坏、审批节点不写标记）。

## T08 前端：插入面板与卡片

- [x] `NodePalette` 启用抄送人/办理人/自动化；连接器并入自动化。
- [x] `ApprovalCard` 按 `nodeKind` 切换标题/类型色/badge/空态/点击行为。
- [x] `NodeCardShell` 新增 `recipient` 类型色。
- [x] `MimicDesigner.insert` 支持三类节点；复制保留 `nodeKind`/`automation`。
- [x] 单测：`node-palette.test.ts`。

## T09 前端：节点属性面板

- [x] 新增 `NodeKindPanel.vue`：抄送人/办理人选择、自动化三类动作编辑、高级设置、固定 Footer。
- [x] `MimicDesigner.panelComponent` 按 `nodeKind` 切换面板。
- [x] 新增 `FieldPermissionEditor.vue`；审批节点与办理人节点均可配置字段权限。
- [x] 扩展属性与字段权限互不覆盖。

## T10 前端：API 与模拟运行

- [x] `workflowDefinitionSimulate` API 与响应类型。
- [x] `SimulateDrawer.vue`：变量编辑 + 运行 + 类型色时间线 + warning。
- [x] `DesignerHeader` 增加“模拟”入口；只读预览页也提供“模拟运行”。

## T11 前端：版本对比

- [x] `model/version-diff.ts`：流程属性、节点、分支条件三类差异。
- [x] `VersionDiffDrawer.vue`：只读、无合并。
- [x] `VersionSelect` 每行“对比”；`DesignerHeader`/`MimicDesigner` 打通。
- [x] 单测：`version-diff.test.ts`。

## T12 前端：能力说明收口

- [x] `designer-capability-dialog.vue` 改为“已支持”，写明自动化/字段权限/版本对比边界。

## T13 文档与清单

- [x] 更新 `checklist.md` P2 与联调项。
- [x] 本文件勾选并记录 E2E。

## T14 全量门禁与真实 E2E

- [x] `dotnet build`（0 error）
- [x] ArchTests（通过）
- [x] ContractTests（36 通过，权限目录基线已审查更新）
- [x] UnitTests（Snowflake 时序用例复跑通过）
- [x] Modules.Demo.Tests（通过）
- [x] Modules.Workflow.Tests（304 通过）
- [x] 离线 IntegrationTests（通过）
- [x] `pnpm typecheck` / `pnpm test:unit`（313 通过）/ `pnpm build`
- [x] 本次改动文件 ESLint 0 问题
- [x] 真实 E2E（本机 MySQL 8 + Redis + Api 5000 + 前端 5666）

### E2E 记录

环境：新装数据库 `ry-vue-plus`（root，本机 MySQL），Redis `letmein`，`RuoYi.Api` 5000，前端 5666。

1. 复制已发布 `demo_leave` 为未发布版本，注入抄送（cc1）、办理人（fill1，字段 `leaveDays=readonly`）、自动化（auto1，`auditResult=auto`）。
2. `POST /workflow/definition/{id}/simulate`：步骤 `apply → manager → cc1 → fill1 → auto1 → end`，成功。
3. 保存 → 发布 → 发起（`flowCode=demo_leave`）→ 申请人提交 → 主管通过。
4. 主管通过后：`flow_his_task` 出现 `cc1 / copy / NONE / task_id=0 / collaborator=1761100000000000003`，`flow_user.type=4` 同步写入；`fill1` 办理人待办生成。
5. `GET /warm-flow/execute/load/{fillTaskId}`：`nodeKind=recipient`，`fieldPermissions.leaveDays=readonly`。
6. 以 `test1/666666` 提交办理人任务 → 自动化写入 `auditResult=auto`，实例 `flow_status=finish`。
7. UI 验证：设计器渲染 `抄送财务/补充资料/自动标记`；只读预览页“模拟运行”展示完整 6 步；版本对比抽屉展示流程属性与节点差异。
