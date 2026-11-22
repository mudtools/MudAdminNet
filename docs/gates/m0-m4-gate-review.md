# 里程碑 Gate 复核纪要（M0–M4）

- 日期：2026-11-19
- 依据：`docs/dotnet10-milestone-plan.md` §3 出口准则、`docs/dotnet10-migration-plan.md` §9
- 说明：本纪要由代码/资产核验形成，**不含生产环境验证**（灰度、双跑、压测、安全扫描需运维与 Java 侧配合）

## 汇总

| 里程碑 | 出口准则达成度 | 结论 |
|---|---|---|
| M0 技术验证 | 8 项 PoC 均有代码落点；结论由本纪要替代；跨栈序列化已决策不验证 | ⚠️ 有条件通过 |
| M1 基础框架 | 认证/FreeSql/Redis/推送/调度/网关齐备；**管道 15 级 + 契约门禁已补** | ✅ 通过（本端） |
| M2 系统核心 | system/monitor 端点齐备（含缓存监控全套）；**E2E 缺**；权限点比对完成（Java 参与比对模块 120/120 = 100%，.NET 239 动作）；性能基线本端首测完成（Java 对照待环境） | ⚠️ 有条件通过 |
| M3 资源与集成 | OSS（含预签名/流式）、短信（阿里云）、邮件、收件箱、MQTT、ip2region 齐备；**ES 未实现（可选）** | ✅ 通过（本端） |
| M4 调度/生成/AI | Quartz 11 执行器、gen 16 套模板、**MAF Agent + MCP SDK 端点已落地**；C# 生成物编译冒烟已补（Vue 页面未编译） | ⚠️ 有条件通过 |
| M5 工作流 | 见 `gates/m5-workflow-cutover-drill.md` | ⚠️ 有条件通过 |
| M6 GA | 未开始 | ❌ |

## M0 技术验证

| 准则 | 状态 | 证据/缺口 |
|---|---|---|
| Mediator+FreeSql CRUD（数据权限/填充/逻辑删除/分页） | ✅ | `DataPermissionExtensionsTests`、`SysUser` 系列集成测试 |
| Identity+JWT + 存量 BCrypt + Redis 会话 | ✅ | `BcryptCompatibilityTests`（真实 hutool 哈希 4 条）、`AuthenticationExtensions` |
| NPOI 映射层 | ✅ | `ExcelInfrastructureTests`、用户导入导出端点 |
| AWSSDK.S3 实际端点 | ✅ | 2026-11-20 对真实 MinIO（S3 兼容）跑通上传→存在性→读回→**预签名直链下载**→删除闭环（`OssS3EndpointTests`，环境变量驱动、密钥不入库）；过程中修复两处真实缺陷：① HTTP 端点下 `DisablePayloadSigning=true` 被 SDK 直接拒绝（改为仅 HTTPS 关闭）；② 预签名默认 HTTPS 导致明文端口 TLS 失败（按 scheme 显式指定 Protocol） |
| RabbitMQ 延迟/优先/Outbox | ⚠️ | 广播（fanout/重连）有测试；**延迟/优先队列未实现，Outbox 为自研非 CAP** |
| Quartz 持久化集群 | ✅ | `QRTZ_*` 五方言脚本 + `SchedulingSqliteStoreTests` |
| warm-flow spike | ✅ | 语义差距已固化为 `workflow-remediation-plan.md` |
| OpenAPI diff 工具链 | ✅ | `tests/RuoYi.ContractTests` + `tools/contract-gate.ps1` |
| LoginUser 跨栈序列化一致性 | ⏭️ | 已决策不做跨栈会话互认，切流/回切一律重新登录（2026-11-22） |
| PoC 结论纪要 | ⚠️ | 本文件替代（无独立纪要目录） |

## M1 基础框架

- 中间件：`docs §3.4` 15 级中 14 级已注册（HTTPS 跳转按 `Web:HttpsRedirection` 开关，默认关闭由网关终止 TLS）。
- 认证：5 策略 + refresh 轮换 + 踢人/顶线/续期/登出。
- 契约门禁：结构 diff（允许新增）+ 黄金报文快照。
- 缺口：`hutool` 逐文件清单（`docs/hutool-inventory.md` 已给能力级映射，缺 Java 侧导出）。
- OpenAPI **5 分组已补齐**（`/openapi/{auth,system,resource,workflow,tool}.json`，全量 `v1` 保留以维持契约基线）；可观测已接 OpenTelemetry（Activity/Meter + ASP.NET Core/HTTP/Runtime 埋点，默认不导出）。

## M2 系统核心

- system 12 个控制器（含 getInfo/getRouters/导入导出），monitor 5 个（含 `monitor/cache` 全套：getNames/getKeys/getValue/clearCacheName/clearCacheKey/clearCacheAll）。
- 数据权限 6 种范围有单测；`DEPT_AND_CHILD` 子树正例已于 2026-11-22 补齐。
- 缺口：plus-ui E2E、生产认证切流。
- 性能基线（本端首测，2026-11-20）：`tools/LoadSmoke`（零依赖执行器，同一参数可指向 Java/.NET 两端）对
  `/system/user/list` 16 并发 15s：**57.4 RPS，P50 30.7ms / P95 1225ms / P99 2200ms**（SQLite 文件库 + 本地 Redis 开发栈，
  非生产 MySQL，尾部延迟受 SQLite 写锁影响）；Java 基线对照需双跑环境。
- 197 权限点：**已与本地 Java 源端逐码比对**（`tools/permission-diff.ps1 -Strict`）：源端 197 处注解 / 142 个码，
  剔除 demo 模块（22 处 / 25 码）后 **120 个码 100% 覆盖**；.NET 239 个受保护动作 / 142 个码，新增 22 个码已补种子
  （核心 `InstallSeedData` + `WorkflowModuleSeedContributor`）。详见 `docs/permission-matrix.md`。

## M3 资源与集成

- OSS：上传/下载/删除/多配置 + **预签名** + **流式上传**。
- 短信：**阿里云实现 + logging 兜底 + 多配置**；缺其它厂商。
- 邮件/收件箱/SSE/MQTT/ip2region 齐备。
- ES：仅 CPM 引用，未实现（源端默认关闭，判为可选项）。

## M4 调度/生成/AI

- 执行器：Demo 10 + 工作流 1 = **11 个**（补齐 `testMapReduceAnnotation2`）。
- 静态分片：**Redis 心跳实例注册表**（`Scheduling:InstanceRegistry=Redis`）已落地，管理端不参与注册。
- 代码生成：12 个端点 + 16 套模块范式模板；`tools/GenCompileSmoke` 已验证 C# 产物 0 error（Vue 页面未编译）。
- AI/MCP：**Microsoft Agent Framework**（NuGet 1.25.0）承载
  `/ai/chat`（`ChatClientAgent` + `AIFunction` 工具 + Redis 会话快照）与 `/ai/chat/stream`
  （`RunStreamingAsync` + SSE）；`/mcp` 由 **ModelContextProtocol 2.2.0**（`McpServer` + `StreamableHttpServerTransport`）
  处理 initialize/tools/list/tools/call（**支持 `Mcp-Session-Id` 有状态会话**：30 分钟空闲回收、DELETE 终止），
  详见 `docs/ai-maf-integration.md`。

## 偏差登记（需在方案正文同步）

1. **AI/MCP 的 HTTP 适配层**：已按方案采用 MAF + MCP SDK；唯一差异是离线环境缺 `ModelContextProtocol.AspNetCore`，
   `/mcp` 的 ASP.NET Core 适配（读 request body、回写 SSE、鉴权）由 `RuoYi.Api/Ai/McpEndpoint.cs` 自写，
   协议解析与工具调用仍由 SDK 完成；联网后可换成官方 `WithHttpTransport()+MapMcp()`。
2. **CAP Outbox**：未采用 `DotNetCore.CAP`，仍为自研 `domain_event_outbox` + Inbox 幂等；`cap.*` 建表脚本未提供。
3. **RabbitMQ 队列语义**：仅实现广播（fanout）；延迟/优先/有界队列与 CAP 延迟发布未实现。
4. **OpenAPI 分组**：~~单一文档，未按源 5 分组拆分~~ → 已补 5 分组（全量 `v1` 保留），见 §M1 与 2026-11-20 补充记录。
5. **ES**：未实现（可选）。
6. **MiniExcel**：已决策不启用，阈值见 `docs/miniexcel-decision.md`。

## 本轮门禁结果（2026-11-19）

| 套件 | 通过数 |
|---|---|
| ArchTests | 37 |
| ContractTests | 32（含 `McpEndpointTests` 9 条 + `McpClientToolSourceTests` 3 条；`/mcp` 为 minimal API，不在 OpenAPI 文档中） |
| UnitTests | 387 |
| Modules.Demo.Tests | 22（执行器 10 个） |
| Modules.Workflow.Tests | 263 |
| 离线 IntegrationTests | 134 |

新增/补齐的验收证据：

- 缓存监控：`monitor/cache` 六个端点（getNames/getKeys/getValue/clearCacheName/clearCacheKey/clearCacheAll），越权键清理被拒；
- AI/MCP：MAF `ChatClientAgent` 会话快照续接 + AIFunction 工具（9 条单测）；MCP SDK 端点 initialize/tools/list/tools/call/通知/415/会话（9 条契约测试）；
  外部 MCP 客户端（`McpClient` 回环：连接→列举→调用、未配置/不可用降级，3 条契约测试）；
  多智能体 Workflows（`SequentialWorkflowBuilder` 规划→回答、`Workflow.AsAIAgent`，2 条单测：调用顺序/最终文本/流式过滤）；
  专家路由（确定性关键词：运维挂工具/闲聊不挂，7 条单测含表驱动）；
- 调度：第 11 个执行器 `testMapReduceAnnotation2`；Redis 心跳实例注册表 5 条测试；
- 契约门禁发现并修正一处**日期格式口径不一致**：出站实际为 ISO 8601（与 `DateTimePipelineTests` 一致），黄金报文断言原写 `yyyy-MM-dd HH:mm:ss`；
  已按实现口径固化并登记为偏差 §A.2-9（若确认必须回到源格式，需同步改转换器 + 8 条日期测试 + 前端）。

## 后续必须完成（阻塞 GA）

1. M6 全套：灰度、压测、安全扫描、回滚演练、Java 退役；
2. ~~LoginUser 跨栈序列化实测~~（已决策不做互认，一律重新登录）；
3. 前端 E2E（权限点静态比对已完成：.NET 239 个受保护动作，见 `docs/permission-matrix.md`）；
4. ~~契约结构层从"单文档"升级为"5 分组"~~（2026-11-20 已完成，见下）。

## 2026-11-20 补充（P0–P3 收口增量）

| 项 | 落点 | 验证 |
|---|---|---|
| OpenAPI 5 分组 | `RuoYi.Api/OpenApi/OpenApiGroupExtensions.cs`；`Program.cs` 在 `AddOpenApi()` 之后追加分组，Scalar 文档下拉含 v1+5 组 | `OpenApiGroupContractTests` 2 条：分组只含本前缀路径；并集等于全量 v1 且互不重叠（新增控制器未归组即红） |
| 权限点目录基线 | `tests/RuoYi.ContractTests/PermissionCatalogTests.cs` + `Baselines/permissions.baseline.json`（动作→权限码，含 `<anonymous>`/`<authenticated>` 标记） | 2 条：每个动作必须声明权限或匿名/仅登录；目录与基线精确一致（漂移须 `RUOYI_CONTRACT_UPDATE=1` 重生成并审查） |
| 197 权限点比对 | `tools/permission-diff.ps1`（Java `@SaCheckPermission` vs .NET 基线；demo 模块独立对账；`-Strict` 已纳入 `gate.ps1`）+ `docs/permission-matrix.md` + 新增权限点核心安装种子 | 源端 197 处 / 142 码；剔除 demo（22 处 / 25 码）后 **120/120 = 100%**；Java-only 0；.NET 新增 22 码已补类实例种子 |
| hutool 逐文件销项 | `docs/hutool-inventory.md`（v2.0 自动生成）+ `tools/hutool-inventory.ps1`（`-Update`/`-Check`，已纳入 `gate.ps1`） | 主源码 193 文件 / 386 import / 74 类；**74/74 有 .NET 替代、0 未映射**；4 处语义差异（BeanUtil/Convert/UserAgent/HtmlUtil）列明 |
| 可观测 | `RuoYi.Infrastructure/Observability/ObservabilityExtensions.cs`（ActivitySource/Meter 名 `RuoYi.Net` + HTTP/Runtime 埋点）；Api 追加 ASP.NET Core 埋点；双宿主同装配，配置节 `Observability` | `ObservabilityTests` 3 条（启用注册 Tracer/Meter Provider、关闭不注册、配置绑定） |
| OSS 实端点 | `S3OssStorageProvider` 两处协议缺陷修复（HTTP 载荷签名、预签名 Protocol）；`OssS3EndpointTests` 以环境变量驱动，密钥不入库 | 真实 MinIO：上传/存在/读回/预签名直链下载/删除闭环通过 |
| 性能基线执行器 | `tools/LoadSmoke`（零依赖：登录 → N 并发 → RPS/P50/P95/P99；同一参数可指向 Java 与 .NET） | 本端 SQLite 16 并发 15s：57.4 RPS / P50 30.7ms / P95 1225ms |
| 本地门禁脚本 | `tools/gate.ps1`（构建 + 五套门禁 + 离线集成子集；CI 直接调用） | 本次全绿：37 / 36 / 387 / 22 / 263 / 132 |
| 密钥治理 | `RuoYi.Infrastructure/Security/SecretGovernance.cs`：非 Development 环境拒绝示例 JWT 密钥、`password=letmein`、`root`/`letmein` 数据库口令（主库与从库连接串）、1024 位 RSA 私钥与示例加密口令；Api 强制 Jwt，Worker 不强制；`Security:AllowInsecureSecrets` 仅离线演示 | 单测 6 条；生产环境实启动被拒并逐项列出 5 处违规 |
| 读写分离 | `FreeSql:SlaveEnabled` + `SlaveConnectionString`；从库 keyed 原始实例（`autoSyncStructure=false`）；`ReadOnlyDatabase` 无事务走从库、事务中回退主库；操作日志/登录日志读模型已切换 | 单测 4 条：从库路由、事务回退、未启用复用主库、容器可解析；默认关闭，门禁零回归 |

本轮门禁（`tools/gate.ps1`，2026-11-20）：ArchTests 37 / ContractTests 36 / UnitTests 387 /
Modules.Demo.Tests 22 / Modules.Workflow.Tests 263 / 离线 IntegrationTests 子集 132，全部通过。

## 2026-11-22 补充（R1 收口后状态刷新）

> 上文的“后续必须完成”与部分计数已被本轮复核覆盖，以此节为准。

| 项 | 最新状态 |
|---|---|
| LoginUser 跨栈序列化 | **不再验证**：项目未发布，已决策不做跨栈会话互认，切流/回切一律重新登录（`docs/cutover-runbook.md` §2/§7） |
| 权限点基线 | 重跑 `permission-diff.ps1 -Strict`：Java 197 处 / 142 码（剔除 demo 后 175/120）；.NET **239 个受保护动作 / 142 码**；Java-only 0；.NET-only **22**（调度 6、AI 1、服务监控 1、公告导出 1、缓存清理 1、模块种子 2、工作流 4+7） |
| 数据权限 | 已补纯 `DEPT_AND_CHILD` 子树正例；用户/角色 Update/Delete IDOR 用例；写命令全量核对见 `docs/permission-matrix.md` §6 |
| AI 路由 | `/snail-ai/*` 已收敛为 `/ai/*`（`SchedulerAiEndpointTests` 守护旧前缀不再暴露）；MAF 固定 NuGet 1.25.0 |
| 服务监控 | 原生 `GET /monitor/server/info` + 前端 `monitor/server` 页已替换 iframe（`ServerInfoQueryHandlerTests` 2 条） |
| 调度中心 | `POST /monitor/job/export` 已补，9 端点；getInfo/run 按重复能力 wontfix |
| 生成物编译 | `tools/GenCompileSmoke` 渲染完整模块并 `dotnet build`：0 error，生成模块 0 warning；`gate.ps1 -IncludeGenSmoke` 可纳入本地门禁 |
| 最新门禁实数 | ArchTests 58 / ContractTests 58 / UnitTests 751 / Demo 22 / Workflow 331 / 离线 Integration 196；前端 53 文件 / 368 用例 |
| 仍阻塞 GA | E2E、Java 双跑性能对照、CI 平台决策、工作流设计器 UX、生成物前端页面编译/E2E |
