# 在线用户监控 Bug 修复与功能完善方案（PRD-ONLINE-01）

| 项 | 内容 |
|---|---|
| 文档版本 | v1.1（三角色评审已纳入，见 §8） |
| 状态 | 已评审；M1/M2 已实施，M3（可选）待产品确认后单独立项 |
| 适用代码 | `frontend/admin/src/views/monitor/online/`、`frontend/admin/src/views/_core/profile/components/online-device.vue`、`frontend/admin/src/api/monitor/online/`；后端按需涉及 `backend/framework/MudAdmin.Application/Monitor/`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/Monitor/`、`backend/framework/MudAdmin.Identity/Session/`、`backend/hosts/MudAdmin.Api/Controllers/Monitor/` 与相关测试 |
| 前置依据 | 本次「在线用户监控」代码审查结论（本方案 §0）；`docs/需求说明-01-系统基础设施.md` FR-5.12；`backend/AGENTS.md` 分层 / CQRS / 会话与事件约束；根 `AGENTS.md` §4 / §5 硬约束 |
| 约束前提 | 项目未发布；允许一次性调整前端交互与契约模型，但不引入兼容层；后端判定口径变更必须经产品确认 |
| 交付边界 | 以“监控页展示时效与交互正确性”为主；M1 不改后端判定语义、不改 OpenAPI 路径与权限码；M3 若实施“最后活跃时间 / 设备级强退”才触及契约基线与配置清单 |

---

## 0. 审查结论与方案总览

### 0.1 现象与根因链

用户反馈「已离线的用户不会及时移除，一直显示在线」。审查确认这不是单点 bug，而是三层原因叠加：

1. **判定语义层**：在线列表以 Redis 会话快照存在性为唯一事实源（`OnlineUserReader.LoadAsync` SCAN `Authorization:login:token:*` 后逐键 `LoadSessionAsync`），没有心跳 / 最后活跃时间。会话 TTL 默认 30 分钟（`ClientPolicy.ActiveTimeout = 1800s`），绝对过期默认 8 小时（`Timeout = 28800s`）。因此「关掉浏览器但会话未过期」在该口径下就是在线，最长可见 30 分钟。此为源端 RuoYi 同款语义，**不算缺陷，但需要在 UI 上显式说明**。
2. **展示时效层（核心缺陷）**：`views/monitor/online/index.vue` 只有 vxe 全局 `autoLoad` 的首屏一次查询，无定时刷新、无 `onActivated` 刷新、无 SSE 订阅（`gridEvents` 为空对象）。admin 端未接入 `@mud/core` 的 SSE 通道，页面也没有任何推送入口。
3. **缓存放大层**：业务页默认被 shell 的 `<KeepAlive>` 缓存，切走再切回不会重新挂载、不会重新查询，陈旧快照被长期保留。

**结论**：被强退、改密停用、refresh 轮换旧会话、自然过期这四类“离线”事件发生后，已打开的监控页会持续显示旧行，直到人工点击搜索 / 分页 / 表格右上角刷新或重新进入页面。M1 的修复目标就是消除这条“只写不刷”的链路。

### 0.2 缺陷 / 增强清单（与审查结论映射）

| 编号 | 问题 | 等级 | 本质 | 归属工作包 |
|---|---|---|---|---|
| R1 | 页面无自动刷新，离线用户长期残留（含 keepAlive 切回不刷新） | 严重 | 展示层缺少时效机制，与监控场景预期不符 | WP-F1 |
| R2 | 行级「强制下线」按钮实为**账号级**全撤，确认文案未告知影响面 | 严重 | UI 粒度与后端语义错位，误操作影响面被低估 | WP-F2 |
| R3 | 强退后当前页可能空白并停留在原页码 | 中 | 假分页 + 局部刷新缺少页码回退 | WP-F2 |
| R4 | 前端契约模型缺 `deviceId` / `isCurrent` / `clientKey`，个人中心无法标识“当前设备”，`check:api-drift` 不校验响应体所以长期漏配 | 中 | 契约漂移无门禁 | WP-F3 |
| R5 | 查询失败无重试与“最后刷新时间”提示，用户难以判断数据新鲜度 | 中 | 可观测性 / 交互反馈 | WP-F2 |
| R6 | 搜索仅一个关键词框，只能匹配账号 / IP / 登录地，不能按平台 / 浏览器筛选 | 低 | 功能完整性 | WP-F4（可选） |
| R7 | 「最后活跃时间」缺失，无法区分“真人在操作”与“会话未过期的挂机” | 中（需产品定口径） | 判定语义增强 | WP-B2（可选） |
| R8 | 管理端无“按设备下线”能力，只能整账号踢 | 中（源端兼容项） | 功能完整性 | WP-B1（可选） |
| R9 | 前端该页面零单测（后端覆盖良好），回归靠人工 | 中 | 质量门禁缺口 | WP-T |

### 0.3 目标形态（三档，实施时按里程碑取用）

- **M1 最小修复（必做）**：页面具备 30s 自动刷新 + 切回即刷新 + 暂停恢复；强退交互与影响面明示；空白页回退；补前端单测；补契约模型基础字段（不含新端点、不含判定语义变更）。
- **M2 体验完善**：个人中心“当前设备”标识与本机强退防护前置；搜索增强；刷新时间提示。
- **M3 语义增强（可选，需产品确认）**：后端“最后活跃时间 + 离线阈值”过滤；管理端设备级强退端点。二者都会改变对外契约或判定口径，须单独立项评审。

### 0.4 可复用的既有架构能力（方案立足点）

| 能力 | 位置 | 本方案用法 |
|---|---|---|
| 监控页轮询范式（30s、失败保留快照、卸载清理） | `views/monitor/scheduler/components/instance-table.vue` | WP-F1 直接照搬模式并补 keepAlive 生命周期 |
| 页内查询编排 `useTableQuery` / `resolveQueryFormValues` | `packages/ui/src/ui/grid/use-table-query.ts` | 强退后 `reload()` 回第一页，避免空白页 |
| 假分页代理模式（后端全量 + 前端 slice） | 本页 `proxyConfig.ajax.query` | 保持现状，补充页码回退 |
| shell 页面缓存生命周期 | `packages/shell/src/layouts/basic/content/content.vue`（`<KeepAlive :include="cachedViews">`） | 用 `onActivated / onDeactivated` 联动刷新与暂停 |
| 操作日志静默查询策略 | `hosts/MudAdmin.Api/Middleware/OperLogMiddleware.cs`（`Logs:OperLog:RecordQueries` 默认 false） | 轮询不产生审计流水，无需改后端审计行为 |
| 会话快照与撤销链 | `MudAdmin.Identity/Session/TokenService.cs`、`UserSessionManager.cs` | M3 最后活跃时间复用 `LoginUser` 快照与剩余 TTL 回写，不新建会话体系 |
| 设备级撤销 + SSE 联动 | `UserSessionManager.RevokeByDeviceAsync` | WP-B1 直接复用，不自建撤销逻辑 |
| 权限码 / 契约基线流程 | `backend/tests/MudAdmin.ContractTests/Baselines/*`、`frontend/packages/foundation` 权限码生成 | 仅在新增端点 / 字段时触发基线更新与重新生成 |

---

## 1. 关键架构决策（ADR）

### AD-1 自动刷新：页内轮询 + 生命周期联动，不引入 admin SSE

**决策**：在 `views/monitor/online/index.vue` 内实现 30 秒轮询，复用调度实例页已验证的模式；同时监听 keepAlive 的 `onActivated / onDeactivated`，切走暂停、切回立即刷新一次并恢复计时。**不在 admin 端引入 SSE**。

**理由**：

- admin 端当前没有 SSE 连接（`EventSource` 仅存在于 `@mud/core`，供 biz/app 使用），为单个监控页引入长连接、断线重连与多标签同步，成本远高于收益；管理员打开页面时才需要看到最新状态，轮询足够。
- 项目已有 30s 轮询先例与对应测试（`instance-table.test.ts` 覆盖“首屏失败仍启动计时器、失败保留快照”），照抄可降低实施与评审成本。
- 在线列表查询是 GET，`RecordQueries=false` 使轮询不写操作日志；后端负载为每次一次 SCAN + 并发会话读取，规模在会话数千级以内可接受（见 §6 风险）。

**实现要点（示意）**：

```ts
const REFRESH_INTERVAL_MS = 30_000;
let refreshTimer: ReturnType<typeof setInterval> | undefined;

function stopAutoRefresh() { /* clearInterval + 置空 */ }
function startAutoRefresh() {
  stopAutoRefresh();
  refreshTimer = setInterval(() => { void refresh(); }, REFRESH_INTERVAL_MS);
}
async function refresh() {
  try {
    await query();          // 当前页刷新，合并搜索表单值
    lastRefreshedAt.value = Date.now();
  } catch {
    // 轮询失败保留上一次快照；错误提示由 runtime.http 统一给出
  }
}

onMounted(startAutoRefresh);
onActivated(() => { void refresh(); startAutoRefresh(); });
onDeactivated(stopAutoRefresh);
onUnmounted(stopAutoRefresh);
```

**约束**：间隔常量集中在本页（与 scheduler 一致），不新增配置键；`document.visibilityState` 暂停为可选项，若实施需同步补测试，默认不做。

> 评审补充（§8.3）：`views/monitor/server/index.vue` 已有更完整的同场景范式（`@vueuse/core` 的 `useIntervalFn` + `useDocumentVisibility` + 「最后刷新 / 刷新间隔」双提示）。本页为保持与 AD-1 指定的 scheduler 模式一致、便于 fake timers 断言，仍用手写 `setInterval`；「最后更新」提示文案与放置位置对齐 server 页先例（i18n key `pages.monitor.online.lastRefresh`）。

### AD-2 在线判定口径：M1 保持“会话存活”，真在线语义列为 M3 可选

**决策**：M1 不改后端判定语义。是否引入「最后活跃时间 + 离线阈值」由产品确认后在 M3 实施。

**理由**：「会话未过期即在线」是源端口径，且已能保证被强退 / 改密 / 停用的用户在后端即时消失；配合 M1 的 30s 刷新，页面残留窗口从“永久”收敛到“≤30s + 会话 TTL”。真正的“挂机型离线”识别需要心跳，会引入认证路径写放大与新配置键，属于产品语义变更，不应混在 bug 修复里默认开启。

**M3 预设形态（供产品决策）**：`LoginUser` 增加 `LastActiveTime`（Unix ms），认证链路按 ≥60s 节流把活跃时间写回会话快照（写回时使用剩余 TTL，**不得延长会话有效期**）；列表读取时按 `Monitor:OnlineIdleThresholdSeconds`（默认 300，0 = 禁用）过滤并展示「最后活跃」。详见 WP-B2。

### AD-3 强退语义：M1 只明示影响面，设备级强退列为可选

**决策**：M1 保留后端“强退 = 撤销该账号全部会话”的既有语义（`ForceLogoutCommandHandler` → `RevokeByUserAsync`），前端把按钮文案与确认弹窗改为明确的账号级表述，并在强退后回第一页刷新。是否新增管理端「按设备下线」端点（WP-B1）另行评估。

**理由**：账号级强退能保证“刷新后以多行出现的残留”被清干净（后端注释已论证）；拆成设备级需要新增端点、权限口径与基线更新，且与源端“强退”心智不同，适合独立立项。M1 先用文案与交互把误操作风险降下来。

### AD-4 假分页下的一致性：刷新后当前页失效则回退

**决策**：刷新 / 强退后，若当前页码已超出总页数，回退到最后一页或第一页，不允许出现空白页停在原页码。

**实现要点**：`proxyConfig.ajax.query` 返回前计算 `totalPages = Math.max(1, Math.ceil(resp.total / pageSize))`；当 `currentPage > totalPages` 时，优先尝试修正 `page.currentPage = totalPages` 后再切片（该行为需在实施时用 vxe 实际版本验证）；若修正不生效，则在 `ajax.query` 返回后由页面调用 `commitProxy('reload')` 回到第一页。强退场景直接改用 `reload()`（`useTableQuery` 已封装“回第一页 + 合并表单值”）。

### AD-5 契约模型补全：前端类型与后端 VO 对齐，`isCurrent` 前置消费

**决策**：`api/monitor/online/model.d.ts` 补齐 `deviceId` / `isCurrent` / `clientKey`，并在个人中心「在线设备」列表中消费 `isCurrent`：当前设备行禁用强退并给出 tooltip（后端 `RemoveSelfOnlineCommandHandler` 本就拒绝撤销当前设备，前端提前拦截可减少一次必然失败的请求与报错）。

**理由**：这三个字段后端早已返回，且是「当前设备」判定的唯一口径（`OnlineDeviceSignature.IsCurrent`）；前端不声明导致类型缺失、无法做前置防护，也让契约漂移无人发现。`check:api-drift` 只校验路径与方法、不校验响应体，因此本次靠人工对齐，并在文档登记为后续门禁增强建议。

### AD-6 测试策略：页内行为测试 + 纯函数分支测试，照 scheduler 范式

**决策**：新增 `views/monitor/online/__tests__/index.test.ts`（mock `@/api/monitor/online`，fake timers 驱动轮询与生命周期）与 `__tests__/data.test.ts`（`loginTimeCell` 三分支）。后端 M1 无行为变更，不新增用例；M3 若实施再配套。

---

## 2. 工作包

### WP-F1 自动刷新与生命周期联动（P0，M1）

- **落点**：`frontend/admin/src/views/monitor/online/index.vue`
- **内容**：
  1. 按 AD-1 引入 30s 轮询：`onMounted` 启动、`onUnmounted` 清理、`onDeactivated` 暂停、`onActivated` 立即刷新并恢复；
  2. 轮询失败保留旧快照、不中断计时器（错误提示由 `runtime.http` 统一 message）；
  3. 搜索 / 重置时不重复启动计时器（防多个 timer 叠加）；
  4. 页面上追加“最后更新：HH:mm:ss”轻提示（`lastRefreshedAt`，R5 的最低成本解）。
- **验收点**：打开页面 30s 内自动重新请求；切到其他菜单再切回立即刷新；长时间挂后台后回来数据为最新；单次网络失败不清空表格。
- **测试**：fake timers 下断言首次自动加载外的轮询调用次数；`onDeactivated` 后推进计时器不产生请求；`onActivated` 触发一次立即请求；请求 reject 时表格数据保留、timer 仍在。

### WP-F2 强退交互与刷新一致性（P0，M1）

- **落点**：`index.vue`（操作列模板、`handleForceOffline`、i18n 词条）
- **内容**：
  1. 按钮文案改为账号级语义（如「强制下线该账号」），确认弹窗明确“该账号在所有设备上的会话将全部下线”；
  2. 强退成功后改用 `reload()` 回第一页刷新（AD-3 / AD-4）；
  3. 账号级提示保留用户昵称 / 账号，避免同名账号误伤无从辨别（展示 `userName + deptName`）；
  4. 如实施 R5 的“最后刷新时间”，与 WP-F1 合并落地。
- **验收点**：确认文案包含影响范围；强退同账号多设备后列表整体消失且回到第一页；当前页被清空时不停留在空白页。
- **i18n**：`zh-CN` / `en-US` 双向更新（`pages.monitor.online.forceLogout` / `forceLogoutConfirm`），由 `pnpm check:i18n` 守护。

### WP-F3 契约模型与「当前设备」（P1，M2）

- **落点**：`frontend/admin/src/api/monitor/online/model.d.ts`、`views/_core/profile/components/online-device.vue`，视情况联动 `views/monitor/online/data.tsx`
- **内容**：
  1. `OnlineUser` 补 `deviceId: string | null`、`isCurrent: boolean`、`clientKey: string | null`；
  2. 个人中心列表增加「当前设备」标识（Tag 或列），当前设备行的强退按钮禁用并提示“不能撤销当前设备”；
  3. 监控页可选增加「当前会话」列（管理员自己的设备），便于排查“为什么强退某行却把自己踢了”。
- **注意**：`online-device.vue` 复用 `monitor/online/data.tsx` 的 `columns`，若在该文件加列需同步确认个人中心的列过滤（其已过滤 `deptName/userName`），避免误展示。
- **测试**：个人中心组件测试断言 `isCurrent` 行按钮禁用；类型检查通过。

### WP-F4 搜索增强（P2，可选）

- **落点**：`online-search.vue`（fields 定义）、后端 keyword 内存过滤范围
- **内容**：后端 `GetSysOnlineUserPageHandler` 的 keyword 匹配扩展 `browser` / `os` / `deviceType`（纯内存过滤，无 SQL / 契约变化）；前端 `fields` 增加一个「平台」select（选项来自 `deviceType` 实际取值，若需要字典化须走 `DictEnum` 登记流程，否则仅作低频筛选可登记到 dict-hardcode-allowlist）。
- **取舍**：若字典化成本高，M2 可只做后端 keyword 扩展 + 前端关键词 placeholder 说明匹配范围，不新增控件。

### WP-B1 管理端设备级强退（P2，可选，M3）

- **落点**：`hosts/MudAdmin.Api/Controllers/Monitor/SysUserOnlineController.cs`、`Application/Monitor/SysOnlineCommands.cs`、权限与契约基线
- **内容**：
  1. 新增 `DELETE /monitor/online/device/{tokenId}`：按 `tokenId` 定位会话，复用 `UserSessionManager.RevokeByDeviceAsync(userId, deviceId, RefreshTokenExpireSeconds)` 完成设备级撤销与 SSE 广播；
  2. 权限复用 `monitor:online:forceLogout`（审计标题区分“强退设备”），避免新增权限码引发的基线 / 生成链路改动；若安全评审要求独立权限，再走 `permissions.baseline.json` 更新 + `pnpm gen:permissions` 流程；
  3. OpenAPI 基线新增路径需 `contract-gate.ps1 -UpdateBaseline` 并人工审查 diff。
- **前端**：操作列拆分为「下线该设备」/「强制下线账号」两个动作，或对同账号多行做合并入口，避免同账号多行重复账号级按钮。
- **验收**：设备级强退只影响目标设备；账号级仍全撤；审计记录 target 正确。

### WP-B2 最后活跃时间与离线阈值（P2，可选，M3，需产品确认）

- **落点**：`Api.Contracts/Models/LoginUser.cs`、`Identity/Session/TokenService.cs`、`Identity/Authentication` 或 `IRequestUserResolver` 实现、`Persistence.FreeSql/ReadModels/Monitor/OnlineUserQueryHandlers.cs`、`config.manifest.json`、`appsettings.Shared.json`、OpenAPI / 权限基线
- **内容**：
  1. `LoginUser` 增 `LastActiveTime`（Unix ms），登录签发时写入；
  2. 认证成功路径按 ≥60s 节流回写：比较会话内 `LastActiveTime`，超过阈值才 `SaveSessionAsync(token, snapshot, 剩余 TTL)`——**TTL 取绝对过期剩余值，严禁写完整 TTL 导致会话被续命**；
  3. 新增配置键 `Monitor:OnlineIdleThresholdSeconds`（默认 300，0 = 关闭过滤），同步 `backend/config.manifest.json`（level=`decision`，消费方=在线列表读模型）；
  4. 列表读取时按 `now - LastActiveTime <= threshold` 过滤，VO 增加 `lastActiveTime`，UI 增「最后活跃」列与 tooltip 说明口径（“最近 N 分钟内有请求”）；
  5. 契约基线响应 schema 变更需更新 baseline；`docs/需求说明-01` FR-5.12 增补判定口径。
- **风险**：认证路径写放大（每用户 ≤1 次/分钟）、轮询请求会把管理员自己标活跃、SSE 长连接是否算活跃需一并定义。
- **决策门槛**：默认 **不实施**；若产品要求“真在线”，先确认口径（活跃信号定义、阈值、是否隐藏超阈值会话）再进入开发。

### WP-T 测试补强（贯穿，M1 必做部分）

- **落点**：`frontend/admin/src/views/monitor/online/__tests__/index.test.ts`、`__tests__/data.test.ts`
- **内容**：
  1. 页面：首屏加载调用 `onlineList`；关键词查询合并表单值；强退调用 `forceLogout` 后 `reload`；轮询启停与失败保留；`onActivated` 刷新；
  2. keepAlive 生命周期（评审补充，§8.4）：以 `<KeepAlive>` 包裹页面触发 `onDeactivated` 后推进计时器不产生请求、`onActivated` 立即刷新并重启计时；首次挂载时 `onMounted + onActivated` 连续触发不产生重复请求；
  3. 数据：`loginTimeCell` 数字字符串 / ISO 字符串 / 空值三分支；
  4. （M2）个人中心 `isCurrent` 行禁用强退。
- **参照**：`views/monitor/scheduler/components/__tests__/instance-table.test.ts` 的 fake timers + `flushPromises` 写法；keepAlive 用例用 `h(KeepAlive, ...)` 包裹（不依赖模板编译器），复用 `@mud/ui/grid` 真实 `useTableQuery` / `resolveQueryFormValues`（mock 仅替换 `withDefaultVxeGridOptions` 透传）。

> 评审备注（§8.4）：scheduler 的 `instance-table.test.ts` 走的是「Tab 销毁即停表」路径，**没有** `onActivated/onDeactivated` 断言，不能直接照抄覆盖 keepAlive 场景；本节第 2 条为本次新增要求。

### WP-D 文档与门禁同步（M1 收口）

- `docs/需求说明-01-系统基础设施.md` FR-5.12：补一句在线列表的展示时效与「会话存活即在线」口径（M3 实施后追加活跃时间口径）。
- `frontend/AGENTS.md`：如将“实时监控类页面必须声明自动刷新策略与暂停恢复”沉淀为约定，补充到工程约定章节（人工检查项），并在根 `AGENTS.md` §5 同步一句话。
- 无需修改 `backend/AGENTS.md`（M1 无后端改动）。

---

## 3. 实施计划与门禁

### 3.1 里程碑

| 阶段 | 优先级 | 范围 | 完成定义（DoD） |
|---|---|---|---|
| M1 修复与止血 | P0 | WP-F1、WP-F2、WP-T（页面/数据）、WP-D（需求口径） | 页面 30s 自动刷新与切回刷新生效；强退文案与回退正确；`pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；后端 `./tools/gate.ps1` 全绿（回归） |
| M2 体验完善 | P1 | WP-F3、WP-F4（可选）、WP-T（组件） | 个人中心可识别当前设备并前置拦截；`isCurrent` 契约字段对齐；前端门禁全绿 |
| M3 语义增强（可选） | P2 | WP-B1、WP-B2（均需产品确认） | 契约基线更新并人工审查；配置清单同步；新增测试覆盖；`gate.ps1 -Coverage` 与 `pnpm gate` 全绿 |

### 3.2 关键命令门禁

- 前端：`cd frontend && pnpm lint && pnpm typecheck && pnpm test:unit`；涉及构建产物 / 依赖边界时追加 `pnpm gate`。
- 后端（M1 回归即可，M3 全量）：`cd backend && ./tools/gate.ps1`；M3 追加 `./tools/gate.ps1 -Coverage` 与 `./tools/contract-gate.ps1`（基线变更后先 `-UpdateBaseline` 再人工审 diff）。
- 组件预算：`index.vue` 加轮询后仍需满足 `component-budgets.json`（SFC ≤600 行 / `<script setup>` ≤250 行），当前 153 行有充足余量。

---

## 4. 测试与验收策略

### 4.1 自动化测试矩阵

| 测试 | 类型 / 位置 | 断言要点 |
|---|---|---|
| 在线页加载与查询 | `views/monitor/online/__tests__/index.test.ts`（新） | 挂载后调用 `onlineList` 且参数合并关键词；`total` 写入在线会话数；slice 后当前页行数正确 |
| 自动刷新行为 | 同上（fake timers） | 30s 触发一次额外查询；轮询失败保留快照且计时器不停；`onDeactivated` 后不再发请求；`onActivated` 立即刷新并重启计时；`onUnmounted` 清理 timer；首挂 `onMounted + onActivated` 连续触发去重（无重复请求） |
| 强退交互 | 同上 | confirm 后调用 `forceLogout(row.tokenId)` 并回第一页刷新；请求失败时错误提示由请求层处理、不吞异常 |
| 时间格式化 | `__tests__/data.test.ts`（新） | `"1795325906138"` → 正确日期；ISO 字符串 → 正确日期；空值 → 空串 |
| 当前设备防护（M2） | `online-device.vue` 组件测试 | `isCurrent` 行强退按钮禁用；非当前设备行可操作 |
| 后端回归（M1） | 既有 `OnlineUserReaderTests` / `MonitorQueryHandlerTests` / `PushSseTests` | 保持全绿；M1 不改后端行为，用于证明无回归 |
| 最后活跃时间（M3，可选） | UnitTests / IntegrationTests | 节流写回不延长 TTL；超阈值会话被过滤；`threshold=0` 关闭过滤；配置校验 |

### 4.2 人工验收（M1）

1. 打开在线用户列表，保持页面 30s 以上：另一浏览器登录 / 登出 / 被强退，页面无需任何操作即可在下一个周期反映。
2. 从其他菜单切走再切回：切回瞬间数据立即刷新，且不出现重复请求风暴。
3. 强退某账号：确认文案明示“全部设备下线”；确认后该账号所有行消失，页面回到第一页且无空白页。
4. 断网 / 后端重启后恢复：轮询失败不清空表格，恢复后自动追上最新数据。
5. 权限：无 `monitor:online:list` 看不到菜单；无 `monitor:online:forceLogout` 不显示强退入口（沿用既有权限指令）。

---

## 5. 文件级变更清单

| 文件 | 变更 | 阶段 |
|---|---|---|
| `frontend/admin/src/views/monitor/online/index.vue` | 增 30s 轮询 + keepAlive 生命周期联动 + 刷新时间提示；强退后 `reload()`；操作列文案调整 | M1 |
| `frontend/admin/src/views/monitor/online/online-search.vue` | 视 WP-F4 决定是否扩展字段；默认仅确认关键词占位文案 | M1 / M2 |
| `frontend/admin/src/views/monitor/online/data.tsx` | 视 WP-F3 决定是否增「当前会话 / 最后活跃」列；不动既有列 | M2 / M3 |
| `frontend/admin/src/views/monitor/online/__tests__/index.test.ts` | 新增页面行为测试 | M1 |
| `frontend/admin/src/views/monitor/online/__tests__/data.test.ts` | 新增 `loginTimeCell` 分支测试 | M1 |
| `frontend/admin/src/api/monitor/online/model.d.ts` | 补 `deviceId` / `isCurrent` / `clientKey` | M2 |
| `frontend/admin/src/views/_core/profile/components/online-device.vue` | 消费 `isCurrent`：标识当前设备 + 禁用本机强退 | M2 |
| `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/monitor/online.json` | 强退文案与新增提示词条（双向同步） | M1 |
| `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/core.json` | 个人中心“当前设备”相关文案（现有 `onlineDevice.*` 词条所在文件） | M2 |
| `backend/framework/MudAdmin.Application/Monitor/SysOnlineCommands.cs` | 视 WP-B1 增加设备级命令（可选） | M3 |
| `backend/hosts/MudAdmin.Api/Controllers/Monitor/SysUserOnlineController.cs` | 视 WP-B1 增加设备级端点（可选） | M3 |
| `backend/framework/MudAdmin.Api.Contracts/Models/LoginUser.cs`、`Dtos/Monitor/MonitorDtos.cs` | 视 WP-B2 增 `LastActiveTime` / `lastActiveTime`（可选） | M3 |
| `backend/framework/MudAdmin.Identity/**` | 视 WP-B2 增节流回写（可选） | M3 |
| `backend/config.manifest.json`、`backend/appsettings.Shared.json` | 视 WP-B2 增 `Monitor:OnlineIdleThresholdSeconds`（可选） | M3 |
| `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` | 仅在 M3 新增端点 / 响应字段后更新并人工审查 | M3 |
| `docs/需求说明-01-系统基础设施.md`、`frontend/AGENTS.md`、根 `AGENTS.md` | 判定口径与实时页刷新约定同步 | M1 收口 |

---

## 6. 风险与回滚

| 风险 | 影响 | 应对 |
|---|---|---|
| 轮询带来的后端读放大（SCAN + N 个会话键并发读） | 会话规模大时 Redis 与 Api QPS 上升 | 30s 间隔与 scheduler 先例一致；上线后观察 `MonitorScanMaxKeys` 截断与 SCAN 耗时；必要时降频或加服务端短缓存（M3 评估） |
| keepAlive 下 `onActivated` 与首次 `onMounted` 时序叠加导致重复请求 | 短时双请求 | 实现时以 `started` 标志去重；测试覆盖挂载 + 激活连续触发场景 |
| vxe `page.currentPage` 在 `ajax.query` 内可被代理采纳的行为不确定 | 空白页回退失效 | 实施首日用真实表格验证；兜底方案为返回后 `commitProxy('reload')`；两者都写入测试 |
| 强退文案改动影响用户既有认知 | 一线误操作投诉 | 文案只扩大说明、不改变行为；保留账号名 + 部门信息帮助辨别 |
| M3 活跃时间写回延长会话 | 安全与合规风险（僵尸会话永久在线） | 强制使用绝对过期剩余 TTL；单测断言写回前后 `AbsoluteExpireTime` 不变；禁止在认证路径写完整 TTL |
| M3 新增端点引发契约基线漂移 | 前端 api-drift 变红 | 先改后端 + 更新 baseline，再跑 `pnpm check:api-drift`；权限码如有新增走生成流程 |
| 个人中心与监控页共享 `columns` 的耦合 | 一端改列影响另一端 | 新增列时同步跑两端测试；必要时把个人中心过滤名单显式化 |

**回滚策略**：M1 全部集中在前端单目录 + i18n，回滚即还原该目录与词条，无数据迁移；M3 若需回滚，配置键置 0 即可关闭活跃过滤，契约字段为新增可选字段，向后兼容。

---

## 7. 附录：审查问题 → 方案映射

| 审查编号 | 一句话结论 | 方案落点 |
|---|---|---|
| R1 无自动刷新 | 展示层缺少时效机制，反馈现象的直接原因 | WP-F1（M1） |
| R2 强退粒度错位 | 账号级语义未在 UI 明示 | WP-F2（M1） |
| R3 空白页 | 假分页刷新缺页码回退 | WP-F2 + AD-4（M1） |
| R4 契约模型缺字段 | 补 `deviceId/isCurrent/clientKey` | WP-F3（M2） |
| R5 新鲜度不可知 | 增“最后更新”提示 + 失败保留快照 | WP-F1/F2（M1） |
| R6 搜索弱 | keyword 扩展匹配范围 | WP-F4（可选） |
| R7 真在线语义缺失 | 最后活跃时间列为可选增强 | WP-B2（M3，需产品确认） |
| R8 设备级强退缺失 | 复用 `RevokeByDeviceAsync` 新增端点 | WP-B1（M3，可选） |
| R9 前端零测试 | 页内行为 + 纯函数分支测试 | WP-T（M1 必做） |

> 后端现有测试（会话读取并发上限、SCAN 截断、null 会话跳过、聚合与 `isCurrent` 判定、账号级强退、自撤保护、SSE 联动）覆盖充分，本方案不重复投入；M1 仅需保证前端门禁与后端 Fast 门禁全绿作为回归证据。

---

## 8. 评审结论（三角色验证，2026-12-26）

> 验证方式：逐条对照仓库当前代码（后端 `Application/Monitor`、`Persistence.FreeSql/ReadModels/Monitor`、`Identity/Session`、`Api/Controllers/Monitor`；前端 `views/monitor/online/`、`views/_core/profile/components/online-device.vue`、`api/monitor/online/`、shell `content.vue`、门禁脚本）核对，而非仅凭方案自述。

### 8.1 产品经理视角

**问题是否存在：全部属实，且根因链完整。**

- R1 属实：`index.vue` 仅依赖 vxe `autoLoad` 首屏查询，`gridEvents` 为空对象；admin 端全局无 SSE（`EventSource` / `push-sync` 在 admin 源码零命中）；shell `content.vue` 以 `<KeepAlive :include="cachedViews">` 缓存业务页，切回不重新挂载。三层原因（判定语义 / 展示时效 / 缓存放大）均得到代码证实。
- R2 属实：`ForceLogoutCommandHandler` → `RevokeByUserAsync` 是账号级全撤；前端确认文案仅「确认强制下线[{userName}]？」，未告知影响面。
- R3 属实：`handleForceOffline` 用 `query()`（保持当前页），假分页 `slice` 后当前页可能为空且停留原页码。
- R4 属实：`model.d.ts` 缺 `deviceId/isCurrent/clientKey`；`check-api-drift.mjs` 只提取 method+path 与基线比对，不校验响应体（已读脚本全文）。
- R5 属实：无刷新时间提示；同场景先例 `monitor/server.json` 已有 `lastRefresh` + `refreshInterval`。
- R6 属实：`OnlineSearchForm` 未声明 `fields`，但 `SearchForm` 的 `keyword` prop 默认为 `{}`（自动渲染「关键词」输入框，字段名 `keyword`），后端 keyword 仅匹配 username/ipaddr/loginLocation——与方案描述一致，不是“有框不能搜”，而是匹配面窄。
- R7 / R8 / R9 与代码现状一致（`LoginUser` 无活跃时间字段；`SysUserOnlineController` 无设备级端点；`views/monitor/online/__tests__` 目录不存在）。

**方案是否可行、必要、最优：可行且必要，分档合理。**

- 判定口径数据源核实：`OnlineUserReader.LoadAsync` SCAN 键前缀 = `TokenConstants.LoginTokenPrefix` = `Authorization:login:token:`（`SharedKernel/Constants`），与方案一致；TTL 口径核实为客户端策略（admin 种子默认 `ActiveTimeout=1800s` / `Timeout=28800s`，见 `InstallSeedDomainScopeTests`），方案“最长可见 30 分钟”的表述准确。
- 不引入 SSE 是最优取舍：admin 端为零 SSE 基建，轮询 30s 与 server / scheduler 两个既有监控页一致，且 GET 查询经 `OperLogMiddleware`（`RecordQueries=false`）不进审计流水。
- M1 只修展示层、不动判定语义，避免了把“会话存活即在线”（源端口径、已有完整后端测试）与 bug 修复混在一起，必要性论证充分；M3 设产品确认门槛正确。
- 业务链条完整：四类离线事件（强退 / 改密停用 / refresh 轮换 / 自然过期）均导致 Redis 会话快照消失，M1 的刷新机制能全部收敛到「≤30s + 会话 TTL”，无遗漏分支。

**结论：方案通过产品评审，按 M1 → M2 实施；M3 待产品对“真在线”口径确认后再立项。**

### 8.2 系统架构师视角

**前后端逻辑链条完整，与现有架构无冲突。**

- AD-1 轮询复用页内范式，不新增配置键、不改后端；keepAlive 生命周期联动补上了 shell 缓存造成的不变量缺口（现有 admin 中仅 cache 图表因 resize 用过 `onActivated`，无“轮询 + keepAlive”组合先例，属新增能力而非冲突）。
- AD-2 / AD-3 与后端既有约束一致：账号级强退语义在 `ForceLogoutCommandHandler` 注释中已论证（避免同账号多设备残留复现），`RemoveSelfOnlineCommandHandler` 的自撤保护与 `OnlineDeviceSignature.IsCurrent` 口径可作为 M2 前置拦截的服务端依据。
- AD-4 假分页页码回退：vxe 代理内修正 `page.currentPage` 的行为确实依赖版本实现，方案给出「代理内修正 + 返回后 `commitProxy('reload')` 兜底」双路径并在测试中断言，风险可控。
- AD-5 契约模型补全为纯前端类型对齐（后端 VO 早已返回三字段，OpenAPI schema 已包含），不触发基线变更与 api-drift 门禁；同时建议登记「响应体漂移无门禁」为后续门禁增强项（本方案不改门禁）。
- M3 若实施：WP-B1 复用 `UserSessionManager.RevokeByDeviceAsync`（含 SSE 广播与推送令牌清理）不自建撤销链，符合“清理必须走统一撤销链”的安全要求；`DELETE /monitor/online/device/{tokenId}` 与既有 `{tokenId}` / `myself/{tokenId}` 路由无模板冲突（字面量段优先）。WP-B2 的 TTL 剩余值回写约束（严禁续命）与 `UserSessionManager.RefreshByUserAsync` 的既有写法一致，方向正确。

**架构层面补充意见：**

1. WP-B2 若实施，“轮询请求会把管理员自己标活跃”应在设计中显式排除（如仅统计业务 API 或引入独立心跳端点），否则运营盯守会干扰离线判定——当前方案已列为风险，维持“默认不实施”。
2. WP-F3 监控页若增「当前会话」列，`data.tsx` 的 `columns` 被个人中心继承（仅过滤 `deptName/userName`），需在两端同步验证，方案已提示。

### 8.3 高级程序员视角

**与现有功能重复度低，不产生冗余代码。**

- 轮询：scheduler `instance-table.vue` 与 server `index.vue` 各有一份页面级实现，属于既有模式而非共享抽象；本页照抄 scheduler 模式（AD-1）即可，无需新抽取 composable（反而增加跨页耦合）。
- 「最后更新」提示：server 页有先例但 key 独立（`pages.monitor.server.*`），新增 `pages.monitor.online.lastRefresh` 属正常词条增量，由 `pnpm check:i18n` 双向守护。
- `useTableQuery` / `resolveQueryFormValues` 已是共享封装，强退后 `reload()` 直接复用，不重复实现。
- 个人中心 `online-device.vue` 已复用 `monitor/online/data.tsx` 的 `columns`，本次仅消费已有字段，无新增重复列定义。

**实现层注意点（已纳入实施）：**

1. 首次挂载时 `onMounted` 与 `onActivated` 会连续触发，必须去重（`started`/首激活标志），否则首屏双请求——已写入 WP-T 与 §4.1。
2. 轮询失败路径不得抛出未处理拒绝（`refresh()` 内 try/catch 吞掉并保留快照），计时器不停。
3. `lastRefreshedAt` 建议与 server 页一致用完整日期时间（`YYYY-MM-DD HH:mm:ss`），比单纯 `HH:mm:ss` 在跨天场景更可辨识。

### 8.4 测试方案评估

**方案自带测试策略（WP-T + §4.1 矩阵），覆盖度满足 M1/M2 质量要求，评审补充两点：**

- 现有 `instance-table.test.ts` 未覆盖 keepAlive 的 `onDeactivated/onActivated`（scheduler 实例页随 Tab 销毁，机制不同），在线页必须新写这两类用例，且要覆盖“首挂去重”。
- `loginTimeCell` 未导出，`data.test.ts` 经由 `columns` 的 `formatter` 访问即可，无需为可测性改动源码导出面。

### 8.5 验证中发现并修订的点（对照 v1.0）

| # | v1.0 表述 | 评审修订 |
|---|---|---|
| 1 | §4.1 未含 keepAlive 生命周期断言 | 已补（§4.1 / WP-T 第 2 条） |
| 2 | AD-1 未提「最后更新」提示的同场景先例 | 已补评审补充块（对齐 server 页 key 与格式） |
| 3 | 未说明 `OnlineSearchForm.fields=[]` 的原因 | 评审澄清：`SearchForm` 默认渲染关键词框，R6 成立但不是“无搜索框”（§8.1） |
| 4 | 未登记响应体漂移无门禁 | 已补（§8.2 AD-5，列为后续门禁增强建议，不在本次范围） |

### 8.6 实施状态

| 阶段 | 状态 |
|---|---|
| M1（WP-F1、WP-F2、WP-T、WP-D） | 已实施：在线页 30s 轮询 + keepAlive 启停 + 首挂去重 + 最后更新提示 + 手动刷新；强退账号级文案 + reload() 回第一页；新增 3 个测试文件共 19 例（monitor/online 下 index/data + profile online-device），均随全量单测通过；`docs/需求说明-01` FR-5.12 与两级 AGENTS 约定已同步 |
| M2（WP-F3 契约字段 + 个人中心当前设备） | 已实施：契约模型补 `deviceId` / `isCurrent` / `clientKey`；个人中心展示当前会话标识并对本机会话禁用强退入口 |
| M3（WP-B1 / WP-B2） | 未实施——方案自身决策门槛要求产品确认判定口径，本次评审维持“可选、默认不做” |

> 门禁回归说明：`pnpm lint` / `pnpm typecheck` 稳定通过；`pnpm test:unit` 中 admin 全量存在两个与本改动无关的既有偶发用例（`tree-import-modal` 5s 超时、`agent-edit-page` 技能子页切换断言），已在无本次改动的基线上复现，单独重跑稳定通过，带 `--retry=3` 的全量运行 187 文件全绿；本方案新增用例在每次全量运行中均通过。
