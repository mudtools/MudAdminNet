# 审查问题修复与功能完善实施方案（v2.0）

- 版本：v2.0（2026-11-22，四视角复核 + R1 首轮实施后修订）
- 依据：2026-11-22 对代码的逐项复核（Java 源端 6.1.0 本地可比对）+ `docs/gates/m0-m4-gate-review.md`、`docs/ga-blockers-remediation-plan.md`、`docs/ai-maf-integration.md`
- 前提：**项目尚未发布，不需要兼容旧数据/旧会话/旧接口**；架构与契约按"一步到位"处理，不做过渡兼容层。
- 定位：只做三类事——修真实缺陷、补验证闭环、收口半成品；与现有能力重复的功能一律不建。
- 冲突优先级：`module-refactor-plan.md`（架构最高）> 本方案 > `ga-blockers-remediation-plan.md` > `dotnet10-migration-plan.md` 正文 > 里程碑计划。

---

## 0. 复核结论摘要

### 0.1 四视角结论

| 视角 | 结论 |
|---|---|
| 产品 | “服务监控白屏、无 E2E、无 CI、生成物未真编译、性能无对照”是真实交付风险；其余多为文档口径失真或半成品，不是新功能缺口。 |
| 架构 | 监控页应作为原生只读观测页落在 `/monitor`；调度导出复用 `IExcelExporter` 与 `monitor:job:list`；MAF 已 NuGet 化，无需兼容层。未发现与现有分层/CQRS/权限体系冲突。 |
| 高级开发 | 原方案的“跨栈会话兼容”“getInfo/run 端点”“双轨 MAF 构建”在未发布前提下均为冗余建设，已删除或收窄；导出与详情页基于现有列表数据实现，不新增重复读模型。 |
| 测试 | 后端现有门禁可覆盖分层/契约/权限；真正的缺口是 E2E、生成物编译、性能对照，以及数据权限正例与写侧越权回归。前端已有 53 个测试文件 / 368 条用例，原文档“37 条”严重失真。 |

### 0.2 复核纠偏（先纠偏再排期）

| 项 | 原文档写法 | 代码事实（2026-11-22） | 处置 |
|---|---|---|---|
| 跨栈会话兼容 | BF-03 作为 S1，要求探测 Redisson `@class` 互通 | 项目未发布，不存在需要共存的 Java 会话 | **BF-03 取消**，不写兼容层、不做探测样本 |
| 前端测试规模 | “仅 37 条纯函数用例” | 实际 **53 个测试文件 / 368 条用例**；`@vue/test-utils` 已在 devDependencies | 已修正口径；组件测试按 BF-11 继续补 |
| MAF 依赖 | 本地源码 `MafRepoRoot`，缺源码构建失败 | `Microsoft.Agents.AI 1.25.0` 已为无条件 NuGet 引用；`MafRepoRoot` / `-UseMafNuGet` 是死配置 | **BF-09 已落地**：删除死配置并回填文档 |
| `/monitor/job` 端点 | “仅 4 端点”，缺 getInfo/export/run | 现为 **9 端点**；已补 export；getInfo/run 与 list/trigger 重复 | BF-08 修订为“只补 export + 前端详情/提示” |
| 代码生成端点 | 文档写 11 个 | `GenController` **12 个**（多 `getDataNames`） | 已回填 `gates/m0-m4-gate-review.md` |
| Demo 控制器 | “3 个控制器” | **4 个**：DemoMqtt / DemoRedis / DemoSample / TestDemo | BF-13 仍只补 encrypt / excel |
| 前端联调端口 | `127.0.0.1:5082` | `vite.config.ts` 与 `launchSettings.json` 均为 **5000** | 已回填 `ga-blockers-remediation-plan.md` |
| 数据权限测试 | 缺 `DEPT_AND_CHILD` 子树正例 | `DataScopeServiceTests` 已有子树用例；`DataPermissionExtensionsTests` 补了纯 DEPT_AND_CHILD 正例 | BF-14 改为“补写侧 IDOR + 全量核对” |
| 权限基线 | 219 个动作 | 当前 **239 个受保护动作 / 142 个权限码** | 以当前基线为准 |
| 服务监控权限 | 可新增权限码 | `monitor:admin:list` 已在基线 | **复用，不新增** |

### 0.3 本轮已实施（代码已在工作区）

| 项 | 落点 |
|---|---|
| 服务监控原生页 | `ServerInfoDtos.cs` + `GetServerInfoQuery` + `ServerInfoQueryHandler` + `ServerController` + 前端 `views/monitor/server/index.vue`；种子菜单改“服务监控”，旧 iframe 页删除 |
| 调度导出/详情/运维提示 | `POST /monitor/job/export` + `JobInfoExportVo`；前端导出按钮、详情抽屉、常驻“作业由代码定义”提示 |
| MAF 去本地源码 | 删除 `MafRepoRoot`、`-UseMafNuGet` 与相关陈旧注释；`AGENTS.md`、`ai-maf-integration.md`、门禁/迁移文档回填 |
| 前端模板残留 | `views/演示使用自行删除/` 已移出仓库 |
| 数据权限回归 | 新增纯 DEPT_AND_CHILD 正例；新增非超管修改/删除不可见用户/角色的 IDOR 用例；写命令全量核对登记 |
| 监控跨平台降级 | 进程指标单项读取失败（Linux 不支持 HandleCount 等）降级为 0，磁盘枚举失败返回空列表，不再整页 500 |
| 调度状态语义 | 仅手动任务在列表/详情/导出统一显示“仅手动”，不再误报“运行中”；导出投影抽为 `JobInfoExportVo.From` |
| 文档口径 | 修正代码生成 12 端点、调度 9 端点、端口 5000、前端测试规模等；M0–M5 勾选、Vben 重写偏差、`flow_event_wait` 说明完成 |
| 权限矩阵 | `permission-diff.ps1 -Strict` 全量重跑：.NET 239 个受保护动作 / 142 码，Java-only 0，.NET-only 22 |
| 生成物编译 | 新增 `tools/GenCompileSmoke` 与 `gate.ps1 -IncludeGenSmoke`；同步修正模板 `ct` 命名与字符串初始化 |

---

## 1. 缺陷清单与状态

> 分级：**S1** = 生产可用性/交付阻断；**S2** = 交付质量与工程闭合；**S3** = 能力广度。

| # | 缺陷 | 级 | 状态 | 证据/落点 |
|---|---|---|---|---|
| 1 | 服务监控菜单指向 Java 侧车 iframe，.NET 部署白屏 | S1 | **已修复** | 旧 `views/monitor/admin/index.vue` 已删除；新 `/monitor/server/info` + 原生页 |
| 2 | 前端零 E2E | S1 | 待办 | 无 `test:e2e`、无 `e2e/`；BF-02 |
| 3 | 跨栈会话互认未验证 | S1 | **取消** | 未发布，无共存需求；不投入 |
| 4 | 代码生成产物从未真编译 | S2 | **已修复** | `tools/GenCompileSmoke` 渲染模块产物并 `dotnet build`；已入 `gate.ps1 -IncludeGenSmoke` |
| 5 | 性能无 Java 对照 | S2 | 待办（缺环境） | 现有 SQLite 数据不能作交付证据；BF-05 |
| 6 | 无 CI | S2 | 待决策 | 仓库无 CI 配置；BF-06 |
| 7 | 调度中心运维语义半成品 | S2 | **已修复** | 导出、详情抽屉、常驻提示；不补重复 getInfo/run |
| 8 | MAF 本地源码阻断新机器/CI | S2 | **已修复** | NuGet 1.25.0 无条件引用；死开关已删 |
| 9 | 工作流设计器非“配置工作台” | S2 | 待办 | 另案执行；BF-10 |
| 10 | 前端组件测试缺口 / 模板残留 | S3 | 部分完成 | 模板残留已清理；组件测试待补；BF-11 |
| 11 | 文档失真 | S2 | **已修复** | 主要口径、M0–M5 勾选、Vben 偏差、`flow_event_wait` 说明、权限矩阵全量重跑已完成；BF-12 |
| 12 | Demo 缺 encrypt / excel 样本 | S3 | 待办 | 4 个控制器均未覆盖；BF-13 |
| 13 | 数据权限正例/写侧越权回归不足 | S2 | **已修复** | 纯 DEPT_AND_CHILD + 用户/角色 Update/Delete IDOR 已补；写命令全量核对见 `permission-matrix.md` §6 |

---

## 2. 修订后的工作包

> 后端收尾统一执行 `./tools/gate.ps1`；前端执行 `pnpm lint`、`pnpm typecheck`、`pnpm test:unit`。

### BF-01 服务监控页收口（S1，已完成）

**最终实现（与原方案的差异）**

- 不引入 `IServerMetricsReader` 端口：`GetServerInfoQuery` 的 Handler 直接落 `Infrastructure/ReadModels/Monitor`，符合“读实现必须在 Infrastructure”约束，且 Application 不依赖 `Process`/`DriveInfo`。
- 端点：`GET /monitor/server/info`，权限复用 `monitor:admin:list`，落 system OpenAPI 分组。
- 采集内容：运行时/进程/CPU/磁盘/依赖健康；依赖检查复用 `HealthCheckService` 的 `ready` 标签，8 秒整体超时，异常/超时降级为 `health-check` 条目，不抛 500。
- 前端：`views/monitor/server/index.vue`，30s 轮询、页面隐藏暂停、失败保留旧数据并显示降级 Alert；无硬编码地址。
- 种子：菜单名改“服务监控”，component 改 `monitor/server/index`，权限码不变。

**测试**：`ServerInfoQueryHandlerTests` 2 条（字段映射、探针异常降级）；进程指标与磁盘枚举失败降级已加保护。权限目录基线已重新生成并审查（`JobController.Export`、`ServerController.Info` 新增动作）。

**剩余验收**：在完整 dev 栈下做一次浏览器手工走查（本环境仅完成 typecheck/lint/unit，未启动浏览器）。

---

### BF-02 E2E（S1，5 人天，待办）

保留原方案目标，但收敛范围：

1. catalog 增 `@playwright/test: 1.62.1`；`package.json` 增 `test:e2e` / `test:e2e:ui`。
2. `frontend/admin/e2e/`：`playwright.config.ts`（baseURL `http://127.0.0.1:5666`，workers=1，`webServer` 起 `pnpm dev`）+ 登录 `storageState` fixture。
3. 首批只做 5 条高价值链路：登录（含加密体）→ 用户 CRUD → 字典回显 → 导出下载 → 服务监控页降级展示。工作流/SSE 作为第二批，避免首版 flaky。
4. `gate.ps1` 增 `-IncludeE2E`（默认关闭）。

**验收**：本地 Api 5000 + 前端 5666 下首批 5 条全绿；每步 `test.step`；失败截图 + trace。

---

### BF-03 跨栈会话兼容（已取消）

**决策记录**：项目未发布，不存在 Java 与 .NET 会话共存的迁移窗口；新增双写兼容层只会产生长期维护成本。`docs/cutover-runbook.md` 明确“切换即重新登录”，不保留会话迁移步骤。原 `session-codec-probe`、`SessionCodecCompatibilityTests`、`Session:CrossStackCompat` 配置全部不做。

---

### BF-04 代码生成物真编译（S2，已完成）

新增 `backend/tools/GenCompileSmoke/`：用 `GenTable` 构造覆盖主键/字符串/金额/字典/文本域/数据权限/乐观锁/逻辑删除的样本，`GenCodeRenderer.RenderAll` 渲染完整模块（含 csproj 与装配扩展）到 `backend/artifacts/gen-smoke/<guid>`，改写 ProjectReference 为绝对路径后执行 `dotnet build`；成功即清理临时目录，失败或 `--keep` 时保留现场。`GenTemplateTests` 继续负责占位替换正确性。

**同步修正模板**（编译冒烟暴露的真实问题）：

- `CancellationToken ct` 统一改为 `cancellationToken`，消除 CA1725；
- 非空 `string` 属性初始化 `= string.Empty`，审计字符串列投影 `?? string.Empty`，消除 CS8618/CS8601。

**验收**：生成物编译 0 error、生成模块 0 warning；`gate.ps1 -IncludeGenSmoke` 通过。

---

### BF-05 性能对照（S2，3 人天 + 环境，待办）

口径不变：MySQL 8 + Redis 单实例；Api 2C4G；预热 30s；`user/list`、`user` 新建、`getRouters`；并发 16/64；P95 ≤ 1.5× Java、错误率 0。Java 环境不可得时如实标“待环境”，不得用开发栈数据替代。

---

### BF-06 CI 流水线（S2，2 人天，待平台决策）

前端 `pnpm lint` + `pnpm typecheck` + `pnpm test:unit`；后端 `tools/gate.ps1`（已无 `-UseMafNuGet`）；`dotnet list package --vulnerable`；密钥扫描。`permission-diff`/`hutool-inventory` 缺 Java 源端时跳过。

**验收**：PR 3 分钟内出结果；故意分层违规能红。

---

### BF-08 调度中心运维收口（S2，已完成）

**最终实现**

- 新增 `POST /monitor/job/export`：复用 `monitor:job:list`，`IExcelExporter` + `JobInfoExportVo` 显式列映射（任务/分组/说明/触发方式/计划/下次触发/状态/重试/可管理）。
- 前端 `job-table.vue`：导出按钮、详情抽屉（基于列表行，不新增 getInfo）、常驻 Alert“任务由代码定义，新增/修改作业需发版”。
- `JobController` 抽 `BuildJobInfosAsync`，列表与导出共用同一投影，避免重复查询逻辑。
- **不补** getInfo：列表已返回完整行，详情抽屉可直接复用；**不补** run：与 trigger 同一语义，别名端点属于冗余。

**测试**：ContractTests 权限基线仅新增 `JobController.Export` 动作，无新增权限码；`JobInfoExportTests` 3 条覆盖仅手动/已暂停/运行中三种状态及计划、重试字段。

---

### BF-09 MAF 去本地源码（S2，已完成）

代码事实是 MAF 早已是 NuGet 1.25.0 无条件引用；本轮清理死配置与陈旧文档：

- 删除 `Directory.Build.props` 的 `MafRepoRoot`。
- 删除 `tools/gate.ps1` 的 `-UseMafNuGet` 参数与 `msbuildArgs`。
- 更新 `backend/AGENTS.md`、`docs/ai-maf-integration.md`、`docs/gates/m0-m4-gate-review.md`、`docs/dotnet10-migration-plan.md`、`docs/ga-blockers-remediation-plan.md`。
- `Microsoft.Agents.AI` / `.Workflows` 版本统一由 `Directory.Packages.props` 管理。

**验证**：干净还原即构建，不再依赖同级 `agent-framework` 仓库。

---

### BF-10 工作流设计器 UX（S2，12 人天，待办）

按 `docs/workflow-designer-ux-gap-and-optimization-plan.md` 的 P0/P1 执行；B-a 纯前端，B-b 涉及后端能力单独立项。验收仍以该文档 §0.5 六条指标为准。

---

### BF-11 前端质量与工具页（S3，5 人天，部分完成）

1. 模板残留：`views/演示使用自行删除/` 已移出仓库（完成）。
2. 组件测试：`@vue/test-utils` 已具备；补 5 个高危组件——`user-modal`、`role-auth-modal`、`job-table`（Manageable=false 禁用）、`NodeCardShell`、`flow-actions`。
3. 独立表单构建器：降为**可选**。`form-create-antd-designer-next` 已在依赖中，但工作流表单设计器已覆盖主要诉求；无真实业务诉求前不新建页面。

**验收**：新增组件测试 ≥10 条且全绿；不引入新依赖。

---

### BF-12 文档失真回填（S2，1 人天，已完成）

已完成：Gen 12 端点、Job 9 端点、端口 5000、前端测试规模、MAF 口径、WP-G 端点状态、M0–M5 勾选、Vben 重写偏差、`flow_event_wait` 上游说明、`permission-matrix.md` 全量重跑（.NET 239 个受保护动作 / 142 个权限码，Java-only 0，.NET-only 22）。

---

### BF-13 Demo 验收样本（S3，2 人天，待办）

在现有 4 个 Demo 控制器基础上补 `demo/encrypt`（请求解密 + 响应加密）与 `demo/excel`（导入导出 + 字典/枚举映射）。新增权限码必须同步种子与 `permission-matrix.md`；队列样本不补。

---

### BF-14 数据权限与越权回归（S2，已完成）

**已完成**

- `DataPermissionExtensionsTests` 新增纯 `DEPT_AND_CHILD` 正例（子树不含本人）。
- `SysUserCommandHandlerTests` 新增“非超管修改/删除不可见用户”用例，断言仓储写方法未被调用。
- `SysRoleCommandHandlerTests` 新增“非超管修改/删除不可见角色”用例，断言仓储写方法未被调用。
- 写命令全量核对：仅用户/角色/部门/岗位四类聚合存在数据权限列，所有管理侧写命令均先校验可见性；用户自助资料/改密为有意例外。公告/配置/字典/菜单/OSS/客户端/生成器/日志/会话在源端同样无 `@DataPermission`，不属于 IDOR 缺陷。明细与复跑命令登记在 `docs/permission-matrix.md` §6。

**不采纳**

- 不要求公告等全局资源补“数据权限 IDOR 用例”：这些实体没有部门列，源端也未挂数据权限。
- 不在仓储层给所有 `Update/Delete` 统一追加 `WHERE dept_id`：用户仓储的权限用户列是 `CreateBy`，且自助资料/改密走独立路径，统一 WHERE 会误伤。保持“命令层显式可见性校验 + 仓储按主键 CAS”的现有结构。

---

### BF-15 / BF-16（S3，按需 / 0 人天）

保持原方案：短信第二厂商、OAuth 平台、WebSocket、批量端点、后端 i18n 均以真实诉求触发；wontfix 清单（ES、延迟队列、MiniExcel、LiteFlow、formCustom 等）写入 `README.md` 能力边界。

---

## 3. 批次排期

| 批次 | 状态 | 内容 | 出口 |
|---|---|---|---|
| **R1（止血）** | **已完成** | BF-01 服务监控、BF-09 MAF 清理、BF-11 模板清理、BF-12 主要口径 | 监控页可用；无 MAF 死配置；文档口径一致 |
| **R2（验证闭环）** | 部分完成 | BF-04 已完成；BF-02 E2E、BF-06 CI 待决策 | 生成物入 gate；5 条 E2E 与 CI 待平台/依赖决策 |
| **R3（运维与性能）** | 部分完成 | BF-05 性能、BF-14 已完成、BF-08 已提前完成 | 双端性能表（待环境）；越权回归与写命令核对已完成 |
| **R4（体验）** | 待办 | BF-10 设计器、BF-11 组件测试、BF-13 Demo | 设计器指标达标；组件测试补齐 |
| **R5（GA）** | 待办 | 灰度、安全测试、回滚演练、Java 退役 | `gates/m6-ga-gate-review.md` |

BF-03 取消后，R1 不再存在会话决策关键路径。

---

## 4. 架构约束遵守清单

| 约束 | 本方案落点 | 检查手段 |
|---|---|---|
| 读实现落 Infrastructure/ReadModels | `ServerInfoQueryHandler` | ArchTests |
| 新增端点落 OpenAPI 分组 | `/monitor/server/info`、`/monitor/job/export` | `OpenApiGroupContractTests` |
| 权限码变更须同步基线/种子 | 监控复用 `monitor:admin:list`；调度导出复用 `monitor:job:list` | `PermissionCatalogTests` |
| 新增配置键须登记 manifest | 本方案未新增配置键 | `ConfigManifestArchitectureTests` |
| 业务代码禁 `DateTime.Now` | Handler 使用 `TimeProvider` | ArchTests |
| 前端请求统一走 `src/utils/http` | 导出走 `commonExport` | 人工评审 + lint |
| 禁止为对齐 Java 建重复能力 | 不补 getInfo/run；不写会话兼容层 | 代码评审 |

---

## 5. 门禁与验收矩阵

**2026-11-22 实测（本地）**

| 套件 | 结果 |
|---|---|
| `RuoYi.ArchTests` | 58 通过 |
| `RuoYi.ContractTests` | 58 通过 |
| `RuoYi.UnitTests` | 754 通过 |
| `RuoYi.Modules.Demo.Tests` | 22 通过 |
| `RuoYi.Modules.Workflow.Tests` | 331 通过 |
| 离线 `RuoYi.IntegrationTests` 子集 | 196 通过 |
| 前端 `pnpm typecheck` | 通过 |
| 前端 `pnpm lint`（仅本次改动文件） | 通过；全仓仍有既有 lint 债 |
| 前端 `pnpm test:unit` | 53 文件 / 368 用例通过 |

**门禁命令**

- 后端：`./tools/gate.ps1`（不再需要 MAF 开关）
- 前端：`pnpm lint` / `pnpm typecheck` / `pnpm test:unit`（E2E 落地后加 `pnpm test:e2e`）
- 契约：`dotnet test tests/RuoYi.ContractTests`；基线变更用 `RUOYI_CONTRACT_UPDATE=1` 后人工审 diff
- 性能：`tools/LoadSmoke` 双端同参数；生成物：`tools/GenCompileSmoke`（BF-04 落地后）

---

## 6. 风险登记

| # | 风险 | 影响 | 应对 |
|---|---|---|---|
| R1 | 性能对照缺 Java 可压测环境 | BF-05 无法收口 | 提前申请双跑环境；不可得时标“待环境” |
| R2 | E2E flaky（SSE/下载） | 门禁不可信 | 首批不含 SSE；下载用例固定 Content-Type；失败 trace 归档 |
| R3 | 监控页范围蔓延成 APM | 工期膨胀 | 只读指标 + 依赖健康；不接链路追踪 UI |
| R4 | 设计器 UX 依赖后端能力 | R4 延期 | B-a 纯前端先行；B-b 单独立项 |
| R5 | CI 平台未定 | BF-06 空转 | 3 个工作日内决策，否则降级为“本地 gate + 明示豁免” |
| R6 | 全仓既有 lint 债 | 无法直接以 `pnpm lint` 作为 CI 门禁 | 先以“改动文件 lint 通过”为过渡，单独批次清理存量 |

---

## 7. 待决策事项

1. **CI 平台**：GitHub Actions / GitLab CI / 暂不自建。
2. **性能环境**：能否提供 Java + .NET 双跑压测环境。
3. **E2E 范围**：首批 5 条是否足够作为 R2 出口（工作流/SSE 是否必须进首批）。

已决策：不做跨栈会话兼容；服务监控走原生页；MAF 固定 NuGet。

---

## 8. 交付物与文档同步清单

**已完成**：`ServerInfoDtos.cs`、`GetServerInfoQuery`、`ServerInfoQueryHandler`、`ServerController`、`views/monitor/server/index.vue`、`JobInfoExportVo`、`/monitor/job/export`、`job-detail-drawer.vue`、`job-table.vue` 运维提示与导出、MAF 死配置清理、数据权限回归用例、权限矩阵重跑与写命令核对、M0–M5 勾选与文档口径回填、`tools/GenCompileSmoke` 与模板编译修正。

**待交付**：`e2e/` + `playwright.config.ts`（BF-02）；CI 配置（BF-06）；`gates/m6-performance-baseline.md`（BF-05）；组件测试（BF-11）；Demo encrypt/excel（BF-13）。

**收尾强制**：每批结束同步 `backend/AGENTS.md`，并在 `docs/gates/` 留当日门禁实数。
