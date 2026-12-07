# PRD-14 · JSON 序列化/反序列化统一治理与缺陷修复

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.1（已实施）** |
| 编制角色 | 系统架构师 + 高级程序员（联合视角） |
| 评审角色 | 系统架构师 / 高级程序员 / 测试负责人 / 运维工程师 |
| 编制日期 | 2026-12-07 |
| 适用代码 | 后端 `backend/` 全量（`MudAdmin.SharedKernel`、`MudAdmin.Api.Contracts`、适配器层、模块层、`hosts/MudAdmin.Api`）；前端仅涉及 `frontend/packages/contracts/src/sse/index.ts` 与 `frontend/packages/core/src/sse/*` 的契约对齐 |
| 上游依据 | `docs/需求说明-01-系统基础设施.md` §FR-9（时间与格式）、§FR-7（实时推送 SSE）、§FR-4（领域事件/发件箱）、§FR-6（调度）；根 `AGENTS.md`、`backend/AGENTS.md`（分层、门禁、配置治理） |
| 文档定位 | 对全仓 JSON 序列化/反序列化做统一治理：消除分散 options 与参数口径漂移、修复 SSE 雪花 ID 精度缺陷、补架构门禁防回归；项目未发布，**不做任何兼容与过渡** |
| 不在本文 | 引入第三方 JSON 库（保持 `System.Text.Json`）；改动 REST 资源的 OpenAPI schema；给 JobWorker 新增 Web 管道；前端 UI 重构；`[Sensitive]` 支持非 `string` 类型（列为 P2 决策，不在本期实施） |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：7 项修复/完善项 + JSON 契约三层模型 + 全量归属表 + 架构门禁 | 架构/高级开发 |
| v1.1 | 2026-12-07 | 全量实施（FIX-01~07）：三档 profile 落地、约 50 处调用点收口、SSE `messageId` 字符串化、前后端契约与单测/门禁同步；后端全套件与前端 lint/typecheck/test:unit 全绿 | 架构/高级开发 |

> **行号说明**：文中 `file:line` 为评审时源码快照，实施以符号（类型/方法/常量名）为准。
>
> **前置事实**：项目尚未发布，历史落库 JSON（发件箱、Quartz 作业数据、工作流变量、安装状态文件）**无需迁移**；允许直接切换序列化口径。下面所有"目标口径"均按终态设计，不保留双写、不保留读取兼容分支。

---

## 0. 先读：结论与承接关系

JSON 处理在当前项目中呈"**一个中心 + 一圈碎片**"：

| 结论 | 证据 |
|---|---|
| **对外 HTTP 契约确有统一入口**：一处构建、同时注入模型绑定与 MVC 输出 | `backend/hosts/MudAdmin.Api/Serialization/Json/MudAdminJsonOptions.cs:16-38`；`backend/hosts/MudAdmin.Api/Serialization/SerializationExtensions.cs:17-41`；`backend/hosts/MudAdmin.Api/Program.cs:154` |
| **全局管线只覆盖 Web 边界**：camelCase、忽略 null、long→string、ISO 日期、`[Sensitive]` 脱敏 | `MudAdminJsonOptions.Create()`；`LongToStringConverter`、`DateTimeFormatConverter`、`SensitiveModifier` |
| **非 HTTP 边界没有统一入口**：全仓约 30 份本地 `JsonSerializerOptions`，参数各写各的 | `RedisService.cs:34`、`SseSessionManager.cs:62`、`SysMessageService.cs:24`、`RabbitMqBroadcastRouter.cs:28`、`DomainEventOutboxSerializer.cs:19`、`MudAdminJob.cs:177/199/205` 等（见附录 A） |
| **存在 1 个真实缺陷（P0）**：SSE 业务帧把雪花 `messageId` 作为 JSON number 下发，JS `JSON.parse` 精度丢失，与前端契约 `messageId: string` 不符 | `SseClient.cs:158-161`；`SseSessionManager.cs:62-65,134`；`frontend/packages/contracts/src/sse/index.ts:4`；`frontend/packages/core/src/sse/notification.ts:22` |
| **存在系统性一致性缺陷（P0/P1）**：持久化 JSON 用裸默认 options（PascalCase），与"全仓 camelCase"事实约定相反；"Web+忽略 null"配置重复 4~5 份，已出现 null 口径不一致 | `DomainEventOutboxSerializer.cs:19`；`MudAdminJob.cs:205`；`WorkflowVariables.cs:12`；`RabbitMqBroadcastRouter.cs:28` vs `SseSessionManager.cs:62` |
| **存在 1 个 HTTP 邻近绕过点**：鉴权 challenge 手写 JSON，未走全局管线 | `AuthenticationExtensions.cs:147-153` |
| **无任何架构门禁兜底**：ArchTests 未约束 JSON 用法，缺陷会持续复现 | `backend/tests/MudAdmin.ArchTests/` 无 JSON 相关用例 |

**方案基线（定案）**：把 JSON 参数收敛为 `SharedKernel` 中的**三个具名 profile**（`Web` / `Storage` / `LocalFile`），Web 宿主的**表现层管线**在 `Web` 之上叠加 long→string、ISO 日期、`[Sensitive]`；所有直接调用 `JsonSerializer` 的代码只能引用 profile 或 profile 工厂；SSE 通过**属性级转换器**精确修复 `messageId`，不改 `timestamp` 类型；新增 `ArchTests` 门禁防止回退。

**不追求"所有序列化都走一个方法"**：`System.Text.Json` 的调用点形态各异（`JsonNode`、`JsonElement`、流、字节），强行包一层门面只会增加抽象成本。统一的是**参数来源**与**准入规则**，而不是调用形式。这是本方案的关键取舍。

---

## 1. 背景与架构事实

### 1.1 分层与宿主

- `MudAdmin.SharedKernel`：领域原语与纯工具，**零 Web/ORM 依赖**，已使用 `System.Text.Json`（如 `BillCodeTemplate`），是放置跨层 JSON 参数的合法落点。
- `MudAdmin.Api.Contracts`：跨模块 DTO 与端口（含 `PushMessages.cs`），引用 `SharedKernel`。
- 适配器层（Persistence.FreeSql / Caching.Redis / Identity / Platform / Ai / Documents）：各自在边界直接序列化。
- 模块层（Workflow / AiKnowledge / Demo 等）：持久化与运行时 JSON。
- 宿主：`MudAdmin.Api`（Web，唯一装配表现层 JSON 管线）；`MudAdmin.JobWorker`（Worker，无 HTTP 管道，仅共享发件箱/调度 JSON）。

### 1.2 当前 Web 管线（成立，保留并加固）

```
MudAdminJsonOptions.Create()
   ├─ PropertyNamingPolicy / DictionaryKeyPolicy = CamelCase
   ├─ DefaultIgnoreCondition = WhenWritingNull
   ├─ Converters: LongToStringConverter, DateTimeFormatConverter
   └─ TypeInfoResolver.Modifiers: SensitiveModifier
        │
AddMudAdminJson() ──复制──▶ Http.JsonOptions（模型绑定/最小 API）
        └────────复制──▶ Mvc.JsonOptions（ObjectResult 输出）
```

问题不在管线本身，而在：**复制方式脆弱**（逐属性手抄，未来新增 options 属性不会自动同步）与**覆盖范围只到 Web**。

### 1.3 跨边界数据面（必须逐一决定口径）

| 数据面 | 生产者 | 消费者 | 对外可见 |
|---|---|---|---|
| REST 响应/模型绑定 | MVC/HttpJson | 浏览器 | 是 |
| SSE 业务帧 | `SseSessionManager` | 浏览器 | 是 |
| Redis Pub/Sub（推送、会话撤销） | `SysMessageService`、`UserSessionManager` | 各节点 `SseSessionManager` | 否 |
| 领域事件发件箱 | `DomainEventOutboxSerializer` | `DomainEventOutboxDispatcher` | 否（落库） |
| Quartz JobDataMap（`wfContext`） | `MudAdminJob` | 后续任务/人工排查 | 否（落库） |
| 工作流变量/定义/触发器上下文 | Workflow 模块 | Workflow 模块 | 否（落库） |
| 缓存（字典/翻译/数据权限） | `RedisService` | `RedisService` | 否 |
| 安装状态/报告/配置合并 | Install 系列 | 安装向导、运维 | 否（本地文件） |
| MCP 协议报文 | `McpEndpoint` | MCP 客户端 | 是（**协议强约束**） |

---

## 2. 复核证据（代码事实盘点）

| # | 事实 | 证据 | 复核 |
|---|---|---|---|
| E1 | 全局管线一处构建、双注入（模型绑定 + 输出） | `MudAdminJsonOptions.cs:19-38`；`SerializationExtensions.cs:21-22`；`Program.cs:154` | 成立 |
| E2 | 管线复制采用逐属性手抄，未复制 `NumberHandling` 等；新增属性易漏 | `SerializationExtensions.cs:26-40` | 成立（脆弱点） |
| E3 | 中间件/异常处理器错误体走 `WriteAsJsonAsync`，命中 HttpJson 管线 | `GlobalExceptionHandler.cs:56`；`ClientIdCheckMiddleware.cs:141`；`RateLimitMiddleware.cs:59` | 成立 |
| E4 | 鉴权 challenge 用裸 `JsonSerializer.Serialize` 手写错误体，绕过管线 | `AuthenticationExtensions.cs:147-153` | 成立 |
| E5 | SSE 业务帧 `data` 由 `_jsonOptions`（Web+忽略 null，无 long 转换器）序列化；`id:` 行单独输出精确 long | `SseSessionManager.cs:62-65,134,151`；`SseClient.cs:158-161` | 成立 |
| E6 | 前端契约声明 `messageId: string`、`timestamp: number`，但 SSE data 实为 number | `frontend/packages/contracts/src/sse/index.ts:4-7`；`frontend/packages/core/src/sse/parse.ts:108-110` | 成立（P0） |
| E7 | 前端已用"按字符串比较"掩盖差异，但 `JSON.parse` 已先将雪花 number 舍入，去重仍会失配；且 `event.id` 未被消费 | `frontend/packages/core/src/sse/notification.ts:22`；`frontend/packages/core/src/runtime/push-sync.ts:76` | 成立（精度缺陷） |
| E8 | 消息主键为 Snowflake（> 2^53） | `backend/tests/MudAdmin.UnitTests/SysMessageServiceTests.cs:29-33`（注释明确"赋值为 Snowflake 主键"） | 成立 |
| E9 | "Web 默认 + 忽略 null"重复定义于 Redis/SSE/消息/原生推送 | `RedisService.cs:34-37`；`SseSessionManager.cs:62-65`；`SysMessageService.cs:24-27`；`NativePushMessageService.cs:19-22` | 成立 |
| E10 | 同一跨进程场景 null 口径不一致：RabbitMQ 广播 **不**忽略 null，SSE 忽略 null | `RabbitMqBroadcastRouter.cs:28` vs `SseSessionManager.cs:62-65` | 成立 |
| E11 | 发件箱、Quartz `wfContext`、工作流变量、MCP 参数用**裸默认** options（PascalCase 输出） | `DomainEventOutboxSerializer.cs:19,27`；`MudAdminJob.cs:177,199,205`；`WorkflowVariables.cs:12`；`WorkflowTriggerDispatcher.cs:46`；`SysAiMcpServer.cs:204,255,372` | 成立（口径偏离） |
| E12 | 工作流定义显式 camelCase + `Never` 忽略 null，并**有意**不做 long→string（注释说明设计器需数字 id） | `FlowDefinitionJson.cs:14-23` | 成立（受控偏离，应保留语义） |
| E13 | 文档草稿已用集中式 `DocumentDraftPayload` 保证读写同口径（正面样本） | `IDocumentDraftWriter.cs:26-53` | 成立（作为范式） |
| E14 | `AiAgentConfigJson` 在 Web 基础上额外 `UnmappedMemberHandling.Disallow`，并用于 SHA-256 确定性哈希 | `AiAgentContracts.cs:194-207` | 成立（需要 profile 工厂） |
| E15 | 安装文件写出需要缩进 + 中文不转义；配置合并读需要跳过注释/尾逗号 | `InstallStateStore.cs:142-150`；`InstallService.cs:30-36`；`InstallConfigWriter.cs:15-28` | 成立（需要 `LocalFile` / 专用读口径） |
| E16 | MCP 端点必须使用 SDK 的 `McpJsonUtilities.DefaultOptions` | `McpEndpoint.cs:84` | 成立（协议豁免） |
| E17 | ArchTests 仅 `ConfigManifestArchitectureTests` 使用 `JsonDocumentOptions`，无 JSON 用法门禁 | `backend/tests/MudAdmin.ArchTests/ConfigManifestArchitectureTests.cs:20` | 成立（门禁缺口） |
| E18 | 前端 `parse.test.ts` 仍断言 `messageId` 为 number，`notification.ts` 注释称"SSE 帧内是数字"，均与终态契约冲突 | `frontend/packages/core/src/sse/__tests__/parse.test.ts:62-66`；`notification.ts:22` | 成立（需同步修正） |

---

## 3. 问题清单与分级

| 编号 | 等级 | 问题 | 影响 |
|---|---|---|---|
| **FIX-01** | P0 | SSE 业务帧雪花 `messageId` 以 JSON number 下发，违反前端 `string` 契约，JS 精度丢失导致通知去重/已读匹配失效 | 用户侧可见的功能 bug |
| **FIX-02** | P0 | 无跨层 JSON 参数来源：约 30 份本地 options，重复且漂移（已出现 null 口径不一致） | 维护成本 + 跨进程难以推理 |
| **FIX-03** | P1 | 持久化 JSON 使用裸默认 options（PascalCase），与"camelCase 事实约定"相反，且与 Web 读取口径不一致 | 未来跨口径读取静默失配 |
| **FIX-04** | P1 | 鉴权 challenge 绕过全局管线；管线复制方式脆弱（手抄属性） | 输出不一致、未来属性漏同步 |
| **FIX-05** | P1 | 无架构门禁约束 JSON 用法 | 修复后会被新代码重新破坏 |
| **FIX-06** | P2 | `[Sensitive]` 仅作用于 `string`，标注在非字符串属性被静默忽略 | 安全边界不显式 |
| **FIX-07** | P2 | 文档/注释/前端测试与终态契约不一致（SSE 数字说明、`parse.test`） | 认知偏差 |

---

## 4. 评审结论

### 4.1 系统架构师视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 统一入口放哪 | **参数来源放 `SharedKernel`，表现层管线留 `Api` 宿主** | `SharedKernel` 是唯一被所有层引用的底座，且已允许 BCL JSON；`[Sensitive]`/`long→string` 属表现层策略，不得下沉到基础设施 |
| 统一到什么程度 | **统一"参数集"与"准入规则"，不统一调用形式** | 强行封装 `Serialize` 门面会与 `JsonNode`/`JsonElement`/流/字节等调用形态冲突，收益低 |
| profile 数量 | **3 个具名 profile + 工厂** | `Web`（跨边界/缓存/AI 输出）、`Storage`（落库/确定性）、`LocalFile`（人读文件）；额外开关用工厂追加，禁止裸 `new` |
| 是否给 profile 设 `DictionaryKeyPolicy` | **不设** | 基础设施存在任意键字典（Quartz `wfContext`、翻译缓存键），camelCase 键会破坏数据；字典键策略只在表现层追加 |
| 持久化口径切换是否安全 | **安全** | `JsonSerializerDefaults.Web` 反序列化默认大小写不敏感，`Storage` 既读 PascalCase 旧行也读 camelCase 新行；且项目未发布，无迁移负担 |
| SSE 修复方案 | **属性级 `[JsonConverter]`，不动 `timestamp`** | 整条表现层管线会把 `timestamp(long)` 也字符串化，破坏前端 `timestamp: number`；属性级转换器精确命中 `messageId` |
| 门禁落点 | **ArchTests 源码扫描** | 复用既有 `ConfigConsumptionArchitectureTests`/`InfrastructureBoundaryTests` 的目录扫描范式 |

### 4.2 高级程序员视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 共享 options 实例是否线程安全 | **是** | `JsonSerializerOptions` 首次使用后只读，可作 `static readonly` 并发共享 |
| `Apply` 是否需要幂等 | **是** | `Configure<T>` 委托理论上可能多次执行；转换器按类型去重，`TypeInfoResolver` 直接替换（不叠加） |
| 现有转换器是否要搬 | **只搬 `LongToStringConverter` 到 `SharedKernel`** | `PushPayload` 在 `Api.Contracts` 需要用属性级转换器；`DateTimeFormatConverter` 仍是表现层策略，留在宿主 |
| 裸默认 options 改 `Storage` 会影响什么 | **属性名 PascalCase→camelCase、null 保留** | 均为内部数据，生产/消费同代码；`Storage` 读取大小写不敏感，双向安全 |
| `WorkflowVariables` 改 camelCase 是否破坏表达式 | **不破坏** | 变量顶层是 `JsonObject` 键（前端字段名），嵌套 POCO 属性改 camelCase 与前端一致，反而更正确 |
| `AiAgentConfigJson` 如何保持确定性哈希 | **用 `CreateWeb` 工厂追加 `UnmappedMemberHandling.Disallow`** | SHA-256 依赖稳定输出，profile 工厂保证基础口径一致 |
| `InstallConfigWriter` 读为何不共用 | **保留专用读口径** | 需要 `ReadCommentHandling=Skip`、`AllowTrailingCommas`，与运行期 JSON 无关，属合理豁免 |

### 4.3 测试负责人视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| SSE 缺陷如何锁定 | **黄金报文断言 `messageId` 为字符串且雪花值逐位不变** | 在 `PushSseTests` 追加：`messageId = 1761400000000020123L` 序列化后 data 文本含 `"messageId":"1761400000000020123"` |
| profile 行为如何锁定 | **`JsonDefaultsTests` 三 profile 矩阵** | 命名策略、null 策略、大小写不敏感读、数字字符串读 |
| 管线是否回退 | **保留现有 `JsonPipelineTests`/`DateTimePipelineTests`/`SensitivePipelineTests`，补字典键与读取用例** | 只增不减 |
| 门禁怎么验 | **新增 `JsonSerializationArchitectureTests` 并故意注入违规验证会红** | 手工验证一次后固化 |
| 前端是否需改 | **仅契约注释与 `parse.test` 期望** | `messageId: string` 类型不变；`timestamp` 保持 number |

---

## 5. 目标与非目标

### 5.1 目标

1. 全仓序列化参数有且仅有三个来源：`JsonDefaults.Web` / `JsonDefaults.Storage` / `JsonDefaults.LocalFile`（及工厂变体）；表现层在 `Web` 上叠加策略。
2. 修复 SSE `messageId` 精度缺陷，前端契约与实际报文一致。
3. 持久化 JSON 统一 camelCase，消除 PascalCase 例外。
4. 表现层管线改为"就地应用"，消除手抄属性漂移。
5. 新增架构门禁，禁止裸 options 与无来源序列化。
6. 文档、注释、测试与终态一致。

### 5.2 非目标

- 不更换序列化库，不引入源生成 `JsonSerializerContext`（可作后续性能项，不在本期）。
- 不改 REST 资源 schema，不重固化 OpenAPI 基线（`PushPayload` 不在 REST 契约面）。
- 不解决 `PushPayload.Of` 使用 `DateTimeOffset.UtcNow` 违反 `TimeProvider` 约定的既有问题（与本主题无关，另案）。
- 不给 `[Sensitive]` 增加非字符串支持（本期仅文档显式边界，见 D5）。
- 不改变 SSE 控制帧（`kicked`/`revoked`）协议。

---

## 6. 总体方案

### 6.1 设计原则

1. **参数集中，调用分散**：options 实例集中定义；调用点保留原形态。
2. **表现层策略不下沉**：long→string、ISO 日期、`[Sensitive]` 只属于 Web 宿主。
3. **基础设施无字典键改写**：profile 不设 `DictionaryKeyPolicy`，避免破坏任意键字典。
4. **确定性优先**：落库/哈希口径必须显式、稳定（`Storage` 保留 null）。
5. **准入即门禁**：不允许"随手 new 一个 options"。

### 6.2 JSON 契约三层模型（核心定案）

| profile | 基础默认 | 命名 | null 策略 | 读大小写 | 数字字符串读 | 额外 | 用途 |
|---|---|---|---|---|---|---|---|
| `JsonDefaults.Web` | `JsonSerializerDefaults.Web` | camelCase 属性 | 写出忽略 null | 不敏感 | 允许 | — | Web 边界的内部载荷：Redis、SSE 载荷、站内信、AI 工具输出、跨进程消息 |
| `JsonDefaults.Storage` | `JsonSerializerDefaults.Web` | camelCase 属性 | **保留 null** | 不敏感 | 允许 | — | 落库/确定性：发件箱、Quartz、工作流变量/定义/触发器、MCP 参数、安装状态 |
| `JsonDefaults.LocalFile` | `JsonSerializerDefaults.Web` | camelCase 属性 | 忽略 null | 不敏感 | 允许 | `WriteIndented=true`、`UnsafeRelaxedJsonEscaping` | 人读本地文件：安装状态/报告/配置写出 |
| 表现层 `MudAdminJsonOptions` | 作用于目标 options | camelCase 属性 + ** camelCase 字典键** | 忽略 null | 不敏感 | 允许 | `LongToStringConverter`、`DateTimeFormatConverter`、`SensitiveModifier` | HTTP 输出与模型绑定 |

> **不变式 I1**：三个 profile **不得**设置 `DictionaryKeyPolicy`；字典键 camelCase 只允许出现在表现层。
>
> **不变式 I2**：`SharedKernel` 的 profile **不得**引用 `Sensitive`、`Translation`、`MudAdmin.Api.Contracts.Context` 等表现层/契约层类型。
>
> **不变式 I3**：`long→string` 只发生在表现层与显式属性级转换器（`PushPayload.MessageId`）；落库/跨进程内部数值保持数字。

### 6.3 统一入口与分层落位

```
framework/MudAdmin.SharedKernel/Serialization/
    JsonDefaults.cs                 ← Web / Storage / LocalFile + CreateWeb/CreateStorage/CreateLocalFile
    LongToStringConverter.cs        ← 从 MudAdmin.Api.Serialization.Json 迁移（供属性级与表现层复用）

hosts/MudAdmin.Api/Serialization/Json/
    MudAdminJsonOptions.cs          ← Create() + Apply(target)（在目标 options 上就地叠加策略）
    DateTimeFormatConverter.cs      ← 保留（表现层）
    SensitiveConverter.cs           ← 保留（表现层）

hosts/MudAdmin.Api/Serialization/SerializationExtensions.cs
    AddMudAdminJson()               ← 改为对 Http/Mvc options 直接 Apply
```

### 6.4 profile 归属决策表（全量）

> 原则：**能落到 Web 的落 Web，落库/确定性落 Storage，人读文件落 LocalFile，协议/专用读口径走白名单**。

| # | 文件 | 当前口径 | 目标 | 说明 |
|---|---|---|---|---|
| 1 | `Caching.Redis/RedisService.cs` | Web + 忽略 null | `JsonDefaults.Web` | 缓存载荷 |
| 2 | `Api/Push/SseSessionManager.cs` | Web + 忽略 null | `JsonDefaults.Web` | `messageId` 由属性级转换器修正，见 FIX-01 |
| 3 | `Application/System/SysMessageService.cs` | Web + 忽略 null | `JsonDefaults.Web` | `DataJson` |
| 4 | `Application/System/NativePushMessageService.cs` | Web + 忽略 null | `JsonDefaults.Web` | 原生推送载荷 |
| 5 | `Identity/Session/UserSessionManager.cs` | Web | `JsonDefaults.Web` | 会话撤销广播 |
| 6 | `Platform/Scheduling/RabbitMqBroadcastRouter.cs` | Web（不忽略 null） | `JsonDefaults.Web` | 统一为忽略 null |
| 7 | `Api.Contracts/Documents/IDocumentDraftWriter.cs` | Web | `JsonDefaults.Web` | 草稿读写 |
| 8 | `Api.Contracts/Ai/AiDtos.cs`（两处） | Web | `JsonDefaults.Web` | 附件载荷 |
| 9 | `Api.Contracts/Ai/AiAgentContracts.cs` | Web + 忽略 null + `UnmappedMemberHandling.Disallow` | `JsonDefaults.CreateWeb(o => o.UnmappedMemberHandling = Disallow)` | 确定性哈希 |
| 10 | `SharedKernel/Numbering/BillCodeTemplate.cs` | camel + 忽略 null | `JsonDefaults.Web` | 单据分段 |
| 11 | `Infrastructure/Install/ModuleSeedSynchronizer.cs` | camel | `JsonDefaults.Web` | 同步明细 |
| 12 | `Workflow/Application/Runtime/FlowTaskWriteCoordinator.cs` | camel + 忽略 null | `JsonDefaults.Web` | 回执 |
| 13 | `Workflow/Domain/WorkflowFormBinding.cs` | camel + 忽略不敏感 + 忽略 null | `JsonDefaults.Web` | 表单绑定 |
| 14 | `Workflow/Application/Configuration/WorkflowAutomationConfig.cs` | 仅大小写不敏感 | `JsonDefaults.Web` | 自动化配置 |
| 15 | `Workflow/Application/Integration/WorkflowConnectorExecutor.cs` | 仅大小写不敏感 | `JsonDefaults.Web` | 连接器配置 |
| 16 | `Ai/Tools/AiRemoteFileParser.cs` | Web | `JsonDefaults.Web` | — |
| 17 | `Ai/Memory/AiMemoryToolService.cs` | Web | `JsonDefaults.Web` | — |
| 18 | `Ai/Memory/AiMemoryEmbeddingProvider.cs` | Web | `JsonDefaults.Web` | — |
| 19 | `Ai/Tools/AiToolService.cs` | 裸默认 + relaxed | `JsonDefaults.CreateWeb(o => o.Encoder = UnsafeRelaxed)` | 中文不转义 |
| 20 | `Ai/Tools/GuardedAIFunction.cs` | 裸默认 + relaxed | 同上 | 错误体 |
| 21 | `Ai/Tools/AiDocumentToolService.cs` | relaxed + camel | 同上 | — |
| 22 | `Ai/Tools/AiBusinessToolService.cs` | 裸默认 + relaxed | 同上 | 输出转 camelCase（修正） |
| 23 | `AiKnowledge/Persistence/QdrantVectorStore.cs` | `SerializeToElement` 默认 | `JsonDefaults.Web` | 过滤器 |
| 24 | `Application/System/AiAgentConfigComparer.cs` | `SerializeToElement` 默认 | `JsonDefaults.Web` | 比较 |
| 25 | `Persistence.FreeSql/Outbox/DomainEventOutboxSerializer.cs` | **裸默认** | `JsonDefaults.Storage` | 落库事件 |
| 26 | `Infrastructure.Abstractions/Scheduling/MudAdminJob.cs`（3 处） | **裸默认** | `JsonDefaults.Storage` | Quartz 上下文 |
| 27 | `Workflow/Domain/WorkflowVariables.cs` | **裸默认** | `JsonDefaults.Storage` | 变量落库 |
| 28 | `Workflow/Application/Integration/WorkflowTriggerDispatcher.cs` | **裸默认** | `JsonDefaults.Storage` | 触发器上下文 |
| 29 | `Workflow/Application/Definitions/FlowDefinitionJson.cs` | camel + 不敏感 + `Never` | `JsonDefaults.Storage` | 定义导出；保持不做 long→string |
| 30 | `Workflow/Application/Forms/WorkflowBusinessFormDescriptorValidator.cs` | 仅 `WriteIndented=false` | `JsonDefaults.Storage` | JsonElement 规范化 |
| 31 | `Domain/System/SysAiMcpServer.cs`（5 处） | **裸默认** | `JsonDefaults.Storage` | MCP 参数/环境 |
| 32 | `Infrastructure/Install/InstallStateStore.cs` | camel + 缩进 + relaxed + 忽略 null + 枚举转换 | `JsonDefaults.CreateLocalFile(o => o.Converters.Add(new JsonStringEnumConverter()))` | 状态文件 |
| 33 | `Infrastructure/Install/InstallService.cs` | camel + 缩进 + relaxed | `JsonDefaults.LocalFile` | 安装报告 |
| 34 | `Infrastructure/Install/InstallService.Seeding.cs` | camel + 缩进 | `JsonDefaults.LocalFile` | 种子配置 |
| 35 | `Infrastructure/Install/InstallConfigWriter.cs`（写） | camel + 缩进 + relaxed | `JsonDefaults.LocalFile` | 配置写出 |
| 36 | `Infrastructure/Install/InstallConfigWriter.cs`（读） | 跳注释 + 尾逗号 | **保留专用** | 白名单 |
| 37 | `Api/Ai/McpEndpoint.cs` | `McpJsonUtilities.DefaultOptions` | **保留** | 协议白名单 |
| 38 | `hosts/MudAdmin.Api/Serialization/Json/*` | 表现层 | 保持，改为 `Apply` | 见 FIX-04 |

> 表中"裸默认"指 `new JsonSerializerOptions()` 或 `JsonSerializer.Serialize(x)` 无 options。

---

## 7. 详细实施方案

### 7.1 FIX-01（P0）SSE `messageId` 精度与契约修复

**根因**：`PushPayload.MessageId` 为 `long?`，SSE 用 `JsonDefaults.Web` 序列化为 number；前端 `JSON.parse` 对 >2^53 的雪花 ID 舍入，导致与消息盒子中的字符串 ID 无法匹配。

**方案**：属性级转换器，不动 `timestamp`。

```csharp
// framework/MudAdmin.SharedKernel/Serialization/LongToStringConverter.cs（迁移后命名空间）
public sealed class LongToStringConverter : JsonConverterFactory { /* 现有实现不变 */ }

// framework/MudAdmin.Api.Contracts/Push/PushMessages.cs
public sealed record PushPayload(
    [property: JsonConverter(typeof(LongToStringConverter))]
    long? MessageId,
    string Type, string Source, string? Message, object? Data, string? Path, long Timestamp);
```

**要点**：

- 转换器从 `MudAdmin.Api.Serialization.Json` 迁到 `MudAdmin.SharedKernel.Serialization`；`MudAdminJsonOptions` 更新 `using`，行为不变。
- `LongToStringConverter` 读取兼容字符串与数字（现有实现已支持），因此 Redis 内部 `PushDto` 的 `messageId` 变字符串后，消费端 `JsonSerializerDefaults.Web`（`AllowReadingFromString`）可正常反序列化。
- `timestamp` 保持 `long` → number，前端契约不变。
- `PushPayload.Data` 中的扩展键（如 `noticeId`）如需承载雪花 ID，**必须由生产者以字符串给出**；本期在契约注释中明确，并新增一条断言 `Data` 内 ID 为字符串的通知场景测试。若后续发现更多 `Data` ID，再评估递归规范化（D1 备选）。

**不做**：不改 `SSEMessage.timestamp` 类型；不把整个表现层管线套到 SSE（会连带字符串化 `timestamp`）。

**前端对齐**：

- `frontend/packages/contracts/src/sse/index.ts` 不变（已是 `messageId: string`、`timestamp: number`）。
- `frontend/packages/core/src/sse/notification.ts:22` 注释改为"SSE 与消息盒子均为字符串"。
- `frontend/packages/core/src/sse/__tests__/parse.test.ts:62-66` 输入改字符串，断言 `"7"`。
- 生产端可选增强：`push-sync.ts` 可优先使用 `event.id`（帧 `id:` 为精确字符串），作为双保险，但非必需。

### 7.2 FIX-02（P0）共享 profile 与去重

**新增** `framework/MudAdmin.SharedKernel/Serialization/JsonDefaults.cs`（草案）：

```csharp
public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Web = CreateWeb();
    public static readonly JsonSerializerOptions Storage = CreateStorage();
    public static readonly JsonSerializerOptions LocalFile = CreateLocalFile();

    public static JsonSerializerOptions CreateWeb(Action<JsonSerializerOptions>? configure = null)
        => Build(JsonIgnoreCondition.WhenWritingNull, indented: false, relaxed: false, configure);

    public static JsonSerializerOptions CreateStorage(Action<JsonSerializerOptions>? configure = null)
        => Build(JsonIgnoreCondition.Never, indented: false, relaxed: false, configure);

    public static JsonSerializerOptions CreateLocalFile(Action<JsonSerializerOptions>? configure = null)
        => Build(JsonIgnoreCondition.WhenWritingNull, indented: true, relaxed: true, configure);

    private static JsonSerializerOptions Build(
        JsonIgnoreCondition ignore, bool indented, bool relaxed, Action<JsonSerializerOptions>? configure)
    {
        // 注意：JsonSerializerDefaults.Web 已含 camelCase + 大小写不敏感 + AllowReadingFromString
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = ignore,
            WriteIndented = indented,
            Encoder = relaxed ? JavaScriptEncoder.UnsafeRelaxedJsonEscaping : JavaScriptEncoder.Default
        };
        configure?.Invoke(options);
        return options;
    }
}
```

- 以 `static readonly` 暴露的实例**只读共享**；需要额外开关一律走 `Create*` 工厂，禁止直接 `new`。
- 删除 §6.4 表中的全部本地 options 定义，改为引用 profile。

### 7.3 FIX-03（P1）持久化 JSON 统一 camelCase

按 §6.4 #25–#31 把裸默认 options 切到 `JsonDefaults.Storage`：

- `DomainEventOutboxSerializer.Serialize/Deserialize` 传 `JsonDefaults.Storage`。
- `MudAdminJob` 的 `ParseWfContext` / `UpdatePersistedWfContextAsync` / `SerializeWfContext` 传 `JsonDefaults.Storage`。
- `WorkflowVariables.WriteOptions`、`WorkflowTriggerDispatcher.JsonOptions`、`FlowDefinitionJson.Options`、`WorkflowBusinessFormDescriptorValidator.CanonicalOptions`、`SysAiMcpServer` 各序列化点改为 `JsonDefaults.Storage`。

**安全论证**：`JsonSerializerDefaults.Web` 反序列化大小写不敏感，`Storage` 同时可读旧的 PascalCase 与新的 camelCase；项目未发布，不保留双写。**不做**任何迁移脚本或兼容分支。

### 7.4 FIX-04（P1）表现层管线就地应用 + 消除 HTTP 邻近绕过

**重写** `MudAdminJsonOptions`：

```csharp
public static class MudAdminJsonOptions
{
    public static JsonSerializerOptions Create() => Apply(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Apply(JsonSerializerOptions target)
    {
        // 复制 Web profile 的参数（唯一来源）
        target.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        target.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        target.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        target.WriteIndented = false;

        if (!target.Converters.Any(c => c is LongToStringConverter))
            target.Converters.Add(new LongToStringConverter());
        if (!target.Converters.Any(c => c is DateTimeFormatConverter))
            target.Converters.Add(new DateTimeFormatConverter());

        target.TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SensitiveModifier.Apply } };
        return target;
    }
}
```

`SerializationExtensions.AddMudAdminJson()` 改为：

```csharp
services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o => MudAdminJsonOptions.Apply(o.SerializerOptions));
services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o => MudAdminJsonOptions.Apply(o.JsonSerializerOptions));
```

- 消除 `SerializationExtensions` 里的逐属性手抄（E2）。
- `Http.JsonOptions` / `Mvc.JsonOptions` 的 `JsonSerializerOptions` 目标本身已基于 Web 默认，`Apply` 只覆盖需要强约束的项；`PropertyNameCaseInsensitive`、`NumberHandling` 由目标自带。
- `TypeInfoResolver` 采用替换；若未来引入源生成 resolver，改为 `JsonTypeInfoResolver.Combine(ourResolver, existing)`（列入 D4 跟踪，不阻塞本期）。

**鉴权 challenge**（`AuthenticationExtensions.cs:147-153`）改为：

```csharp
private static readonly JsonSerializerOptions ChallengeJson = MudAdminJsonOptions.Create();
...
var body = JsonSerializer.Serialize(R.Fail(HttpStatus.Unauthorized, message), ChallengeJson);
```

- 与 `GlobalExceptionHandler` 的输出口径一致（camelCase、忽略 null）。
- 由于 `DefaultIgnoreCondition = WhenWritingNull`，响应将**省略** `data`（原手写含 `data:null`）；与全局错误体一致，属期望行为。

### 7.5 FIX-05（P1）架构门禁

新增 `backend/tests/MudAdmin.ArchTests/JsonSerializationArchitectureTests.cs`，沿用 `ConfigConsumptionArchitectureTests` 的目录扫描范式：

| 用例 | 规则 | 白名单 |
|---|---|---|
| `禁止裸JsonSerializerOptions` | 生产源码（排除 `tests/`、`tools/`）除 `JsonDefaults.cs` 外不得出现 `new JsonSerializerOptions(` | `JsonDefaults.cs` |
| `序列化必须有参数来源` | 文件内出现 `JsonSerializer.Serialize(`/`Deserialize(`/`SerializeToUtf8Bytes(`/`SerializeToNode(`/`SerializeToElement(` 时，必须同时引用 `JsonDefaults` 或 `MudAdminJsonOptions` | `McpEndpoint.cs`、`WorkflowJson.cs`（仅 `Deserialize<JsonElement>`）、`InstallConfigWriter.cs`（读） |
| `禁止表现层策略下沉` | `SharedKernel` 的 `Serialization/*` 不得引用 `Sensitive`/`Translation`/`Api.Contracts.Context` | — |
| `profile 不含字典键策略` | `JsonDefaults.cs` 不得出现 `DictionaryKeyPolicy` | — |

> 门禁实现以文本扫描为主（与既有 ArchTests 一致），允许少量白名单；新增白名单必须在 PR 说明中给出理由。

### 7.6 FIX-06（P2）`[Sensitive]` 边界显式化

- 本期不改行为；在 `SensitiveAttribute` 的 XML 注释与 `docs/需求说明-01` 中明确：**仅对 `string` 属性生效**，非字符串属性标注无效。
- 作为 D5 决策项跟踪（是否扩展数值/日期脱敏）。

### 7.7 FIX-07（P2）文档与测试对齐

- `docs/需求说明-01-系统基础设施.md` 新增 **FR-16 JSON 序列化契约与治理**，内容即 §6.2 三层模型 + 不变式 + 门禁。
- `backend/AGENTS.md` 增补工程约定：新增序列化必须引用 profile、禁止裸 options、表现层策略不下沉。
- 前端注释与测试按 §7.1 更新。
- 修正 `SerializationExtensions` 注释"AddControllers 之后调用"（`Configure` 委托与注册顺序无关，措辞改为"与 AddControllers 同装配阶段"）。

---

## 8. 测试方案

### 8.1 后端单元测试（`MudAdmin.UnitTests`）

新增 `Serialization/JsonDefaultsTests.cs`：

| 用例 | 断言 |
|---|---|
| Web 命名与 null | 属性输出 camelCase；null 属性被省略 |
| Web 读取 | 大小写不敏感；字符串数字可读为数值（`AllowReadingFromString`） |
| Storage null | null 属性保留；属性 camelCase |
| Storage 读取旧口径 | 输入 PascalCase JSON 能反序列化（大小写不敏感） |
| LocalFile | 输出缩进、中文不转义、camelCase |
| `LongToStringConverter` | `long`/`long?`/`ulong`/`ulong?` 写出字符串；字符串与数字输入均可读 |
| 实例共享 | `JsonDefaults.Web` 为同一引用（防止各处重新 new） |

新增 `Serialization/PushPayloadSerializationTests.cs`（或并入 `SysMessageServiceTests`）：

| 用例 | 断言 |
|---|---|
| 雪花 `messageId` | `PushPayload { MessageId = 1761400000000020123L }` 序列化文本含 `"messageId":"1761400000000020123"`，且不含裸数字 |
| `timestamp` | 仍为 JSON number |
| null 省略 | `MessageId = null` 时文本不含 `messageId` |

### 8.2 后端集成测试（`MudAdmin.IntegrationTests`）

- `PushSseTests`：新增"SSE data 中 `messageId` 为字符串且逐位精确"用例；保留 `id: 42` 帧断言。
- `JsonPipelineTests`：补字典键 camelCase、`long→string`、忽略 null 的组合断言（现有用例不回退）。
- `DateTimePipelineTests` / `SensitivePipelineTests`：不改，作为回归。

### 8.3 架构门禁（`MudAdmin.ArchTests`）

- 新增 `JsonSerializationArchitectureTests` 四用例（§7.5）。
- 实施后手工注入一次违规（如临时 `new JsonSerializerOptions()`）确认会红，再移除。

### 8.4 契约门禁（`MudAdmin.ContractTests`）

- `PushPayload` 不在 REST OpenAPI 契约面，**预期无基线变更**。
- 运行 `dotnet test tests/MudAdmin.ContractTests` 确认黄金报文不受影响。

### 8.5 前端

- `frontend/packages/core/src/sse/__tests__/parse.test.ts`：`messageId` 输入/断言改字符串。
- 若 `push-sync.ts` 采纳 `event.id` 优先，补一条"缺 `id` 时回退 payload.messageId"的用例。
- `pnpm --dir packages/core test:unit`（或 workspace 聚合命令）通过。

### 8.6 手工回归

1. 登录后触发一条站内信推送：浏览器 DevTools 查看 SSE `data` 中 `messageId` 为字符串，与"消息盒子"接口返回的字符串一致；消息去重不出现两条。
2. 断线重连：同一条历史消息不重复弹通知。
3. AI 对话流式响应：`message` 帧正常，`done` 帧正常（不回归）。
4. 工作流发起/办理：变量与定义读写正常（落库 camelCase 生效）。
5. 安装向导：状态文件/报告可读、中文不乱码、配置合并正常。
6. 调度：JobWorker 执行 DAG 演示任务，`wfContext` 跨任务传递正常。

---

## 9. 门禁与验证命令

```powershell
# backend/ 下
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.Modules.Demo.Tests
# 离线 IntegrationTests（沿用 AGENTS.md 过滤器，追加 PushSseTests）
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~PushSseTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~DateTimePipelineTests|FullyQualifiedName~SensitivePipelineTests"

# frontend/ 下
pnpm lint
pnpm typecheck
pnpm test:unit
```

交付前 `./tools/gate.ps1`（Fast）全绿。

---

## 10. 风险、取舍与回滚

| 风险 | 评估 | 缓解 |
|---|---|---|
| 持久化 JSON 改 camelCase 导致旧行不可读 | 低 | `Storage` 读取大小写不敏感，旧 PascalCase 行仍可读；项目未发布，无存量 |
| `RabbitMqBroadcastRouter` 改忽略 null 影响跨节点 | 低 | 生产/消费同版本同口径；null 省略对反序列化无影响 |
| `WorkflowVariables` 嵌套属性改 camelCase 影响表达式 | 低 | 表达式按顶层键取值；嵌套字段名与前端一致，方向正确 |
| SSE `MessageId` 属性转换器影响 Redis 内部报文 | 低 | 转换器读取兼容字符串；Web 默认允许字符串读数值 |
| `Apply` 替换 `TypeInfoResolver` 丢失自定义 resolver | 低 | 当前无源生成/自定义 resolver；D4 跟踪 Combine 方案 |
| challenge 响应省略 `data:null` | 低 | 与全局错误体一致；前端按可选字段处理 |
| 门禁误伤合法调用 | 中 | 白名单 + 文本扫描；新增白名单需评审 |
| 共享 `JsonSerializerOptions` 并发问题 | 极低 | 首次使用后只读，官方支持并发 |

**回滚**：改动均为源码级集中替换，`git revert` 单 PR 即可整体回滚；无数据库迁移、无配置键变更、无外部契约变更（SSE 属缺陷修复）。

---

## 11. 验收清单

| # | 验收点 | 期望 |
|---|---|---|
| A1 | 全仓 `new JsonSerializerOptions(` | 仅 `JsonDefaults.cs`（及白名单）出现 |
| A2 | 全部序列化调用 | 均引用 `JsonDefaults` / `MudAdminJsonOptions` / 白名单 |
| A3 | SSE `messageId` | data 中为字符串，雪花值逐位精确；`timestamp` 为 number |
| A4 | 发件箱/Quartz/工作流变量 | 落库 JSON 为 camelCase；读取正常 |
| A5 | REST 输出 | camelCase、忽略 null、long→string、ISO 日期、`[Sensitive]` 不回归 |
| A6 | 鉴权 challenge | 与全局错误体同口径（camelCase、忽略 null） |
| A7 | ArchTests | 新增 JSON 门禁全绿，且人为违规会红 |
| A8 | 前端 | `messageId: string`、`timestamp: number`；去重正确；lint/typecheck/test 全绿 |
| A9 | 文档 | 新增 FR-16；AGENTS.md 增补；注释与测试无"SSE 内为数字"残留 |
| A10 | 门禁总量 | 后端五套件 + 离线集成 + 前端三件套全绿 |

---

## 12. 决策点

| 编号 | 决策 | 建议 | 状态 |
|---|---|---|---|
| D1 | SSE `messageId` 修复方式 | 属性级 `[JsonConverter]`（保留 `timestamp: number`）；`Data` 内 ID 由生产者给字符串 | **定案** |
| D2 | profile 数量与命名 | `Web` / `Storage` / `LocalFile` + `Create*` 工厂 | **定案** |
| D3 | profile 落位 | `MudAdmin.SharedKernel/Serialization` | **定案** |
| D4 | `TypeInfoResolver` 替换 vs 组合 | 本期替换；引入源生成时改 `Combine` | 跟踪 |
| D5 | `[Sensitive]` 是否支持非字符串 | 本期文档化边界，不扩展 | **定案：不扩展** |
| D6 | 是否引入 `JsonSerializerContext` 源生成 | 本期不做，性能项另案 | 跟踪 |

---

## 13. 实施顺序与规模估计

| 阶段 | 内容 | 规模 |
|---|---|---|
| 阶段一 | 新增 `JsonDefaults` + 迁移 `LongToStringConverter` + `MudAdminJsonOptions.Apply` | 3~4 个文件，小 |
| 阶段二 | 按 §6.4 批量替换本地 options（适配器/模块/安装） | ~30 处调用点，中（机械改动） |
| 阶段三 | FIX-01 SSE 属性转换器 + 前端对齐 | 4~5 个文件，小 |
| 阶段四 | 新增 `JsonSerializationArchitectureTests` + 单测/集成用例 | 3~4 个测试文件，中小 |
| 阶段五 | 文档（FR-16、AGENTS.md、注释）+ 全量门禁回归 | 小 |

建议单 PR 分两个提交：**提交 A（基础设施 + 批量替换）**、**提交 B（SSE 修复 + 门禁 + 文档）**，便于评审与回滚。

---

## 附录 A · 文件级改造清单

**新增**

- `backend/framework/MudAdmin.SharedKernel/Serialization/JsonDefaults.cs`
- `backend/framework/MudAdmin.SharedKernel/Serialization/LongToStringConverter.cs`（自 Api 宿主迁移）
- `backend/tests/MudAdmin.ArchTests/JsonSerializationArchitectureTests.cs`
- `backend/tests/MudAdmin.UnitTests/Serialization/JsonDefaultsTests.cs`
- `backend/tests/MudAdmin.UnitTests/Serialization/PushPayloadSerializationTests.cs`（或并入既有）

**修改（生产代码）**

- `backend/hosts/MudAdmin.Api/Serialization/Json/MudAdminJsonOptions.cs`（改为 `Apply`）
- `backend/hosts/MudAdmin.Api/Serialization/Json/LongToStringConverter.cs`（删除，迁出）
- `backend/hosts/MudAdmin.Api/Serialization/SerializationExtensions.cs`（直接 Apply）
- `backend/hosts/MudAdmin.Api/Authentication/AuthenticationExtensions.cs`（challenge 走管线）
- `backend/framework/MudAdmin.Api.Contracts/Push/PushMessages.cs`（`MessageId` 属性转换器）
- §6.4 表中 #1–#35 的 options 定义替换为 profile 引用

**修改（测试）**

- `backend/tests/MudAdmin.IntegrationTests/PushSseTests.cs`（新增字符串断言）
- `frontend/packages/core/src/sse/__tests__/parse.test.ts`（字符串期望）
- `frontend/packages/core/src/sse/notification.ts`（注释）

**文档**

- `docs/需求说明-01-系统基础设施.md`（新增 FR-16）
- `backend/AGENTS.md`（JSON 治理约定）

**不修改（白名单）**

- `backend/hosts/MudAdmin.Api/Ai/McpEndpoint.cs`（MCP 协议 options）
- `backend/framework/MudAdmin.Infrastructure/Install/InstallConfigWriter.cs` 的读口径
- `backend/modules/MudAdmin.Modules.Workflow/Domain/WorkflowJson.cs`（仅 `JsonElement` 解析）
- `backend/tools/SeedDiff/Program.cs`（工具）

---

## 附录 B · 合规声明

- 本方案不新增任何配置键，`backend/config.manifest.json` 无需变更。
- 不改变数据库结构、不新增种子数据、不触碰 `db/quartz` 脚本。
- 不跨越 `backend/AGENTS.md` 分层边界：profile 位于 `SharedKernel`（纯 BCL），表现层策略留宿主；模块只引用 `SharedKernel`/`Api.Contracts`/`Infrastructure.Abstractions` 的既有依赖面。
- 注释、日志、用户可见文案使用中文。
- 交付以 `./tools/gate.ps1`（Fast）全绿为准；发布前按 `-Profile Full` 复跑。
