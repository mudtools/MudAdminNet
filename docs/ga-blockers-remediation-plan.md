# GA 收口工作方案（文档一致性审查落地）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

- 版本：v1.0（2026-11-20）
- 依据：`docs/dotnet10-migration-plan.md` §A.2/§A.3、`docs/dotnet10-milestone-plan.md` §3、`docs/gates/m0-m4-gate-review.md`、`docs/gates/m5-workflow-cutover-drill.md`，以及 2026-11-20 对代码的逐项一致性核对。
- 定位：M0–M5 已"有条件通过"，**本方案只处理尚未完成项**；已通过部分不再复述，避免与 `gates/` 纪要重复。
- 冲突时优先级：`module-refactor-plan.md`（架构最高）> 本方案 > `dotnet10-migration-plan.md` 正文 > 里程碑计划。

---

## 1. 现状结论

审查共识别 **18 项实现缺口 + 8 项工作流能力边界**，按"是否阻塞 GA"归三档：

| 档 | 含义 | 处置 |
|---|---|---|
| **G0** | 阻塞 GA（M6 入口准则或生产切流前置），必须完成 | 本方案排期落地 |
| **G1** | 能力/一致性缺口，有门禁价值或降低后续返工 | 择机落地，不阻塞 GA |
| **G2** | 无真实消费方，或收益低于风险 | 明确 wontfix + 登记触发条件 |

**核心判断（决定本方案形态）**：

1. 缺口集中在**验证与工程闭合**（跨栈会话、E2E、生成物编译、CI），而不是业务功能缺失——因为 M0–M5 的端点/引擎/集成已齐备。
2. **不追加新基础设施**：CAP / ES / MiniExcel / QueueUtils 全语义四项，当前均无真实消费方，强行补齐会引入"双 Outbox 双写""包引用但无调用""超阈值业务不存在"三类无效复杂度。
3. 唯一**真实架构缺陷**是"自研 Outbox 派发走进程内 Mediator，消息出不了进程"（`Infrastructure/Persistence/Outbox/DomainEventOutboxDispatcher.cs` → `IPublisher.Publish`）。当前业务没有跨进程事件诉求，故按"预留端口 + 按需实现"处理，不切 CAP。
4. 审查发现的文档失真（勾选框全未勾、gen 端点数量、plus-ui→Vben 重写未登记偏差）必须随批次修，否则后续 Gate 无法复核。

---

## 2. 工作包

> 约定：人天为研发人天；"落点"给出具体项目/文件；所有新代码遵守 `backend/AGENTS.md` 的层依赖、CQRS、事务与模块范式，收尾必须过五套门禁。

### WP-0 M6 回归与切换（G0，跨团队；本方案只给前置与验收）

| 项 | 内容 |
|---|---|
| 现状 | `gates/m0-m4-gate-review.md:17` 标 M6 ❌；`docs/gates/` 无 m6 纪要；`strangler.override.json:4` 仍 `KillSwitch: true`（从未真实切流） |
| 前置（本方案负责打通） | WP-A 会话决策落定、WP-B E2E 全绿、WP-C 生成物编译通过、WP-D CI 或明确豁免 |
| 剩余（本方案外） | 灰度 10%→50%→100%（每档 ≥3 天）、压测 Java 对照、安全测试（越权/脱敏/加密重放/密钥扫描）、回滚演练、Java 与 snailjob/monitor 侧车退役 |
| 验收 | 新增 `docs/gates/m6-ga-gate-review.md`，逐条对照 `dotnet10-milestone-plan.md` §3 M6 出口准则 |

### WP-A 跨栈会话序列化兼容（G0，3 人天）

| 项 | 内容 |
|---|---|
| 现状 | `LoginUser` 跨栈一致性为 Gate 唯一 ❌ 项（`m0-m4-gate-review.md:31`）。代码只有约定注释（`Contracts/Models/LoginUser.cs:14`、`Infrastructure/Caching/RedisService.cs:12`），零验证。Java 侧 Redisson `JsonJacksonCodec` 默认写 `@class` 类型包装，.NET 侧为纯 camelCase JSON，**大概率互不可读** |
| 目标 | 用事实替代假设：产出"能否互读"的结论，并按住结论落地回切策略 |
| 落点 | ① `backend/tools/session-codec-probe.ps1`：连 Redis 抓 `Authorization:login:token:*` 真实值 + 从 Java 侧导出样本，落 `tests/RuoYi.ContractTests/Baselines/session/redisson-*.json`（**密钥/令牌脱敏后入库**）；② 新增 `SessionCodecCompatibilityTests`（UnitTests 或 ContractTests）：以固化样本断言解码能力；③ 决策落 `docs/cutover-runbook.md` §2 前置 |
| 实现要点 | 若判定不兼容，**不改造现有序列化**（会破坏已上线会话），而是加一层双写：`{token}` 保持 .NET JSON，另写 `{token}:java` 为 Redisson 形态（含 `@class`），读取时双读；开关 `Session:CrossStackCompat`（默认 false，零行为变化）。兼容层实现放 `Infrastructure/Caching`，端口声明进 `Contracts/Caching` |
| 验收 | 单测 4 条（双写、双读、缺键降级、开关关闭零变化）+ probe 实环境记录；`docs/dotnet10-migration-plan.md` §A.3-2 关闭 |
| 分支出口 | 兼容 → 开双写；不兼容且不投入 → runbook 明确"回切须重新登录"并出公告模板，§A.3-2 标"DoR（已决策）" |

### WP-B plus-ui 等价 E2E（G0，6 人天）

| 项 | 内容 |
|---|---|
| 现状 | `frontend/admin/package.json` 仅 `test:unit`（vitest，当前 53 个测试文件 / 368 条用例）；无 runner、无 `playwright.config.*`、无 e2e 目录；catalog 只有 `playwright: 1.62.1`（缺 `@playwright/test`）。好消息：`vite.config.ts` 代理已指向 `127.0.0.1:5000`，E2E 可直连 .NET |
| 目标 | 覆盖 `dotnet10-migration-plan.md` §6「前后端闭环走查清单」全部 9 行 |
| 落点 | ① `frontend/admin/e2e/`（`playwright.config.ts` + `fixtures/` + 用例）；② `pnpm-workspace.yaml` catalog 增 `@playwright/test: 1.62.1`；③ `package.json` 增 `test:e2e`；④ 数据准备：`backend/tools/SmokeSeed` 当前只支持 SQLite（`Program.cs:11` 入参为 db 绝对路径），新增 `-Db mysql` 分支复用于 E2E |
| 用例集 | 登录（含 `encrypt-key` 加密体）→ `getInfo`/`getRouters` → 用户/角色/菜单 CRUD → 字典回显 → 上传 → 导出 → 工作流（`WorkflowInstallSeedContributor` 的 demo_leave：发起→办理→拿回→完成→状态回写）→ SSE 收消息（Query token） |
| 验收 | 本地 dev 栈（Api 5000 + MySQL + Redis）`pnpm test:e2e` 全绿；`tools/gate.ps1` 增 `-IncludeE2E` 可选段（默认跳过，避免无浏览器环境误红） |
| 注意 | 不引入第二套 HTTP 层：E2E 走真实浏览器会话；断言以用户可见行为为准，不做接口级重复断言（接口层已由 ContractTests 覆盖） |

### WP-C 代码生成物真编译验证（G0，2 人天）

| 项 | 内容 |
|---|---|
| 现状 | `GenTemplateTests` 只有 `Assert.Contains` 字符串级断言（`tests/RuoYi.UnitTests/GenTemplateTests.cs:283`「生成产物应满足编译契约」），并非真编译；M4 Gate 因此"有条件通过" |
| 落点 | 新增 `backend/tools/GenCompileSmoke`（控制台，与 `LoadSmoke`/`Probe` 同风格）：复用 `Application/Tool/GenCodeRenderer` 渲染 `demo_*` 表 16 套模板 → 写临时目录 → 生成临时 csproj（引用 SharedKernel/Contracts/Infrastructure）→ `dotnet build`；`tools/gate.ps1` 增 `-IncludeGenSmoke` 开关 |
| 要点 | 产物落 `%TEMP%`，不入库；模板含 `{{...}}` 占位，需传最小 `GenCodeRenderer.ToModel` 上下文；若产物需要模块装配接线，脚本内一并生成并编译 |
| 验收 | 脚本 exit 0、产物 0 error；`docs/dotnet10-milestone-plan.md` M4 出口准则 1 可勾选 |
| 不做 | 不把 `dotnet build` 塞进 xUnit（单测会因嵌套 build 变慢且易被文件锁破坏） |

### WP-D CI 流水线（G1，2 人天；**需用户决策托管平台**）

| 项 | 内容 |
|---|---|
| 现状 | 仓库无任何 CI 配置（无 `.github/`、无 pipeline 文件）；AGENTS.md 明确"本地门禁是唯一把关"。M0 WP0.1 交付物要求「CI」，属未完成 |
| 落点 | `.github/workflows/gate.yml`：后端 `tools/gate.ps1`、前端 `pnpm lint` + `pnpm typecheck` + `pnpm test:unit`、`dotnet list package --vulnerable`、密钥扫描（grep 示例口令/RSA）；`permission-diff`/`hutool-inventory` 依赖 Java 源端，CI 缺失时 `gate.ps1` 已容错跳过 |
| 决策点 | 远端是否 GitHub；若不自建 CI → 本项降 G2，并在 `dotnet10-migration-plan.md` §A.2 登记"CI 由本地 gate.ps1 承担" |

### WP-E 跨进程事件传输（G1，5 人天｜✅ 已落地 2026-11-20，方案 C）

| 项 | 内容 |
|---|---|
| **状态** | ✅ **已落地**。落点：① `SharedKernel/Domain/IIntegrationEvent.cs`（标记接口，放 SharedKernel 而非 Contracts——领域层禁止依赖契约层，模块领域事件才能实现）；② `Api.Contracts/Messaging/IIntegrationEventTransport.cs`（端口 + `IntegrationEventEnvelope` 封包，直取发件箱行不重序列化）；③ `Infrastructure/Messaging/NullIntegrationEventTransport.cs`（默认空实现）；④ `DomainEventOutboxDispatcher.PublishIntegrationAsync`（**进程内 Mediator 分发之后**投递，传输失败整行按退避重试）；⑤ `FreeSqlConfigurator` 注册 `TryAddSingleton<IIntegrationEventTransport, NullIntegrationEventTransport>()`；⑥ ArchTests 新增 `集成事件传输实现必须位于基础设施层`。测试：`tests/RuoYi.UnitTests/IntegrationEventTransportTests.cs` 5 条（标记事件投递且顺序在进程内之后 / 非标记事件不进传输层 / 传输失败保留重试并记错误 / 已发布行不重复投递 / 未注册传输层零行为变化）。门禁：ArchTests 38、ContractTests 36、UnitTests 402、Demo 22、Workflow 263、离线集成 132 全绿，build 0 error |
| 现状 | 自研 Outbox 已具备同库事务一致 + 指数退避 + 死信 + Inbox 幂等（`Persistence/Outbox/*`、`Inbox/IdempotentNotificationPublisher.cs`），但 `DomainEventOutboxDispatcher` 调 `IPublisher.Publish` 为**进程内多播，出不了进程**；CAP 仅 CPM 声明（0 调用） |
| 目标 | 补齐"跨进程"这一维：零新增基础设施、不改动既有事务与去重语义（Outbox 仍是唯一发件箱、Inbox 仍是唯一去重表） |
| 落点 | ① `Contracts/Messaging/IIntegrationEventTransport.cs`（端口）+ 标记接口 `IIntegrationEvent`；② `Infrastructure/Messaging/NullIntegrationEventTransport.cs`（默认 no-op，零行为变化）；③ `DomainEventOutboxDispatcher` 在派发后对标记事件投递 transport；④ 需要时实现 `RabbitMqIntegrationEventTransport`（topic exchange + 以 outbox id 作幂等键） |
| 验收 | 单测：标记事件走 transport、未标记不投递、transport 异常回退为 outbox 重试、Inbox 去重仍生效；ArchTests 守护（Application 不得直接引用 transport 实现） |
| **决策（2026-11-20 已定：方案 C）** | **保留自研 Outbox/Inbox + 补 transport 端口，不引入 CAP。** 评估结论：CAP 10.0.2 是唯一现实替代项（MassTransit v9 转商业许可；Wolverine/NServiceBus/Rebus 自带 handler 分发，与 Mediator 3.0.2 冲突；Paramore.Brighter 可只用 outbox 子包但文档薄、同样需自写提交钩子）；且在 FreeSql 栈下 CAP 的事务集成**不能开箱**（其 EF Core 适配不适用，须自写 `CapTransactionBase` 适配器约 50 行），净收益仅为"900 行自研 → 50 行胶水"；而域事件消费者全在进程内，CAP 默认经 MQ 往返会抬高延迟并把 RabbitMQ 变为 Api/JobWorker 的运行时强依赖 |
| 不再引用的否决理由 | `dotnet10-migration-plan.md` §A.2-2 原以"需补四方言 `cap.*` 脚本"为由否决 CAP —— 该论据不成立：CAP 10.x 由 `IStorage.InitializeAsync` 启动时自建 `cap.published`/`cap.received`，仅达梦/金仓等非官方 provider 才需手写脚本。登记/复核时请引用本行的真实理由（事务适配胶水 + MQ 往返语义），勿再引用脚本成本 |

### WP-F 队列语义（G2，决策登记，0 人天实现）

| 项 | 内容 |
|---|---|
| 现状 | 仅 fanout 广播（`Infrastructure/Scheduling/RabbitMqBroadcastRouter.cs:142-156` 声明 `durable:false, exclusive, autoAck`），无 `x-max-priority` / `x-dead-letter` / `x-max-length` / topic |
| 处置 | **不实现**。在 `Contracts/Messaging` 预留 `IMessageQueue` 端口注释（优先/延迟/有界/topic 四种声明语义），并在 `dotnet10-migration-plan.md` §A.2-3 补"广播为 at-most-once 语义"说明（当前无重投） |
| 触发条件 | 出现真实诉求（如订单超时、任务优先级队列）时，按端口落地并补 DLX/TTL 队头阻塞验证（对应风险 R4） |

### WP-G `/monitor/job/*` 端点补齐（G2，2 人天）

| 项 | 内容 |
|---|---|
| 现状 | 9 端点（`Api/Controllers/Monitor/JobController.cs`：list/export/overview/instances/trigger/pause/resume/`{name}/pause`/`{name}/resume`），已覆盖源端可管理语义 |
| 补 | `POST /monitor/job/export` 已落地（复用 list 权限 + `IExcelExporter` 显式映射）；getInfo/run 与 list/trigger 能力重复，**不补**，避免冗余端点 |
| wontfix | add/edit/remove/changeStatus/getInfo/run：Quartz 作业由 `[JobExecutor]` 元数据驱动，运行期增删与"代码即定义"冲突；详情由前端基于列表行渲染 |
| 门禁 | 新增端点必须落 OpenAPI 分组（否则 `OpenApiGroupContractTests` 红）+ `contract-gate.ps1 -UpdateBaseline` 后审查 diff + 权限码补种子 |

### WP-H 第三方登录平台补齐（G2，2 人天）

| 项 | 内容 |
|---|---|
| 现状 | `Infrastructure/Social/OAuth2/PlatformCatalog.cs` 内置 10 个（gitee/oschina/baidu/github/gitea/gitlab/wechat_open/wechat_mp/qq/weibo），源 JustAuth 16 平台；未收录平台需配置 `token-url`/`user-info-url` 兜底 |
| 补 | dingtalk / alipay / douyin / wechat_mini 四个高频 profile（每项约 20 行），其余保留配置兜底 |
| 验收 | `SocialAuthProviderTests` 补 4 条（端点拼装、字段点路径、回调 state） |

### WP-I 短信多厂商（G2，3 人天/家，按需）

| 项 | 内容 |
|---|---|
| 现状 | 抽象已就绪（`ISmsProvider` 聚合 + blends 多配置），仅阿里云 + logging 兜底 |
| 处置 | 无第二家厂商账号则不实施；接入时复用现有聚合层，只在配置启用时加载 |

### WP-J Demo 验收样本补齐（G1，2 人天）

| 项 | 内容 |
|---|---|
| 现状 | Demo 模块 7 个控制器（TestDemo/Swagger/Sensitive/RedisLock/RateLimiter/Cache/Mqtt），缺方案 M4 WP4.6 列举的「加密 / Excel / 队列」样本 |
| 补 | `demo/encrypt`（`[ApiEncrypt]` 请求解密 + 响应加密）、`demo/excel`（导入导出映射层 + 字典/枚举格式）；队列样本待 WP-F 触发 |
| 门禁 | 新增权限码须同步 `docs/permission-matrix.md` 与核心安装种子 `InstallSeedData`（`permission-diff.ps1 -Strict` 会红） |

### WP-K MiniExcel 阈值实测（G1，1.5 人天）

| 项 | 内容 |
|---|---|
| 现状 | `docs/miniexcel-decision.md:26-30` 自列 3 项未完成（内存基线、stream 通道、字段级 diff）；决策为"不启用"但缺实测支撑 |
| 落点 | 新增 `backend/tools/ExcelMemoryProbe`（控制台）：导出 10 万行 / 导入 5 万行，记录耗时与 RSS 峰值，产出报告并回填 `docs/miniexcel-decision.md` §3 |
| 不做 | 不预先实现 `IExcelExportService` 流式通道与 MiniExcel 分支（现有业务规模远低于阈值） |

### WP-L 工作流责任链收敛（G2，决策：**不拆分**）

| 项 | 内容 |
|---|---|
| 现状 | `modules/RuoYi.Modules.Workflow/Application/Completion/` 仅 Load→Variables→Target 三步（Order 100/200/300），对应源 LiteFlow「办理链」；start / instance-delete / task-op 三族仍内联在 `WarmFlowEngine` |
| 决策 | **保持现状**。行为等价，属整洁度；拆分需回归 263 个工作流用例，收益低于风险 |
| 动作（0.5 人天） | 在 `docs/workflow-remediation-plan.md` 补「源 16 组件 → 当前落点」对照表，消除"疑似遗漏"的误判；触发条件：需要新增链步骤（如子流程 CallActivity）时同步拆分 |

### WP-M 文档与验收收口（贯穿，每批 0.5 人天）

| 项 | 内容 |
|---|---|
| 1 | 按 `gates/` 纪要认真回填 `dotnet10-milestone-plan.md` M0–M5 出口准则勾选框（当前全部 `[ ]` 未勾，与实际进度脱节） |
| 2 | 修正 `gates/m0-m4-gate-review.md:65`「11 个端点」→ 实际 12 个（多 `getDataNames`，见 `Api/Controllers/Tool/GenController.cs`） |
| 3 | `dotnet10-migration-plan.md` §A.2 新增偏差条：**前端 plus-ui「零改动」→ 实际 Vben 5.7 单仓重写**（含工作流设计器去 iframe 原生化、`formCustom=Y` 本期不迁），引用 `docs/workflow-frontend-migration-plan.md` |
| 4 | §A.3 五项改为按 WP 编号引用（WP-A/WP-B/WP-D/WP-0），去掉重复描述 |
| 5 | `gates/m5-workflow-cutover-drill.md` 的 `flow_event_wait` "按 BPMN 推定"补一句"上游无 Java 实现，无源端行为可对照"（已在 `dotnet10-migration-plan.md` ⑫ 注明，纪要未同步） |

---

## 3. 批次排期

| 批次 | 周期 | 内容 | 出口 |
|---|---|---|---|
| **B1** | 1 周 | WP-A、WP-C、WP-M（1/2/4 项） | 会话结论落定；生成物编译脚本入 gate；文档勾选回填 |
| **B2** | 2 周 | WP-B、（WP-D 若批准） | E2E 9 条闭环全绿；CI 或豁免决策落档 |
| **B3** | 1 周 | ~~WP-E~~（✅ 2026-11-20）、WP-J、WP-K | ~~transport 端口 + 单测~~已完成；Demo 样本补齐；Excel 内存报告入库 |
| **B4** | 按需 | WP-G、WP-H、WP-I、WP-L | 各自门禁绿；无诉求则只留决策记录 |
| **B0 并行** | — | WP-0（跨团队） | M6 Gate 纪要落档 |

关键路径：**B1 的 WP-A → B2 的 WP-B → WP-0**。WP-A 若判定"不兼容且不投入"，则直接改走"回切重登"预案，不阻塞 B2。

---

## 4. 门禁与验收矩阵

| 层 | 命令 | 通过标准 |
|---|---|---|
| 后端全套 | `./tools/gate.ps1` | build 0 error + ArchTests/ContractTests/UnitTests/Modules.Demo.Tests/Modules.Workflow.Tests + 离线集成全绿 |
| 契约 | `./tools/contract-gate.ps1`（基线变更后 `-UpdateBaseline` 并人工审查 diff） | 结构 diff 仅允许新增；黄金报文快照通过 |
| 前端 | `pnpm lint` / `pnpm typecheck` / `pnpm test:unit` /（B2 后）`pnpm test:e2e` | 0 error |
| 权限点 | `./tools/permission-diff.ps1 -Strict` | 120/120 不退化 |
| 新增代码 | 单测覆盖率 ≥80%（领域规则/状态机/映射层强制） | 按里程碑 §4 |

> 每批收尾必须同步：`docs/` 对应章节 + `gates/` 纪要（如有 Gate 判定变化）。

---

## 5. 不做清单（wontfix 登记）

| 项 | 理由 | 触发条件 |
|---|---|---|
| DotNetCore.CAP（cap.* 表） | **已决（2026-11-20）**：保留自研 Outbox/Inbox + transport 端口（WP-E 方案 C）。真实理由＝FreeSql 下事务集成须自写适配器（净收益仅"900 行自研→50 行胶水"）+ 域事件在进程内、CAP 默认经 MQ 往返抬高延迟并强依赖 RabbitMQ；**勿再引用"cap.* 四方言脚本"为由**（CAP 启动自建表，该论据不成立） | 需与外部系统做可靠异步集成，且 `IIntegrationEventTransport` 端口 + RabbitMQ 实现仍不足 |
| QueueUtils 延迟/优先/有界/topic | 无业务消费方 | 真实延迟/优先级队列诉求 |
| Elasticsearch | 源端默认关闭；仅包引用 | 源端启用 ES 或检索需求出现 |
| MiniExcel 分支 | 现有导出量远低于阈值（10 万行 / 500 万单元格） | WP-K 实测超阈值 |
| 责任链 16 组件拆分 | 行为等价，属整洁度 | 新增链步骤时同步拆分 |
| `/monitor/job` add/edit/remove/changeStatus | 作业由代码元数据驱动 | 需要运行期 DDL 式作业管理 |
| 工作流：子流程 CallActivity / 网关中途汇聚 / 顺签 `@sequence` / 循环定时边界 / `AFTER`·`POINT_IN_TIME` 重复触发 / 跨库分片等待行 | 上游同样未实现或无调用方；保存期已显式拒绝（`workflow-remediation-plan.md` §8） | 上游实现或产品明确要求；届时另立方案 |
| `formCustom=Y` 自定义表单前端 | 渲染适配包 `@form-create/antdv-next@3.3.6` 已支持 antdv-next；冲突的只是官方**设计器**（`@form-create/designer` 强绑 element-plus）→ 需自研设计器，见 `workflow-bugfix-and-enhancement-plan.md` §9（S4，POC 闸门未过不启动） | 业务提出"流程自带表单"诉求时按 §9 立项 |

---

## 6. 需用户决策的 3 件事

1. **CI 托管平台**：GitHub Actions / 其他 / 暂不自建（WP-D）。
2. **回切策略**：投入 WP-A 双写兼容层（3 人天），还是直接接受"回切须重新登录"（0 人天 + 公告）。
3. **短信第二厂商 / ES 是否有真实启用计划**：决定 WP-I 与 ES wontfix 是否维持。

---

## 7. 交付物清单

- 代码：`frontend/admin/e2e/`、`backend/tools/GenCompileSmoke`、`backend/tools/ExcelMemoryProbe`、`backend/tools/session-codec-probe.ps1`、`Contracts/Messaging/IIntegrationEventTransport.cs`、`.github/workflows/gate.yml`（若批准）。
- 测试：`SessionCodecCompatibilityTests`、E2E 9 条闭环、transport 单测、`SocialAuthProviderTests` 新增 4 条。
- 文档：本方案、`gates/m6-ga-gate-review.md`（WP-0 产出）、`docs/cutover-runbook.md` §2 前置更新、`docs/miniexcel-decision.md` §3 实测回填、`docs/workflow-remediation-plan.md` 组件对照表、`docs/dotnet10-migration-plan.md` §A.2/§A.3 与 `dotnet10-milestone-plan.md` 勾选框回填。

---

## 附录：审查缺口 → 工作包映射

| # | 缺口 | 档 | WP |
|---|---|---|---|
| 1 | M6 全量回归/压测/安全/灰度/退役 | G0 | WP-0 |
| 2 | LoginUser 跨栈序列化未验证 | G0 | WP-A |
| 3 | plus-ui E2E 缺失 | G0 | WP-B |
| 4 | 生产双跑真实切流未演练 | G0 | WP-0 |
| 5 | 性能基线 Java 对照缺失 | G0 | WP-0 |
| 6 | CAP 未接入（自研 Outbox 出不了进程） | G1 | WP-E |
| 7 | QueueUtils 优先/延迟/有界/topic 未实现 | G2 | WP-F |
| 8 | Elasticsearch 未实现 | G2 | 不做清单 |
| 9 | MiniExcel 缺实测与流式通道 | G1 | WP-K |
| 10 | LiteFlow 16 组件仅落 3 步 | G2 | WP-L |
| 11 | `formCustom=Y` 前端不迁 | G2 | 不做清单 |
| 12 | 短信仅阿里云 | G2 | WP-I |
| 13 | OAuth 内置 10/16 平台 | G2 | WP-H |
| 14 | 生成物真编译验证缺失 | G0 | WP-C |
| 15 | Demo 样本缺 加密/Excel/队列 | G1 | WP-J |
| 16 | `/monitor/job` 端点缺口 | G2 | WP-G（已补 export；getInfo/run 判定为重复不补） |
| 17 | 无 CI 流水线 | G1 | WP-D |
| 18 | M0 PoC 纪要 / 大文件内存报告缺失 | G1 | WP-K（内存）+ WP-M（纪要引用） |
| 19 | 工作流 8 项能力边界 | G2 | 不做清单 |
| 20 | 文档失真（勾选/数量/plus-ui 偏差） | G0 | WP-M |
