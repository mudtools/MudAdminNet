# RuoYi-Vue-Plus → .NET 10 迁移实施方案

> **修订（2026-11-23）**：基础设施拆分已落地，文中"模块引用 RuoYi.Infrastructure / 类型位于 Infrastructure 目录"等表述为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准。

- 版本：v2.3（研发交付版，2026-11-17，纳入 DotNetCore.CAP 与 MiniExcel）
- 源系统：RuoYi-Vue-Plus 6.1.0（Java 21 / Spring Boot 4.1.2，分支 6.X）
- 目标平台：.NET 10（LTS，官方支持至 2028-11）
- 迁移性质：**按契约重写 + 绞杀者模式分批切流**，非代码翻译。

## 1. 概述

### 1.1 目标与硬性约束

1. 采用 DDD 分层架构，CQRS/中介者组件使用 **Mediator 全家桶**（Mediator.Abstractions + Mediator.SourceGenerator）。
2. **WebAPI 接口签名保持一致**：路由、HTTP 方法、参数名、请求/响应体结构、Header 约定、错误码全部复刻，前端 plus-ui 零改动。
3. 技术栈：ORM = **FreeSql**（多数据库）、缓存 = **StackExchange.Redis**、消息队列 = **RabbitMQ.Client**、计划任务 = **Quartz.NET**、OSS = **AWSSDK.S3**、Excel = **NPOI**、认证 = **ASP.NET Core Identity + JWT**、AI = **Microsoft.Agents.AI（Microsoft Agent Framework）**。
4. warm-flow 工作流按 **12 表模型与办理语义自研移植**为 .NET 领域模块，**最后迁移**。
5. SnailJob 由 **Quartz.NET + 自研**重试/广播/分片/MapReduce 替代；hutool 被引用功能全部 **.NET 自研实现**（SharedKernel 工具集）。
6. **数据库 Schema 由 FreeSql CodeFirst 自动同步**（`UseAutoSyncStructure(true)`，以显式实体映射为准，不再维护手写建表脚本），不做数据迁移。

### 1.2 总体策略

- 新建 .NET 解决方案，**YARP 网关**按路由前缀分流（配置驱动 + 热更新），逐模块灰度；Java 与 .NET 双跑共库，任一模块同一时刻只有一端可写。
- **认证原子切流**：登录/令牌体系不跨栈拆分，随 P2 一次性切换；沿用源 jwt-secret-key 与 Redis 会话 key 规则，保证回切时登录态有效。
- **工作流最后迁移**：其余模块切流后实施 P5；期间 Java 工作流侧车经 HTTP 回调适配器与 .NET 业务交互。
- 新增基础设施：RabbitMQ 集群（源端消息队列基于 Redis，无 MQ）、Quartz AdoJobStore 表（QRTZ_*）、CAP Outbox 表（cap.*），均备四方言脚本；snailjob-server / snailai-server / monitor-admin 随切流退役。
- 回滚：网关按模块粒度秒级回切；Schema 未变，无数据迁移；若双栈会话序列化不兼容，回切后要求重新登录（需提前公告）。

---

## 2. 源系统盘点

### 2.1 模块与规模

| 分组 | 模块 | 说明 |
|---|---|---|
| 入口 | ruoyi-admin | DromaraApplication，Jetty 8080，AuthController/CaptchaController 等 3 个 Controller |
| 业务 | ruoyi-system | 19 个 Controller（system 15 + monitor 4：online/operlog/loginInfo/cache） |
| 业务 | ruoyi-workflow | 7 个 Controller，warm-flow 2.1.1，12 张流程表 |
| 业务 | ruoyi-gen | 1 个 Controller（/tool/gen），anyline 读元数据 + FreeMarker 模板（20 个 .ftl） |
| 业务 | ruoyi-job | 0 个 Controller，SnailJob 执行器（11 个任务，含 MapReduce/广播/分片） |
| 业务 | ruoyi-ai | 1 个 Controller，snail-ai-agent（gRPC + OpenAPI） |
| 业务 | ruoyi-demo | 20 个演示 Controller（作为迁移验收样本） |
| 契约 | ruoyi-api | 进程内接口层：8 个 Service 接口 + DTO + LoginUser/LoginBody + 工作流事件 |
| 通用 | ruoyi-common × 25 | core/web/security/satoken/mybatis/redis/excel/oss/job/log/json/translation/sensitive/encrypt/push/mqtt/sms/mail/social/doc/liteflow/elasticsearch/ai/mcp/bom |
| 扩展 | ruoyi-extend | monitor-admin、snailjob-server、snailai-server（均退役） |

规模：@RestController 共 **52 个**；@SaCheckPermission **197 处**；@Log **121 处**；hutool import 涉及 **210 个文件**。

### 2.2 WebAPI 契约要点（必须复刻）

- 统一返回体 `R<T>`：`code:int / msg:string / data:T`，成功码 200。
- 分页返回体 `PageResult<T>`：`total:long / rows:Collection<T>`（6.X 已非旧版 TableDataInfo）；入参 `PageQuery`（pageNum/pageSize/orderByColumn/isAsc）。
- 路由前缀：`/auth/*`、`/system/*`、`/monitor/*`、`/resource/*`（oss、oss/config、message、sms/code、email/code）、`/workflow/*`、`/tool/gen`、`/demo/*`、`/snail-ai`。
- 认证：`POST /auth/login`（body 含 clientId + grantType，password/sms/email/social/xcx 五种策略，@ApiEncrypt 接口加密）；token 放 Header `Authorization`，另需 Header/Param `clientid` 与 token 内一致。
- 登录返回体 `LoginVo` 为 **snake_case**：`access_token / refresh_token / expire_in / refresh_expire_in / client_id / scope / openid`；前端随后调用 `GET /system/user/getInfo`（user/roles/permissions）与 `GET /system/menu/getRouters`（动态路由）。
- sa-token 配置：token-name=Authorization、is-concurrent=true、is-share=false、jwt-secret-key；token 可从 **Header/Cookie/Query** 读取（SSE EventSource 依赖 Query 传 token）。
- 存量密码哈希为 **hutool BCrypt**（sys_user.password）。
- 接口加密：RSA 传 AES 密钥，Header `encrypt-key`。
- 实时推送：SSE `GET /resource/message`（默认）或 WebSocket 同路径二选一；收件箱 `GET /resource/message/box`；MCP 端点 `/mcp`（Streamable HTTP）。
- JSON 行为：大数字（Long/雪花 ID）转字符串、定制日期格式、序列化期字段翻译（@Translation）与脱敏（@Sensitive）。
- 验证码 `GET /auth/code`；全局异常统一 R 错误体；XSS 过滤、防重提交、CORS、I18n。

### 2.3 核心机制清单

| 机制 | 源实现 | 迁移关注点 |
|---|---|---|
| 认证鉴权 | sa-token 1.46 + JWT，LoginUser 存 Redis TokenSession | Identity + JWT + 自研会话层（§5.1） |
| ORM | MyBatis-Plus 3.5.18 + MPJ 联表 + dynamic-datasource | 拦截器链：数据权限→分页→乐观锁；自动填充、逻辑删除、雪花 ID |
| 数据权限 | @DataPermission/@DataColumn + DataScopeType（全部/自定义/本部门/部门及以下/仅本人） | FreeSql 全局过滤器 + 表达式树 |
| 缓存 | Redisson 4.8 + Caffeine 二级缓存 | StackExchange.Redis + 本地缓存 + 失效广播 |
| 锁/限流/幂等 | lock4j + @RateLimiter + @RepeatSubmit | 自研 Lua 锁（看门狗）/令牌桶/幂等键 |
| 消息队列 | RedisUtils/QueueUtils（阻塞/优先/延迟/有界队列 + 主题订阅），**源端无 MQ** | RabbitMQ 承载，新增基础设施 |
| 调度 | SnailJob 2.0.2（独立 server + 重试 + MapReduce/广播/分片） | Quartz.NET + 自研语义（§5.7） |
| Excel | Fesod 2.1.0（EasyExcel 系），注解驱动（@ExcelDictFormat/@ExcelDynamicOptions/@CellMerge 等） | NPOI + 自研 Attribute 映射层 |
| OSS | AWS SDK v2 S3AsyncClient，OssFactory 按 sys_oss_config 多配置 | AWSSDK.S3 v4 |
| 工作流 | warm-flow 2.1.1（12 表）+ LiteFlow 办理链（16 组件）+ SpEL 办理人 + 内置设计器 /warm-flow-ui | 自研移植，最后迁移（§5.6） |
| 日志 | @Log → 异步事件 → sys_oper_log / sys_login_info | Mediator Notification + 后台队列 |
| 翻译/脱敏/加密 | Jackson JsonValueEnhancer；@EncryptField（AES/RSA/SM2/SM4） | System.Text.Json 转换器管线 + FreeSql AOP |
| 三方集成 | JustAuth 16 平台、sms4j、hutool 邮件、mica-mqtt、Easy-Es（默认关）、ip2region | 逐项替代（§4） |
| AI | snail-ai-agent（gRPC）+ spring-ai MCP | Microsoft.Agents.AI + MCP C# SDK |
| 多租户 | **6.X 已移除**（sys 表无 tenant_id，仅 warm-flow 表保留该列） | 无需移植租户拦截器 |
| 数据库脚本 | MySQL 主脚本 + Oracle/PostgreSQL/SQLServer 方言（ry_vue 24 表、ry_workflow 12、ry_job 23、ry_ai 23） | Schema 保留；FreeSql 可额外支持达梦/金仓 |

---

## 3. 目标架构设计（DDD + Mediator）

### 3.1 解决方案结构

```
RuoYi.Net/
├── src/
│   ├── RuoYi.Api/                        # 接入层（ASP.NET Core 10，唯一装 Mediator.SourceGenerator 的 Web 宿主）
│   │   ├── Controllers/                  #   52 个 Controller 按源路由 1:1 复刻（薄壳：DTO→Command/Query→R<T>）
│   │   ├── Filters/                      #   响应包装 R<T>、端点元数据（[Log]/[RepeatSubmit]/[RequirePermission]）
│   │   ├── Middleware/                   #   请求日志、API 解密、XSS、clientid 校验、限流、幂等、操作日志（§3.4 管道）
│   │   └── OpenApi/                      #   内建 OpenAPI + Scalar，分组与源 springdoc 对齐
│   ├── RuoYi.Application/                # 应用层：Command/Query/Handler、DTO 映射(Mapperly)、Pipeline Behaviors
│   │   ├── System/  Workflow/  Gen/  Job/  Ai/  Resource/  Auth/  Demo/
│   │   └── Behaviors/                    #   Validation、Logging、Transaction、DataPermission、RateLimit、RepeatSubmit
│   ├── RuoYi.Domain/                     # 领域层：聚合/实体/值对象/领域事件/仓储接口/领域服务（零基础设施依赖）
│   │   ├── System/（User/Role/Dept/Menu/Dict/Config/Oss/OperLog…）
│   │   ├── Workflow/（FlowDefinition/FlowInstance/FlowTask + 办理状态机）
│   │   └── Shared/（IDomainEvent、IRepository<T>、业务规则）
│   ├── RuoYi.Infrastructure/             # 基础设施层
│   │   ├── Persistence/                  #   FreeSql（多库 Provider、全局过滤器、AOP 填充/加密、UnitOfWork）
│   │   ├── Caching/                      #   StackExchange.Redis、二级缓存、分布式锁、Lua 限流
│   │   ├── Messaging/                    #   RabbitMQ.Client + DotNetCore.CAP（Outbox/重试/仪表盘）、Redis pub/sub
│   │   ├── Scheduling/                   #   Quartz.NET（AdoJobStore 集群、自研重试/广播/分片/MapReduce）
│   │   ├── Storage/                      #   AWSSDK.S3 OssClient（sys_oss_config 多配置，keyed DI）
│   │   ├── Excel/                        #   NPOI + Attribute 映射层
│   │   ├── Identity/                     #   Identity 自定义 Store/BCrypt Hasher + TokenService（JWT+Redis 会话）
│   │   ├── Ai/                           #   Microsoft.Agents.AI（MAF）+ MCP C# SDK
│   │   ├── Integration/                  #   MQTTnet、自研 MailUtil、SmsProviders、OAuth、ip2region、ES
│   │   └── Serialization/                #   System.Text.Json 管线（翻译/脱敏/大数/日期 Converter）
│   ├── RuoYi.SharedKernel/               # R<T>/PageResult<T>/PageQuery/异常体系/错误码/自研工具集(hutool 替代)/常量
│   └── RuoYi.Api.Contracts/              # 对应 ruoyi-api：跨模块契约接口 + DTO + LoginUser + 事件定义
├── modules/
│   ├── RuoYi.Modules.Demo/               # 纵向切片演示模块（模块范式样板；扩展模块照此新建，见 module-refactor-plan §5）
│   └── RuoYi.Modules.Workflow/           # 工作流模块（warm-flow 12 表移植：分类/表达式已落地，定义/实例/任务引擎待续）
├── workers/
│   └── RuoYi.JobWorker/                  # Quartz 宿主（可独立部署，装 SourceGenerator）
├── tests/
│   ├── RuoYi.ContractTests/              # OpenAPI 契约对比 + 双跑报文 diff
│   ├── RuoYi.UnitTests/                  # xUnit + NSubstitute
│   └── RuoYi.IntegrationTests/           # Testcontainers（MySQL/Redis/RabbitMQ）
└── docs/
```

依赖方向：`Api → Application → Domain ← Infrastructure`；SharedKernel 横切；跨模块调用走 Api.Contracts，禁止模块间直接引用实现。以 NetArchTest 架构守护测试固化。

> 修订（2026-11-17）：读侧 QueryHandler 已下沉到 `Infrastructure/ReadModels`（方案 B），Application 只保留 Command + Query 定义；
> 表示层过滤器/中间件/JSON 管线归 Api；Contracts 保持零基础设施包。细则与门禁见 `docs/layering-refactor-plan.md`。

> 修订（2026-11-18，模块化重构）：新增 `modules/` 模块程序集层——Demo/TestDemo 全量收敛于 `RuoYi.Modules.Demo`，
> 扩展模块（项目管理/费控）照模块范式新建（一个模块 = 一个程序集，只引用 SharedKernel/Contracts/Infrastructure）；
> 领域原语与纯标记特性归 SharedKernel，跨切端口/调度编写抽象归 Contracts；核心程序集禁止引用模块。
> 代码生成产物同步改模块范式（16 套：模块全切片 + csproj + 装配扩展 + 前端 + SQL），渲染器为自研
> `PlaceholderTemplateRenderer`（零第三方依赖，非 Scriban）。细则见 `docs/module-refactor-plan.md`（最高优先）。

> 进度（2026-11-18，P5 工作流）：
> ① `RuoYi.Modules.Workflow` 模块已建立并接入双宿主；
> ② `flow_category`（含 `categoryTree`、Excel 导出、分类名翻译实现）与 `flow_spel` 端点 1:1 对齐；
> ③ `flow_definition` 定义管理全量落地（list/unPublishList/getHisListByKey/{id}/POST/PUT/publish/unPublish/
> remove/copy/active/importDef/exportDef/xmlString），含 `DefJson` 导入导出、按 flowCode 递增版本、
> 发布时旧版本"已用→失效(9)/未用→未发布(0)"、节点办理人前置校验、结构校验（移植 warm-flow
> `FlowConfigUtil`/`checkFlowLegal`）；`flow_node`/`flow_skip`/`flow_instance`/`flow_his_task` 已映射。
> ④ 设计器后端 `/warm-flow/**` 已落地：`save-json`（结构校验 + 版本/发布态保护 + 节点跳转整体替换）、
> `query-def`（含分类树）、`query-flow-chart`（实例 def_json 快照 + 三原色/顶部文字）、
> `handler-type/result/feedback/dict`（用户/角色/部门/岗位/SpEL 五页签，经新增 Contracts 只读端口
> `ISystemDirectory` 读取系统目录）、`node-ext`、`listener-list`，以及 `/warm-flow-ui/config`。
> ⑤ 实例/任务**查询侧**已落地：`flow_task`/`flow_user`/`flow_instance_biz_ext` 映射补齐，
> `/workflow/instance`（pageByRunning/pageByFinish/pageByCurrent/getInfo/flowHisTaskList/instanceVariable）与
> `/workflow/task`（pageByTaskWait/pageByTaskFinish/pageByAllTaskWait/pageByAllTaskFinish/pageByTaskCopy/
> getTask/currentTaskAllUser）端点齐备，含状态名/分类名/办理人姓名翻译与办理时长格式化。
> 已记录的实现偏差：待办/已办不 join `flow_user` 以避免一人多角色造成重复行（"我的"先解析任务 id 集合），
> 因此"全部待办"包含未落办理人行（引擎未写出）的历史数据。
> ⑥ 办理写侧（引擎最小闭环）已落地：`/workflow/task/startWorkFlow|completeTask|terminationTask`、
> `/workflow/instance/cancelProcessApply|invalid|active/{id}|updateVariable`；引擎 `WarmFlowEngine` 实现
> 实例创建（def_json 快照）、申请人节点待办、通过/退回/任意跳转、退回沿用原办理人、结束节点收尾、
> 终止/撤销/作废清空待办并写历史留痕、变量合并、`flow_instance_biz_ext` 写入；
> 办理人解析支持纯用户 id、`role:/dept:/post:`（新增目录端口 3 个方法）与 `${initiator}`。
> ⑦ 请假单示例闭环已落地（`test_leave`）：`/workflow/leave` 的 list/export/{id}/POST/PUT/DELETE/
> `submitAndFlowStart`；新增/修改按"起止日差 +1"重算天数、申请编号取时间戳、状态缺省 draft；
> 提交内联调引擎发起（缺省流程编码 `leave1`，变量带 leaveDays/leaveType/remark）；
> 新增 `IFlowProcessListener` 回调替代源端 `ProcessEvent` 监听，流程状态变化自动回写 `test_leave.status`；
> 删除请假单同步级联逻辑删除实例/待办/办理人/历史任务。
> ⑧ 跳转条件求值已落地：`WorkflowCondition` 实现源端条件 DSL（`eq/ne/gt/ge/lt/le/like/notLike`
> 的 `type@@变量|值` 形式）与 `spel/snel/default` 前缀的基础布尔表达式（比较/逻辑/括号/字面量，
> 无前缀条件亦按表达式求值）；`WorkflowPath.ExpandGateway` 复刻互斥（空条件兜底）/并行/包容（条件过滤）
> 三类网关分支展开并递归嵌套网关；引擎按展开结果一次生成多分支待办；新增
> `POST /workflow/task/getNextNodeList`（BFS + 条件试算，变量缺失分支跳过）与
> `GET /workflow/task/getBackTaskNode/{taskId}/{nowNodeCode}`（固定驳回节点 > 受托人限制 > 历史可达节点）。
> ⑨ 会签/票签已落地：`WorkflowCooperate` 移植源 `CooperateType` 的 nodeRatio 编码
> （0 或签 / 100 会签 / 0~100 票签通过率 / `passCount=N` / `rejectCount=N`）与
> `TaskServiceImpl.cooperate` 的比例、人数、驳回率公式；引擎在多办理人节点上先做协作判定——
> 未达阈值只写一条办理留痕并移除该办理人待办权限（任务保持），达阈值/或签/会签驳回才关闭任务并流转。
> ⑩ 票签表达式与协作动作已落地：
> ① 票签表达式策略按源 `VoteSignStrategy{Default,Spel}` 实现——`default@@${...}` 剥离包裹、`spel@@...`
> 直接求值，注入 `skipType/passNum/rejectNum/todoNum/allNum/isPass` + 流程变量；Bean 调用明确拒绝；
> ② `POST /workflow/task/taskOperation/{taskId}` 支持 transfer 转办 / depute 委派 / addSignature 加签 /
> reduceSignature 减签，全部走「校验权限 → 写协作留痕（skipType=NONE、状态 approval）→ 增删 flow_user」，
> 委派办理完成自动回到委托人（源 handleDepute）。
> 关于顺签：上游 core 仅定义了 `CooperateType.isSequenceSign` 而**无任何调用方**（`@sequence` 未被引擎使用），
> 故本端同样只识别不串行，待上游实现后再跟。
> ⑪ 主链路集成测试与并行汇合修正：新增 `FlowEngineSqliteTests`（Sqlite 临时库 + 真实映射 + 审计 AOP）覆盖
> 「发起 → 条件网关分支 → 并行网关双分支 → 会签两人 → 汇合结束」与「大天数走另一分支」「未发布不可发起」；
> 相应修正并行汇合语义——某分支到达结束节点但仍有其它待办时实例保持运行中，最后一条分支办结才结束。
> 工程要点（坑）：FreeSql 3.5 批量插入传 `IReadOnlyList<T>` 会在 Sqlite/MySql 分片 SQL 生成阶段抛 NRE，
> 仓储一律先转 `List<T>`。
> ⑫ 流程图节点着色与 `flow_event_wait` 事件等待已落地：
> ① 着色：`WorkflowChartStatus`（0未办理/1待办理/2已办理，三原色按源端 `getChartRgb` 顺序下发）、
> `query-flow-chart` 按历史任务/当前待办计算节点状态，并输出悬浮提示（任务名称、审批人、状态、耗时、时间、意见）
> 与顶部文字；
> ② 事件等待：`flow_event_wait` 全列映射（含 status/next_trigger_at、retry、lock、version 等抢占字段），
> `WorkflowEventTriggers` 支持 AFTER（ISO-8601/秒）、FIXED（`R{n}/时长` + 重复次数）、POINT_IN_TIME；
> 定时/消息捕获节点（`node.event_type` + `node.ext` 的 eventTrigger* 参数）在生成待办时不派办理人而是落等待行；
> `POST /workflow/event/timer/scan` 扫描到期行、`POST /workflow/event/message/{eventName}` 投递消息，
> 均经引擎 `FireEventAsync` 以 system 身份留痕并继续流转；`GET /workflow/event/wait/list` 查询等待记录。
> 等待行触发后一次性消耗（置 `DEAD`，`next_trigger_at` 清空）；重复型定时事件由节点再次进入时重新建行。
> 上游此快照的 `flow_event_wait` 仅有表结构、无 Java 实现，上述语义按表注释与 BPMN 约定推定（已在此注明）。
> ⑬ 调度与任务维护三件：① 定时事件扫描已注册为 JobWorker 作业 `workflowEventTimer`（`[JobExecutor]` +
> `Scheduling:Jobs` 30 秒间隔，多实例按 status+next_trigger_at 抢占式扫描，`RETRY` 行到点重试）；
> ② `PUT /workflow/task/updateAssignee/{userId}` 批量改派（清空原办理人 + 重建 type=1 权限）；
> ③ `POST /workflow/task/urgeTask` 催办，经契约端口 `IMessageService` 落库 sys_message 并跨节点推送
> （跳转待办页），发送人数为 0 时明确报错。
> ⑭ 收尾补齐：① `getTask` 详情补全 `buttonList`（节点 ext 的 ButtonPermissionEnum）、`varList`（VariablesEnum，
> key=value）、`copyList`（node_config 未启用时为空）、`applyNode` 标记，并按源 `checkTaskReadAccess`
> 加读权限（管理员/发起人/当前办理人）；② `POST /workflow/task/backProcess` 驳回到申请人（当前已在申请人节点则拒绝）；
> ③ 新增工作流字典种子（wf_business_status / wf_task_status 本端语义化取值 + leave_type，定义于 `WorkflowInstallSeedContributor.GetSeedData()`）
> 与 demo_leave 演示流程种子（同一贡献者，可直接跑通请假单闭环）。
> ⑮ 交付前核验与修复（本轮）：逐项核对源端路由与实现，修复 8 个缺陷 ——
> ① 设计器保存/复制/导入导出丢失节点事件字段（DefJson 缺 eventType/eventName/attachedToNodeCode/interrupting，
> 重新保存会静默把定时/消息节点变成普通审批节点）；② 设计器保存覆盖 `def_config` 与激活状态（挂起定义被改回激活）；
> ③ 同一业务可重复发起多个运行中实例；④ 挂起实例仍可办理；⑤ 已结束实例仍可终止/作废；
> ⑥ `getInfo/{businessId}` 未发起时抛 500（源端返回 null）；⑦ `RETRY` 等待行不再被扫描（失败永不重试）；
> ⑧ FIXED 定时事件触发后遗留 `WAITING` 行（下次扫描因任务已关闭而空转）。同时补齐：
> 实例删除端点（`deleteByInstanceIds`/`deleteByBusinessIds`）、任务/实例写端点权限码（`workflow:task:edit`、
> `workflow:instance:cancel|invalid|active|variable|remove`）、抄送分页缺失的实例/申请人/分类过滤。
> ⑯ 定时任务（事件等待）管理面与定时启动已落地：
> ① `POST /workflow/task/startWorkflow` 之外的契约补齐——`/workflow/instance/cancelProcessApply` 方法由 POST 修正为 **PUT**
> （源端 `@PutMapping`，此前方法不一致会让 plus-ui 收到 405）、新增 `DELETE /workflow/instance/deleteHisByInstanceIds/{ids}`
> （只清理已结束实例，运行中实例原样保留）；
> ② 新增源端 `FlwEventWaitController` 对应端点：`GET /workflow/eventWait/list`（statuses/eventTypes 多选、
> timerOnly 默认只查定时类、flowCode/businessId/nodeCode/eventName、nextTriggerAt 区间、排序白名单）、
> `GET /workflow/eventWait/summary`（waiting/retry/running/dead/cancelled 计数）、`GET /workflow/eventWait/{id}`、
> `POST /workflow/eventWait/trigger`（定时启动手动补发）、`POST /workflow/eventWait/{id}/revive`（已死记录复活）；
> 视图对象按源 `FlowEventWaitVo` 补全 flowName/businessId/eventTypeName/statusName/timezone/retry*；
> ~~`timerEnabled`~~（第二轮配置审计 T-08 已删除该配置键与 DTO 字段：定时扫描是否开启由执行端
> `Scheduling:Jobs → workflowEventTimer` 单一决定，不再返回"假绿灯"）；
> ③ **定时启动（TIMER_START）**：定义发布/激活时按开始节点事件配置重建等待行（`definition_id + node_code`，
> 无实例），下架/挂起/删除取消待触发行，旧发布版本一并取消；到期扫描区分 `TIMER_START`（新建实例）与
> `TIMER_CATCH`（唤醒实例）；定时启动实例的申请节点按 `auto_pass` 自动通过（留痕 approver=system），
> 首个待办落在后续节点配置的办理人上；`FIXED` 策略按 `R{n}/间隔` 推进并在达到上限后终结等待行；
> 业务主键按源端约定生成 `T{waitId}_{计划时间}`，手动补发可指定业务主键且**不推进**等待行；
> ④ 仍然保留的裁剪：消息启动（MESSAGE_START）只识别不建等待行（外部按事件名投递的启动链路未接）。
> 测试：`FlowEngineSqliteTests` 新增 6 条（发布建行+扫描自动通过+`FIXED` 推进终结、手动补发不推进、
> 下架取消、复活重排期、查询/统计/详情回填、已结束实例删除边界），模块测试 175 通过。

> ⑰ 监听器体系已接入（依据本地 warm-flow 源码 `ListenerUtil` / `ListenerVariable` / `InsServiceImpl.start` /
> `TaskServiceImpl.skip`，本地源码为 1.8.9，监听器 SPI 与源端 2.1.1 调用面一致）：
> ① 新增 `Application/Listeners`：`IWorkflowListener`（`Path` 对齐设计器 `listener_path`）、`IWorkflowGlobalListener`
> （start/assignment/finish/create 四钩子）、`WorkflowListenerDispatcher` 与 `WorkflowListenerConfig`；
> 派发顺序「节点 → 定义 → 全局」，`listener_type`（逗号）与 `listener_path`（`@@`）按下标对齐，
> 路径 `path({"k":"v"})` 的括号原文经 `ListenerParams` 透出（等价源 `WarmListenerParam`）；未注册路径只记日志跳过。
> ② 引擎挂钩：`StartAsync`（start→assignment→create）、`CompleteAsync`（start → assignment → finish → create）、
> 自动推进（事件触发/定时启动，assignment→finish→create）、`TerminateAsync`（start）；
> 监听器可读写流程变量（派发后按字典整体回写实例，支持删除被消费的键）与改写 `Approvers`（落库时重建办理人）。
> ③ 内置 `RuoYiGlobalListener` 复刻源 `WorkflowGlobalListener` 的两条硬语义：start 合并节点 ext 的
> `VariablesEnum` 变量；assignment 按 `{pass|back}:{节点编码}` 变量改派办理人（pass 只消费一次、back 保留），
> 申请节点回落发起人。办理人解析失败先留空交给监听器补齐，派发后仍为空才拒绝。
> ④ `/warm-flow/listener-list` 改为列出应用注册的 `IWorkflowListener`（源端由宿主实现 SPI，RuoYi 未提供即空）。
> 测试：新增 `WorkflowListenerTests` 6 条（节点/定义派发与参数、未注册路径降级、ext 变量注入参与网关条件、
> `pass:` 改派并消费、`back:` 改派并保留、监听器下拉），模块测试 181 通过。

> ⑱ 事件模型收口——消息启动与边界事件（本轮）：
> ① **MESSAGE_START**：发布/激活时开始节点按 `event_name` 生成常驻订阅行（`definition_id + node_code`，无实例、
> 无 `next_trigger_at`）；`POST /workflow/event/message/{eventName}` 在未指定实例（业务主键也未命中实例）时
> 按事件名匹配订阅并新建实例（申请节点 `AUTO_PASS`，业务主键 `M{waitId}_{时间}`，可显式指定；同一事件可反复起流程，
> 订阅行只累加 `repeat_count`）；`POST /workflow/eventWait/trigger` 手动补发同样支持消息启动且不推进订阅行。
> ② **边界事件**：`TIMER_BOUNDARY`/`MESSAGE_BOUNDARY` 按节点 `attached_to_node_code`，在待办创建时落等待行
> （定时边界计算排期、消息边界按 `event_name` 匹配）；触发时按 `interrupting`（空默认中断，兼容 Y/N、true/false、1/0）
> 决定是否关闭附属待办：中断型以 `AUTO_PASS` + `system` 留痕并沿边界节点 PASS 跳转（含网关展开），非中断型保留待办、
> 并行开出边界分支；同任务其它边界等待行随待办关闭统一置 `CANCELLED`。
> ③ 结构校验：消息类事件必须有 `eventName`，边界事件必须挂载到流程内其它节点；发布办理人校验跳过所有事件节点
> （此前定时/消息捕获节点会被误判"未配置办理人"而无法发布）。
> 测试：`FlowEngineSqliteTests` 新增 5 条（消息启动发布建订阅+按事件名投递+重复投递、手动补发不推进、定时边界中断
> 附属待办走 escalate、消息边界中断直达结束、正常办结取消边界），`FlowDefinitionRulesTests` 新增 3 条（消息事件缺名、
> 边界未挂载、事件节点免办理人校验），模块测试 189 通过。

> ⑲ SpEL 命名 Bean（本轮，销项"完整 SpEL 的 bean 方法调用"）：
> ① 新增 `IWorkflowSpelBean`（`Name` 对齐源 Spring bean 名）与 `IWorkflowSpelBeanResolver`
> （实现 `WorkflowSpelBeanResolver`，模块装配时注入全部 Bean，缺名/重名在构造期失败）；
> `WorkflowSpelBeanInvoker` 反射调用 public 实例方法，方法名不区分大小写（兼容定义里的 Java camelCase 与
> C# PascalCase 实现），参数按目标类型转换（decimal→long/int、string→bool/枚举/Guid 等），异常转业务错误；
> ② 表达式求值扩展（源 `SpelHelper` / `HandlerStrategySpel` / `ListenerStrategySpel` / `ConditionStrategySpel`）：
> `WorkflowCondition.EvaluateTemplate` 实现模板语义（`${变量}` 取变量值、`#{表达式}` 求值、多段拼接）；
> `Evaluate`/`EvaluateExpression` 支持 `#{...}` 内的 `@bean.method(args)` 与裸 `@bean`，条件内模板段落可作
> 比较左值（如 `spel@@#{@vote.pass(#passNum,#todoNum)}`）；`WorkflowPath.ExpandGateway` 与
> `WorkflowCooperate.ShouldFinish` 递增透传解析器（旧签名保留，无解析器时给出明确错误）；
> ③ 三处落地：**办理人** `WorkflowAssigneeService` 支持 `${变量}` 取值与 `#{@bean.method(...)}`，结果按源
> `HandlerStrategy.afterEval` 转用户 id（数字/逗号串/集合/JsonElement），分隔符兼容 "," 与源端 "@@"，
> `#{}`/括号内的逗号不拆分，引擎把合并后的流程变量透传进来；**监听器** `listener_path` 为
> `#{@bean.method(#listenerVariable)}` 时按表达式侧效执行（变量含 `listenerVariable` 与流程变量），
> `WorkflowListenerConfig.Resolve` 不再把表达式括号当参数截断；**票签** `nodeRatio` 表达式同样可调 Bean；
> ④ 内置 Bean `spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)`（源 RuoYi `SpelRuleComponent`），
> 经 Contracts 新增同步读端口 `ISystemDirectory.GetDeptLeaderId`（FreeSql 同步查询 sys_dept.leader）；
> 部门未设负责人时回源文案"当前部门未设置负责人，请联系管理员操作。"；`WorkflowAssigneeStorage.ToUserIds`
> 统一表达式结果转换，内置全局监听器的变量改派复用该实现。
> 测试：新增 `WorkflowSpelBeanTests` 12 条（注册表解析/重名、条件布尔与比较、未注册/无解析器拒绝、
> 办理人 Bean 结果与变量取值、内置 `spelRuleComponent` 与缺负责人、监听器表达式执行与路径整体保留），
> `WorkflowCooperateTests` 票签 Bean 用例改为经注册表求值，`FlowEngineSqliteTests` 新增 1 条端到端
> （发起→申请人通过→`#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}` 落到部门负责人），
> 模块测试 204 通过。

> ⑳ 设计器表单与 execute 端点（本轮，销项"execute/* 与表单端点"）：
> ① 新增 `flow_form` 表（由 `FlowForm` 显式映射经 CodeFirst 自动同步，列对齐 warm-flow Form：
> form_code/form_name/version/is_publish/form_type/form_path/form_content/ext + 审计列；不改动源端既有表），
> `FlowForm` 实体（发布态禁止改内容的领域断言）与显式映射、`IFlowFormRepository`/`FlowFormRepository`
> （已发布列表 is_publish=1、内容落库按 del_flag 过滤）；
> ② 设计器端点补齐（`/warm-flow/**`，响应沿用 R&lt;T&gt;）：`GET /published-form`（已发布表单下拉）、
> `GET /form-content/{id}`、`POST /form-content`（FlowDto 的 id+formContent，已发布表单按源
> FORM_ALREADY_PUBLISH 拒绝）、`GET /execute/load/{taskId}`、`GET /execute/hisLoad/{hisTaskId}`、
> `POST /execute/handle?taskId&skipType&message&nodeCode`（表单数据以流程变量 `formData` 落实例/历史任务后复用引擎办理）；
> ③ 表单解析复刻源 TaskServiceImpl.load/hisLoad：节点 `form_custom=Y` 取 `task.form_path`，节点未设置时回落
> 定义级 `form_custom=Y`，未启用返回空表单；`data` 取变量 `formData` 原样返回；`load` 读取前派发
> 节点/定义的 `formLoad` 监听器（`WorkflowListenerDispatcher` 引擎类型新增 FORM_LOAD）；
> ④ `WorkflowVariables.ToMap` 保留对象/数组结构（此前嵌套值被拍平为字符串，formData 回写后无法按对象读取）；
> 新增 `IFlowEngineRepository.GetHisTaskAsync` 支撑已办表单回显。
> 测试：`FlowEngineSqliteTests` 新增 2 条（已发布列表与内容读写/发布态拒绝；发起→加载节点表单 1→表单办理写
> formData→下一节点回落定义级表单 3→已办回显），模块测试 206 通过。

> ㉑ 超时自动审批（本轮，销项"超时自动审批"）：
> ① 约定节点 ext 增加 `timeout`（ISO-8601 时长，如 `PT12H` / `P1D`，兼容纯秒数）：申请节点与后续待办创建时
> 生成 `TIMER_TASK` 等待行（挂接 `attached_task_id`，`next_trigger_at = 创建时间 + timeout`）；
> ② 到点由既有定时扫描（`POST /workflow/event/scan` 与 JobWorker `workflowEventTimer`）触发：以 `AUTO_PASS` +
> `system` 留痕关闭待办，并沿 PASS 跳转（含网关展开）继续流转，与事件触发的自动推进共用同一路径；
> ③ 待办关闭时统一取消挂接其上的等待行（`CancelBoundaryWaitsAsync` 纳入 TIMER_TASK），人工办理/退回/终止后
> 超时不再触发；实例挂起期间不自动审批，等待行顺延一小时再扫描；`/workflow/eventWait` 的 timerOnly 范围
> 纳入 TIMER_TASK（文案"任务超时"）；
> ④ 说明：源端该能力由应用侧 create 监听器 + 外部调度实现（无内置实现），本端按事件等待模型统一承载，
> 配置键 `timeout` 为本端约定。
> 测试：`WorkflowTimeoutTests` 9 条（ISO 解析/非法值降级/等待行字段），`FlowEngineSqliteTests` 新增 2 条
> （到点扫描自动通过并结束、人工办理后等待行取消），模块测试 218 通过。

> 已知裁剪（后续补齐）：顺签 `@sequence`（上游 `isSequenceSign` 无调用方）。
> 另注：`flow_task/flow_his_task.flow_status` 本端使用语义化字符串（pending/pass/back/approval…），
> 与源端数字键（1/2/9/13）不同，字典已由 `WorkflowInstallSeedContributor` 提供。

> ㉒ 流程实体基类统一（工程收敛）：`flow_definition/node/skip/instance/task/user/his_task/flow_form` 统一继承
> `LogicalDeleteEntity`（移除专用 `WarmFlowEntity`）；源核心表缺 `create_dept`（`flow_his_task` 另缺
> `create_by/update_by`），已补齐映射，缺失列由 CodeFirst 自动同步补列
> （`flow_form` 映射同步含 `create_dept`）。

> ㉓ 前后端契约核对与副作用收口（本轮，验收/修复）：
> ① 发起返回补齐 `taskId`（前端办理弹窗直接使用，源 `StartProcessReturnDTO.taskId`）：`FlowStartVo`
> 承载实例 id + 申请节点待办 id，`StartFlowCommand` 返回类型由 `long` 改为 `FlowStartVo`；
> ② 办理入参补齐 `fileId`、`flowCopyList`、`assigneeMap`、`messageType`、`notice`：附件落历史任务 `ext`；
> 弹窗指定办理人合并实例既有候选（`pass:/back:{node}` 变量，源 `setPopAssigneeMap`）；抄送写历史
> （`flow_status=copy`）+ `flow_user(type=4)`；这些一次性办理上下文在落库前从实例变量移除（源 `removeVariables`）；
> ③ 站内信通知落地（源 `WorkflowTaskMessageEvent` → `FlwCommonService.sendMessage`）：`messageType` 含 `"1"`
> 时向本次新待办办理人推送「我的待办」消息（未填 `notice` 用源默认文案）；回退到申请人时只保留结果事件不重复提醒；
> 邮件/短信通道属平台 P3 能力，未接入时忽略；抄送/催办推送来源统一 `PushSource.Workflow`；
> ④ 任务协作操作按路由取类型（`/workflow/task/taskOperation/{taskOperation}`），未知类型直接拒绝，避免静默不生效；
> ⑤ 实例契约对齐：作废入参改 `id`（源 `FlowInvalidBo`），`updateVariable` 改 `key/value` 单键覆盖（源 `FlowVariableBo`），
> 前端 `deleteByBusinessIds` 路径补齐斜杠；
> ⑥ 删除无消费方的 `submit` 变量与重复的待办路径常量（统一 `WorkflowConstants.TASK_WAITING_PATH`）。
> 测试：`FlowEngineSqliteTests` 新增 3 条（发起命令返回实例+待办、办理时指定办理人/抄送/附件/站内信/变量不残留、
> 操作命令按路由转办与未知类型拒绝），模块测试 221 通过。

> ㉔ P3 集成能力收尾（本轮，销项 MQTT / ip2region）：
> ① **IP 归属地**：新增 `IIpLocationService`（`Infrastructure/Integration/IpLocation`），移植源 `AddressUtils.getRealAddressByIP`
> 与 `RegionUtils.getRegion`——HTML 标签清洗、非 IPv4/IPv6 → `XX XX`、内网（10/8、172.16/12、192.168/16、127/8、
> 169.254/16、100.64/10 与 IPv6 通配/环回/链路本地/站点本地）→ `内网IP`、公网查 xdb 且把结果中的 `0` 占位替换为 `未知`；
> xdb 延迟加载，缺失/损坏只告警一次并降级"未知"，不阻断启动与登录。数据文件与源端同源
> （`ruoyi-admin/src/main/resources/ip2region_v4.xdb` → `RuoYi.Api/ip2region_v4.xdb`，随输出目录发布），
> 配置节 `Ip2Region:Enabled/XdbPath/CachePolicy`；`LoginUserBuilder` 按源 `LoginHelper.fillRequestContext` 回填
> `Ipaddr/LoginLocation/Browser/Os`，登录/操作日志消费者在 location 为空时按 IP 兜底
> （源 `SysLoginInfoServiceImpl` / `SysOperLogServiceImpl`）。
> ② **MQTT**：新增契约端口 `IMqttPublisher`（`Contracts/Mqtt`）与 `MqttConnection`
> （`Infrastructure/Integration/Mqtt`，MQTTnet 5 客户端 + `IHostedService`）：启动按 `Mqtt` 配置连接 broker 并订阅
> （QoS 0/1/2、`+`/`#` 通配），收到消息按源 `MqttController` 语义记录 topic+payload，断线按固定间隔自动重连，
> 未启用（默认）不建立连接；新增 `GET /demo/mqtt/send`（源 `MqttController` 同路由，向 `/test/client` 发布"测试测试"，
> 未启用/未连接返回 false）。订阅主题与源端 `@MqttClientSubscribe` 对齐：`/test/#`(QoS0)、`/qos1/#`(QoS1)、
> `/sys/+/+/thing/sub/register`、`/test/json`。
> 测试：新增 `IntegrationCapabilityTests` 24 条（内网/非法/HTML 清洗/`0` 占位替换/查询异常与缺库降级；
> MQTT 未启用不建连、启用未连接发布返回 false、订阅默认 QoS），UnitTests 283 通过。


### 3.2 Mediator 使用约定

- 写操作 = `ICommand<R<T>>`；读操作 = `IQuery<PageResult<T>>` / `IQuery<R<T>>`；Controller 只做绑定与转发。
- 领域/集成事件 = `INotification`（OperLogEvent、LoginInfoEvent、ProcessEvent、ProcessTaskEvent 与源事件同名同载荷）。
- Pipeline 顺序（用例级）：`Validation → Transaction → Handler`；请求级限流/幂等/鉴权/操作日志统一在**中间件管道**实现（§3.4），不进 Mediator Behavior，避免双重拦截。
- SSE/AI 流式响应用 `IStreamRequest<T>` + `IAsyncEnumerable<T>`。
- **生命周期**：配置 `ServiceLifetime.Scoped`（默认 Singleton 会捕获 Scoped 的 UoW/仓储，造成跨请求串扰）；SourceGenerator 只装在 Api/Worker 宿主，各层只装 Abstractions。
- 事务：Command Handler 内 FreeSql UnitOfWork；跨聚合/跨服务一致性用领域事件 + **CAP 事务 Outbox**（业务写入与 cap.published 同库同事务），不用分布式事务。
- CQRS 务实原则：查询侧 ISelect→DTO 直出，不强制聚合根；写侧经聚合根与领域规则。

### 3.3 关键机制映射

| 源机制 | .NET 实现 |
|---|---|
| sa-token | Identity + JWT + Redis 会话（§5.1） |
| 登录策略 ×5 | Application 层 `IAuthStrategy` 策略模式 1:1 移植，grantType 路由 |
| 数据权限拦截器 | FreeSql 全局过滤器 + DataPermission 表达式树（按 DataScopeType 生成 dept_id/user_id 条件）；提供 DisableDataPermission 逃生口 |
| 自动填充/逻辑删除/乐观锁 | FreeSql `Aop.CurdBefore`（create_by/time、update_by/time）+ del_flag 全局过滤器 + `[Column(IsVersion = true)]` |
| 多数据源 | 多 IFreeSql 实例按名注册（IdleBus），`[DataSource("slave")]` 或 AsyncLocal 切换 |
| 二级缓存 | **HybridCache**（GA，L1 内存 + L2 StackExchange.Redis backplane、stampede 保护、tag 失效映射源 cache names） |
| QueueUtils | RabbitMQ：阻塞=普通队列、优先=x-max-priority、延迟=TTL+DLX（或延迟插件）、有界=x-max-length；订阅=topic exchange |
| @RateLimiter/@RepeatSubmit | UseRateLimiter 内建中间件（Redis Lua 分布式分区）+ 幂等中间件（Redis SETNX），见 §3.4 |
| @Log 异步日志 | 操作日志中间件（读 [Log] 元数据，响应完成后发事件）→ Mediator Notification → Channel 后台消费 → 批量入库 |
| 翻译/脱敏 | System.Text.Json `JsonTypeInfo` Modifier：扫描 [Translation]/[Sensitive]，序列化期替换值（UserName/DeptName/Dict/OssUrl/Nickname 五种翻译器） |
| 字段加密 | FreeSql AOP 写入前加密/读取后解密（AES/RSA/SM2/SM4，BouncyCastle.Cryptography） |
| API 加密 | 中间件：Header encrypt-key → RSA 解出 AES 密钥 → 解密请求体/加密响应体 |
| SSE/WebSocket | SSE：IAsyncEnumerable + text/event-stream；WebSocket：ASP.NET Core 原生；PushSessionManager 移植，跨节点 Redis pub/sub |
| 雪花 ID | IdGen（45 时间戳 + 6 workerId + 12 序列，2020 纪元），workerId 按实例分段，双跑期与 Java 端不冲突（docs/idgen-migration-plan.md） |
| 全局异常/错误码 | IExceptionHandler + 统一 R 错误体；错误码表与源 R 常量逐一对齐 |

### 3.4 中间件管道设计（横切关注点统一入口）

源端 Spring 拦截器/Filter/AOP 三件套，在 ASP.NET Core 中统一映射为 **中间件（全局）→ 授权策略/Endpoint Filter（端点）→ Mediator Behavior（用例）** 三级拦截体系。

**三级拦截分工**

| 层级 | 技术 | 职责 | 源端对应 |
|---|---|---|---|
| 请求管道（全局） | Middleware | 异常、CORS、请求日志、API 解密、XSS、认证、授权、限流、幂等、操作日志 | SaInterceptor、CryptoFilter、XssFilter、RepeatableFilter、@RateLimiter、@RepeatSubmit、LogAspect、耗时拦截器 |
| 端点（元数据驱动） | Authorization Policy / Endpoint Filter | [RequirePermission] 权限要求、响应包装 R<T> | @SaCheckPermission、ResponseEnhancementAdvice |
| 用例（业务级） | Mediator IPipelineBehavior | 校验、事务、领域事件 | jakarta.validation、@Transactional、Spring Event |

**管道顺序（Program.cs，顺序为硬约束）**

```csharp
var app = builder.Build();

app.UseExceptionHandler();      // 1  IExceptionHandler → 统一 R 错误体（最外层，捕获后续所有中间件异常）
app.UseHttpsRedirection();      // 2
app.UseResponseCompression();   // 3  内建响应压缩（Brotli/Gzip）
app.UseCors("default");         // 4  对应源 ResourcesConfig
app.UseRequestLogging();        // 5  Serilog 请求日志：traceId/用户/耗时 → OTel Activity（对应耗时拦截器）
app.UseApiCrypto();             // 6  API 解密：encrypt-key → RSA 解 AES 密钥 → 解密请求体/加密响应（对应 CryptoFilter）
app.UseXss();                   // 7  XSS 过滤（对应 XssFilter，GeneratedRegex 源生成）
app.UseRequestLocalization();   // 8  内建请求本地化（I18n，对应源 MessageSource）
app.UseRouting();               // 9
app.UseAuthentication();        // 10 JwtBearer 验签 + OnTokenValidated 查 Redis 会话（踢人/到期即时失效）
app.UseClientIdCheck();         // 11 clientid 与 token 一致性校验（对应 SecurityConfig 拦截器）
app.UseAuthorization();         // 12 [RequirePermission] → 动态 Policy → AuthorizationHandler（197 权限点）
app.UseRateLimiter();           // 13 内建限流中间件 + 自定义 Redis Lua 分布式分区（对应 @RateLimiter）
app.UseRepeatSubmit();          // 14 幂等：端点元数据 + Redis SETNX（对应 @RepeatSubmit）
app.UseOperLog();               // 15 操作日志：读 [Log] 元数据，响应完成后发 OperLogEvent（对应 LogAspect）
app.MapControllers();           // 16 SSE/WebSocket 端点走同一管道（认证支持 Query token）
app.Run();
```

**实现要点**

- **Body 缓冲**：解密/XSS/幂等均需读 body，统一 `EnableBuffering()` + 读后 rewind，避免流消费冲突；SSE/WebSocket/文件下载路径按端点元数据跳过 body 类中间件。
- **认证中间件**：JwtBearer 的 `MessageReceived` 事件实现 token 三来源读取（Header/Cookie/Query，SSE 依赖 Query）；`OnTokenValidated` 事件异步查 Redis TokenSession，不存在即 401——以无状态 JWT 承载 sa-token 的有状态语义（踢人/顶线/续期/登出即时失效）。
- **授权中间件**：[RequirePermission] 实现为 `IAuthorizationRequirement` + 动态 `IAuthorizationPolicyProvider`（无需逐一注册 197 个策略），`AuthorizationHandler` 从 HttpContext 取 LoginUser 权限集判定；数据权限不走授权中间件，在 FreeSql 过滤器层生效（§5.2）。
- **限流中间件**：`UseRateLimiter`（.NET 内建 System.Threading.RateLimiting）按 用户/IP/clientid 分区；单机场景用内建 TokenBucket/Concurrency，分布式场景自定义 Redis Lua 原子令牌桶分区；时间窗口/次数/提示消息语义对齐源 @RateLimiter。
- **幂等中间件**：读端点 [RepeatSubmit] 元数据（interval/message），Redis SETNX + TTL；键 = userId + path + body 哈希。
- **操作日志中间件**：响应完成后采集请求/响应摘要（对应 LogAspect 环绕语义），经 Mediator Notification 异步落库 sys_oper_log，不阻塞请求；登录日志由登录策略发 LoginInfoEvent。
- **请求日志中间件**：traceId 贯穿（OTel Activity）、结构化字段（用户/路径/耗时/状态码），与源耗时拦截器对齐；业务用例日志仍由 Mediator Logging Behavior 负责。
- **选型规则**：需在 MVC 模型绑定前短路的关注点（解密/认证/限流/幂等）必须用中间件；依赖 Action 上下文的（响应包装）用 Filter；用例级事务/校验用 Mediator Behavior。禁止同一关注点在多层重复实现。
- **Scoped 中间件**：需注入 Scoped 服务的中间件（操作日志/幂等）实现 `IMiddleware` 并经 `IMiddlewareFactory` 激活（按请求创建），避免传统中间件单例捕获 Scoped 依赖；无状态中间件用传统委托式。

---

## 4. 组件选型清单

| 能力 | 源（Java） | 目标（.NET 10） | 实现说明 |
|---|---|---|---|
| Web 框架 | Spring Boot 4.1.2 / MVC / Jetty | ASP.NET Core 10 / Kestrel | Controllers 特性路由 1:1 复刻 |
| 分流网关 | （外部网关） | YARP | 配置驱动模块级切流，热更新、秒级回切 |
| CQRS/中介者 | —（Service 直调） | Mediator.Abstractions + Mediator.SourceGenerator 3.0.x（MIT） | 源生成器，编译期诊断 |
| ORM | MyBatis-Plus + MPJ + dynamic-ds | FreeSql 3.2.x + Provider.MySql/SqlServer/PostgreSQL/Oracle/Sqlite/Dameng/Kingbase | CodeFirst 按显式映射自动同步既有表结构；XML 动态 SQL 改写为表达式/原生 SQL |
| 缓存 | Redisson + Caffeine | StackExchange.Redis 2.9.x + **HybridCache**（L1+L2） | 锁/限流见 DistributedLock 与自研 Lua（§7.2） |
| 消息队列 | （Redis 队列） | RabbitMQ.Client 7.x + **DotNetCore.CAP** | Outbox/重试/仪表盘；新增基础设施 |
| 计划任务 | SnailJob 2.0.2 | Quartz 3.15.x + AdoJobStore 集群 + 自研重试/广播/分片/MapReduce | §5.7 |
| OSS | AWS SDK v2 | AWSSDK.S3 4.x | S3 兼容端点需设 RequestChecksumCalculation=WHEN_REQUIRED |
| Excel | Fesod 2.1.0 | NPOI 2.7.x + 自研 Attribute 映射层；大文件备选 MiniExcel | 导出 SXSSF 流式；导入行数限制（§5.5） |
| 认证鉴权 | sa-token 1.46 | ASP.NET Core Identity + JwtBearer + 自研会话/令牌层 | §5.1；BCrypt 兼容 |
| 工作流 | warm-flow 2.1.1 + LiteFlow | 自研移植 12 表模型（RuoYi.Domain.Workflow） | §5.6；最后迁移 |
| AI | snail-ai + Spring AI | Microsoft.Agents.AI（Agent Framework）1.x + Microsoft.Extensions.AI + 模型连接器 | §5.8；锁定版本 |
| MCP | spring-ai MCP | ModelContextProtocol C# SDK | /mcp Streamable HTTP |
| 对象映射 | MapStruct-Plus | Mapperly 4.x | 源生成器 |
| 校验 | jakarta.validation 分组 | FluentValidation 12.x | 复刻 AddGroup/EditGroup |
| JSON | Jackson + 增强点 | System.Text.Json + 自定义 Modifier/Converter | 契约关键（§6） |
| 国密/加密 | BouncyCastle 1.86 | BouncyCastle.Cryptography 2.x | 含 BCrypt/SM2/SM4 |
| 工具库 | hutool 5.8.47 | 自研 RuoYi.SharedKernel 工具集 | BCL + BouncyCastle，不引第三方全能工具库；调用清单逐项销项 |
| 邮件 | hutool MailBuilder | 自研 MailUtil（System.Net.Mail 封装） | 纳入 SharedKernel |
| 短信 | sms4j 3.3.5 | 自研 ISmsProvider 聚合层 + 厂商官方 SDK | 复刻 blends 多配置 |
| 第三方登录 | JustAuth 3.0.1 | AspNet.Security.OAuth.Providers + 自研 | state 缓存、/auth/binding、/auth/social/callback |
| MQTT | mica-mqtt | MQTTnet 5.x | |
| ES | Easy-Es 3.0.2 | Elastic.Clients.Elasticsearch | 源端默认关闭，按启用情况实施 |
| 代码生成 | anyline + FreeMarker | FreeSql IDbFirst + 自研 PlaceholderTemplateRenderer | 零模板引擎依赖；产物为模块范式 C# 全切片 + Vue 模板（module-refactor-plan §6） |
| 规则编排 | LiteFlow | 责任链/Mediator Pipeline（工作流内） | 通用规则可选 RulesEngine |
| IP 定位 | ip2region | IP2Region.Net | xdb 同源 |
| 内部序列化 | Fory | MessagePack-CSharp / MemoryPack | Redis 值/内部传输 |
| API 文档 | springdoc | Microsoft.AspNetCore.OpenApi（.NET 10 内建）+ Scalar | 5 分组对齐 |
| 监控 | Spring Boot Admin | OpenTelemetry + Prometheus/Grafana 或 Aspire Dashboard | |
| 分布式锁 | lock4j | DistributedLock（MIT）+ Redis provider | 内建看门狗续期（§7.2） |
| ID 生成 | MP 雪花 | IdGen | workerId 分段 |
| 重试 | SnailJob retry | Polly 8.x + 失败持久化重投 | |
| 测试 | JUnit5/Mockito | xUnit + NSubstitute + Testcontainers + WebApplicationFactory | |

> 版本号为 2026-11 时点核对结果，实施时以 NuGet 最新稳定版为准，经 Directory.Packages.props 中央管理。

---

## 5. 关键实现要点（研发技术要求）

### 5.1 认证（Identity + JWT）

- Identity 仅作**凭证/用户管理框架**：自定义 `IUserStore/IUserPasswordStore/IUserRoleStore<SysUser,long>`，FreeSql 映射 sys_user/sys_role/sys_user_role，**不新建 AspNet\* 表**；禁用默认 Cookie/ExternalLogin/2FA 管线。
- **自定义 IPasswordHasher 走 BCrypt**（BouncyCastle 实现）：Identity 默认 PBKDF2 与存量 hutool BCrypt 哈希不兼容，直接替换会导致存量用户全部无法登录；P0 用存量哈希样本验证。
- 自研 `TokenService` 签发 JWT：**沿用源 jwt-secret-key**，claims 对齐 sa-token（loginId/device/extra userId/deptId/clientid）；LoginUser 存 Redis，key 规则对齐 `Authorization:login:token:*`。
- **JwtBearer 验签后必须再查 Redis 会话**：JWT 无状态，踢人/顶线/续期/登出即时失效全部依赖会话层；会话校验在 `JwtBearerEvents.OnTokenValidated` 实现（异步查 Redis，不存在→401），token 三来源读取在 `MessageReceived` 事件实现；refresh_token 流程自研。
- token 读取支持 **Header/Cookie/Query** 三来源（SSE EventSource 无法带 Header）。
- clientid 一致性校验中间件；`[RequirePermission]` EndpointFilter 复刻 197 处权限注解。
- 锁定语义映射 sys_user.status + Redis 失败计数（复刻 SysPasswordService）；SecurityStamp 映射 Redis 会话版本号。
- LoginVo 输出 **snake_case**（显式 JsonPropertyName）。
- 双跑期 LoginUser 的 Redis 序列化格式须与 Java 端 Redisson codec 兼容（P0 验证）；不兼容则回滚预案降级为"回切重新登录"。

### 5.2 数据访问（FreeSql）

- IFreeSql 单例 + AsyncLocal 数据权限上下文；**全局过滤器对原生 SQL/ADO 旁路不生效**——数据权限相关查询必须走 ISelect 表达式（代码评审门禁）。
- **联表查询逐表挂数据权限过滤器**（P0 验证）；五种 DataScopeType 逐一单测。
- 四方言（MySQL/PG/SQLServer/Oracle）集成测试矩阵；慢 SQL 与源端对比。

### 5.3 Mediator

- `ServiceLifetime.Scoped` 显式配置，避免 Singleton 捕获 Scoped 依赖；并发压测验证无串扰。
- SourceGenerator 仅装宿主项目（Api/JobWorker），误装多层会编译失败；NetArchTest 守护包引用。

### 5.4 序列化管线

- 大数字→字符串、null/空串语义与源 JacksonConfig 对齐。
- **日期时区契约已升级为 ISO 8601**（`docs/datetime-utc-remediation-plan.md`）：时刻带 `Z`/偏移、日历日期无偏移；
  存储基准 UTC，查询区间半开。源端 `yyyy-MM-dd HH:mm:ss` 输出不再复刻，前端统一按浏览器时区展示。
- 翻译/脱敏在**序列化期**生效（JsonTypeInfo Modifier），不是查询期——保证响应字段值与源一致。
- 加密字段（@EncryptField）经 FreeSql AOP 透明加解密。

### 5.5 Excel（NPOI）

- 自研 Attribute→NPOI 映射层，覆盖源端全部注解：@ExcelProperty/@ExcelDictFormat/@ExcelEnumFormat/@ExcelDynamicOptions（下拉）/@CellMerge/@ExcelRequired。
- 导入校验复刻 DefaultExcelListener（含 updateSupport 语义）；导入响应为消息字符串契约。
- 导出用 SXSSF 流式写；导入限制行数/分片读取，防 OOM；大缓冲走 ArrayPool/RecyclableMemoryStream 池化（§7.3）。
- **大文件备选路径**：P0 对 NPOI 导入导出做内存实测，不达标的路径启用 MiniExcel 流式读写（低内存、无注解模型，映射层为其适配同一套 Attribute）；其余路径保持 NPOI。
- 以源端 TestExcel 用例为验收样本。

### 5.6 工作流（自研移植，最后迁移）

- **移植基准**：warm-flow 上游源码（本地仓库 `D:\Repos\warm-flow`，含 `DefServiceImpl`/`TaskServiceImpl`/
  `InsServiceImpl`/`UserServiceImpl`/`FlowConfigUtil`、`DefJson` 契约与 `sql/mysql/warm-flow-all.sql`；
  RuoYi 侧 `ruoyi-workflow` 的 7 个控制器与 Mapper 内联 SQL 是接口契约基准）。
- warm-flow 12 表映射为 FlowDefinition/FlowInstance/FlowTask 聚合 + 办理状态机领域服务。
- 办理语义全覆盖：通过/退回/驳回/撤销/拿回/任意跳转/转办/终止/会签/票签/委派/加减签/互斥并行网关/超时自动审批。
- SpEL 办理人规则 → C# 表达式（FlwSpel 契约保留）；LiteFlow 办理链（16 组件）→ 显式责任链。
- 设计器：静态资源保留，后端按 warm-flow UI 的 HTTP 契约实现；定义 JSON/XML 导入 + publish。
- **过渡期跨栈回调**：业务模块先切 .NET 后，Java 流程引擎的 ProcessEvent 回写改为 HTTP 回调适配器 → .NET 内部回调 API（幂等 + CAP Outbox）；test_leave 等耦合业务随 P5 切流。
- 以源端流程用例集做行为回归。

### 5.7 调度（Quartz + 自研）

- AdoJobStore 持久化集群（`Scheduling:UseAdoStore=true`，`AdoProvider` 支持
  mysql/sqlserver/postgres（postgresql）/oracle 四方言）；QRTZ_* 建表脚本见 `db/quartz/`
  （QRTZ_mysql.sql / QRTZ_sqlserver.sql / QRTZ_postgres.sql / QRTZ_oracle.sql，依据
  Quartz.NET 4.7.3 官方脚本，含执行历史三表），安装向导在 Schema 步骤按方言自动执行（脚本嵌入
  Infrastructure 程序集，免依赖部署目录中的 db 文件）。11 个 SnailJob 执行器逐个映射。
- 广播（RabbitMQ fanout + 每实例独占队列，`Scheduling:Broadcast:Transport=RabbitMQ`
  切换，规避 Quartz 集群单实例执行语义）、**静态分片**（JobDataMap 分片参数 + 实例注册表）、
  **MapReduce**（自研拆分/汇总 Job）、**重试**（指数退避 + maxRetryTimes/retryInterval）。
- 管理端：自研轻量 Quartz 管理 API `/monitor/job/*`（新增端点，不破坏既有签名；
  plus-ui 无原生 job 页面）。权限点 `monitor:job:list/trigger/pause/resume` 的菜单
  种子见核心 `InstallSeedData`（新增 C 菜单+按钮，不修改源端菜单/角色）。

### 5.8 AI（Microsoft Agent Framework）

- Microsoft.Agents.AI 1.x + Microsoft.Extensions.AI（IChatClient）：AIAgent/会话线程、多智能体编排（Workflows）、多模型连接器、OTel 埋点。
- 基于 MAF 重实现 /snail-ai 契约（聊天室/Agent 执行），以源端报文为黄金样本回归；snailai-server 退役。
- MAF 迭代快：**锁定版本**（中央包管理），升级走回归门禁。
- MCP：ModelContextProtocol C# SDK 实现 /mcp 端点与工具扫描（对应 @McpTool）。

### 5.9 推送与集成

- SSE/WebSocket 会话管理（PushSessionManager 移植）+ Redis pub/sub 跨节点广播。
- OSS：keyed DI 承载 sys_oss_config 多配置；S3 兼容存储关闭默认 checksum（WHEN_REQUIRED），P0 用实际端点验证；大文件上传走 Kestrel 流式直通 S3 分片（§7.3）。
- hutool 自研：P1 建立 210 文件调用清单，SharedKernel 工具集逐项销项（StrUtil/DateUtil/BeanUtil/BCrypt/MailUtil/ReflectUtil 等）。

### 5.10 消息与一致性（RabbitMQ + CAP）

- **DotNetCore.CAP + RabbitMQ transport**：发布侧事务 Outbox（cap.published 与业务同库同事务），订阅侧 cap.received 幂等去重 + 自动重试；替代自研 Outbox/投递可靠性代码。
- 源 QueueUtils 语义映射：阻塞=普通队列、优先=x-max-priority、延迟=CAP `PublishDelayAsync`（或 TTL+DLX）、有界=x-max-length、主题订阅=topic exchange；广播任务经 fanout（§5.7）。
- CAP 仪表盘接入统一认证（仅管理员可见），运维视图与 Aspire Dashboard 并存。
- 新增 cap.* 表（四方言脚本），不影响源端 Schema；订阅者 Handler 必须幂等（业务唯一键 + cap.received 去重）。
- 进程内异步（操作日志等）仍走 Channel + BackgroundService，不滥投 MQ。

---

## 6. WebAPI 签名一致性规范

**以 plus-ui 与源端 OpenAPI 为契约基准，机器化验收。**

1. **契约基线**：从源 springdoc 导出全量 OpenAPI JSON（5 分组）+ 典型请求/响应报文样本（登录、分页、上传、SSE、加密接口）入库为黄金基线。
2. **路由 1:1**：路径大小写、路径参数名、[FromQuery] 名称、表单/文件上传字段名逐字复刻。
3. **报文精确复刻**：R<T>/PageResult<T> 字段名/类型/null 行为；错误码表逐项对齐；Long→字符串；日期格式/时区；翻译/脱敏字段值一致。
4. **Header 契约**：Authorization、clientid、encrypt-key、Content-Type 边界、401/403 触发条件与响应体。
5. **契约回归（CI 门禁）**：
   - 结构层：目标 OpenAPI 与基线 schema diff，零差异（允许新增、不允许变更/缺失）；
   - 行为层：双跑环境同请求录制 Java/.NET 响应 JSON diff（动态字段白名单）；
   - 前端层：plus-ui 指向 .NET 端 E2E 冒烟（登录→菜单→CRUD→上传→导出→流程办理）。
6. SSE/WebSocket/MCP 以连接级测试验收（事件名、data 载荷、心跳/关闭行为）。

### 前后端闭环走查清单（验收对照）

| 闭环 | 路径 | 承接阶段 |
|---|---|---|
| 登录初始化 | /auth/code → /auth/login（加密体）→ LoginVo(snake_case) → getInfo → getRouters | P1+P2 |
| 会话维持 | 续期/踢人/并发登录/登出即时失效（Redis 会话双重校验） | P1 |
| CRUD 全链路 | list→字典回显→新增/修改（分组校验+防重）→逻辑删除→导出/导入 | P2 |
| 权限 | 197 权限点 + getRouters 一致 + 5 种数据范围 | P2 |
| 消息推送 | EventSource(Query token)→SSE→跨节点→收件箱 | P1 |
| 文件 | 上传→sys_oss 多配置→预签名 URL 回显 | P3 |
| 工作流 | 定义导入/发布→发起→办理→事件回写（过渡期跨栈回调） | P5 |
| 调度 | Quartz 管理 API + 执行器 | P4 |
| 代码生成 | db/list→importTable→preview→download→生成物可运行 | P4 |

---

## 7. 工程规范与现代 .NET 技术采纳

### 7.1 工程与语言规范

| 项 | 规范 |
|---|---|
| API 风格 | Controllers（签名复刻需要；不采用 Minimal API） |
| 异常处理 | IExceptionHandler（.NET 8+）+ 统一 R 错误体 |
| 拦截分层 | 中间件（全局横切）/ Authorization Policy + Endpoint Filter（端点元数据）/ Mediator Behavior（用例级），管道顺序见 §3.4 |
| 限流 | UseRateLimiter 内建中间件 + 自定义 Redis Lua 分布式分区（替代 @RateLimiter） |
| 包管理 | Directory.Packages.props 中央包管理 + NuGet 审计 + 锁文件 |
| 语言特性 | record + required members 承载 DTO/Command/Query；nullable enable；Mapperly 映射 |
| 时间抽象 | TimeProvider（token 有效期/调度/流程超时统一注入，可测试） |
| 多配置注入 | Keyed Services（多 OSS/多短信配置） |
| 可观测 | OpenTelemetry（ActivitySource/Meter `RuoYi.Net` + ASP.NET Core/HTTP/Runtime 埋点）；OTLP/Console 导出按需（`Observability:*` + `OTEL_EXPORTER_OTLP_ENDPOINT` 回退，默认只采集不导出）→ Collector/Prometheus/Grafana 或 Aspire Dashboard；Serilog `TraceIdEnricher` 关联 trace/日志；Api/JobWorker 共享 `AddRuoYiObservability`、Gateway 内联对齐 |
| 健康检查 | `/health` 静态存活 + `/health/ready` 就绪（DB/Redis/MQTT/RabbitMQ，tag `ready`，故障 503+明细），与业务 monitor 端点并存 |
| 二级缓存 | HybridCache（GA）+ StackExchange.Redis backplane（§7.2） |
| AOT/Trimming | **整体应用不启用**（FreeSql/NPOI/Identity 反射密集）；Mediator 的 AOT 能力仅限未来纯计算模块 |
| 架构守护 | NetArchTest：分层依赖方向、SourceGenerator 包引用位置、数据权限查询走 ISelect |

### 7.2 成熟生态组件采纳（指定组件之上的现代方案）

| 场景 | 采纳组件 | 替代/增强内容 |
|---|---|---|
| 绞杀者分流网关 | **YARP**（Microsoft 官方反向代理库） | 自建 .NET 网关承载模块级切流：配置驱动路由 + 热更新，秒级回切；与主应用同栈运维，不引入 Nginx/Java 网关双栈 |
| 开发编排与可观测基座 | **.NET Aspire** | AppHost 一键编排 MySQL/Redis/RabbitMQ（Testcontainers 同源）；OTel 经 `AddRuoYiObservability`（Api/JobWorker 共享、Gateway 内联）、健康检查在 Infrastructure 按 tag `ready` 注册，AppHost `WithHttpHealthCheck` 指 `/health/ready`；Dashboard 替代 Spring Boot Admin 开发态视图 |
| 二级缓存 | **HybridCache**（Microsoft.Extensions.Caching.Hybrid，GA） | L1 内存 + L2 Redis、stampede 保护、tag 失效（映射源 cache names 语义）、内建 metrics；替代自研二级缓存与失效广播 |
| 分布式锁 | **DistributedLock**（madelson，MIT）+ Redis provider | 内建看门狗续期/可重入/超时语义，基于 StackExchange.Redis；替代手写 Lua 锁（限流令牌桶仍自研 Lua） |
| 出站 HTTP 弹性 | **Microsoft.Extensions.Http.Resilience**（Polly v8 官方集成） | SMS/OAuth/Java 侧车回调等出站调用统一标准弹性管道（重试/熔断/超时/对冲），替代散落的手写重试 |
| 结构化日志 | **Serilog.AspNetCore** | 请求日志中间件基于 Serilog RequestLogging；`TraceIdEnricher` 注入 TraceId、请求日志补 UserName；独立 error 文件 sink（api/worker/gateway）+ 常规滚动文件 |
| 契约快照测试 | **Verify** | 黄金报文/导出文件/OpenAPI 文档以快照断言承载，diff 即失败，替代手写 JSON 比对脚本 |
| 消息可靠性/Outbox | **DotNetCore.CAP**（MIT） | 事务 Outbox（cap.published/received 表）、自动重试、内置仪表盘；底层 RabbitMQ.Client；替代自研 Outbox 与投递可靠性代码。不选 Wolverine（其自带 mediator 与 Mediator 职责重叠）；MassTransit v9 商业许可，排除 |
| Excel 大文件备选 | **MiniExcel**（MIT） | NPOI 为主（注解映射层）；大文件导入导出路径 P0 内存实测不达标即启用 MiniExcel 流式读写 |
| 时间模拟测试 | **FakeTimeProvider**（Microsoft.Extensions.TimeProvider.Testing） | token 有效期/流程超时/调度触发的确定性单测 |
| 性能与压测 | **BenchmarkDotNet + NBomber** | 关键路径微基准（序列化/权限查表/Excel 映射）；NBomber 负载测试对比 Java 基线 |
| 集成测试数据库复位 | **Respawn** | 测试间快速清表，配合 Testcontainers |

> 消息队列上层框架已选定 **DotNetCore.CAP**（见上表）；MassTransit v9 已转商业许可，**排除**。

### 7.3 .NET 特有性能与托管技术

| 技术 | 应用场景 |
|---|---|
| **FrozenDictionary/FrozenSet**（.NET 8+） | 启动期构建、运行期只读的高频查表：197 权限点集、URL 白名单（AllUrlHandler）、字典缓存、路由表——查表性能显著优于 Dictionary |
| **System.Text.Json 源生成**（JsonSerializerContext） | DTO 序列化元数据编译期生成，降低反射与启动开销；与翻译/脱敏 Modifier 管线兼容 |
| **LoggerMessage 源生成** | 高频日志路径零装箱/零分配 |
| **[GeneratedRegex]** 源生成 | XSS 过滤、校验、路径匹配等正则编译期生成 |
| **ArrayPool / RecyclableMemoryStream**（Microsoft.IO） | Excel 导入导出、文件上传的大缓冲池化，缓解 NPOI 内存压力（R5） |
| **Kestrel 流式上传** | 请求体 PipeReader 直通 S3 分片上传，不落盘/不整体缓冲（大文件 OSS 场景） |
| **Channel\<T\> + BackgroundService + PeriodicTimer** | 操作日志等进程内异步用有界 Channel + 后台服务（跨服务可靠投递归 CAP Outbox）；进程内轻量定时（会话清理、warm-flow 定时器辅助）用 PeriodicTimer；持久化调度仍归 Quartz |
| **IMiddlewareFactory** | Scoped 中间件按请求激活（§3.4） |
| **Options + IValidateOptions** | 配置强类型绑定 + 启动期校验（对应 @ConfigurationProperties），失败即拒绝启动 |
| **内建请求本地化/响应压缩** | UseRequestLocalization（I18n）、UseResponseCompression（Brotli/Gzip），不自研 |
| **无 Dockerfile 容器发布** | `dotnet publish -p:PublishProfile=DefaultContainer` 直出 OCI 镜像；生产用 chiseled 精简基础镜像 + 非 root 运行 |
| **密钥治理** | jwt-secret-key/RSA 私钥/DB 口令移出 appsettings（源端为明文示例值）：开发用 user-secrets，生产用环境变量/密钥管理服务；CI 加密钥扫描 |
| **Kestrel HTTP/2 & HTTP/3** | 启用多协议监听，SSE/API 长连接收益；反向代理（YARP）透传 |

---

## 8. 风险与缓解

| # | 风险 | 等级 | 缓解措施 |
|---|---|---|---|
| R1 | warm-flow 办理语义复杂（会签/票签/委派/加减签/跳转/退回/超时/SpEL） | 高 | P0 spike 提前暴露语义差距；源端流程用例集行为回归；过渡期 Java 侧车 + HTTP 回调适配器，不阻塞其他模块 |
| R2 | Identity 默认 PBKDF2 与存量 BCrypt 不兼容；JWT 无状态无法踢人/续期 | 高 | 自定义 IPasswordHasher（BouncyCastle BCrypt）P0 样本验证；JwtBearer + Redis 会话双重校验；认证原子切流；197 权限点自动扫描比对 |
| R3 | 双跑期数据一致性（共库双写、ID 冲突、缓存串扰） | 高 | 按模块切流；同模块单端可写；雪花 workerId 分段；缓存 key 前缀隔离（共享会话除外） |
| R4 | Redisson 高级特性缺口（看门狗锁/二级缓存失效/延迟队列语义） | 中-高 | 锁用 DistributedLock 库（内建续期）+ 续期测试；HybridCache tag 失效混沌测试；RabbitMQ TTL+DLX 队头阻塞验证（必要时延迟插件） |
| R5 | NPOI 映射层自研 + 大文件内存压力 | 中 | 映射层覆盖源端全部注解用例；SXSSF 流式导出；导入行数限制；ArrayPool/RecyclableMemoryStream 池化 |
| R6 | hutool 长尾依赖（210 文件）遗漏 | 中 | P1 调用清单逐项销项；BeanUtil 语义差异用 Mapperly 显式映射规避 |
| R7 | SQL 方言与拦截器行为差异（数据权限/逻辑删除/分页 count） | 中 | 全局过滤器逐 DataScopeType 单测；四方言 Testcontainers 矩阵；慢 SQL 对比 |
| R8 | Quartz 与 SnailJob 语义差（重试/MapReduce/广播/分片/控制台） | 中 | 11 执行器逐个映射设计；自研语义（§5.7）；调度双跑对比 |
| R9 | 翻译/脱敏/加密序列化管线复刻不完整 | 中 | 源端报文字段级 diff；脱敏/加密用例纳入契约门禁 |
| R10 | 团队 Java→C# 技能转换 | 中 | P0 培训 + .NET 编码规范；Pair/Review；先易后难模块顺序 |
| R11 | 代码生成器产物语言变化（Java→C# 模板重写） | 低-中 | 模板与 DDD 脚手架联动（生成 Command/Query/Handler/Controller 骨架） |
| R12 | MAF 语义对齐与版本演进快 | 中 | 锁定版本；/snail-ai 黄金样本回归；P4 验收后 snailai-server 退役 |
| R13 | AWSSDK v4 默认 checksum 对 S3 兼容存储的行为变化 | 低 | WHEN_REQUIRED 配置；P0 实际端点验证 |
| R14 | Mediator SourceGenerator 误装多层 | 低 | NetArchTest 守护；CI 模板固化 |
| R15 | Mediator Singleton 捕获 Scoped 依赖 | 中 | ServiceLifetime.Scoped；并发压测验证 |
| R16 | 工作流最后迁移期间跨栈事件回写 | 中-高 | Java 侧车 HTTP 回调适配器 → .NET 回调 API（幂等 + CAP Outbox）；耦合业务随 P5 切流 |
| R17 | Identity 语义错配（SecurityStamp/锁定/双因子默认行为） | 中 | 仅启用所需 Store 接口；锁定映射 sys_user.status + Redis 失败计数；SecurityStamp 映射会话版本号 |

---

## 9. 迁移路线图

| 阶段 | 内容 | 出口准则（Gate） | 预估 |
|---|---|---|---|
| **P0 技术验证** | ① Mediator+FreeSql+DDD 骨架跑通 CRUD（数据权限/自动填充/逻辑删除/分页契约）；② Identity+JWT 复刻 /auth/login（**存量 BCrypt 样本验证**）+ Redis 会话 + 权限 Filter + clientid 校验；③ NPOI 映射层导出/导入 TestExcel 样本；④ AWSSDK.S3 对接实际 OSS（预签名/上传/checksum）；⑤ RabbitMQ 延迟/优先队列 + CAP Outbox/重试/延迟发布验证；⑥ Quartz 持久化集群验证；⑦ warm-flow 移植 spike（定义导入+单节点办理+会签/退回语义差距清单）；⑧ OpenAPI 契约 diff 工具链 | 8 项 PoC 通过并产出纪要；另完成：LoginUser Redis 序列化跨栈可读性验证、FreeSql 联表数据权限验证、SSE Query token+跨节点验证、HybridCache+Redis backplane 集成验证、Mediator Scoped 并发压测 | 2–3 周 |
| **P1 基础框架** | SharedKernel（R/PageResult/错误码/异常/hutool 自研工具集）、序列化管线、**中间件管道（§3.4 全链路）**、**YARP 分流网关 + Aspire 编排**、认证完整（Identity Store/BCrypt/5 登录策略/refresh_token/注册/登出/验证码/第三方登录）、FreeSql 基础设施（四方言/多数据源/加密字段）、Redis 全套（HybridCache/DistributedLock/限流）、RabbitMQ+CAP 封装、Quartz 宿主、SSE/WebSocket 推送、@Log 管线、API 加解密、XSS/CORS/I18n、OpenAPI 分组、工程规范落地（§7） | /auth/*、/resource/message、/monitor/online 契约通过；存量 BCrypt 登录通过；hutool 清单销项 ≥90% | 3–4 周 |
| **P2 系统核心** | system 15 + monitor 4 Controller，Api.Contracts 契约层，数据权限全场景；**认证原子切流** | plus-ui 系统管理全功能 E2E；OpenAPI diff 零差异；切流 /system/*、/monitor/*、/auth/* | 3–4 周 |
| **P3 资源与集成** | OSS（/resource/oss*）、短信、邮件、消息收件箱、MQTT、ip2region、ES（如启用） | 上传/下载/预签名/短信验证码 E2E；切流 /resource/* | 2 周 |
| **P4 调度/生成/AI/演示** | Quartz 迁移（11 执行器）+ 自研重试/广播/分片/MapReduce + 管理 API；gen（FreeSql 元数据 + Scriban 模板产 C#/Vue）；AI（Microsoft.Agents.AI 重实现 /snail-ai）+ MCP C# SDK；demo 裁剪（仅保留验收样本） | /tool/gen 生成物可编译运行；/mcp、/snail-ai 契约通过；调度双跑对比；snailai-server 退役 | 3–4 周 |
| **P5 工作流（最后迁移）** | 12 表模型自研移植：定义导入/发布/设计器后端契约、办理全语义、SpEL→C# 表达式、LiteFlow 链→责任链、事件回写；**Java 侧车 HTTP 回调适配器联调**；test_leave 随本阶段切流 | 源端流程用例集行为回归通过；跨栈回调幂等验证；切流 /workflow/*，Java 工作流侧车退役 | 4–6 周 |
| **P6 回归与切换** | 全量契约回归、双跑报文 diff、性能压测（对比 Java 基线）、安全测试（越权/脱敏/加密）、灰度切流、Java 端与 snailjob/monitor 侧车退役、文档与运维交接 | 生产灰度 ≥2 周无 P1/P2 缺陷；回滚预案演练通过 | 2–3 周 |

**总量级：约 5–7 个月（2–3 名全职 .NET 工程师 + 1 名 Java 端配合），合计约 12–18 人月。**

回滚预案：网关模块级秒级回切；Java 端热备 ≥2 周；Schema 未变无数据迁移；会话序列化不兼容时回切重新登录（提前公告）；新增表（QRTZ_*、cap.*）不影响源端。

---

## 10. 测试与验收

1. **契约测试（CI 门禁）**：OpenAPI schema diff + Verify 快照断言黄金报文（动态字段白名单），每 PR 执行。
2. **单元测试**：xUnit + NSubstitute + FakeTimeProvider（时间确定性）；数据权限表达式、工作流状态机、Excel 映射覆盖率 ≥80%。
3. **集成测试**：Testcontainers（MySQL/Redis/RabbitMQ）+ Respawn 清表；四方言数据库矩阵；CAP Outbox 一致性（业务回滚则消息不发）与订阅幂等测试。
4. **行为回归**：源端 demo 20 个 Controller 用例作为活验收样本（锁/限流/队列/加密/脱敏/Excel/SSE）。
5. **双跑对比**：灰度期镜像流量录制，Java/.NET 响应自动 diff 报表。
6. **性能基线**：BenchmarkDotNet 微基准 + NBomber 负载测试，以 Java 端压测为基线，.NET 端 P95/吞吐不劣化。
7. **安全验收**：197 权限点越权矩阵、脱敏泄露扫描、API 加密重放测试、存量密码哈希兼容回归、CI 密钥扫描。

---

## 11. 参考资料

- Mediator：https://github.com/martinothamar/Mediator
- FreeSql：https://freesql.net/guide/ 、https://github.com/dotnetcore/FreeSql
- Quartz.NET：https://www.quartz-scheduler.net/
- .NET 支持策略：https://dotnet.microsoft.com/en-us/platform/support/policy
- warm-flow（源端语义基准）：https://github.com/dromara/warm-flow
- Microsoft Agent Framework：https://github.com/microsoft/agent-framework 、https://www.nuget.org/packages/Microsoft.Agents.AI
- HybridCache：https://learn.microsoft.com/aspnet/core/performance/caching/hybrid
- YARP：https://github.com/dotnet/yarp ；.NET Aspire：https://learn.microsoft.com/dotnet/aspire/
- DistributedLock：https://github.com/madelson/DistributedLock
- DotNetCore.CAP：https://github.com/dotnetcore/CAP ；MiniExcel：https://github.com/mini-software/MiniExcel
- 源系统依据：本仓库 pom.xml、ruoyi-common/*、ruoyi-modules/*、ruoyi-admin application*.yml、script/sql/*

---

## 附录 A：执行状态与偏差登记（2026-11-19）

> 本节记录实施过程中与正文不同的现实选择，**正文条款以本节为准**。Gate 复核见 `docs/gates/m0-m4-gate-review.md`、`docs/gates/m5-workflow-cutover-drill.md`。

### A.1 已完成（本端代码 + 门禁）

| 范围 | 状态 |
|---|---|
| P1 中间件管道 | §3.4 共 15 级（HTTPS 跳转按 `Web:HttpsRedirection` 开关，默认由网关终止 TLS）；CORS/XSS/本地化/clientid/限流（Redis Lua）全部落地 |
| 契约门禁 | `tests/RuoYi.ContractTests`：OpenAPI 结构 diff（允许新增）+ 黄金报文快照 + `tools/contract-gate.ps1` |
| 文档分组与可观测 | OpenAPI 5 分组（`/openapi/{auth,system,resource,workflow,tool}.json`，全量 `v1` 保留；Scalar 按文档名切换）；OpenTelemetry Activity/Meter + ASP.NET Core/HTTP/Runtime 埋点（`Observability:*`，默认只采集不导出） |
| P3 资源与集成 | OSS 预签名 + 流式上传；短信聚合层（阿里云 + logging 兜底 + 多配置）；邮件/收件箱/SSE/MQTT/ip2region |
| P4 调度 | 执行器 11 个（Demo 10 + `workflowEventTimer`）；静态分片改 **Redis 心跳实例注册表**（`Scheduling:InstanceRegistry=Redis`） |
| P4 AI/MCP | **Microsoft Agent Framework**（NuGet 1.25.0）：`/snail-ai/chat`（`ChatClientAgent` + `AIFunction` 工具 + Redis 会话快照）、**`/snail-ai/chat/stream`（`RunStreamingAsync` + SSE）**、`/snail-ai/config`；`/mcp` 用 **ModelContextProtocol 2.2.0** 的 `McpServer` + Streamable HTTP 传输（initialize/tools/list/tools/call），支持 `Mcp-Session-Id` 有状态会话（30 分钟空闲回收、DELETE 终止）；并对接**外部 MCP 服务**（`McpClientToolSource`，工具并入 Agent）；`Ai:UseMultiAgent=true` 时走 **MAF Workflows 顺序编排**（规划 Agent → 回答 Agent，`Workflow.AsAIAgent`）；`Ai:UseSpecialistRouting=true` 时按关键词路由到运维/通用专家（确定性、省 token）；详见 `docs/ai-maf-integration.md` |
| P5 工作流 | 责任链拆分（`Application/Completion`）、拿回（`POST /workflow/task/takeBack`）、跨栈回调（出站 `IProcessEventPublisher` + 入站 `/workflow/callback/processEvent`） |
| 切流 | `tools/cutover-drill.ps1` + `docs/cutover-runbook.md` |
| OSS 实端点 | 对真实 MinIO 验证上传/存在性/读回/**预签名直链下载**/删除闭环；修复 HTTP 端点载荷签名与预签名协议两处缺陷（`OssS3EndpointTests` 环境变量驱动，密钥不入库） |
| 性能基线 | `tools/LoadSmoke` 零依赖执行器（登录 → N 并发 → RPS/P50/P95/P99，同一参数可指向 Java/.NET）；本端首测 16 并发：57.4 RPS / P95 1225ms（SQLite + 本地 Redis 开发栈），Java 对照待双跑 |
| 本地门禁 | `tools/gate.ps1` 一条命令执行构建 + Arch/Contract/Unit/Demo/Workflow/离线集成 |
| 密钥治理 | 启动守卫 `SecretGovernance`：非 Development 环境使用仓库示例 JWT/Redis/DB/加密口令或 1024 位 RSA 私钥即拒绝启动（`Security:AllowInsecureSecrets` 仅供离线演示） |
| 读写分离 | `FreeSql:SlaveEnabled` + `SlaveConnectionString`：从库原始实例按 keyed 注册（从库不执行 DDL），`ReadOnlyDatabase` 无事务走从库、事务中回退主库；日志/登录日志读模型已切换，默认关闭零行为变化 |
| 权限点比对 | `tools/permission-diff.ps1` 与本地 Java 源端逐码比对：197 处注解 / 142 个码，剔除 demo（22 处 / 25 码）后 **120/120 = 100% 覆盖**；.NET 239 个受保护动作 / 142 个码，新增 22 个码已补核心/工作流类实例种子，见 `docs/permission-matrix.md` |

### A.2 偏差（与正文不一致之处）

| # | 正文要求 | 实际实现 | 原因/后续 |
|---|---|---|---|
| 1 | AI 用 Microsoft.Agents.AI + MCP C# SDK | **已按正文采用**：`Microsoft.Agents.AI` 走 NuGet 发行版 1.25.0（版本见 `Directory.Packages.props`）；MCP 用 `ModelContextProtocol` 2.2.0 的 `McpServer`+`StreamableHttpServerTransport`，并实现 `Mcp-Session-Id` 有状态会话。唯一差异：离线环境无 `ModelContextProtocol.AspNetCore` 包，HTTP 适配层（会话/SSE/鉴权）自写，协议仍由 SDK 处理，见 `docs/ai-maf-integration.md` §1/§3 | 联网后可换成官方 `AddMcpServer().WithHttpTransport()+MapMcp()`（会话由官方包管理），删除 `RuoYi.Api/Ai/McpEndpoint.cs` 与 `McpSessionStore` |
| 2 | 消息可靠性用 DotNetCore.CAP（cap.* 表） | 自研 `domain_event_outbox` + `sys_event_inbox`；CAP 仅 CPM 声明 | CAP 与自研 Inbox/Outbox 职责重复；如切 CAP 需补四方言 `cap.*` 脚本 |
| 3 | QueueUtils 语义（阻塞/优先/延迟/有界） | 仅实现广播（RabbitMQ fanout + 实例独占队列） | 源端无 MQ；延迟/优先队列待有真实业务诉求时补 |
| 4 | OpenAPI 5 分组 | **已补 5 分组**：`/openapi/{auth,system,resource,workflow,tool}.json` 按路由前缀裁剪，全量 `v1` 文档保留（契约基线不变）；Scalar 文档下拉含 6 项 | 分组覆盖由 `OpenApiGroupContractTests` 守护（存在未归属分组的路径即门禁红） |
| 5 | Elasticsearch（Easy-Es 替代） | 未实现（仅包引用） | 源端默认关闭，判为可选项 |
| 6 | 代码生成用 Scriban（§9 P4 表述） | 自研 `PlaceholderTemplateRenderer` | 与 §3.1 一致；零模板引擎依赖 |
| 7 | Excel 大文件备选 MiniExcel | 不启用，阈值与触发条件见 `docs/miniexcel-decision.md` | 现有数据规模远低于阈值 |
| 8 | hutool 210 文件销项清单 | **已逐文件销项**：`docs/hutool-inventory.md`（主源码 193 文件 / 386 import / 74 类，全部有 .NET 替代，0 未映射；`tools/hutool-inventory.ps1 -Check` 已入 gate） | 210 为含 `src/test` 的全量口径（17 个测试文件不参与迁移）；4 处语义差异已列明 |
| 10 | 性能基线用 NBomber | 自研零依赖 `tools/LoadSmoke`（登录 → N 并发 → RPS/P50/P95/P99），同一参数可指向 Java 与 .NET | 本机无 NBomber 包缓存；后续接 CI 时可替换为 NBomber 场景，指标口径不变 |
| 9 | 日期出站格式 `yyyy-MM-dd HH:mm:ss`（§5.4/§6.3 与源 JacksonConfig 对齐） | **ISO 8601**：Utc 带 `Z`、浮空值无后缀、`DateTimeOffset` 保留偏移（`DateTimeFormatConverter`） | 实现与 `DateTimePipelineTests`/`JsonPipelineTests` 已固化；如需回到源格式须同步前端与全部契约测试 |
| 11 | 前端 plus-ui 零改动（接口签名保持一致即可复用） | **前端按 Vben 5.7 单仓版重写**（antdv-next + alova + vxe-table），请求统一走 `src/utils/http`；仅后端路由/报文保持源端契约 | 新前端补齐了源端缺失的服务监控原生页、调度中心四 Tab 与工作流表单；后端契约不变，因此“接口零改动”仍成立，但“plus-ui 代码零改动”不再适用 |

### A.3 尚未完成（GA 阻塞项）

1. M6 全量回归/压测/安全测试/灰度/回滚演练/Java 退役；
2. ~~LoginUser 跨栈序列化一致性实测~~（已决策：不做跨栈会话互认，切流/回切一律重新登录，见 `docs/cutover-runbook.md`）；
3. 前端 E2E（Vben 管理端；权限点静态比对已完成：Java 120/120 覆盖，.NET 239 个受保护动作，见 `docs/permission-matrix.md`）；
4. 生产双跑环境下的真实切流演练（脚本已就绪，见 `docs/cutover-runbook.md` §8）；
5. 性能基线 Java 对照（`tools/LoadSmoke` 已可复用同一参数，需 Java 端可压测环境）。
