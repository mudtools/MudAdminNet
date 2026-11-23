# 工作流模块缺陷修复与能力完善方案

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

- 版本：**v2.0（2026-11-19，评审修订 + 实施回填）**
- 依据：v1.0 方案 +《RuoYi.Modules.Workflow 架构评审报告》（2026-11-19）
- 定位：`dotnet10-milestone-plan.md` **M5（工作流切流，2027-05-07 Gate）的切流前质量收口**
- 范围：`backend/modules/RuoYi.Modules.Workflow`（含 `JobWorker` 调度接线、`ReadModels` 查询口径、`db/` 索引脚本）
- 非范围：设计器前端实现、Java 源端语义变更、跨栈双跑回调适配器
- 前置约束（本次新增）：**项目尚未发布，不保留兼容层与过渡方案**——旧数据迁移、双写、灰度开关、静默降级一律不做，直接一次改到位。

---

## 0. 本次结论摘要

v1.0 提出的三条正确性链路（退回后待办不可见、并发无幂等、退回落点可能命中自己）经逐行代码复核**全部属实**，并已全部修复；评审另补充了 3 项 v1.0 未识别的缺陷、1 项用户感知缺口，并修正了 3 处不可落地的设计（见 §2.2 / §2.5）。

| 维度 | 评审结论 | 落地情况 |
|---|---|---|
| 产品 | 问题真实，严重度判断基本准确；补 1 项用户感知缺口（退回无通知）、下调 1 项误判（超时自动审批并非"默认开启"） | 已修 + 已补 |
| 架构 | 前后端闭环成立，改动全部落在模块内；零 DDL、零新增基础设施成立；但 v1.0 的"整批事务里 catch"改法不成立（嵌套回滚会吞掉外层） | 按修正方案实施 |
| 工程 | 消除 4 处重复口径（实例状态、退回算法、flow_user 过滤、申请人节点解析），不引入新抽象 | 已收敛 |
| 质量 | 12 条用例不足以覆盖 v1.0 自身列出的验收口径（挂起、改派、委派优先级、变量口径、级联清理无对应用例） | 新增 26 条用例并全绿 |

**门禁结果（2026-11-19 本仓实测）**

```text
dotnet build RuoYi.Net.slnx            0 error
tests/RuoYi.ArchTests                  35 / 35  通过
tests/RuoYi.UnitTests                  259 / 259 通过
tests/RuoYi.Modules.Demo.Tests         22 / 22  通过
tests/RuoYi.Modules.Workflow.Tests     247 / 247 通过（既有 221 条断言零修改，新增 26 条）
tests/RuoYi.IntegrationTests（离线子集）52 / 52  通过
```

---

## 1. 一页纸结论（修订版）

模块功能覆盖面已接近源端，架构分层与仓储边界干净。问题集中在**三条正确性链路未闭合**：

1. **退回后申请人看不到待办**：实例置 `back`，待办查询只认 `waiting`，流程实际卡死；
2. **并发无幂等**：任务关闭与事件触发都是无条件 `UPDATE ... WHERE id=`，双人同时办理 / 多节点同时扫描会重复审批、重复起流程；
3. **退回目标可能命中自己**：抄送与协作留痕共用 `flow_his_task`，退回落点算法未排除，会"退回到当前节点"。

三者全部**零 DDL、零新增基础设施**即可修复（`flow_event_wait` 的 `status`/`lock_owner`/`lock_until`/`version`/`retry_at`/`max_retry_count` 列在实体映射中已存在，只是从未使用）。

v1.0 的三批次（R1 止血 / R2 正确性 / R3 能力）在"未发布"约束下**合并为一次交付（本方案 D1）**：R1+R2 全部落地，R2 中原本"显式拒绝"的顺签改为保存期拒绝且不再保留降级路径；R3 的四项重型改造（真汇聚、顺签实现、快照权威化、引擎拆分）仍需业务决策，单列 §6。

---

## 2. 多维评审记录

### 2.1 产品视角

**问题真实性**：以"用户可观察行为"复核 v1.0 的角色 × 场景矩阵，三条 P0 全部可复现：

| 场景 | 复核结果 | 证据 |
|---|---|---|
| 被退回后重新提交 | 真实缺陷。实例 `back` + 待办查询硬编码 `waiting`，申请人列表为空 | `WarmFlowEngine.CompleteAsync` 退回分支置 `BACK`；`GetFlowTaskWaitPageQueryHandler` 过滤 `WAITING` |
| 两人同时点同意 | 真实缺陷。关闭为无条件更新且不看影响行数 | `FlowEngineRepository.DeleteTasksAsync` |
| 抄送/加签后退回 | 真实缺陷。`GetLatestBetweenHisTaskAsync` 只按 `NodeType + UpdateTime` 取最新，协作/抄送留痕同表同节点 | `WorkflowCooperate` 留痕与 `AddCopyRecordsAsync` 写入 `SkipType=NONE` |

**方案必要性**：均为"合法业务操作即卡死/重复审批"，属上线阻断项，无替代方案（不做则必须关闭退回能力）。

**业务完整性缺口（v1.0 遗漏，本次补）**：

1. **退回缺少用户通知**。v1.0 只修"待办可见"，但退回发生时申请人既没收到消息也没有系统提示；线上表现为"单据停在待办里没人知道"。→ 已在退回时按 `messageType` 给发起人推送「已退回」站内信（与办理弹窗的"通知方式"一致）。
2. **超时自动审批的定性有误**。v1.0 记为"默认语义危险、现状会静默通过审批"。实际语义是**节点 `ext.timeout` 显式配置才启用**，未配置不生成等待行，即已经是 opt-in。真正的风险在设计器缺少二次确认文案，属前端体验项，不改后端默认值（见 ADR-05 修订）。
3. **退回白名单需要产品口径**。"只能退回已办理节点"会把"退回到并列分支上未办理的节点"这类诉求挡掉。当前实现保留图中上游节点可达（`WorkflowPath.CollectAncestors`），既阻断"向前跳过审批"，也不误伤正常的回退路径。

**是否为当前能力下最优解**：是。三条 P0 均可用既有列/既有条件更新语义实现，无需引入分布式锁、状态机框架或新表；代价集中在读侧口径与落点算法。

### 2.2 系统架构师视角

**前后端闭环**：前端 `taskWaiting` / `allTaskWaiting` / `getBackTaskNode` / `completeTask` 的契约不变，改动全部在后端读侧口径、引擎落点与保存期校验；无 DTO 破坏性变更（`SaveWarmFlowDefinitionCommand` 只是新增一个业务拒绝分支）。

**架构合理性**：

- 幂等与抢占都落在**仓储条件更新**（`WHERE del_flag/status` + 影响行数），不需要引入 `IUnitOfWork` 直调，符合"仓储不注入工作单元"的既有约束；
- 判定函数下沉 `Domain/WorkflowPath`，引擎与查询侧共用，消除"前端拦住、后端不管"的读写漂移；
- 定义保护复用既有端口 `IFlowDefinitionRepository.HasInstanceAsync`，不新增端口。

**兼容性风险与修订**：

| v1.0 设计 | 复核问题 | 修订 |
|---|---|---|
| W-06「把整批包在一个事务里再 `catch` 继续」改成"逐行事务" | 只说了目标没说边界。本仓 `TransactionPipelineBehavior` 对 `ITransactionalCommand` 使用 `Propagation.Required` 深度计数，**内层失败会 `RollbackAsync` 把 `_depth` 清零并回滚整个外层事务**，若在外层 catch 里再写 RETRY，写不进去 | 外层扫描**不再声明事务**；`FireDueEventCommand` 独立成事务（失败整行回滚）；失败登记由扫描侧另起一次单行原子更新 |
| W-06-2「重试上限」直接读 `MaxRetryCount` | `UpdateEventWaitAsync` 从未写 `max_retry_count` 列，配置不落库，上限形同虚设（v1.0 未发现） | 补齐该列写入；未配置时默认 5 次 |
| W-08「保存前 `HasInstanceAsync` 拒绝」 | `OnlyNodeSkip=true` 分支同样执行"删节点/删跳转 + 重插"，只挡默认分支等于放行改写 | 保护对所有编辑分支生效 |
| W-09「入线 ≥2 且来源分属不同并行分支」 | 用"入线数"判定会误伤普通多入线节点（正常节点常有一条 PASS 入线 + 一条 REJECT 回退入线） | 改为"并行/包容网关两条分支的 PASS 可达集合在**非结束节点**相交即拒绝"：正面描述"只能各自收敛到结束节点"，无误伤 |
| W-10「对 skip_condition / node_ratio / permission_flag 全部试解析」 | `permission_flag` 可能是 `deptLeader`、`role:5`、`1,2,3` 等占位/标识，按表达式校验必然误伤 | 只校验 `skip_condition` 与票签表达式（`spel/snel/default` 前缀），`permission_flag` 不校验 |
| W-11「激活仅发起人或管理员」 | 定时启动/消息启动实例的 `CreateBy` 取定义创建人；审批人临时挂起也会被挡 | 与终止/作废统一为"发起人 / 当前办理人 / 管理员"三选一 |

**新发现（v1.0 未覆盖）**：

1. `StartAsync` 未显式写 `flow_instance.create_by`，依赖审计 AOP 的 `CurrentUserAmbient`；后台任务、消息启动、测试等无 ambient 用户场景下发起人为空，撤销/挂起权限判定与 `${initiator}` 回退全部失效。→ 发起时显式落库。
2. `DeleteInstancesCascadeAsync` 只清了 `flow_user.associated ∈ flow_task.id`，抄送权限行（`associated = flow_his_task.id`）成为孤儿，抄送列表会残留已删单据。→ 级联一并清理。
3. 级联删除不清理 `flow_event_wait`，单据删除后定时行继续被扫描并按 5 分钟间隔永久 RETRY。→ 随实例置 `CANCELLED`。

### 2.3 高级程序员视角（重复与冗余）

复核后收敛了 4 处重复，未新增抽象：

| 重复点 | 处理 |
|---|---|
| 实例"运行态"口径：引擎用 `WorkflowStatus.Running`，待办查询写死 `waiting`，实例分页用 `Running` | 待办查询统一改 `Running.Contains(...)`，字典集合本身不动（对外 `wf_business_status` 已固化） |
| 申请人节点解析：`WorkflowPath.ResolveApplyNode` 与 `FlowDefinitionRules.ResolveApplyNodeCode` 各写一份 | 后者委托前者 |
| 退回留痕过滤："审批类留痕"在引擎落点与查询侧「可退回节点」各写一份 | 统一排除 `SkipType=NONE` + `FlowStatus=copy`，两处口径一致 |
| `flow_user` 过滤：`LoadMyTaskIdsAsync` 手写、`WorkflowUrgeService`/抄送查询走仓储 | 明确口径：查询由 `del_flag` 全局过滤器统一排除（`FlowUser : LogicalDeleteEntity`），不再逐处手写；条件更新处显式过滤用于稳定语义 |

删除/避免了 3 类冗余：不再新增 `flow_task.version` 列（用 `del_flag` 条件更新等价表达）、不再为顺签保留"静默降级"分支（直接保存期拒绝）、不再为事件扫描保留"批事务 + catch 继续"的半提交结构。

**未做的事**：不对 `WarmFlowEngine`（1860 行）做职责拆分。拆分需要先有完整行为基线，本次新增用例正好是该基线，拆分放在 §6。

### 2.4 质量保障视角

v1.0 的 12 条用例方向正确，但有两处不可落地：

1. **"并发用例在 Sqlite 下可能假通过"只给了原则**。引擎内部没有可注入的暂停点，"两个 scope 并发"无法稳定命中"条件更新失败"分支（很可能一个请求在另一个提交后才 `GetTaskAsync`，走的是"任务不存在"分支）。→ **拆成两层**：仓储层断言 `CloseTaskAsync` 第一次 `true`、第二次 `false`（稳定覆盖条件更新）；再加一条双 scope 并行用例断言"恰好 1 次成功 + 1 条历史 + 1 份下游待办"。
2. **测试夹具与生产不同构**。原先模块测试只注册 `AddRuoYiInfrastructure + 模块`，**没有事务管道**，`ITransactionalCommand` 在测试里是自动提交，无法验证"失败整行回滚"。→ 夹具补 `AddRuoYiApplication()`，命令经 mediator 发送即具备真实事务边界。
3. 补齐 v1.0 验收里没有用例覆盖的项：挂起期间事件顺延、已结束实例不可挂起、改派留痕、委派/审批双重身份优先级、变量大小写口径、级联取消等待行与抄送孤儿、定义占用保护。

用例清单见 §5，全部落在 `tests/RuoYi.Modules.Workflow.Tests`。

### 2.5 对 v1.0 清单的复核修订

| 编号 | v1.0 判定 | 复核结论 | 依据 |
|---|---|---|---|
| W-01 退回后待办不可见 | P0 | **维持 P0，已修** | `i.FlowStatus == waiting` 写在 `!query.All` 分支内，与 `WorkflowStatus.Running` 自相矛盾 |
| W-02 全部待办缺运行态过滤 | P1 | **维持 P1，已修** | 运行态条件应提升为公共条件 |
| W-03 退回落点命中自己 | P0 | **维持 P0，已修** | 留痕未排除 `SkipType=NONE`/`copy`，且未排除当前节点 |
| V-01 会签后待办仍可见 | P0-2（待验证） | **降级为非缺陷**：`FlowUser` 继承 `LogicalDeleteEntity`，`del_flag` 全局过滤器已覆盖；只补回归断言 | `FreeSqlConfigurator` 的 `GlobalFilter.Apply<LogicalDeleteEntity>`；T-02 通过 |
| W-05 办理关闭幂等 | P0，改为零 DDL | **维持 P0，已修**；实现点从"改造 `DeleteTasksAsync`"修正为"新增 `CloseTaskAsync(taskId)`"——批量结束（终止/撤销/作废/失效）必须保持幂等，不能共用严格语义 | 新增端口方法 + `CloseTasksAsync(requireAllClosed)` |
| W-06 事件抢占/重试/单行事务 | P0 | **维持 P0，已修**；补 `max_retry_count` 落库缺陷 | 见 §2.2 表格 |
| W-07 任意跳转白名单 | P1 | **维持 P1，已修**；并补"退回目标只能是已办理/上游节点"，堵住借退回向前跳审批 | `WorkflowPath.EnsureSkipTargetAllowed` / `EnsureBackTargetAllowed` |
| W-08 定义占用保护 | P1 | **维持 P1，已修**；`OnlyNodeSkip` 分支一并保护 | `SaveWarmFlowDefinitionCommandHandler` |
| W-09 并行汇聚 | P0（降级为显式拒绝） | **维持，已修**；判定规则改为"可达集合相交" | `FlowDefinitionRules.EnsureParallelSplitOnly` |
| W-10 表达式预校验 | P1 | **维持 P1，已修**；范围收窄到跳转条件与票签表达式，并补短路口径 | `WorkflowCondition.Validate` / `ValidateExpression` |
| W-11 挂起语义 | P1 | **维持 P1，已修** | 统一 `DeferSuspendedEventAsync` + 激活权限/终态校验 |
| W-12 一致性小项 | P1 ×5 | **全部修复**；另新增发起人落库 | 见 §4.4 |
| W-13 可观测性 | P2 | **用结构化日志落地**（评审确认不需要新组件） | 扫描汇总行 + 退回停留时长 |
| 顺签 `@sequence` | R3 实现 | **R2 显式拒绝**已落地；实现仍列 §6（实现需处理退回/减签/lintener 改派，不应与本次混做） | `FlowDefinitionRules` 保存期拒绝 |
| 时区 | R3 | 维持 §6（未发布期无跨时区实例，先声明边界） | — |
| TestLeave 示例 | R3 | 维持 §6（本仓 `DemoModule` 同属示例，单独决策） | — |
| 引擎拆分 | R3 | 维持 §6（依赖本次行为基线） | — |

---

## 3. 架构能力盘点（复核后仍然成立）

| 现有能力 | 位置 | 本次用途 | 结论 |
|---|---|---|---|
| 事务管道 `ITransactionalCommand → IUnitOfWork` | `Application/Behaviors`、`Infrastructure/Persistence` | 单行事件处理独立提交/回滚 | 复用（注意嵌套回滚语义） |
| FreeSql 条件更新返回影响行数 | `FlowEngineRepository` 全部方法 | 幂等关闭 / 事件抢占 | 复用，零 DDL |
| `flow_event_wait` 的 `status`/`lock_owner`/`lock_until`/`version`/`retry_at`/`max_retry_count` | `Domain/FlowEventWait.cs` + `WorkflowEntityMappings` | 分布式抢占与重试上限 | 列已存在，本次启用 |
| `LogicalDeleteEntity` 全局过滤器 | `FreeSqlConfigurator` | 统一 `del_flag` 口径 | 已验证覆盖 `FlowUser`/`FlowTask` |
| `ISystemDirectory` / `IMessageService` | `Api.Contracts` | 办理人解析、退回通知 | 不变 |
| Sqlite 真实映射集成夹具 | `tests/.../FlowEngineSqliteTests.cs` | 全部回归用例 | 复用并补事务管道 |
| ArchTests 分层门禁 | `tests/RuoYi.ArchTests` | 无需新增 | 通过 |

R1+R2（本方案 D1）**未新增表、未新增列、未新增基础设施程序集**。

---

## 4. 交付清单（D1：止血 + 正确性 + 能力补齐）

> 目标：任何合法业务操作都不会卡死流程、不会产生不可见待办、不会重复审批；配置错误在保存期暴露。

### 4.1 可见性与落点

**W-01 退回后待办可见**（已修）

- 待办查询的实例状态条件由 `FlowStatus == waiting` 改为 `WorkflowStatus.Running.Contains(FlowStatus)`；`Running = [draft, waiting, back, cancel]` 不变（对外字典 `wf_business_status` 已固化）。
- 退回时给发起人推送「已退回」站内信（按 `messageType` 判定通道），避免"待办可见但没人知道"。
- 验收：T-01（含站内信断言）。

**W-02 「全部待办」公共运行态过滤**（已修）

- "运行态"提升为公共条件，`All=true` 只跳过"办理人=当前用户"；已结束实例的残留任务行不再出现。
- 验收：T-04。

**W-03 退回落点不得命中自己**（已修）

- 仓储取数排除协作留痕（`skip_type=NONE`）与抄送留痕（`flow_status=copy`），并排除当前节点；
- `ResolveBackNode` 增加"落点 ≠ 当前节点"的兜底；引擎在退回落点等于当前节点时抛业务异常；
- 查询侧「可退回节点」的 `hisCodes` 同口径过滤，消除读写漂移。
- 验收：T-03（含连续两次退回）。

### 4.2 并发与可靠性

**W-05 办理关闭幂等（零 DDL）**（已修）

- 新增 `IFlowEngineRepository.CloseTaskAsync(taskId)`：`WHERE id=? AND del_flag != '1'` 条件关闭，影响 1 行才成功；
- `CloseTasksAsync(..., requireAllClosed: true)` 用于人工办理/事件自动通过（后到者抛"任务已被他人办理，请刷新后重试"并整体回滚）；终止/撤销/作废/失效保持批量幂等；
- 求解顺序：**先条件关闭、再删办理人、再写历史**，失败不产生半截数据。
- 验收：T-05（仓储层两次条件关闭）+ T-05b（双 scope 并行只一人成功）。

**W-06 事件抢占、租约回收、重试上限、单行事务**（已修）

- 命令结构改为：`ScanEventTimersCommand`（非事务，取候选 + 抢占 + 失败登记）→ `FireDueEventCommand`（`ITransactionalCommand`，单行业务处理）；
- 抢占：`UPDATE ... SET status='RUNNING', lock_owner, lock_until WHERE id=? AND status IN (WAITING, RETRY)`，影响 1 行才继续；租约 5 分钟；
- 回收：扫描前重置 `status='RUNNING' AND lock_until < now()` 的行，进程崩溃自愈；
- 重试：失败单独一次原子更新累加 `retry_count`，写 `last_error` 与 `retry_at`，达到 `max_retry_count`（缺省 5）置 `DEAD`；
- 删除清理：级联删除时把该实例的等待行置 `CANCELLED`；抄送权限行按 `flow_his_task.id` 一并清理；
- 验收：T-06（双扫描只触发一次）、T-07（异常整行回滚 + RETRY）、T-08（超上限 DEAD）、T-16（级联取消 + 孤儿清理）。

### 4.3 配置期防线（把运行期故障前移）

| 项 | 规则 | 位置 |
|---|---|---|
| **W-07 任意跳转白名单** | PASS + `TargetNodeCode` 只允许「当前节点的直接 PASS 后继」或「`anyNodeSkip`」；REJECT + `TargetNodeCode` 只允许「已办理节点」或「图中上游节点」，且不得等于当前节点 | `WorkflowPath.EnsureSkipTargetAllowed` / `EnsureBackTargetAllowed` |
| **W-08 定义占用保护** | 已产生实例的定义不允许原地编辑（含 `OnlyNodeSkip`），提示"复制为新版本" | `SaveWarmFlowDefinitionCommandHandler` |
| **W-09 并行汇聚拒绝** | 并行/包容网关两条分支的 PASS 可达集合若在**非结束节点**相交 → 保存失败，文案引导"收敛到结束节点或改串行网关" | `FlowDefinitionRules.EnsureParallelSplitOnly` |
| **W-10 表达式预校验** | 跳转条件（DSL / spel / 无前缀）与票签表达式在保存期做语法试解析；`permission_flag` 不校验 | `FlowDefinitionRules.EnsureExpressionsValid` + `WorkflowCondition.Validate` |
| **顺签拒绝** | `nodeRatio` 带 `@sequence` 后缀 → 保存期拒绝，不再静默退化成或签 | `FlowDefinitionRules.Structure` |

**W-10 附带语义修正**：`||` / `&&` 改为短路求值（左侧已决定结果时右侧只做语法解析不求值），与 SpEL 对齐，避免右侧 Bean 未注册时影响左侧已确定的判断；同时表达式解析要求消费完全部词法单元（`#a > 1 2` 这类尾随内容在保存期即报错）。

### 4.4 语义补齐（W-11 / W-12）

- **挂起**：所有实例级事件（TIMER_CATCH/TIMER_BOUNDARY/TIMER_TASK/MESSAGE_*）在挂起期间一律顺延（定时类 +1 小时后重排、消息类保持待触发），不流转、不消耗、不报错；激活后按新排期触发。`ActivateAsync` 补"已结束实例拒绝"、状态幂等、业务状态回调与操作人权限（发起人/当前办理人/管理员）。
- **改派留痕**：`UpdateAssigneeAsync` 写 `cooperate_type=change_assignee`、`skip_type=NONE`、`flow_status=approval` 的留痕；目标任务不存在或目标用户非法时抛业务异常，不再静默 `false`。
- **委派优先级**：同时具备 `APPROVER`/`TRANSFER` 与 `DEPUTE` 身份时按"审批"处理，避免误走"回到委托人"分支造成原地打转。
- **变量口径**：发起入参统一按大小写不敏感字典合并，内置变量（`initiator`/`businessId`）先删同名键再按标准名写入，杜绝 `initiator`/`INITIATOR` 双键。
- **作废权限**：与终止一致（办理人/发起人/管理员）；**发起人落库**：`flow_instance.create_by` 由引擎显式写入。
- 验收：T-13、T-14、T-14b、T-15、T-16。

### 4.5 可观测性（W-13）

不引入新组件，用固定字段的结构化日志承载灰度观察：

| 指标口径 | 落点 | 字段 |
|---|---|---|
| 退回后重新办理的停留时长 | `WarmFlowEngine.CompleteAsync` | `instanceId` / `nodeCode` / `backPendingMinutes` |
| 每轮扫描的候选、触发、失败、租约回收、RETRY 堆积、DEAD 数量 | `ScanEventTimersCommandHandler` | `Candidate` / `Fired` / `Failed` / `Released` / `RetryPending` / `Dead` |
| 单行重试与置死 | `ScanEventTimersCommandHandler.MarkFailureAsync` | `waitId` / `eventType` / `retryCount`，置死走 `LogError` 并带异常 |

### 4.6 文档口径（W-04）

| 位置 | 原表述 | 现状 |
|---|---|---|
| `Domain/WorkflowPath.cs` 类注释 | "跳转条件暂不求值" | 已改为"网关出线按条件求值展开" |
| `Domain/WorkflowCooperate.cs` | "表达式策略本端暂不求值" | 已改为"按表达式求值判定"，并说明顺签在保存期拒绝 |
| `Domain/FlowInstance.cs` | "引擎按快照流转" | 已改为"快照用于流程图渲染与追溯，流转读当前定义" |
| `Jobs/WorkflowEventTimerJob.cs` | "按 status+next_trigger_at 抢占语义天然支持并发扫描" | 已改为"先按 status 条件更新抢占，租约过期由下一轮回收" |
| `Persistence/FlowEngineRepository.cs` / `FlowDefinitionRepository.cs` / `FlowFormRepository.cs` | "引擎表不挂全局过滤器" | 已改为"实体继承 LogicalDeleteEntity，查询由全局过滤器排除，写侧显式过滤用于稳定语义" |

### 4.7 索引

代码侧不新增列；两条复合索引直接声明在 `WorkflowEntityMappings`，由 CodeFirst 自动同步（不新增表/列）：

| 映射索引 | 索引列 | 用途 |
|---|---|---|
| `idx_flow_event_wait_status_lock` | `(status, lock_until)` | 到期扫描 + 过期租约回收 |
| `idx_flow_task_instance_node` | `(instance_id, node_code)` | `GetTaskByNodeAsync` / 事件唤醒 |

---

## 5. 测试与门禁

### 5.1 新增回归用例（全部落 `tests/RuoYi.Modules.Workflow.Tests`）

| 编号 | 用例 | 覆盖 |
|---|---|---|
| T-01 | `退回后申请人待办应包含退回任务`（含「已退回」站内信） | W-01 |
| T-02 | `会签第一人签完后其待办应为空` | V-01 |
| T-03 | `加签后再退回应回到上一节点而非自己`（含连续两次退回） | W-03 |
| T-04 | `全部待办不应包含已结束实例的残留任务` | W-02 |
| T-05 | `并发办理同一任务应只有一次成功`（条件关闭两次） | W-05 |
| T-05b | `两个请求同时办理同一任务应只有一人成功` | W-05 |
| T-06 | `并发扫描同一定时事件只应触发一次` | W-06 |
| T-07 | `事件处理异常应整行回滚并置重试` | W-06 |
| T-08 | `重试超过上限应置为已死` | W-06 |
| T-09 | `跳转到未授权节点应被拒绝`（含 `anyNodeSkip` 放行） | W-07 |
| T-10 | `已产生实例的定义不允许原地编辑` | W-08 |
| T-13 | `挂起期间定时事件顺延且已结束实例不可再挂起` | W-11 |
| T-14 | `改派应留痕且新办理人可继续办理` | W-12 |
| T-14b | `同时是审批人与受托人时应按审批办理` | W-12 |
| T-15 | `变量字典应大小写不敏感且内置变量不被覆盖` | W-12 |
| T-16 | `删除实例应取消等待行并清理抄送权限行` | W-06 / W-12 |

领域层用例（纯函数，不触库）：

| 文件 | 用例 | 覆盖 |
|---|---|---|
| `FlowDefinitionRulesTests` | 并行分支汇聚中间节点拒绝 / 各自收敛结束通过 / 顺签保存期拒绝 / 不支持条件拒绝 / 票签表达式语法错误拒绝 | W-09 / W-10 / 顺签 |
| `WorkflowConditionTests` | `||` 短路（右侧 Bean 未注册不抛）/ `&&` 短路 / 右侧真正需要求值时仍报错 / 保存期校验不支持的语法 / 合法表达式与 Bean 调用通过 | W-10 |

既有 31 条主链路用例（连同其余 190 条模块用例）**断言零修改**（仅把手工 `new ScanEventTimersCommandHandler(...)` 改为从容器解析，以走真实命令管道）。

### 5.2 门禁

```powershell
cd backend
dotnet build RuoYi.Net.slnx
dotnet test tests/RuoYi.ArchTests
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
dotnet test tests/RuoYi.Modules.Workflow.Tests
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests"
```

M5 入口准则新增一条：本方案 D1 的用例进入 `RuoYi.Modules.Workflow.Tests` 常规回归，且每次改动后全绿。

---

## 6. 剩余项（R3，需业务决策后立项）

| 项 | 内容 | 仍不做的理由 |
|---|---|---|
| 真汇聚（原 §7.1 方案 B） | 分支到达计数后一次性派办 | 需处理"分支中途中止/退回"的令牌作废；当前保存期已能拒绝错误配置，业务暂无"并行后统一审批"诉求 |
| 顺签实现 | 只派第一个办理人，办结后派下一位 | 与退回/减签/监听器改派交互复杂，必须独立评审 + 独立用例集 |
| 快照权威化 | 引擎从 `def_json` 构建节点视图 | 现有"W-08 挡住编辑"已消除运行期漂移；改造涉及无快照实例回退，收益需审计要求驱动 |
| 引擎拆分 | `WarmFlowEngine` 拆为 TaskCloser / NodeRouter / Cooperator / Notifier | 本次新增用例是可用的等价性基线，但拆分仍应与业务功能迭代解耦 |
| TestLeave 示例迁出 | 拆到 `AddRuoYiWorkflowDemoModule` | 与 `DemoModule` 示例策略一并决策，避免只挪一半 |

---

## 7. 决策记录（评审后定稿）

| 编号 | 决策点 | 结论 | 说明 |
|---|---|---|---|
| ADR-01 | 退回后实例状态 | **① 保持 `back`，读侧纳入运行态** | 与源端状态字典一致，改动只在读侧；`back` 保留"被退回"业务语义 |
| ADR-02 | 并行汇聚 | **① 保存期显式拒绝，真汇聚延后** | 先消除"静默重复审批"，把 8 人日投入留给业务确认 |
| ADR-03 | 表达式引擎 | **① 自研 + 子集校验 + 短路** | 已补保存期语法校验，运行期不可解析的配置不再出现；换第三方依赖的收益不足以抵消安全边界重估 |
| ADR-04 | 实例是否冻结流程结构 | **① 靠定义占用保护** | 已产生实例的版本禁止原地编辑，复制即新版本；快照仅用于渲染 |
| ADR-05 | 超时自动审批 | **现状即"节点 ext 显式开启"，不改默认值；转为设计器提示项** | 未配置 `timeout` 不生成等待行，不存在"默认静默通过"；风险在设计器缺少二次确认文案（前端跟进） |
| ADR-06（新） | 顺签配置 | **保存期拒绝** | 未发布期不做"静默降级"，把不支持显式化 |
| ADR-07（新） | 事件扫描事务边界 | **外层非事务 + 单行事务 + 失败登记独立** | 嵌套 `ITransactionalCommand` 回滚会破坏外层事务 |

---

## 8. 能力边界声明（对外文档口径）

以下为**已知不支持**，需在用户文档与设计器提示中明示，避免被当作缺陷反复反馈：

1. 无子流程 / CallActivity（节点类型仅 0–5）；
2. 并行/包容网关只支持"分裂后各自收敛到结束节点"，汇聚到中间节点在保存期直接拒绝；
3. 顺签 `@sequence` 在保存期直接拒绝（不静默降级为或签）；
4. 循环型定时边界（重复触发的非中断边界）不支持，触发一次即终结；
5. `AFTER` / `POINT_IN_TIME` 不支持重复触发，仅 `FIXED` 支持；
6. 表达式支持子集：`${var}` / `#{@bean.method(...)}` / 比较与逻辑运算（短路）/ 括号 / 字面量；**不支持** `?.`、集合投影、任意方法调用（`@bean` 之外），保存期即报错；
7. 时区：`POINT_IN_TIME` 按节点 `Timezone` 换算后以 UTC 存储；未配置时回退 `Scheduling:TimeZone`（默认 `Asia/Shanghai`）；`AFTER`/`FIXED` 为时长，与时区无关。
8. 事件等待行的抢占以"单库条件更新"实现，要求 `flow_event_wait` 可写同一库（跨库分片部署不支持）。

---

## 附录 A：评审缺陷 → 方案条目映射

| 评审编号 | 严重度 | 方案条目 | 状态 |
|---|---|---|---|
| P0-1 待办可见性 | P0 | W-01 / ADR-01 | 已修（T-01） |
| P0-2 待办用户 `del_flag` | 待验证 | V-01 | 非缺陷，已补断言（T-02） |
| P0-3 退回自环 | P0 | W-03 | 已修（T-03） |
| P0-4 并发无抢占 | P0 | W-05 + W-06 | 已修（T-05/T-05b/T-06） |
| P0-5 扫描批事务吞异常 | P0 | W-06-3 / ADR-07 | 已修（T-07） |
| 并行网关无汇聚 | P0 | W-09 | 保存期拒绝（领域用例） |
| P1-1 快照与活定义 | P1 | W-08 + ADR-04 | 已修（T-10） |
| P1-2 挂起语义 | P1 | W-11 | 已修（T-13） |
| P1-3 边界事件一次性 | P1 | §8-4 声明 | 不修 |
| P1-4 任意跳转 | P1 | W-07 | 已修（T-09） |
| P1-5 改派无留痕 | P1 | W-12 | 已修（T-14） |
| P1-6 委派优先级 | P1 | W-12 | 已修（T-14b） |
| P1-7 变量比较器 | P1 | W-12 | 已修（T-15） |
| P1-8 无短路求值 | P1 | W-10 | 已修（短路用例） |
| P1-9 顺签/子流程 | P1 | §8-3 / §8-1 | 保存期拒绝 / 边界声明 |
| P1-10 重试上限/残留等待行 | P1 | W-06-2/4 | 已修（T-08/T-16） |
| P1-11 抄送权限孤儿 | P2 | W-12 | 已修（T-16） |
| A6 文档口径 | P2 | W-04 | 已修 |
| 时区字段无效 | P2 | §8-7 | 边界声明 |
| TestLeave 内嵌 | P2 | §6 | 待决策 |
| 引擎 God class | P2 | §6 | 待决策 |
| 可观测性缺失 | P2 | W-13 | 已补结构化日志 |

## 附录 B：本次变更文件

**模块代码**

- `Domain/WorkflowConstants.cs`（新增错误文案）、`Domain/WorkflowPath.cs`（落点守卫、跳转/退回白名单、上游收集）、`Domain/WorkflowCondition.cs`（短路求值、保存期校验、尾随内容校验）、`Domain/WorkflowCooperate.cs`（注释口径）、`Domain/WorkflowVariables.cs`（大小写口径、内置变量写入）、`Domain/FlowDefinitionRules.cs`（并行汇聚、表达式、顺签校验；申请人节点解析去重）、`Domain/FlowInstance.cs`（注释口径）
- `Application/WarmFlowEngine.cs`（退回可见性配套、落点白名单、幂等关闭、挂起顺延、激活/作废权限、改派留痕、委派优先级、退回通知、可观测日志、发起人落库）
- `Application/FlowEventCommands.cs`（扫描/抢占/单行事务/重试上限/失败登记拆分）
- `Application/WarmFlowDesignerCommands.cs`（定义占用保护）
- `Application/Ports/IFlowEngineRepository.cs` + `Persistence/FlowEngineRepository.cs`（条件关闭、留痕过滤、已办理节点、事件抢占/回收/统计、级联清理）
- `Persistence/FlowFormRepository.cs`、`Jobs/WorkflowEventTimerJob.cs`（注释口径）
- `ReadModels/FlowTaskQueryHandlers.cs`（待办运行态、全部待办、退回节点留痕口径）

**测试**

- `tests/RuoYi.Modules.Workflow.Tests/FlowEngineSqliteTests.Remediation.cs`（新增 T-01～T-16）
- `tests/RuoYi.Modules.Workflow.Tests/FlowEngineSqliteTests.cs`（夹具补事务管道、扫描器改容器解析）
- `tests/RuoYi.Modules.Workflow.Tests/FlowDefinitionRulesTests.cs`、`WorkflowConditionTests.cs`（领域层用例）

**映射索引**

- `WorkflowEntityMappings`：`idx_flow_event_wait_status_lock`、`idx_flow_task_instance_node`
