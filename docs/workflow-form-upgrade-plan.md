# 工作流引擎与自定义表单：jnpf 对标证据与研发约束

> 外部对照基线：jnpf v7.0.0 的 `jnpf-dotnet` 与 `jnpf-web-apps-main`。
> 定位：本文只保留非规范性的产品对照证据，不规定当前架构、实施批次或完成度。
> **已被 `workflow-system-completion-plan.md` 取代**：工作流域的当前事实、研发要求与验收标准以主文档为准；本文与之冲突时不得作为实现依据。

---

## 0. 一句话结论

jnpf 的外部基线采用「外置 BPMN 引擎（Flowable）+ 业务状态机 + 全场景审批 + 决策/触发/打印/报表」的产品组合。MudAdmin 当前采用「自研轻量 MIMIC 引擎 + 受控 form-create 在线表单 + CQRS/DDD/Contract 门禁」，两者不按功能名称简单等同。

研发约束：**不引 Flowable、不上 BPMN XML、不执行用户脚本**；沿用主文档规定的 `WarmFlowEngine`、Completion 步骤、专项节点处理器与仓储端口。任何新增能力先区分已实现、部分实现/已知限制、未实现路线，再进入验收，不以本文的历史缺口清单推定当前状态。

---

## 1. 对标总览

| 维度 | jnpf v7.0.0 外部基线 | MudAdmin 当前事实 | 对照约束 |
|---|---|---|---|
| 流程真源 | BPMN 2.0 XML（`WorkFlowVersionEntity.Xml`），Flowable 部署 | `flow_definition/flow_node/flow_skip` 关系表；`DefJson` 仅为设计器 DTO | 结构不同，不建议对齐 XML 真源 |
| 引擎内核 | 外置 Flowable，经 `IBpmnEngine` HTTP 调用 | 自研 `WarmFlowEngine` + Completion + `IFlowEngineRepository` | 不新增虚构 `IFlowEngine`/`TokenScheduler` 层 |
| 节点类型 | start/approver/processing/outside/subFlow/end/connect/timer/global + 决策族 + 触发族 | MIMIC 支持审批、抄送、办理、自动化、子流程、规则集与并行/包容分支；定时/消息事件走等待模型 | 不按节点数量等价推导能力 |
| 并行/汇聚 | Flowable 原生并行、包容、多实例 | 仅 all/inclusive，汇聚到共同结束节点或同族网关 | any/ratio join、join timeout 未实现 |
| 顺签 | `@sequence` 依次审批 | `flow_task.pending_handlers` 队列逐位放行 | 已实现；无 before/after 插入 |
| 子流程 | `subFlow` 节点 + `completeRatio` 回填 | 子实例 `finish` 后按输出映射恢复父流程 | 已实现；无完成比例，异常终态需人工干预 |
| 审批人 | 主管/部门主管/本人/表单变量/环节/候选/接口/逐级等 assigneeType | 用户、`role:/dept:/post:`、变量、Bean、manager/deptLeader/level、静态/candidate/suspend 兜底 | 不照搬 assigneeType 数字键 |
| 多人规则 | 或签/会签/依次 + 比例/人数 + 加签减签转办 | 或签/会签/票签/表达式/顺签 + 转办/委派/加减签 | 以当前 `node_ratio` 与协作为准 |
| 审批动作 | 同意/退回/撤回/加签/减签/转审/暂停/重启/复活/指派/催办/协办/撤销/终止等 | 办理、退回、拿回、终止、撤销、作废、挂起/激活、催办、转办、委派、加减签、改派、跳转、复活、迁移 | compensation 未实现 |
| 条件 | 伪 SQL 与决策节点族 | `WorkflowCondition` 受限表达式 + Bean；规则集节点已实现 | 不引入数据库伪 SQL 或任意脚本 |
| 异常兜底 | `errorRule` 五档 + 候选区补录 + `Compensation` 重建 taskId | `ApproverFallback` 支持静态人员、candidate、suspend、不兜底 | 不虚构 AdminFallback/Skip/CompensateCommand |
| 事件/触发 | 节点事件 + EventBus + 表单/定时/通知/Webhook 触发器 | 定时/消息启动、捕获、边界、任务超时；EVENT/WEBHOOK/TIMER 触发器 | 错误/终止/消息抛出事件未实现；无 FORM_EVENT |
| 超时 | 提醒 + 自动通过/转审 | 多个提前提醒；`autoPass/transferTo/suspend`，前端已有三种动作 UI | timeout terminate 未实现 |
| 表单设计 | FormGenerator、较多控件、JS 脚本/公式/联动/关联表单/OCR | form-create、受控白名单、公式、子表联动、字段权限、远程选项 | 不执行用户脚本 |
| 表单权限 | `formOperates{read,write,required}` 三态 | `hidden/readonly/required/editable` 四态 + 服务端执行 | 保留当前四态模型 |
| 表单数据 | VisualDev 在线表单独立业务表 | 实例 `formData` 供办理；`flow_form_data` 为同事务单据投影 | 不把投影当流程状态真源 |
| 版本 | 模板版本 + 部署 | 定义版本、表单版本、发布冻结、实例版本迁移 | 迁移有明确结构限制 |
| 打印/报表 | PrintDesign + 报表/大屏/门户/数据集 | `flow_print_template` + `IDocumentRenderer`，WORD/HTML→PDF，WORD→DOCX | 不做重前端打印设计器 |
| AI | AI 建表单/流程 | `IFormSchemaGenerator` 已接入表单，需人工确认 | AI 生成流程未实现 |

---

## 2. 可借鉴的产品思路与当前约束

1. **推进与业务适配分离**：沿用 `WarmFlowEngine`、Completion 步骤、专项处理器和 Contracts 端口实现职责分离，不新增第二套引擎接口或处理器注册表。
2. **审批人解析与兜底闭环**：扩展 `WorkflowAssigneeService` 的既有解析链；当前兜底为静态人员、candidate、suspend 或不兜底，不默认转超管，不增加 Skip。
3. **触发与主流程解耦**：沿用 `flow_trigger/flow_trigger_record/flow_trigger_delivery` 与持久化投递，不引入 jnpf 的任务表或完成比例回填。
4. **表单契约贯穿设计、渲染与校验**：沿用受控 rule JSON、白名单与服务端复核，不采用用户脚本。
5. **节点字段权限与版本固化**：沿用四态字段权限和 `form_binding` 快照；发布新表单版本只影响新实例，不级联改写历史单据。
6. **超时提醒与最终动作分离**：沿用 `flow_event_wait` 的 TIMER_TASK 租约与现有设计器，当前最终动作仅 `autoPass/transferTo/suspend`。

---

## 3. 当前项目已有的优势（不要在对标中丢掉）

- **契约与门禁**：OpenAPI 分组 + 黄金报文 + 权限目录双向校验（`ContractTests`/`SeedPermissionCoverageTests`），jnpf 没有等价物。
- **持久化与事务**：FreeSql 显式映射 + `UnitOfWork` + 聚合事件发件箱/收件箱幂等（`domain_event_outbox`/`sys_event_inbox`），流程事件可靠投递的底座已经存在。
- **双宿主调度**：Api（ManageOnly）/ JobWorker（执行端）+ AdoStore/RabbitMQ 广播，`flow_event_wait` 已实现抢占租约、重试、DEAD 状态，优于 jnpf 的裸 Job 表。
- **推送**：`IMessageService` + SSE + Redis Pub/Sub 跨节点，待办/抄送通知无需另造。
- **字段权限四态**：比 jnpf 三态更细，且**服务端二次执行**（防前端绕过）。
- **表单安全模型**：白名单渲染 + 禁用 `script/hook/v-html`，服务端执行字段权限与公式；jnpf 的 JS 脚本能力不作为对标目标。
- **AI/文档适配器**：`IFormSchemaGenerator` 已接入 AI 表单结构生成，`IDocumentRenderer` 已接入打印模板；不得继续描述为“未接工作流”。

---

## 4. 明确不建议照搬

| jnpf 做法 | 不采纳原因 |
|---|---|
| 外置 Flowable（JVM + HTTP） | 引入跨语言部署、分布式事务割裂与引擎升级成本；当前自研引擎按实际验收边界评估，不使用覆盖率猜测 |
| BPMN XML 作为唯一真源 | 与 MIMIC 设计器、表模型、门禁体系冲突；XML 的可读性收益低于维护成本 |
| 伪 SQL 条件求值（`select ... where`） | 依赖数据库方言、难做静态校验、有注入与慢查询风险；用强类型 AST 替代 |
| 用户 JS 脚本（表单 `onLoad/beforeSubmit`、按钮 JS） | 安全与可测试性红线；用声明式规则 + 受限表达式 + `@bean` 扩展替代 |
| 决策表矩阵编辑器 / 评分 / 多元计算全量 | 不按未经验证的使用率决策；当前以已实现的规则集与赋值满足声明范围 |
| 报表/大屏/门户/数据集全家桶 | 超出当前产品定位，且与主数据模型耦合过深 |

---

## 5. 当前差距与限制

### 5.1 已实现，不得重复立项

- 实例固定 `definition_id/definition_version`，运行与历史按固化定义版本读取；不存在 `flow_instance.def_json` 快照。
- 顺签使用 `flow_task.pending_handlers`；子流程仅按子实例 `finish` 恢复父流程；并行/包容 all 汇聚已由 `flow_token` 实现。
- `ApproverFallback`、委托代理、强制跳转、复活、实例版本迁移、规则集、事件/Webhook/定时触发器均已实现。
- 超时提醒与 `autoPass/transferTo/suspend` 已有后端和前端配置；子表联动、服务端公式、受控远程选项、打印模板、AI 表单生成和流程维度指标均已接通。

### 5.2 部分实现或已知限制

| 主题 | 当前限制 | 研发要求 |
|---|---|---|
| 业务状态回写 | 端口与同事务链路存在，当前只注册请假示例适配器 | 新业务实现并注册 `IBusinessStatusSink`，单独验证幂等与回滚 |
| 实例迁移 | 只接纳 `waiting/back`、至少一个待办、全 ACTIVE 令牌等结构；拒绝顺签与 RUNNING 等待；不拒绝挂起实例 | 保持真实边界，补充拒绝路径与失败回滚测试 |
| 拿回 | 超管或原办理人可操作；按历史时间基准检测后续有效记录，不区分办理人 | 测试同人后续办理、同秒历史与完整范围恢复 |
| 事件配置 | 设计器只读透传流程 JSON | 保存不丢字段；可视化编辑未完成前不得宣称可配 |
| 自动化与连接器 | 直连为 GET/POST/PUT/DELETE；连接器为 GET/POST/PUT/PATCH | 分别校验方法、协议、出网策略与失败语义 |
| 汇聚拓扑 | 只允许共同结束节点或同族网关 | 不把 any/ratio 或普通节点汇聚写成当前能力 |

### 5.3 未实现路线

any/ratio join、join timeout、汇聚到普通审批节点、`ERROR_CATCH/ERROR_BOUNDARY`、`TERMINATE_END`、`MESSAGE_THROW/MESSAGE_END`、compensation、超时 terminate、AI 生成流程、OAuth2 客户端连接器和事件可视化编辑均未实现。具体纳入交付前置条件以主文档 §8 为准。

---

## 6. 研发要求

### 6.1 引擎、并发与版本

- `flow_token` 已承载分支谱系、join 作用域、到达计数与等待状态；不存在 `flow_join_wait` 或 `flow_task.branch_key`。当前只实现 all/inclusive，any/ratio 与 join timeout 保持未实现。
- 任务办理采用 Version CAS 单赢预留，关闭采用 `pending + 未逻辑删除` 条件；候选认领采用 `claimed_by IS NULL`；join 采用条件累加和单赢完成；事件租约按状态与时间抢占，不统一描述为 Version CAS。
- 实例在“无后续阻塞节点且无剩余待办”时结束；不能以令牌是否全部清空作为结束条件。
- 沿用 `WarmFlowEngine`、Completion 步骤、专项处理器和 `Ports/IFlowEngineRepository`，不新增 `IFlowEngine`、`TokenScheduler`、`SubProcessNodeHandler` 或 `IHandlerResolver`。

#### A2 引擎职责边界

当前不存在 `IFlowEngine`、`IHandlerResolver`、`INotificationSink` 或 `IFormBindingResolver`。职责分离沿用 `WarmFlowEngine`、Completion、专项处理器与 Contracts 端口，不新增第二套引擎抽象。

#### A3 实例版本与迁移

- 实例创建固定 `definition_id/definition_version`，推进和历史按固化定义版本读取，不使用 `DefJson` 快照。
- 迁移要求 `workflow:instance:intervene`；实例为 `waiting/back`，至少一个待办，目标为同编码不同已发布版本。
- 拒绝顺签队列、非 ACTIVE 令牌、RUNNING 等待和非法落点；允许挂起实例进入当前校验链，不宣称其为推荐场景。
- 任务、绑定、活动令牌、实例版本、等待、迁移历史与业务通知在同一事务更新，失败整体回滚。

#### A4 审批人兜底

- `ext.ApproverFallback` 支持未配置、静态 `user:/role:/dept:/post:` 人员、`candidate`、`suspend` 和不兜底。
- `candidate` 生成无办理人任务，由有权限用户条件认领；`suspend` 生成无办理人任务并等待改派。
- 当前没有 AdminFallback、Skip 或默认转超管策略；不得把旧策略链写成现状。

#### A5 事件边界

- 已实现定时/消息启动、捕获、边界和任务超时；设计器事件字段只读透传。
- `ERROR_CATCH/ERROR_BOUNDARY`、`TERMINATE_END`、`MESSAGE_THROW/MESSAGE_END` 只有常量或查询映射，没有完整执行链，保持未实现路线。

#### A6 子流程

- 节点 `ext` 使用 `SubProcessCode/SubProcessVersionPolicy/SubProcessVersion/SubProcessInput/SubProcessOutput`，支持 fixed/latest。
- 父令牌置 `WAITING_SUB`，子实例通过 `parent_instance_id/parent_token_id` 关联；仅子实例 `finish` 时按输出映射恢复父流程。
- 深度上限 5 与保存期引用图校验已实现；终止、作废或撤销子实例不会自动恢复父流程，需人工干预。
- 当前没有 `completeRatio`、`SubProcessCompleteRatio` 或独立的 `SubProcessNodeHandler`。

### 6.2 审批语义（主题 B）

#### B1 顺签

- `@sequence` 建任务时只激活首位办理人，其余写入 `flow_task.pending_handlers`；当前办理权限在 `flow_task_user`。
- 当前人通过后删除其任务人权限、写入 sequence 历史并弹出下一人；队列为空才关闭任务，驳回直接结束串行链路。
- 顺签加签/减签只修改 `pending_handlers` 与当前办理人，不新增分支，也不使用不存在的 `flow_user` 表。

#### B2 审批人解析

- 当前支持用户 ID、`role:/dept:/post:`、`${变量}`、`#{@bean}`、`manager`、`deptLeader`、部门/汇报线 `level:*`；组织目录只通过 Contracts `ISystemDirectory` 访问。
- 委托在任务创建时按定义、分类、全局优先级选择一条生效记录，只替换一跳，不递归代理。
- `node:节点编码`、`http:连接器编码` 和表单子表 `[*]` 展开不是当前已实现来源；如需扩展，必须沿既有解析链增加实现与测试，不得先写入完成清单。

#### B3 超时与提醒

- `ext.timeout` 使用 ISO-8601 时长，`ext.remind` 配置多个提前提醒，`ext.timeoutAction` 为 `autoPass`、`transferTo:<办理人标识>` 或 `suspend`。
- 提前提醒只通知，不推进；未知最终动作按 `autoPass`，转办失败按 `ApproverFallback` 处理。
- 复用 `flow_event_wait` 的 TIMER_TASK 与现有调度扫描，不新造作业表；当前没有 terminate 动作。

#### B4 流程干预

- 跳转端点 `POST /workflow/task/jump` 要求 `workflow:task:edit`；复活端点 `POST /workflow/instance/revive` 要求 `workflow:instance:active`；迁移要求 `workflow:instance:intervene`。
- 拿回仅原办理人或超管可执行，并拒绝目标历史之后存在有效办理记录的情况，不区分后续办理人。
- 当前没有 `CompensateCommand` 或 compensation 执行器；所有干预写命令沿用 `ITransactionalCommand`、操作审计和控制器权限。

#### B5 规则集节点

- 规则集使用 `Between` 节点与 `ext.NodeKindEnum=decision`，配置位于 `ext.DecisionEnum`。
- `DecisionNodeHandler` 复用 `WorkflowCondition`，按声明顺序匹配首条规则，执行 `then` 赋值并显式路由；无命中走末位 `else`，不创建待办。

### 6.3 自定义表单（主题 C）

#### C1 子表联动

- `group/subForm` 行级 `display/required/disabled` 联动由前端执行，服务端在发起与办理时复核。
- 测试必须覆盖隐藏行数据剔除、必填/禁用绕过和行级规则，与根层字段权限分开验证。

#### C2 受控远程选项

- `remoteSelect` 只接受登记的 `sourceKey`，通过 Contracts `IRemoteOptionSource` 获取选项；不接受任意 URL 或请求头。
- 平台实现限定 HTTPS GET、公网地址、域名白名单、禁重定向与 Cookie，并限制超时、响应大小、缓存、查询参数和选项条数。
- 保存/发布时校验 sourceKey 登记状态，运行期再次按登记键出网；统一使用 `remoteSelect.sourceKey`，不采用 `dataType=remote` 或任意 URL 配置。

#### C3 声明式公式

- 根层字段使用 `calculate:{expr,strict?}`，复用 `WorkflowCondition` 的受限表达式与白名单函数，不执行任意 JS。
- 前端重算只改善交互；发起与办理时服务端再次计算并覆盖提交值，测试不得把前端结果当可信数据。

#### C4 AI 表单结构生成

- `IFormSchemaGenerator` 已接入 `POST /workflow/form/ai/schema`，生成结果必须经 `WorkflowFormRuleValidator` 校验并由用户确认后保存。
- 当前没有 `IFlowDefinitionGenerator`，AI 生成流程保持未实现路线，不以表单生成能力代替。

#### C5 打印模板

- `flow_print_template` 绑定 `form_id/form_version_id`、引擎、`sys_oss` 文件与字段映射；渲染走 Contracts `IDocumentRenderer`。
- WORD/HTML 模板输出 PDF，WORD 可输出 DOCX；渲染校验数据范围、实例参与人、启用状态与固化版本，不做重前端打印设计器。

#### C6 表单版本固化

- `flow_form` 表头编码唯一，`flow_form_version` 同表头版本唯一；发布后版本不可变，复制只生成下一草稿版本。
- 节点/实例/任务/历史使用 `form_binding` 快照，单据固化 `form_id/form_version_id`；新版本只影响新实例。
- 当前不提供在途表单版本迁移、双轨存储或通过复制新 `formId` 批量改绑历史单据。

### 6.4 流程与业务闭环（主题 D）

#### D1 触发器

- `flow_trigger` 只支持 EVENT、WEBHOOK、TIMER；不存在 FORM_EVENT 来源。
- Webhook 真实入口为 `POST /workflow/hooks/{code}`，匿名访问，由 HMAC、时间窗、nonce/幂等键和限流保护；受理返回 HTTP 202。
- 触发记录与投递分别使用 `flow_trigger_record`、`flow_trigger_delivery`；失败按策略重试，不使用 `flow_event_wait` 代替触发投递。

#### D2 自动化与连接器

- 直连 HTTP 允许 GET/POST/PUT/DELETE，仅 HTTP/HTTPS 公网地址，禁自动重定向，单次超时 10 秒。
- 连接器允许 GET/POST/PUT/PATCH，仅 HTTPS、公网、白名单，支持 NONE/API_KEY/BEARER/BASIC/HMAC；OAuth2 枚举已声明但执行器拒绝。
- 连接器超时 1~60 秒、重试 0~5 次、响应上限 64KB，仅瞬时错误且请求幂等时重试；不提供失败补偿策略。

#### D3 业务键与状态回写

- `flow_instance` 直接保存业务字段与 `active_business_key`，唯一索引保证同一业务同时只有一条非终态实例；不存在 `flow_instance_biz_ext`。
- `IBusinessStatusSink` 在流程状态写入的同一事务内同步通知；当前只注册 `TestLeaveStatusSink`，其它业务需自行接入。

### 6.5 可观测、性能与治理（主题 E）

- `WorkflowTelemetry` 已提供 `MudAdmin.Workflow` ActivitySource/Meter，`GET /workflow/monitor/overview` 提供实例、积压与趋势查询；性能必须通过实际压测验收。
- 新增索引必须进入 `UniqueIndexInstaller` 或相应显式映射/安装流程，不得在文档中虚构既有索引。
- 新端点同步 OpenAPI、权限目录与前端 API；新增 Contracts 端口放 `Api.Contracts`，模块依赖面由 ArchTests 校验。
- 新增配置键同步 `backend/config.manifest.json` 与启动一致性校验；不增加兼容开关、影子实例或双写回退。

---

## 7. 当前模型与接口索引

| 类型 | 名称 | 当前事实 |
|---|---|---|
| 定义 | `flow_definition/flow_node/flow_skip` | 版本化定义真源；`DefJson` 仅为 DTO |
| 实例 | `flow_instance` | 固定 `definition_id/definition_version`，直接承载业务字段、变量、绑定与父流程关联 |
| 令牌 | `flow_token` | 分支谱系、join 作用域、到达计数与等待状态 |
| 任务 | `flow_task` | `pending_handlers` 为顺签队列，`approver_snapshot` 为完整办理范围，`token_id` 关联令牌 |
| 任务人 | `flow_task_user` | 当前办理权限；没有 `sequence/status/source` 字段 |
| 表单 | `flow_form/flow_form_version/flow_form_data` | 表头、冻结版本与单据投影 |
| 打印 | `flow_print_template` | 绑定 `form_id/form_version_id`、引擎、OSS 文件与字段映射 |
| 集成 | `flow_trigger/flow_trigger_record/flow_trigger_delivery/flow_connector` | 触发配置、记录、投递与受控 HTTP 连接器 |
| 端口 | `IRemoteOptionSource`、`IFormSchemaGenerator`、`IBusinessStatusSink`、`IDocumentRenderer` | 均位于 Contracts；不存在 `IFlowDefinitionGenerator` |
| Webhook | `POST /workflow/hooks/{code}` | 匿名 + 签名 + 时间窗 + 幂等 + 限流 |
| 迁移 | `GET /workflow/instance/getMigrateInfo/{instanceId}`、`POST /workflow/instance/migrate` | 权限 `workflow:instance:intervene` |
| 干预 | `POST /workflow/task/jump`、`POST /workflow/instance/revive` | 权限分别为 `workflow:task:edit`、`workflow:instance:active`；无 compensate 端点 |

---

## 8. 后续路线约束

- 只对主文档 §8 列明的未实现路线安排新增研发；已完成能力不得重新进入实施批次。
- 项目未发布，不保留兼容层、过渡开关、影子实例、双写或旧模型回退。
- 本文不规定人日、历史测试数量或 P1~P8 批次；验收结果以最终门禁日志为准。

---

## 9. 风险与控制

| 风险 | 影响 | 控制要求 |
|---|---|---|
| 并发办理或 join 竞争 | 重复推进、覆盖结果 | 单赢预留、条件关闭、原子到达与单赢放行；不得增加兼容开关或影子实例 |
| 子流程递归/环或异常终态 | 实例风暴、父流程停滞 | 深度上限、保存期引用图校验、干预时级联清理；异常终态人工处理 |
| 自动化/远程选项出网 | SSRF、内网探测 | 登记键、协议与公网校验、白名单、禁重定向、超时与响应上限 |
| AI 表单生成不可控 | 非法 schema、越权字段 | 服务端白名单校验、人工确认，生成结果不直接发布 |
| 定义或表单版本变化 | 历史语义漂移 | 实例固定定义版本、单据固化表单版本；仅通过受控迁移改写在途实例 |
| 超时转办失败 | 任务停滞 | 按 `ApproverFallback` 的静态人员、candidate、suspend 或不兜底处理，不默认转超管 |
| 业务回写接入不完整 | 流程与单据状态不一致 | 当前仅请假示例；新业务独立实现幂等 sink 并验证异常回滚 |

---

## 10. 与主文档的关系

- `workflow-system-completion-plan.md` 是工作流域唯一决策主文档，规定当前事实、研发要求、验收标准与未实现路线。
- 本文只保留 jnpf 外部产品对照；其中历史差距、批次、评审过程和完成声明均不构成当前实现依据。

---

## 11. 验收口径

- 以后端构建、ArchTests、ContractTests、UnitTests、Modules.Demo.Tests、Modules.Workflow.Tests、离线 IntegrationTests，以及前端 `lint/typecheck/test:unit` 的最终实跑日志为准。
- 当前能力的验收条件使用主文档 A01~A30；未实现路线不得进入当前 E2E 必过项。
- 新增端点同步权限、菜单、OpenAPI 与前端 API；动态数据源、自动化、连接器和 AI 表单生成必须有负向用例。
- 不附回退开关、影子实例、双写方案或历史测试数量。

---

