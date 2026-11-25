# 工作流系统功能与验收基准

| 项 | 内容 |
|---|---|
| 文档角色 | 工作流域主文档，规定当前实现口径、产品边界与验收要求 |
| 状态 | 以当前仓库代码为实现基准；未实现项单列，不按计划描述为已交付 |
| 适用代码 | `backend/modules/MudAdmin.Modules.Workflow`、`frontend/admin/src/views/workflow`、`frontend/admin/src/api/workflow` |
| 对照文档 | `docs/workflow-form-upgrade-plan.md` 仅保留非规范性对标证据 |
| 硬约束 | 项目未发布：不保留兼容层、过渡开关、影子实例、双写或旧模型回退；有错误直接修正当前实现与文档 |

本文中的“当前”均指仓库现有代码，不表示历史计划已经完成。代码与本文冲突时，先修正代码或重新核实并同步本文，不得沿用旧文档中的完成声明。

---

## 1. 产品定位与边界

### 1.1 定位

面向企业内部的低代码流程平台，以“流程设计器 + 表单设计器 + 审批办理 + 业务状态回写”为核心，支持定时、消息、事件与 Webhook 触发，并通过受控连接器接入现有业务系统。

当前采用自研轻量执行令牌模型，不引入 Flowable、BPMN 2.0 建模或 XML 交换，不执行用户提供的 JavaScript、Python 或任意脚本。

### 1.2 用户与场景

| 角色 | 核心场景 |
|---|---|
| 流程设计者 | 配置节点、分支、表单、办理人、发布版本、检查与模拟 |
| 表单设计者 | 配置控件、校验、联动、公式、字段权限、远程选项、发布版本 |
| 发起人 | 从发起中心或业务表单创建实例、查看进度与历史 |
| 审批人 | 待办/已办/批量审批、退回、转办、委托、加签、减签、催办 |
| 流程管理员 | 实例查询、挂起/激活、跳转、复活、版本迁移、事件等待维护、候选池认领与改派 |
| 集成开发者 | 配置触发器、连接器、自动化动作、业务状态回写端口 |

### 1.3 范围边界

当前范围包括流程与表单设计、版本管理、审批办理、多人协作、基础并行/包容汇聚、子流程、定时/消息事件、任务超时、触发器、连接器、打印模板、流程监控和业务回写。

以下不属于当前交付范围：通用 BPMN 套件、跨租户编排、用户脚本引擎、移动端独立产品、报表/大屏/门户。移动端后续与全系统移动端方案统一规划，当前只保证 PC 端可用。

### 1.4 验收原则

1. 所有完成声明必须能由实体映射、应用代码、控制器、前端页面或自动化测试证明。
2. 常量、DTO 字段或菜单入口不等于执行能力；必须核实从配置到运行期落库和流转的完整链路。
3. 当前能力与路线分开描述。路线项未实现前不得进入现状表、E2E 必过项或发布门槛。
4. 不固定历史测试数量；测试结果以本轮门禁实跑为准。
5. 不保留旧表、旧字段、旧路由或双轨存储的兼容说明。

---

## 2. 当前实现事实

### 2.1 权威代码入口

| 主题 | 代码入口 |
|---|---|
| 定义、节点、跳转 | `Domain/FlowDefinition.cs`、`Domain/FlowNode.cs`、`Domain/FlowSkip.cs` |
| 实例与状态机 | `Domain/FlowInstance.cs`、`Domain/WorkflowInstanceState.cs` |
| 令牌与任务 | `Domain/FlowToken.cs`、`Domain/FlowTask.cs`、`Domain/WorkflowTaskSequence.cs` |
| 办理与汇聚 | `Application/WarmFlowEngine.cs`、`Domain/WorkflowCooperate.cs`、`Domain/WorkflowPath.cs` |
| 办理前置链 | `Application/Completion/CompletionLoadStep.cs`、`CompletionTargetStep.cs`、`CompletionVariablesStep.cs` |
| 专项节点处理器 | `Application/Engine/WorkflowNodeHandlers.cs`、`CcNodeHandler.cs`、`AutomationNodeHandler.cs`、`DecisionNodeHandler.cs` |
| 并发写入门禁 | `Application/Ports/IFlowEngineRepository.cs`、`Persistence/FlowEngineRepository.cs` |
| 显式表映射 | `Persistence/WorkflowEntityMappings.cs` |
| 唯一索引 | `framework/MudAdmin.Infrastructure/Install/UniqueIndexInstaller.cs` |
| API | 模块 `Controllers/` |
| 菜单与路由 | `Install/WorkflowInstallSeedContributor.cs`、`frontend/admin/src/router/access.ts` |

### 2.2 定义与实例真源

- 流程定义真源是 `flow_definition`、`flow_node`、`flow_skip`。同一流程编码的多版本分别落在不同 `flow_definition` 行，`FlowDefinition.Version` 是字符串。
- `DefJson` 是设计器保存、查询、导入导出和流程图展示 DTO，由关系表组装；它不是定义存储真源，也不是实例快照列。
- 当前不存在持久化的 `flow_definition.def_json`、`def_config`，不存在 `flow_instance.def_json`。
- 实例显式保存 `definition_id` 与 `definition_version`。运行期按实例对应的定义版本读取节点和跳转，不读取其他“当前版本”。
- `flow_instance` 直接承载 `business_id`、`business_code`、`business_title`、`active_business_key`、`variable`、`form_binding`、父实例/父令牌与并发版本。
- 当前不存在 `flow_instance_biz_ext` 表或 `FlowInstanceBizExtBo`，也不存在 `flow_user` 表。

设计器 DTO 仍包含 `eventType`、`eventName`、`attachedToNodeCode`、`interrupting`、`ext` 等节点字段；保存、复制、导入导出必须完整往返这些字段。

### 2.3 实际模块分层

当前模块采用 Domain、Application、Persistence、ReadModels、Controllers、Install 的纵向结构。

- `WarmFlowEngine` 是推进与人工/自动办理的核心实现。
- `Application/Completion` 是办理前置步骤链：加载、目标解析、变量处理。
- `Application/Ports/IFlowEngineRepository` 是运行态仓储端口，封装 CAS、单赢预留、条件关闭、join 原子更新和事件租约抢占；`Application/Ports` 还包含定义、表单、委托、打印、触发器等其它端口。
- `Application/Engine/IWorkflowNodeHandler` 实际存在，但只用于就地执行的专项节点。当前处理器为抄送、自动化、规则集三类；审批、子流程、事件和结束节点由推进核心阻塞处理。
- 子流程没有独立的 `SubProcessNodeHandler`，由 `CreateNextTasksAsync` 与 `StartSubProcessAsync`、`ResumeParentSubProcessAsync` 实现。
- 当前不存在 `Application/Engine/IFlowEngine`、`TokenScheduler` 或上述虚构分层。不得以此类名称描述架构或设置实现任务。

### 2.4 状态与枚举

| 对象 | 当前取值 | 说明 |
|---|---|---|
| 实例业务状态 `flow_instance.flow_status` | `draft/waiting/back/cancel/finish/invalid/termination` | 由 `WorkflowInstanceState` 校验迁移 |
| 实例活动状态 `activity_status` | `0` 挂起、`1` 激活 | 与业务状态分离 |
| 任务状态 `flow_task/flow_his_task.flow_status` | `pending/approval/pass/auto_pass/back/invalid/take_back/copy/cancel/transfer/depute/add_signature/reduction_signature/termination/jump` | 语义化字符串，不使用旧数字键作为现行值 |
| 令牌状态 `flow_token.status` | `ACTIVE/WAITING_JOIN/WAITING_EVENT/WAITING_SUB/COMPLETED/CANCELLED` | 大写枚举值 |
| 任务人类型 `flow_task_user.type` | `APPROVER/TRANSFER/DELEGATE` | 抄送不进入该表 |
| 事件等待状态 `flow_event_wait.status` | `WAITING/RUNNING/CANCELLED/RETRY/DEAD` | 租约与重试状态 |
| 发布状态 `is_publish` | `0` 未发布、`1` 已发布、`9` 已失效 | 定义、表单及表单版本使用 |

实例状态机规则：

- `draft` 只能进入 `waiting`；
- `waiting/back` 可进入 `waiting/back/finish/invalid/termination/cancel`；
- `finish/invalid/termination` 可回到 `waiting`；角色权限由复活命令的 API 权限校验，状态机本身不判断管理员身份；
- `cancel` 为终态；
- 终态为 `finish/invalid/termination/cancel`，进入终态时清空 `active_business_key`。

`termination` 实例状态与 `/workflow/task/terminationTask` 的人工终止治理已存在，但不能据此宣称 `TERMINATE_END`、错误事件或消息抛出事件已经实现。

### 2.5 当前表模型

| 域 | 当前表 | 职责 |
|---|---|---|
| 定义 | `flow_category`、`flow_definition`、`flow_node`、`flow_skip`、`flow_spel` | 分类、版本化定义、节点、跳转、表达式配置 |
| 运行 | `flow_instance`、`flow_token`、`flow_task`、`flow_task_user`、`flow_his_task`、`flow_cc` | 实例、执行令牌、待办、办理权限、轨迹、抄送已读 |
| 事件与协作 | `flow_event_wait`、`flow_delegate`、`flow_delegate_lock` | 事件等待、委托时间窗与并发锁 |
| 表单 | `flow_form_category`、`flow_form`、`flow_form_version`、`flow_form_data`、`flow_print_template` | 表单分类、表头、版本、单据投影、打印模板 |
| 集成 | `flow_trigger`、`flow_trigger_record`、`flow_trigger_delivery`、`flow_connector` | 触发配置、执行记录、持久化投递、受控 HTTP 连接器 |
| 示例业务 | `test_leave` | 请假示例及 `IBusinessStatusSink` 适配 |

旧模型中的 `flow_user`、`flow_instance_biz_ext`、`flow_join_wait` 不再作为现行表；分支谱系和汇聚计数统一由 `flow_token` 承载。

### 2.6 唯一约束与并发边界

当前由 `UniqueIndexInstaller` 安装的工作流相关唯一索引包括：

| 索引 | 列 | 用途 |
|---|---|---|
| `uk_flow_form_code` | `flow_form.form_code` | 表单编码唯一 |
| `uk_flow_form_version` | `flow_form_version(form_id, version)` | 同表头版本唯一 |
| `uk_flow_form_data_instance` | `flow_form_data.instance_id` | 一个实例至多一张单据投影 |
| `uk_flow_instance_active_business` | `flow_instance.active_business_key` | 同一业务同时只允许一条非终态实例 |
| `uk_flow_token_join` | `flow_token(instance_id, join_group, branch_key)` | 同一汇聚组分支唯一 |
| `uk_flow_trigger_code_del_flag` | `flow_trigger(code, del_flag)` | 存活触发器编码唯一 |
| `uk_flow_connector_code_del_flag` | `flow_connector(code, del_flag)` | 存活连接器编码唯一 |
| `uk_flow_trigger_record_dedupe` | `flow_trigger_record(trigger_id, dedupe_key)` | 触发幂等 |
| `uk_flow_trigger_delivery_outbox_trigger` | `flow_trigger_delivery(outbox_id, trigger_id)` | 事件投递去重 |

并发写入必须满足：

- 实例、任务、令牌与事件等待的常规更新使用各自 `Version` CAS；不得把不同对象的条件更新统称为同一种 Version CAS；
- 人工办理先通过 `TryReserveTaskAsync` 单赢预留，只有 `pending`、未逻辑删除且版本匹配的任务影响 1 行才可继续；
- 任务关闭使用 `pending + 未逻辑删除` 条件更新，不以任务 Version 作为关闭条件；预留与关闭共同保证后到竞争者不能覆盖先提交结果；
- 候选池认领使用 `pending + claimed_by IS NULL` 条件，原子写入认领人、快照并递增版本；
- 边界/超时与人工办理竞争时，由任务条件关闭、等待取消和事件租约决定唯一结果，不得重复推进；
- join 到达以 `ACTIVE + JoinArrived < JoinExpect` 条件原子累加，再以 `ACTIVE + JoinArrived >= JoinExpect` 竞争完成作用域令牌，只有影响 1 行的一方获得放行权；
- `UpdateEventWaitAsync` 使用 Version CAS，但 `TryLockEventWaitAsync` 与过期租约回收按状态及租约时间条件抢占，不额外比较 Version。

### 2.7 能力状态矩阵

| 能力 | 状态 | 当前边界 |
|---|---|---|
| 定义、版本、MIMIC 设计、表单绑定、设计态 dry-run 模拟 | 已实现 | 关系表为定义真源；事件配置仍只读透传，不提供可视化编辑 |
| 串行/或签/会签/票签/顺签、抄送、转办、委托、加减签 | 已实现 | 顺签队列为 `flow_task.pending_handlers`；无 before/after 插入 |
| 并行与包容汇聚 | 已实现 | 仅 all/inclusive，且汇聚到共同结束节点或同族网关 |
| 子流程 | 已实现 | 仅子实例 `finish` 恢复父流程；终止/作废/撤销需人工干预 |
| 定时/消息启动、捕获、边界与任务超时 | 已实现 | 超时最终动作为 `autoPass/transferTo/suspend`，无 terminate |
| 超时策略设计器 | 已实现 | 三种最终动作与多个提前提醒均有 UI；错误/终止/消息抛出事件不在其中 |
| 在线表单、版本固化、字段权限、公式、子表联动、远程选项 | 已实现 | 服务端复核字段权限与公式；远程选项只接受登记的 `sourceKey` |
| AI 表单结构生成 | 已实现 | 只生成表单 schema，需用户确认并再次校验，不生成流程定义 |
| 打印模板 | 已实现 | WORD/HTML 模板输出 PDF，WORD 可输出 DOCX；表单版本与单据必须一致 |
| 触发器、Webhook、受控连接器、站内通知 | 已实现 | 事件/Webhook/定时三种来源；连接器 HTTPS，OAuth2 未开放 |
| 业务状态回写 | 部分实现/已知限制 | 端口与事务链路已实现，当前注册的业务适配器只有请假示例 |
| 实例干预与版本迁移 | 部分实现/已知限制 | 迁移只接纳特定在途结构，拒绝顺签、非 ACTIVE 令牌与 RUNNING 等待 |
| any/ratio join、join timeout、错误/终止/消息抛出事件、compensation | 未实现路线 | 不得作为当前完成声明或 E2E 必过项 |

---

## 3. 表单与表达式模型

### 3.1 表单表头、版本与绑定

当前表单模型是“表头 + 版本行 + 单据投影”：

- `flow_form` 保存 `form_code/form_name/is_publish/form_type/category_id/form_path/current_version_id/ext`。当前仍保留 `form_type=0` 内置表单、`form_type=1` 业务表单及业务表单 `form_path`，不得宣称这些表头字段已删除。
- `flow_form_version` 实体为 `FlowFormVersionRecord`，保存整数 `version`、`form_content`、发布状态、变更说明和发布时间。发布后版本不可变，新内容通过复制生成下一草稿版本。
- `FlowFormVersion` 是版本号静态助手，不是表实体。
- 节点、实例、任务、历史的绑定存储统一为 `form_binding` JSON：`{"kind":"ONLINE","formId":123}` 或 `{"kind":"BUSINESS","route":"/x"}`。
- 定义级默认绑定落在申请人/开始节点；启动时快照到实例，创建任务时快照到任务，办理时沿用至历史。
- 一个流程定义只能绑定一张在线表单，所有显式在线表单节点必须沿用该默认表单；实例办理期间不得切换在线表单。
- 发起页按已发布且激活的定义读取申请节点绑定表单的当前发布版本，不使用表单库草稿，也不额外要求表单库查询权限。
- 解析顺序为任务/历史快照 → 节点绑定 → 未绑定。显式快照非法时不回落到节点，避免单据串表单。
- 当前没有定义、节点、任务、历史上的旧 `form_custom/form_path` 存储列；设计器 DTO 中的相应文本仅是绑定投影。

### 3.2 表单数据与版本固化

- 实例变量中的 `formData` 是办理时使用的数据；`flow_form_data.data` 是按表单查询/导出的同事务投影，不是流程状态真源。
- `flow_form_data` 保存 `form_id/form_version_id/definition_id/instance_id/business_id/business_title/data`，发起时固化 `form_version_id`。
- 历史单据按固化版本渲染；发布新表单版本只影响新实例，不提供在途表单版本迁移或双轨兼容。
- 业务表单的数据仍由对应业务模块维护；不得为未实现的 `IBusinessFormDataPort` 或其它虚构端口编写验收。

### 3.3 当前表单能力

- form-create 设计器与受控控件白名单；
- `hidden/readonly/required/editable` 四态字段权限及服务端执行；
- 根层字段公式 `calculate:{expr,strict?}`，服务端重算并覆盖提交值；
- 子表 `group/subForm` 行级 `display/required/disabled` 联动与服务端复核；
- `remoteSelect` 仅使用登记的 `sourceKey`，经 Contracts `IRemoteOptionSource` 获取选项；平台实现只允许 HTTPS GET、公网地址、域名白名单、禁重定向与 Cookie，并限制响应大小、超时、缓存和选项条数；
- `IFormSchemaGenerator` 提供 AI 表单结构生成，结果必须经 `WorkflowFormRuleValidator` 校验后由用户确认；不执行生成内容中的任意脚本；
- `flow_print_template` 绑定表单与版本，经 `IDocumentRenderer` 渲染；WORD/HTML 模板可输出 PDF，仅 WORD 模板可输出 DOCX。

当前不存在 `IFlowDefinitionGenerator`，不得把 AI 生成流程写成已交付能力。

### 3.4 打印模板

- 模板保存 `form_id/form_version_id`、引擎、`sys_oss` 模板文件、字段映射与启用状态；占位符经映射从 `flow_form_data.data` 取值，并可直接使用 `businessId/businessTitle/instanceId/formId/formVersionId` 等内置字段。
- `POST /workflow/print-templates/{id}/render` 同时校验单据数据范围、实例参与人、模板启用状态、表单与固化版本；版本不一致直接拒绝，不静默改用当前发布版本。
- 打印数据来自单据投影，不重新执行流程，也不提供在途表单版本迁移。

### 3.5 表达式与规则

当前统一入口是 `Domain/WorkflowCondition.cs`，不是计划中的新 `WorkflowExpression` 类型：

- 支持 `eq/ne/gt/ge/lt/le/like/notLike` 条件 DSL；
- 支持 `spel/snel/default` 前缀与无前缀布尔表达式；
- 支持 `${变量}`、`#{表达式}`、混合模板、算术与字符串函数；
- `@bean.method(...)` 只解析 DI 中注册的 `IWorkflowSpelBean`，不是任意脚本执行；
- 工作流条件、办理人/监听器模板、票签表达式、规则集和触发器过滤复用该求值体系；工作流表达式可显式放行合法的 `@bean.method(...)`；
- 表单字段公式默认禁止 Bean 调用，只使用表单数据、受控函数和已登记远程选项；字符串中的普通 `@` 不构成 Bean 调用；
- 保存/发布阶段执行语法校验；运行期异常转为中文领域错误，不静默选择错误分支。

规则集节点使用 `Between` 节点与 `ext.NodeKindEnum=decision`，配置为 `ext.DecisionEnum`。`DecisionNodeHandler` 按声明顺序匹配首条规则，执行 `then` 赋值并显式路由；无命中走末位 `else`，不生成待办。

---

## 4. 引擎与办理语义

### 4.1 推进链

`WarmFlowEngine.CompleteAsync` 的当前路径为：

1. Completion 步骤加载实例、任务、定义、变量并解析目标；
2. `TryReserveTaskAsync` 单赢预留任务；
3. 执行委派、顺签、会签/票签等协作语义；
4. 解析下一节点，穿透抄送、自动化和规则集；
5. 按动作关闭当前任务及同任务待办人，条件关闭失败则回滚；
6. 处理退回时取消实例令牌和未完结子实例；
7. 处理 join 到达或创建下一批任务、监听器、通知与业务状态回写；
8. 本次没有解析出后续阻塞节点且实例已无剩余待办时进入 `Finish`，由结束处理取消剩余令牌；整个写路径在一个事务内提交。

实例结束不是“所有活跃/等待令牌均为空”的判断。没有剩余待办但其它分支仍在等待 join、事件或子流程时，实例必须继续运行。人工路径要求当前任务及同任务待办全部关闭后才允许继续；自动穿透路径可在关闭至少一条任务后继续。不得用无条件 `UPDATE` 替代这些条件。

### 4.2 令牌模型

`flow_token` 是执行游标，核心字段为：

`instance_id/node_code/node_type/node_kind/status/parent_token_id/branch_key/join_group/join_expect/join_arrived/version`。

- 每个阻塞待办对应一条令牌，`flow_task.token_id` 指回令牌。
- 分裂时额外创建作用域令牌，`join_group` 指向共同汇聚点，`join_expect` 为本次实际命中分支数。
- 分支到达时创建 `WAITING_JOIN` 停放令牌，并对作用域令牌原子累加 `join_arrived`。
- 最后到达方将作用域令牌与全部停放令牌置 `COMPLETED`、清空 `join_group`，再生成下游令牌。
- 退回、撤销、作废、终止或重新分裂时取消相关未完成令牌，避免遗留等待。
- `WorkflowNodeKind` 的业务种类为 `approval/cc/recipient/automation/subProcess/decision`；`start/end/gateway/event` 是令牌节点种类，不应混写成同一枚举。

### 4.3 并行与包容汇聚

当前只实现基础 all/inclusive 汇聚：

- 并行网关等待本次实际命中的全部分支；
- 包容网关只等待条件命中的分支，`join_expect` 等于命中分支数，不等待未命中分支；
- 保存/发布期要求多分支汇聚到同一个结束节点或同族并行/包容网关，拒绝分散汇聚、汇入普通/互斥节点、空分支与成环；
- 运行期使用作用域令牌、停放令牌、原子到达计数、集合条件完成和唯一索引保证不重复放行；
- 取消与重走必须清理旧 join 组和等待令牌。

当前没有 any/ratio join、`join_mode`、`join_ratio`、`join timeout` 或 `Workflow:Engine:JoinTimeout` 自动终止。`flow_node.node_ratio` 的票签通过率是多人办理阈值，与网关汇聚比例不是同一能力。

若未来需要汇聚到普通审批节点或增加其它 join 策略，必须同时修改保存期拓扑规则、引擎、设计器校验和并发测试；未完成前不得作为现状或当前验收项。

### 4.4 多人办理与顺签

`flow_node.node_ratio` 当前支持：

| 配置 | 模式 | 结束条件 |
|---|---|---|
| 空或 `0` | 或签 | 任一有效办理后结束 |
| `100` | 会签 | 全部通过；任一驳回结束并清理剩余办理人 |
| `0~100` | 票签通过率 | 通过率达到阈值，或驳回率超过补集 |
| `passCount=N` | 固定通过人数 | 达到通过人数，或剩余人数不足以达到阈值 |
| `rejectCount=N` | 固定驳回人数 | 达到驳回人数，或剩余人数不足以避免通过 |
| `spel/default/snel` 前缀 | 表达式策略 | 使用办理计数与流程变量求值 |

顺签使用 `@sequence` 后缀：

- 完整办理范围保存在 `flow_task.approver_snapshot`；
- 当前可办理人落在 `flow_task_user`，类型为 `APPROVER`；
- 后续队列保存在 `flow_task.pending_handlers`，格式为逗号分隔用户 ID；
- 队列中的用户没有 `flow_task_user` 待办权限；
- 当前人通过后写 `cooperate_type=sequence` 历史，删除当前办理人，弹出下一人并加入 `flow_task_user`；
- 队列为空才由主流程关闭任务；驳回直接进入驳回路径。

当前 `flow_task_user` 没有 `sequence/status/source` 字段，不得按这些字段设计查询或迁移。

### 4.5 抄送、转办、委托与加减签

- 抄送接收人与已读状态真源是 `flow_cc`；`flow_his_task.flow_status=copy` 保存抄送轨迹，供时间线和列表关联。
- 转办替换当前操作人的待办权限；委派移除当前操作人并交给受托人，受托人办理后按委托配置恢复委托人。
- 委托代理由 `flow_delegate` 维护时间窗与范围。任务创建时按定义、分类、全局优先级选择一条生效记录，只替换一跳，不递归代理；退回原办理人路径不替换。
- 转办/委派/加签/减签均保持原任务与令牌，不创建新分支。
- 加签保留原办理人并增加目标办理人；减签至少保留一位办理人。
- 顺签加签把目标追加到 `pending_handlers`；顺签减签从队列移除。当前没有 before/after 插入语义，也不把减签人写成 `flow_task_user.status=SKIPPED`。

前端 `flow-actions.vue` 调用 `taskOperation`，实际动作值为 `addSignature` 与 `reductionSignature`；文档不得写成不存在的 `addSign/reduceSign` 动作或顺序插入界面。

### 4.6 子流程

当前子流程配置位于节点 `ext`：

| 键 | 含义 |
|---|---|
| `SubProcessCode` | 子流程编码 |
| `SubProcessVersionPolicy` | `fixed` 或 `latest` |
| `SubProcessVersion` | `fixed` 时指定版本 |
| `SubProcessInput` | 输入映射，子变量 = 父变量 |
| `SubProcessOutput` | 输出映射，父变量 = 子变量 |

运行语义：

- 一个父令牌创建一个子实例，父令牌置 `WAITING_SUB`；
- 子实例通过 `parent_instance_id/parent_token_id` 固化关联，`CreateBy` 沿用父实例；
- 子申请节点自动通过后进入统一推进链；
- 仅当子实例 `FlowStatus=finish` 时恢复父流程；
- 恢复前校验父实例存在、可运行且父令牌仍为 `WAITING_SUB`；
- 按输出映射把子变量写回父变量，父令牌 CAS 置 `ACTIVE` 后继续推进；
- 运行期递归深度上限为 5，保存期校验子流程引用图；
- 父实例取消、作废、终止、退回或跳转时清理未完结子实例。

当前没有 `SubProcessCompleteRatio`、`complete_ratio` 或按完成比例恢复父流程的语义。不得把“多个子实例完成比例”写入配置、模型或验收。

### 4.7 事件与任务超时

已经接通执行链的事件：

| 事件 | 当前能力 |
|---|---|
| `TIMER_START` | 发布/激活时创建无实例等待，到点创建实例 |
| `MESSAGE_START` | 按 `event_name` 创建常驻订阅，到消息投递时创建实例 |
| `TIMER_CATCH` | 实例令牌等待到点后继续流转 |
| `MESSAGE_CATCH` | 实例等待指定消息后继续流转 |
| `TIMER_BOUNDARY` | 按挂载节点与 `interrupting` 中断或并行开出边界分支 |
| `MESSAGE_BOUNDARY` | 按消息名称触发边界分支 |
| `TIMER_TASK` | 任务超时与提前提醒 |

任务超时配置位于节点 `ext`：

- `timeout`：ISO-8601 时长；
- `remind`：多个提前提醒时长；
- `timeoutAction`：`autoPass`、`transferTo:<办理人标识>`、`suspend`；
- 未配置 `timeoutAction` 时使用 `autoPass`；保存、发布、复制和运行期只接受 `autoPass`、`suspend` 或非空的 `transferTo:<办理人标识>`，非法值直接拒绝，不得静默自动通过；
- 转办解析失败时按 `ApproverFallback` 的静态人员、候选池、挂起或不兜底策略处理；
- 提醒只发送通知，最终动作才改变任务或实例；
- 任务关闭时取消挂接的边界/超时等待，人工办理与超时竞争由条件更新收敛。

当前后端没有 `terminate` 超时动作。前端 MIMIC 的 `ApprovalNodePanel.vue` 已提供人工审批、`autoPass`、`transferTo:<办理人标识>`、`suspend` 三种超时处理动作和多个提前提醒配置；该面板不提供 terminate。节点事件字段仅展示已有事件标签，并明确提示需在流程 JSON 中维护，保存时原样透传，不提供可视化事件编辑。

仅声明常量、没有完整执行链的事件为 `ERROR_CATCH`、`ERROR_BOUNDARY`、`TERMINATE_END`、`MESSAGE_THROW`、`MESSAGE_END`。它们不得出现在当前能力矩阵的已交付项中。

### 4.8 流程干预

| 能力 | 当前边界 |
|---|---|
| 强制跳转 | `POST /workflow/task/jump` 要求 `workflow:task:edit`；引擎校验实例状态、当前定义内审批目标及非当前节点，不自行判断管理员角色；原待办按 `jump` 留痕并重建目标任务 |
| 拿回 | 仅原办理人或超管可操作已通过任务；实例非终态、未挂起，且该历史记录之后没有其它有效办理/退回/拿回记录；按历史记录顺序判断后续办理，避免同秒时间戳误判；按 `approver_snapshot` 恢复完整会签/票签/顺签范围 |
| 复活 | `POST /workflow/instance/revive` 要求 `workflow:instance:active`；已完成、已终止、已作废实例按指定节点或回退节点重建待办，撤销实例不可复活；引擎不自行判断管理员角色 |
| 挂起/激活 | `activity_status` 独立控制；挂起实例不可办理，定时任务不自动通过 |
| 撤销/作废 | 按状态机与权限执行，清理待办、令牌和附属等待并留痕 |
| 候选池 | 无办理人任务由有权限用户条件认领；认领后可改派 |
| 批量审批 | 每条任务独立事务，返回成功数与失败明细；在线表单节点不能走批量路径 |
| 人工终止 | `/workflow/task/terminationTask` 与实例 `termination` 状态属于治理能力，不等于终止事件 |

当前没有 compensation/补偿执行器，也不存在 `CompensateCommand`。

### 4.9 实例版本迁移

当前迁移端点为 `GET /workflow/instance/getMigrateInfo/{instanceId}` 与 `POST /workflow/instance/migrate`，均要求 `workflow:instance:intervene`。引擎负责结构与状态校验，不自行判断管理员或超管角色。

迁移必须满足：

- 实例状态为 `waiting/back`；当前实现不拒绝挂起实例，因此挂起实例会进入校验链，但这不是推荐场景，也不得据此宣称已支持挂起迁移；
- 目标为同 `flow_code` 的不同 `Published` 版本，不额外要求目标定义 `ActivityStatus=Active`；
- 至少存在一个待办；拒绝 `pending_handlers` 非空的顺签队列待办；
- 所有非 `COMPLETED/CANCELLED` 令牌必须为 `ACTIVE` 且关联当前任务令牌，因此汇聚、事件或子流程等待令牌均拒绝迁移；
- 附属等待只接受可取消的 `WAITING/RETRY`；存在 `RUNNING` 等待时拒绝，避免取消正在执行的事件；
- 目标落点必须是目标版本的 `Between` 审批/办理节点，不能是抄送、自动化、子流程或捕获事件；
- 使用显式 `nodeMapping` 或同编码映射，拒绝缺失、重复目标与非法映射；
- 校验全部通过后在一个事务内改写任务 `definition_id/node_code/node_name/node_type` 与 `form_binding`；
- 取消旧附属 `WAITING/RETRY` 等待，按目标节点重建边界/超时等待；
- 更新活动令牌、实例 `definition_version`、默认表单绑定和当前节点；
- 写 `cooperate_type=migrate` 历史并调用业务状态通知；
- 任一校验或写入失败时整体回滚，不保留半迁移实例。

### 4.10 审批人兜底与组织解析

节点 `ext.ApproverFallback` 当前支持：

- 未配置：解析不到办理人时拒绝流转；
- 静态标识：`user:/role:/dept:/post:` 或逗号组合；
- `candidate`：生成无办理人候选池任务；
- `suspend`：生成无办理人任务并等待有权限用户改派。

当前没有“转超管/流程管理员”的兜底端口或默认动作，不得把它写成已实现。

办理人支持用户 ID、`role:/dept:/post:`、`${变量}`、`#{@bean}`、`manager`、`deptLeader` 和部门/汇报线 `level:*`。组织目录只通过 Contracts `ISystemDirectory` 访问；`sys_user.manager_id` 与部门链路属于 System 域，工作流模块不得直读系统表。

---

## 5. 集成、通知与可观测性

### 5.1 触发器

`flow_trigger` 当前支持 `EVENT`、`WEBHOOK`、`TIMER` 三种来源，公共链路为幂等记录 → 过滤 → 定义解析 → 输入映射 → 发起实例。

- `EVENT` 经持久化发件箱观察与 `flow_trigger_delivery` 投递；
- `WEBHOOK` 入口为 `POST /workflow/hooks/{code}`，校验 HMAC、时间窗、nonce/幂等键并限流；
- `TIMER` 使用 cron、时区与 `next_fire_at` CAS 抢占；
- `latest` 解析当前发布定义，`fixed` 使用指定版本；
- 失败记录按退避重试，执行记录可由 `/workflow/triggers/{id}/records` 查询。

当前没有 `FORM_EVENT` 触发来源，不得沿用旧计划中的四类来源声明。

### 5.2 连接器与自动化

- 自动化节点支持 `http`、`variable`、`message` 三类动作，按配置顺序执行；HTTP 或消息动作失败会使当前办理事务回滚，接收人为空的消息动作只告警并跳过。
- 直连 HTTP 动作允许 `GET/POST/PUT/DELETE`，仅允许 HTTP/HTTPS 公网地址，禁自动重定向，单次超时 10 秒；请求地址、Header 与请求体支持 `${变量}` 替换。
- HTTP 动作引用连接器编码时，方法由连接器配置决定，允许 `GET/POST/PUT/PATCH`；节点只提供相对路径、请求体和附加 Header。
- 连接器仅允许 HTTPS、公网地址、域名白名单、禁重定向与 Cookie；自定义 Header 按白名单与 CRLF 规则校验。
- 当前可用凭据为 `NONE/API_KEY/BEARER/BASIC/HMAC`；`OAUTH2_CLIENT` 已在枚举中声明，但执行器明确拒绝，未开放。
- 连接器超时为 1~60 秒、重试为 0~5 次、响应上限 64KB；只有可重试错误且请求幂等时才自动重试。
- 不接受自定义凭据类型或签名脚本。

### 5.3 通知与业务状态回写

- 待办、抄送、催办与超时提醒复用 Contracts `IMessageService` 与平台 SSE/站内消息。
- Contracts `IBusinessStatusSink.OnStatusChangedAsync(BusinessStatusChange)` 是业务回写端口；引擎在状态写入的同一事务内同步调用。
- `BusinessStatusChange` 包含实例、定义版本、业务 ID、流程状态、节点、活动状态与操作人。
- 示例 `TestLeaveStatusSink` 写回 `test_leave.status`。当前模块装配只注册该示例适配器；其它业务模块需自行实现并注册端口，工作流模块不得直连业务表，也不得把示例适配器写成所有业务已接入。

### 5.4 可观测性

`Application/Observability/WorkflowTelemetry.cs` 提供 `MudAdmin.Workflow` ActivitySource/Meter，记录实例发起/结束、实例耗时、任务创建/关闭、自动通过与触发器结果。`GET /workflow/monitor/overview` 提供实例、积压与趋势查询。

性能时延必须通过实际压测验收，不能由代码中存在索引或指标直接推导。

---

## 6. 当前 API 与前端路由

### 6.1 控制器前缀

当前真实前缀如下，均为单数或代码中既有名称：

`workflow/definition`、`workflow/connectors`、`workflow/hooks`、`workflow/monitor`、`workflow/event`、`workflow/instance`、`workflow/delegate`、`workflow/eventWait`、`workflow/form`、`workflow/task`、`workflow/spel`、`workflow/triggers`、`workflow/print-templates`、`workflow/leave`、`warm-flow`、`warm-flow-ui`、`workflow/category`。

不存在 `/workflow/instances`、`/workflow/tasks`、`/workflow/definitions`、`/workflow/event-waits` 等旧资源式端点，也不存在 `/workflow/callback/processEvent` 当前入口。

### 6.2 关键真实端点

| 场景 | 方法与路径 |
|---|---|
| 设计器保存/查询 | `POST /warm-flow/save-json`、`GET /warm-flow/query-def`、`GET /warm-flow/query-def/{id}` |
| 流程图 | `GET /warm-flow/query-flow-chart/{id}` |
| 表单加载/办理 | `GET /warm-flow/execute/load/{taskId}`、`GET /warm-flow/execute/hisLoad/{hisTaskId}`、`POST /warm-flow/execute/handle` |
| 在线表单发起/远程选项 | `GET /workflow/form/startable`、`GET /workflow/form/startable/{definitionId}`、`POST /workflow/form/start`、`GET /workflow/form/options/{sourceKey}` |
| 打印渲染 | `POST /workflow/print-templates/{id}/render` |
| 发起/办理/批量 | `POST /workflow/task/startWorkFlow`、`POST /workflow/task/completeTask`、`POST /workflow/task/batchApprove` |
| 协作动作 | `POST /workflow/task/taskOperation/{taskOperation}` |
| 拿回/认领/抄送已读 | `POST /workflow/task/takeBack`、`POST /workflow/task/claimTask/{taskId}`、`POST /workflow/task/ccRead/{hisTaskId}` |
| 跳转/改派/催办/退回 | `POST /workflow/task/jump`、`PUT /workflow/task/updateAssignee/{userId}`、`POST /workflow/task/urgeTask`、`POST /workflow/task/backProcess` |
| 撤销/作废/激活/复活 | `PUT /workflow/instance/cancelProcessApply`、`POST /workflow/instance/invalid`、`PUT /workflow/instance/active/{instanceId}`、`POST /workflow/instance/revive` |
| 实例迁移 | `GET /workflow/instance/getMigrateInfo/{instanceId}`、`POST /workflow/instance/migrate` |
| 事件投递/扫描 | `POST /workflow/event/message/{eventName}`、`POST /workflow/event/timer/scan` |
| Webhook | `POST /workflow/hooks/{code}` |
| 监控 | `GET /workflow/monitor/overview` |

完整端点以控制器特性路由和 OpenAPI 为准。新增或修改端点必须同步权限、菜单、OpenAPI 分组、前端 API 模块与契约测试。

### 6.3 当前前端页面路由

菜单由 `WorkflowInstallSeedContributor` 声明组件路径，`router/access.ts` 通过 `import.meta.glob('../views/**/*.vue')` 动态加载。当前真实页面为：

| 路由 | 页面 |
|---|---|
| `/workflow/category/index` | 流程分类 |
| `/workflow/spel/index` | 表达式配置 |
| `/workflow/processDefinition/index` | 流程定义 |
| `/workflow/processDefinition/design` | MIMIC 流程设计器 |
| `/workflow/processInstance/index` | 流程实例 |
| `/workflow/monitor/index` | 监控看板 |
| `/workflow/task/allTaskWaiting` | 全部待办 |
| `/workflow/leave/index` | 请假示例 |
| `/workflow/eventWait/index` | 事件等待 |
| `/workflow/form/index` | 表单库 |
| `/workflow/form/design` | 表单设计器 |
| `/workflow/form/detail` | 表单详情 |
| `/workflow/form/data` | 表单数据 |
| `/workflow/trigger/index` | 触发器 |
| `/workflow/connector/index` | 连接器 |
| `/workflow/print/index` | 打印模板 |
| `/workflow/delegate/index` | 委托代理 |
| `/workflow/task/myDocument` | 我发起的 |
| `/workflow/task/taskWaiting` | 我的待办 |
| `/workflow/task/taskFinish` | 我的已办 |
| `/workflow/task/taskCopyList` | 我的抄送 |
| `/workflow/start/index` | 发起中心 |

不得使用 `/workflow/task/waiting`、`/workflow/task/finished`、`/workflow/task/copy`、`/workflow/instance`、`/workflow/event-wait`、`/workflow/print-template` 等不存在的页面路径。

### 6.4 前端能力口径

- 加签、减签按钮通过 `taskOperation` 调用 `addSignature`、`reductionSignature`；`addSign/subSign` 只是节点 `buttonPermissions` 的 UI 键，不是种子权限码。操作条统一以 `workflow:task:edit` 控制显隐，接口同样要求该权限。
- 当前审批面板没有顺签 before/after 插入控件。
- MIMIC 审批节点已配置人工审批、`autoPass`、`transferTo`、`suspend` 和多个提前提醒；不提供 terminate。
- 节点事件配置只读透传，提示在流程 JSON 中维护；保存不得丢弃原事件字段。
- 设计器节点包括审批人、抄送人、办理人、条件分支、并行分支、包容分支、规则集、自动化与子流程；不提供 any/ratio join 配置。
- 直连自动化的方法选项为 `GET/POST/PUT/DELETE`；连接器方法由连接器配置决定，不能把受控连接器的 `PATCH` 当成直连动作已开放。
- 设计器是唯一 MIMIC 形态，不再保留经典 LogicFlow 画布或双设计器开关。

---

## 7. 安全与研发约束

### 7.1 权限与数据范围

- 写端点显式声明 `RequirePermission`；Webhook 以签名、时间窗、限流和幂等替代登录权限。
- 权限以控制器与种子为准，关键映射如下；不得把按钮 UI 键、状态机校验或引擎方法误写成独立权限码。

| 操作 | 权限 |
|---|---|
| 发起、办理、终止、退回、拿回、认领、跳转、改派、催办、协作动作 | `workflow:task:edit` |
| 我的待办/已办/抄送、任务详情、下一节点 | `workflow:task:list` |
| 全部待办/已办 | `workflow:task:all` |
| 批量审批 | `workflow:task:batch` |
| 实例列表、我发起、详情/轨迹 | `workflow:instance:list`、`workflow:instance:currentList`、`workflow:instance:query` |
| 撤销、作废、挂起/激活/复活、迁移 | `workflow:instance:cancel`、`workflow:instance:invalid`、`workflow:instance:active`、`workflow:instance:intervene` |
| 实例变量查询/修改、删除、导出 | `workflow:instance:variableQuery`、`workflow:instance:variable`、`workflow:instance:remove`、`workflow:instance:export` |
| 事件消息/扫描、等待维护 | `workflow:event:message`、`workflow:event:scan`、`workflow:eventWait:*` |
| 打印模板与渲染 | `workflow:print:list/query/add/edit/remove/render` |

- 实例/任务/表单数据查询必须校验当前用户、办理人、发起人、抄送人或管理员身份，并应用平台数据范围。
- 新增权限码必须同步 C# 种子，通过权限目录与 `SeedPermissionCoverageTests` 双向校验。

### 7.2 表单与表达式安全

- 只渲染白名单控件；禁止 `script/hook/v-html` 等任意执行入口。
- 保存、发布、发起、办理及历史读取必须执行同一套字段权限与数据约束。
- `hidden` 字段不进入可信提交数据，`readonly` 字段以服务端已有值为准。
- 远程选项只接受登记 `sourceKey`，不接受任意 URL；出网必须执行 HTTPS、公网地址、白名单、重定向与响应大小限制。
- Bean 只能使用显式注册的实现；新增函数、语法或 Bean 必须补负向测试。
- 不得声称当前已实现代码中不存在的求值超时、AST 节点上限或任意代码沙箱；如产品需要此类限制，应实现后纳入验收。

### 7.3 审计与事务

- 定义/表单发布、实例干预、迁移、跳转、复活、批量审批、委托配置必须留操作审计。
- 办理轨迹写 `flow_his_task`，保留办理人、协作类型、动作、目标节点、意见、变量和表单绑定。
- 引擎写路径不得注入 `IUnitOfWork` 自行开启嵌套事务；由命令事务边界保证实例、任务、令牌、历史、等待与业务回写一致。
- 时间统一使用 `TimeProvider`，不得新增 `DateTime.Now`；新增配置键必须同步 `backend/config.manifest.json` 与启动一致性校验。

### 7.4 平台复用

| 需求 | 复用入口 |
|---|---|
| 持久化与事务 | FreeSql、显式实体映射、CodeFirst、平台事务行为 |
| 定时事件 | JobWorker、Quartz、`flow_event_wait` 租约扫描 |
| 通知 | Contracts `IMessageService`、SSE、站内消息 |
| 组织目录 | Contracts `ISystemDirectory` |
| 业务回写 | Contracts `IBusinessStatusSink` |
| AI 表单生成 | Contracts `IFormSchemaGenerator`、`MudAdmin.Ai` |
| 文档渲染 | Contracts `IDocumentRenderer`、`MudAdmin.Documents` |
| 远程选项 | Contracts `IRemoteOptionSource`、`MudAdmin.Platform` |
| 可观测性 | `WorkflowTelemetry`、OpenTelemetry |

---

## 8. 当前未实现项与后续路线

以下内容不属于当前完成度，也不得作为当前 E2E 必过项：

| 路线项 | 当前事实 | 纳入交付前要求 |
|---|---|---|
| any/ratio join、join timeout | 未实现；当前仅 all/inclusive | 先定义策略、拓扑与并发语义，再改保存规则、令牌、设计器和测试 |
| 汇聚到普通审批节点 | 当前保存规则只允许共同结束节点或同族网关 | 先修改 `EnsureJoinTopology`，并证明分支不重复派办、不永久等待 |
| `ERROR_CATCH/ERROR_BOUNDARY` | 只有类型常量 | 明确自动化/子流程失败如何进入错误分支、是否回滚及审计语义 |
| `TERMINATE_END` | 只有类型常量；人工终止是另一能力 | 定义全实例取消、并行分支、子流程与业务回写语义 |
| `MESSAGE_THROW/MESSAGE_END` | 只有类型常量 | 定义消息端口、投递可靠性、幂等与失败处理 |
| compensation | 未实现 | 先定义补偿对象、重放边界、幂等键与审计，再增加命令和执行器 |
| 超时 terminate | 未实现且不在当前枚举 | 如需新增，必须与人工终止、状态机、业务回写统一设计 |
| 事件可视化编辑 | 当前仅展示并透传流程 JSON 中的事件配置 | 增加启动/捕获/边界事件的编辑、校验、摘要与模型往返测试；未完成前不得宣称可视化可配 |
| AI 生成流程 | 当前只有 AI 生成表单 | 新增 Contracts 端口、定义校验与人工确认，不以表单生成能力代替 |
| OAuth2 客户端连接器 | 枚举已声明，执行器拒绝 | 实现令牌获取、刷新、密钥保护与失败重试后再开放 |

路线项不依赖 `IFlowEngine`、`TokenScheduler`、`SubProcessNodeHandler` 等虚构层。实现应沿用现有 `WarmFlowEngine`、Completion 步骤、专项处理器和仓储端口。

---

## 9. 可执行验收要求

### 9.1 模型与架构

| 编号 | 验收条件 |
|---|---|
| A01 | 定义保存后可由 `flow_definition/flow_node/flow_skip` 完整还原；`DefJson` 仅作为 DTO，不存在持久化双真源 |
| A02 | 实例固定 `definition_id/definition_version`，业务字段直接从 `flow_instance` 读取；不存在旧扩展表或旧任务人表依赖 |
| A03 | 架构描述和代码使用 `WarmFlowEngine + Completion + Ports/IFlowEngineRepository`；专项处理器仅描述实际存在的抄送、自动化、规则集 |
| A04 | 实例状态迁移全部经过状态机；同一业务并发发起只允许一条非终态实例，终态后可重新发起 |
| A05 | 同一任务并发办理只产生一次有效推进；失败方不得覆盖结果；边界/超时与人工办理竞争不产生重复任务或重复回写 |

### 9.2 办理与汇聚

| 编号 | 验收条件 |
|---|---|
| A06 | 并行 2/3 分支全部到达共同结束节点或同族网关后才继续；重复到达不增加计数 |
| A07 | 包容网关只等待实际命中分支；未命中分支不创建任务、不增加 `join_expect` |
| A08 | join 完成或取消后清空 `join_group`，重新进入分支不触发唯一索引冲突；退回/终止不遗留 `WAITING_JOIN` |
| A09 | 三人顺签按 `pending_handlers` 逐人放行，队列外用户不能越级办理；驳回结束串行链路 |
| A10 | 会签、票签通过率、固定人数、表达式策略按 `node_ratio` 计算，剩余办理人清理与历史轨迹一致 |
| A11 | 抄送接收人/已读只写 `flow_cc`，历史轨迹为 `flow_his_task(copy)`；他人不能标记已读 |
| A12 | 加减签保持任务和令牌不变；加签保留原办理人，减签至少保留一人；顺签只修改队列与当前办理人 |

### 9.3 子流程、事件与超时

| 编号 | 验收条件 |
|---|---|
| A13 | 一个父令牌只创建一个子实例；输入/输出映射方向正确；仅子实例 `finish` 时恢复父令牌 |
| A14 | 子流程深度超过 5、保存期引用成环被拒绝；父实例干预时未完结子实例被正确清理 |
| A15 | 定时/消息启动、捕获、边界事件从配置到等待、触发、继续/取消完整可用；事件节点字段导入导出不丢失 |
| A16 | `ERROR_*`、`TERMINATE_END`、`MESSAGE_THROW` 等未实现事件不能通过设计器配置为可执行节点，也不能出现在完成清单 |
| A17 | 超时提前提醒不推进任务；最终动作只支持 `autoPass/transferTo/suspend`，缺省为 `autoPass`，未知值或空转办目标在保存/发布/运行期拒绝；人工办结后等待取消，不产生 terminate 行为 |
| A18 | 前端三种超时动作与多个提醒配置可正确序列化、回显和保存；事件配置只读透传且保存不丢失；不宣称 terminate 或事件可视化编辑已实现 |

### 9.4 干预、迁移与表单

| 编号 | 验收条件 |
|---|---|
| A19 | 拿回仅原办理人或超管可执行，从 `approver_snapshot` 恢复完整范围；终态、挂起或该历史记录之后存在 `pass/back/auto_pass/take_back` 记录时拒绝，不区分后续办理人，同秒办理按记录顺序判定 |
| A20 | 迁移按目标节点改写任务、表单绑定、活动令牌与实例版本；旧等待取消、目标边界/超时重建、migrate 历史和业务通知同事务完成；目标只要求已发布，不要求激活 |
| A21 | 迁移拒绝顺签队列、非 ACTIVE 令牌、RUNNING 等待、非法落点和重复映射，失败时数据库无部分写入；挂起实例不得作为推荐验收场景，若保留当前允许行为，须补测试并形成明确产品结论 |
| A22 | 表单发布后版本不可变，新实例使用当前发布版本，历史实例与打印模板按固化的 `form_version_id` 渲染；版本不一致拒绝打印 |
| A23 | 任务/历史表单按绑定快照渲染；显式非法快照不回落节点；`formData` 与 `flow_form_data.data` 同事务一致 |
| A24 | 字段权限、公式、子表联动和远程选项均有服务端校验与前端绕过负向用例 |

### 9.5 集成、权限与门禁

| 编号 | 验收条件 |
|---|---|
| A25 | Webhook 签名错误、超窗、重放、超限请求被拒绝；同一幂等键只发起一次实例，失败记录可按策略重试 |
| A26 | 直连自动化与连接器分别按各自方法集合、协议和出网策略校验；连接器拒绝 HTTP、私网/回环、用户信息、非法 Header、CRLF、未开放凭据和重定向，敏感值不写入日志 |
| A27 | 业务状态变化经 `IBusinessStatusSink` 同事务通知；当前仅验证请假示例适配器，其它业务接入需独立实现、幂等与回滚测试，不得以端口存在推定已接入 |
| A28 | 所有文档端点与控制器一致，所有页面路由与种子/视图一致；不保留复数资源路由或旧页面路径 |
| A29 | 新增端点、权限、菜单和配置键同步登记；OpenAPI、权限目录、配置 manifest 与架构门禁通过 |
| A30 | 后端构建与全部规定测试套件、前端 `lint/typecheck/test:unit` 以本轮实跑为准；不得引用历史通过数量作为本次结论 |

---

## 10. 验证与交付

### 10.1 后端门禁

在 `backend/` 下执行：

```powershell
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
```

离线集成测试按 `backend/AGENTS.md` 中列出的过滤器执行，不依赖 Docker 的用例必须全绿；全量依赖 Docker 的用例需在具备 MySQL/Redis/RabbitMQ 的环境执行。

### 10.2 前端门禁

在 `frontend/admin/` 下执行：

```powershell
pnpm lint
pnpm typecheck
pnpm test:unit
```

设计器模型层至少覆盖节点/分支/表单绑定/顺签/子流程/事件字段的 parse、serialize、validate 往返；审批操作条覆盖真实动作值与按钮权限；超时配置覆盖当前 UI 实际暴露的能力。

### 10.3 场景回归

至少覆盖：

1. 串行审批、退回、拿回、撤销、作废、复活；
2. 并行/包容 all 汇聚、重复到达、退回重走、终止清理；
3. 或签、会签、票签、表达式、顺签与加减签；
4. 子流程启动、输入/输出映射、父流程恢复、深度限制与级联清理；
5. 定时/消息启动、捕获、中断/非中断边界、超时提醒与三种后端动作；
6. 候选池认领、改派、委托时间窗与范围；
7. 实例版本迁移成功与全部拒绝路径；
8. 表单版本固化、字段权限、公式、子表联动、远程选项；
9. Webhook 重放/重试、连接器 SSRF 与 Header 防护；
10. 业务状态回写、站内通知、流程图与监控指标。

### 10.4 文档一致性检查

交付前必须全文检查：

- 无旧实体、旧字段或虚构架构被描述为现行实现；
- 无未实现事件、补偿、any/ratio join、join timeout、timeout terminate 被描述为已交付；
- API 方法、路径、参数路由与控制器一致；
- 前端页面路径与 `WorkflowInstallSeedContributor`、实际视图文件一致；
- 状态、枚举与领域常量一致；
- 章节编号与交叉引用有效；
- 不保留开发过程、评审标注、进度日志或历史测试数量。

### 10.5 验收结果回填

以下数据由主线程在最终门禁执行后回填；本文不预填通过数量，也不以历史日志代替本轮结果。

| 门禁 | 结果 | 日志/证据位置 | 执行时间 |
|---|---|---|---|
| 后端构建 | 成功，0 警告 / 0 错误 | `backend/` 下 `dotnet build MudAdmin.slnx` 本地输出 | 2026-11-25 |
| ArchTests / ContractTests / UnitTests | 75/75、102/102、1021/1021 | 本地 `dotnet test`；ContractTests 以非 update 模式复验 | 2026-11-25 |
| Modules.Demo.Tests / Modules.Workflow.Tests | 23/23、715/715 | 本地 `dotnet test` | 2026-11-25 |
| 离线 IntegrationTests | 224/224 | 按 `backend/AGENTS.md` 过滤器本地执行 | 2026-11-25 |
| 前端 lint / typecheck / test:unit | 本轮改动文件 lint 0 error、Prettier 0 差异；`vue-tsc` 0 error；Vitest 75 文件 / 587 用例全通过 | 本地 `prettier`/`eslint`/`stylelint`、`vue-tsc`、`vitest` 输出 | 2026-11-25 |

仓库既有的非工作流 lint 债（`cspell.json`、`pnpm-workspace.yaml`、`src/utils/**`、`src/components/**`、`src/stores`、`src/views/system` 等 12 个文件、34 个 ESLint error 及对应 Prettier 差异）不在本轮工作流改造范围，保持原状。

---

## 11. 术语

| 术语 | 当前含义 |
|---|---|
| 定义 | `flow_definition` 一行代表一个 `flow_code + version` 版本 |
| 实例 | 一次流程运行，固定 `definition_id/definition_version` |
| 令牌 | 实例内的执行游标，可并行、等待 join、事件或子流程 |
| 汇聚 | 本次实际命中的分支到达共同结束节点或同族网关后继续 |
| 顺签 | 当前办理人通过后，从 `pending_handlers` 弹出下一人 |
| 子流程 | 父令牌创建一个子实例，子实例完成后按输出映射恢复父流程 |
| 表单绑定 | `form_binding` 中 ONLINE 表单 ID 或 BUSINESS 前端路由 |
| 触发器 | 事件、Webhook、定时来源的流程发起配置 |
| 连接器 | 受控 HTTPS 出站调用配置 |
| 业务状态回写 | 引擎经 `IBusinessStatusSink` 通知业务模块更新单据状态 |
