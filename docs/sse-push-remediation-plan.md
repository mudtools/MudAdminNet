# SSE 消息推送修复与功能完善方案（sse-push-remediation-plan）

> **版本**：v2.1（2026-11-21 全链条代码审查 + 改造落地 + 交付验证补丁，见 §9）
> **状态**：已实施并通过门禁（ArchTests 44 / ContractTests 39 / UnitTests 653 / Modules.Demo 22 /
> Modules.Workflow 306 / 离线 IntegrationTests 192；前端 `typecheck` 通过、改动文件 `eslint` 干净、`test:unit` 51 文件 354 例全绿，
> 其中 `src/utils/sse` 28 例）
> **关系**：本版取代 v1 的 WP0–WP8 划分。§0 给出对 v1 的逐条裁定与修正理由，§4 是与代码一一对应的最终方案，
> §9 记录 v2 交付后逐条验证发现的缺陷与补丁。
> **关联**：`auth-hardening-plan.md`（会话治理）、`auth-security-remediation-plan.md`（安全基线）、
> `backend/AGENTS.md` §推送与站内消息、`docs/§3.4`（请求管道顺序）。
> **影响面**：`RuoYi.Api`（宿主层，主战场）＋ `RuoYi.Application`（1 个 Handler）＋ 前端 `frontend/admin`；
> Contracts 端口签名未变（无分层违规风险）。

---

## 0. 审查结论：v1 的问题成立性、方案必要性与架构裁定

结论先行：**v1 的缺陷清单整体成立、证据准确，但方案层存在三处"过度设计/选错根因"和两处"设计缺陷"**，
本版全部修正后实施。

### 0.1 缺陷裁定

| 编号 | v1 定级 | 裁定 | 审查修正 |
|---|---|---|---|
| D1 连接泄漏 | P0 | **成立** | 补充精确边界：心跳仍在跑，真正泄漏的是**已被摘除的会话**（踢线/撤销/close 后字典中已无该连接，心跳不再覆盖），其 HTTP 请求悬挂到 Kestrel 超时 |
| D2 实例误删 | P0 | **成立，且更严重** | v1 漏了一条同族路径：`SendMessageAsync` 写失败分支 `perUser.TryRemove(token)` + `Dispose`，同样按 key 误删重连后的新会话 |
| D3 控制帧被当 JSON | P0 | **成立** | `watch` 内 `JSON.parse('kicked')` 抛错，后续 `data.value = null` 不再执行；不登出、不提示 |
| D4 `Message:Enabled` 假开关 | P1 | **成立** | `PushOptions.Enabled` 全仓无读取；`appsettings.json` 有 `Message` 节但无人消费；两个测试宿主靠它"假装关闭"（实为摘除 HostedService 兜底） |
| D5 发布失败穿透业务 | P1 | **成立** | 根因位置在宿主层（`PublishMessageAsync` 直接 `_bus.PublishAsync`），不在 Application；降级应落在 `SseSessionManager` |
| D6 token 不联动 | P1 | **成立** | URL 只在首帧拼装；3 次重连后永久失联 |
| D7 断线消息丢失 | P1 | **成立** | 采纳"前端补拉 + messageId 去重"，服务端不做重放（理由见 §3 非目标） |
| D8 多标签互踢 | P1 | **成立，设计需修正** | v1 用 `key = token:connectionId` 字符串拼接 + `StartsWith(token)` 前缀匹配撤销，属脆弱的键格式耦合（token 可能是另一 token 的前缀）。改为 `key = connectionId` + `SseClient` 自持 `Token`，撤销按实例字段精确匹配 |
| D9 业务 ct 写帧 | P1 | **成立，且危害被低估** | 不只是"半帧"：取消会让 `SendQuietlyAsync` 返回 false → 会话被摘除，**一次被取消的业务请求会误杀健康连接** |
| D10 拉取失败阻断监听 | P2 | **成立** | `await getNotificationList()` 在 `watch` 注册之前 |
| D11 未观察任务 | P2 | **成立** | 心跳 fire-and-forget 未捕获 `OperationCanceledException`；`StopAsync` 不等待心跳；`/close` fire-and-forget |
| S1 JWT 入 URL | P1 | **成立，方案否决** | 见 §0.2 ADR-1 |
| S2 登出不广播 | P1 | **成立** | `LogoutCommandHandler` 直调 `ITokenService.RevokeAsync`；`session-revoked` 全链路（`UserSessionManager.RevokeByTokenAsync`）被绕过 |
| S3 无连接上限 | P2 | **成立** | `[RateLimit]` 原语已存在（`SharedKernel.Web/RateLimitAttribute.cs`），直接复用 |
| S4 XSS 前缀豁免过宽 | P2 | **成立，降权** | `/resource/message` 前缀确实把 `/box` 一并豁免；但 `/box` 是 GET 且无请求体，中间件只清洗 query/body，实际可利用面很小 —— 这是**防御性收窄**，不是漏洞修复，故不升级为 P1 |

**v1 未识别、本版补充的问题**：D9 的"误杀会话"后果、D2 的写失败分支、`StopAsync` 不等待心跳任务。

### 0.2 方案裁定（架构师视角）

| 决策 | 裁定 | 理由 |
|---|---|---|
| **ADR-1 凭证入 URL（S1）** | **否决 v1 的"一次性票据模式"，改为 `fetch` 流式 SSE + `Authorization` 头** | v1 的票据方案要新增：匿名端点 + 一次性票据存储 + `AuthMode` 双模式 + `TicketTtlSeconds` + 换票端点限流，共 5 项新概念；且匿名端点**绕过** `clientid` 校验/当前用户作用域/授权过滤器，与"匿名必须显式声明"的安全基线冲突。当前项目未发布、可一步重构，而 `ExtractToken` 本就支持 Header —— 前端换用流式 fetch 后**后端零改动即消除 S1**，且顺带获得 token 联动、断点补拉、控制帧分派所需的完全控制权（这些本来就是 WP6 要写的代码）。协议仍是 SSE（`text/event-stream`），只换客户端 API |
| **ADR-2 会话主键** | `key = connectionId`，`SseClient` 自持 `(UserId, Token, ConnectionId, CreatedAt)` | 消除键格式耦合与前缀匹配；撤销按 `client.Token` 精确匹配；连接上限淘汰按 `CreatedAt` |
| **ADR-3 关闭语义** | 每连接一个"关闭令牌"；所有关闭动作只发信号，控制器在 `WaitForCloseAsync()` 收口 | 跨线程 `Dispose` 响应流是 D1/D11 的共同根因；信号化后"关闭连接"与"结束请求"解耦，`ObjectDisposedException` 竞态消失 |
| **ADR-4 发布降级** | 主题未就绪或发布失败 → 本节点投递，异常不外抛 | 推送是旁路能力；消息已落库，不允许"半成功变全失败"。**不新增 Meter 指标**（无消费方＝预设性建设），改为结构化 Warning 日志 |
| **ADR-5 撤销闭环** | 主动（登出走 `IUserSessionManager` 广播）+ 被动（心跳周期复验会话） | 复验覆盖"广播丢失/节点重启错过订阅窗口/令牌自然过期"三类事件驱动覆盖不到的场景。原 v1 的"每 N 拍"改为"按秒配置"，语义更直观 |
| **ADR-6 `SessionRevoked` 载荷哈希化** | **否决** | `login_tokens:{token}` 键本身就含明文令牌，能读 Redis pub/sub 通道者同样能读会话键，哈希化收益≈0；代价是跨层字段改名。改为"禁止把载荷写进日志" |
| **ADR-7 `/resource/message/close`** | **删除** | 前端 abort 即触发 `RequestAborted`，服务端收口天然完成；保留端点只带来 fire-and-forget、跨设备误伤（同令牌多标签只能靠它）、契约面冗余。登出后其他标签由 `session-revoked` 广播关闭 |
| **ADR-8 v1 的 WP0"红测先行"** | 不再单列工作包 | TDD 是常态做法，单列只是形式切分；本次直接以新增测试与改造同批交付 |

### 0.3 与现有能力是否重复、是否产生冗余代码

- ✅ **删除** 重复能力：`GET /resource/message/close`、前端 `seeConnectionClose`、`useSseMessage`（仅被 notify store 使用）、`SseClient` 的 `IDisposable` 语义（与 `Close()` 重复表达）。
- ✅ **收敛** 双事实源：`PushOptions.Enabled` 与 `NullPushSessionManager` 曾分别"表达关闭"，现统一为 `SseSessionManager.Enabled` 单一来源（宿主注册 + 端点拦截共用）。
- ✅ **保留** 必要冗余：`NullPushSessionManager` 仍是 JobWorker/测试组合的兜底注册（非 Web 宿主不挂 SSE）。
- ✅ **未新增** 第三方依赖、未上移 `PushOptions` 到 Contracts、未改 `IPushSessionManager` 签名。

---

## 1. 缺陷清单（最终版）

| 编号 | 问题 | 定级 | 根因（改造前） | 修复位置 |
|---|---|---|---|---|
| D1 | 踢线/撤销/close 后请求不结束，连接悬挂 | P0 | 控制器唯一退出条件是 `RequestAborted`；`SseClient.Dispose` 只释放信号量 | `SseClient.Close/WaitForCloseAsync` + 控制器收口 |
| D2 | 旧请求收尾摘掉重连后的新会话（含写失败分支） | P0 | 会话表按 key 删除，无实例比对；`IsEmpty`→`TryRemove` 有 ABA | `SseSessionManager.TryRemove`（`KeyValuePair` 重载） |
| D3 | 前端把 `kicked` 当业务 JSON 解析 → 抛错 | P0 | 控制帧复用 `event: message` | 控制帧改名 `kicked`/`revoked` + `parsePushPayload` 容错 |
| D4 | `Message:Enabled` 未生效 | P1 | 配置只绑定、无消费方 | `Program.cs` 条件注册 + `SseController` 拦截 |
| D5 | 发布失败抛回业务（Redis 抖动 → 公告保存失败） | P1 | `Publish*` 无降级 | `PublishMessageAsync` catch → 本节点投递 |
| D6 | token 轮换后重连全 401，3 次后永久失联 | P1 | URL 固化 token，无联动 | `useNotifySse` 监听 `accessToken` |
| D7 | 断线期间消息静默丢失 | P1 | 无补拉、无去重依据 | 重连后补拉 + `id:` 帧 + messageId 去重 |
| D8 | 多标签互相踢线；`useSseMessage` 重复调用不关旧实例 | P1 | 会话主键只有 `(userId, token)` | `connectionId` 作为连接键 + store 幂等启动 |
| D9 | 业务请求取消写出半帧并摘除会话 | P1 | `WriteAsync(frame, 调用方 ct)` | 写帧改用连接令牌（与 `RequestAborted` 联动） |
| D10 | `getNotificationList()` 失败导致 `watch` 未注册 | P2 | 拉取在注册之前且未 try/catch | 先建监听、后拉历史，拉取失败只告警 |
| D11 | 心跳/关闭任务未观察；`StopAsync` 不等待 | P2 | fire-and-forget | 心跳任务持有 + `OperationCanceledException` 捕获 + `StopAsync` 等待 |
| S1 | JWT 落在 URL（反代/APM 日志） | P1 | 凭证只能拼 URL（EventSource 限制） | fetch 流式 + `Authorization` 头 |
| S2 | 登出不广播 → 多副本已登出会话继续收推送 | P1 | Handler 直调 `ITokenService` | 改走 `IUserSessionManager.RevokeByTokenAsync` + 心跳复验 |
| S3 | 无连接数/频率上限 | P2 | 无并发上限、无 `[RateLimit]` | `MaxConnectionsPerUser` + 端点限流 |
| S4 | XSS 前缀豁免把 `/box` 一并豁免 | P2 | `StartsWithSegments("/resource/message")` | SSE 端点改 `[SkipXss]`，配置移除该前缀 |

---

## 2. 目标、非目标与架构约束

**目标**：连接生命周期可收口、会话表并发正确、端到端语义闭环（控制帧/补拉/撤销）、推送不反噬业务、门禁全绿。

**非目标（含理由）**：

- **不做 `Last-Event-ID` 服务端重放**：`sys_message` 只存 `message`/`notice`，LLM/在线消息不落库，重放语义不完整；前端补拉 + messageId 去重已覆盖可落库场景。`id:` 帧仍输出（前端去重与排障依据）。
- **不引入 WebSocket 通道**：源端提供但默认关闭，不在本次范围。
- **不把 `SseSessionManager` 下沉 Infrastructure**：依赖 `HttpResponse`，留在宿主是正确的。
- **不做 SSE 票据端点**（ADR-1）、**不做 `SessionRevoked` 哈希化**（ADR-6）、**不新增推送 Meter 指标**（ADR-4）。

**架构约束（违反即门禁红）**：

1. `SseSessionManager` 是 Singleton，`ITokenService`/`IUserSessionManager` 是 Scoped → 心跳复验必须
   `IServiceScopeFactory.CreateAsyncScope()` + `await using`（禁止同步 `Dispose`）。
2. 新增代码禁止 `DateTime.Now/Today`、`DateTimeOffset.Now`（`DateTimeArchitectureTests` 扫描）；用 `TimeProvider`
   （`AddRuoYiInfrastructure` 已 `TryAddSingleton(TimeProvider.System)`）。
3. 控制器动作必须显式返回 `R<T>`；SSE 流式端点靠 `[SseEndpoint]` 豁免，但 `Connect` 必须在写 SSE 头**之前**抛业务异常。
4. 新增控制器必须落入 `OpenApiGroupExtensions` 分组（`/resource` 已覆盖）。
5. 注释/日志/用户可见文案一律中文；`sealed`/主构造函数/file-scoped namespace。
6. 包版本只写 `Directory.Packages.props`；不为 SSE 新增第三方依赖（前端只用平台 API：`fetch`/`ReadableStream`/`TextDecoder`）。

---

## 3. 线协议与语义（最终约定）

| 场景 | 帧格式 |
|---|---|
| 连接建立 | `: connected\n\n` |
| 心跳（浏览器忽略，零解析成本） | `: heartbeat\n\n` |
| 业务消息（落库后回填 MessageId） | `id: {messageId}\nevent: message\ndata: {PushPayload JSON}\n\n` |
| 业务消息（未落库，如 LLM） | `event: message\ndata: {PushPayload JSON}\n\n`（无 `id:`） |
| 踢线（同标识重连 / 连接数超限） | `event: kicked\ndata: {"reason":"kicked"}` 或 `{"reason":"too-many-connections"}` |
| 会话撤销（强踢/登出/停用/改密/令牌过期） | `event: revoked\ndata: {"reason":"revoked"}` |

会话语义：

- 会话键 `(userId, connectionId)`；**同标识重连 = 幂等替换**（旧连接收 `kicked`），**不同标识 = 并存**（多标签互不踢线）。
- `connectionId` 缺省（未传/非法）→ 退化为按 `token` 登记（旧语义：同令牌只保留一条）。
- `CloseByTokenAsync` 关闭该令牌下**全部**连接（登出＝关闭该浏览器所有标签）。
- 撤销一律"先摘除、再关闭"：关闭窗口内该连接不会再收到新推送。

---

## 4. 实施方案（与代码一一对应）

### 4.1 P1 — 连接生命周期收口（D1 / D9 / D11）

**原则：每个连接拥有自己的生命周期令牌；关闭动作只发信号，管理器绝不跨线程 Dispose 别人的响应流。**

`backend/hosts/RuoYi.Api/Push/SseClient.cs`

- 新增 `_lifetime`（关闭令牌）+ `_closed`（`TaskCompletionSource`）：
  - `WaitForCloseAsync()`：控制器唯一退出点；
  - `Close()`：同步、幂等，取消令牌并完成等待（无写帧）；
  - `CloseAsync(event, data)`：尽力写关闭帧后 `Close()`。
- 写帧统一 `TryWriteAsync(frame)`：串联"关闭令牌 + `RequestAborted`"，写失败/已关闭返回 `false` **不抛异常**，
  并自动 `Close()`（写失败 ⇒ 连接作废，交给控制器收口）。
- 帧 API：`SendCommentAsync`（注释）、`SendEventAsync`（命名事件）、`SendMessageAsync(json, messageId)`（带 `id:` 的业务帧）。
- 连接身份内聚为 `SseConnectionIdentity(UserId, Token, ConnectionId, CreatedAt)`；AI 流式对话用
  `BeginStreamAsync`（无身份的请求内短流，复用同一套帧写出与串行化，但不参与推送登记）。
- `IDisposable` 移除（`Dispose` 只是 `Close()` 的劣化版，且 `SemaphoreSlim` 无原生句柄，交给 GC 即可）。

`backend/hosts/RuoYi.Api/Controllers/Push/SseController.cs`

```csharp
var client = await SseClient.BeginAsync(Response, ct, identity, ct);
await using var aborted = ct.Register(static s => ((SseClient)s!).Close(), client);   // 客户端断开归一
try { await sessionManager.ConnectAsync(client, ct); await client.WaitForCloseAsync(); }
finally { await sessionManager.DisconnectAsync(client); }
```

`SseSessionManager`：心跳任务用 `_heartbeat` 持有并捕获 `OperationCanceledException`；`StopAsync` 先对全部连接
`CloseAsync(null, null)` 再 `Clear()`，最后 `await` 心跳任务（带超时）。

**验证**：`SseClientLifecycleTests`（8 例）——关闭后等待 1s 内完成、关闭后写帧返回 false、重复关闭幂等、
2×100 并发写不交错、请求中止不留半帧、写失败自动关闭、`id:` 帧格式、匿名流不参与会话。

### 4.2 P2 — 会话表并发正确性（D2 / D8 / S3）

`backend/hosts/RuoYi.Api/Push/SseSessionManager.cs`

- 结构 `ConcurrentDictionary<long, ConcurrentDictionary<string, SseClient>>`（`userId → connectionId → client`，键比较器 `Ordinal`）。
- **唯一的移除通道** `TryRemove(userId, connectionId, expected)`：`perUser.TryRemove(new KeyValuePair<..>(key, expected))`
  + 用户字典清空也用 `KeyValuePair` 重载 → 消除"判空→删除"的 ABA。
- `ConnectAsync(client)` 顺序固定 **先入表、再关旧**：`AddOrUpdate` 的更新委托按桶加锁执行，闭包捕获"本次被替换掉的实例"
  → 并发重连不漏关；随后 `EnforceConnectionLimitAsync` 按 `CreatedAt` 淘汰最早连接（`MaxConnectionsPerUser`，0=不限）。
- `DisconnectAsync(client)` 按实例比对，旧请求收尾永远摘不掉新会话。
- `CloseByTokenAsync(userId, token)` 按 `client.Token` 精确过滤后"先摘除再关闭"。

**验证**：`SseSessionConcurrencyTests`（8 例）——旧收尾不摘新会话、多标签并存、200 并发建连/断开无残留、
50 并发同标识重连只保留一条、用户字典清空后可重建、超限淘汰最早、撤销只关匹配令牌、发布降级仍本节点投递。

### 4.3 P3 — 关闭语义、开关与端点护栏（D3 后端侧 / D4 / S3 / S4）

- 控制帧改名（见 §3）。
- `Message:Enabled=false` 真实生效：
  - `Program.cs` 不注册 `SseSessionManager` 的 `IHostedService`、`IPushSessionManager` 保持 Infrastructure 的空实现；
  - 会话管理器仍注册（供控制器解析并读取开关），`SseController.Connect` 在写 SSE 头前抛 `ServiceException("推送功能未启用")`；
  - 消息落库逻辑不变（消息盒子不因推送关闭而丢数据）。
- 端点护栏：`[RateLimit(Count=20, Seconds=60, Partition=User, Message="推送连接建立过于频繁")]`；
  `[SkipXss]` + `Xss:ExcludePaths` 移除 `/resource/message`（`/resource/oss/download` 保留整段豁免）。
- `connectionId` 规整为 `[A-Za-z0-9_-]{1,64}`（防脏键/日志注入），非法或缺省退化为 `token`。

**验证**：`PushSseTests` 控制帧/`id:` 断言、`Enabled` 标记、`[SkipXss]`+`[RateLimit]` 元数据断言、
"关闭端点已下线"断言；`WebPipelineTests.Xss路径豁免只覆盖显式列举的路径`（`/resource/message/box` 必须被清洗）；
`ContractTests/PushRegistrationTests`（关闭时端口回落 `NullPushSessionManager`、不注册后台服务）。

### 4.4 P4 — 推送解耦与降级（D5）

```csharp
if (!_busReady) { await DeliverLocallyAsync(dto); return; }          // 未订阅（无 Redis/首次安装/订阅失败）
try { await _bus.PublishAsync(Topic, Serialize(dto), ct); }
catch (Exception ex) when (ex is not OperationCanceledException)
{
    _logger.LogWarning(ex, "推送主题发布失败，已降级为本节点投递：topic={Topic} users={Count}", ...);
    await DeliverLocallyAsync(dto);
}
```

- `_busReady` 由 `StartAsync` 设置（`Redis:Configuration` 为空或订阅失败 → false）。
- `DeliverLocallyAsync` 同时是"主题回分发"与"降级投递"的唯一实现（不重复两套路由）。
- **不改 Application 代码**：`SysMessageService` 仍是"落库 → publish"，服务层不吞异常，语义纯净。
- 反向一致性：落库成功但推送全失败 → 用户刷新页面仍能从 `/resource/message/box` 看到消息（读模型按 `SendUserIds` 过滤）。

**验证**：`主题发布失败应降级为本节点投递且不抛异常`、`未订阅主题时发布应直接本节点投递`。

### 4.5 P5 — 会话撤销闭环（S2）

- **主动**：`LogoutCommandHandler` 改依赖 `IUserSessionManager`，调用 `RevokeByTokenAsync`（撤销 + refresh 清理 +
  `session-revoked` 广播一次完成）；空令牌保持幂等。
- **被动**：`Message:RevalidateOnHeartbeat`（默认 true）+ `Message:RevalidateIntervalSeconds`（默认 300）：
  心跳循环按周期 `CreateAsyncScope()` 取 `ITokenService.LoadSessionAsync(token)`，会话不存在或 `UserId` 不匹配
  → `revoked` + 摘除；**异常（缓存抖动）不关闭连接**，下一拍重试。首个心跳即做一次全量复验（覆盖启动前建立的连接）。
- 载荷保持 `SessionRevoked(UserId, Token)`（ADR-6）。

**验证**：`LogoutCommandHandlerTests`（断言 `IUserSessionManager.RevokeByTokenAsync`）、
`心跳复验发现会话失效应关闭连接`、`心跳复验异常不得关闭连接`、`强制下线应经会话撤销主题联动关闭SSE`。

### 4.6 P6 — 前端链路重建（D3 / D6 / D7 / D8 / D10 / S1）

新增 `frontend/admin/src/utils/sse/`：

```
sse/
├── parse.ts             // parseSseFrames（增量帧解析）+ parsePushPayload（容错 JSON）+ parseCloseReason
├── url.ts               // buildSseUrl（不含 token，只带 clientid/connectionId）
├── connection.ts        // fetch + ReadableStream + 指数退避重连 + abort 关闭
├── notification.ts      // mergeNotificationItems（按 id 去重排序）+ createLocalNotificationId
├── lifecycle.ts         // 本地监听闸门（主动登出先断开，避免 session-revoked 自伤）
├── use-notify-sse.ts    // 令牌联动 + 控制帧分派（组合式，薄胶水）
└── __tests__/           // parse 12 / url 5 / connection 7 / notification 4，共 28 例
```

关键点：

1. **凭证走请求头**（S1）：`headers: { Authorization: 'Bearer ' + token }`；URL 只有非敏感标识。
2. **令牌联动**（D6）：`watch(accessStore.accessToken)` → 关闭旧连接、按新令牌重建。
3. **控制帧分派**（D3）：`kicked`/`revoked` 走独立回调，`message` 才走 `parsePushPayload`；非 JSON 返回 `null` 不抛。
   `kicked` 的 `reason` 经 `parseCloseReason` 取出后交给业务侧：**只有 `revoked` 才登出**，
   `kicked`（同标识替换）与 `too-many-connections`（超限淘汰）只停本页推送 —— 若也走登出，
   会撤销令牌把该账号全部标签与全部节点一起踢下线（11 个标签互相顶替的极端场景会连锁登出）。
   `kicked` 帧一律停止本连接重试，否则同标识连接会互相顶替形成重连风暴。
4. **退避重连**（D6）：1s→2s→4s→…→30s 上限，无限重试；**只有收到过事件才重置退避**（服务端秒断时不刷请求）；
   401/403 视为凭证失效直接停止（交由令牌联动重建）；**HTTP 200 但 `content-type` 不是 `text/event-stream`**
   （推送未启用 / `clientid` 校验失败 / 建连限流等业务错误体）不算连接成功：取 `R.msg` **只告警一次**、
   不触发 `onOpen`，继续按退避重试（限流窗口过去或配置恢复后自愈，不需要用户刷新页面）。
5. **断线补拉**（D7）：`onReconnected` → `refreshNotificationList()`，与本地列表按 `messageId` 去重（后端 long 在帧内是数字、
   在消息盒子里是字符串，统一按字符串比较）。**首次建连失败后恢复同样算重连**（否则建连失败窗口内的消息会静默丢失）。
   未落库消息（LLM/在线消息）没有 `messageId`：以 `createLocalNotificationId()` 生成本地唯一 ID，
   避免 `undefined` 参与去重把第二条起全部丢弃。
6. **多标签**（D8）：`connectionId` 每标签页生成一次（`crypto.randomUUID`，缺失时降级随机串），重连复用。
7. **启动顺序**（D10）：先建监听、后拉历史；拉取失败只告警，不阻断实时消息。
8. **幂等启动**：`startListeningMessage` 加 `listening` 守卫，布局重复挂载不会建第二条连接；`$reset`（登出/`resetAllStores`）
   关闭连接。主动登出（`authStore.logout`）在调用登出接口**之前**经 `lifecycle.ts` 摘除本地监听，
   避免服务端 `session-revoked` 在本标签触发"登录状态已失效"提示与嵌套登出（其他标签页仍由广播关闭）。

配套清理：`utils/message.ts` 删除 `useSseMessage`（保留源端遗留 WebSocket 备选实现）；
`api/core/auth.ts` 删除 `seeConnectionClose`（连同两级 barrel 导出）；`stores/auth.ts` 的 `logout` 只调 `doLogout()`。

**验证**：`parse.test.ts`(12)、`url.test.ts`(5)、`connection.test.ts`(7)、`notification.test.ts`(4)。

---

## 5. 契约、配置与文档变更

| 类别 | 变更 | 兼容性 |
|---|---|---|
| Contracts | **无变更**（`IPushSessionManager`/`IMessageService`/`SessionRevoked` 签名与字段不变） | — |
| SSE 线协议 | 控制帧 `message` + 文本 → 命名事件 `kicked`/`revoked` + JSON data；业务帧新增可选 `id:` | 前端同批改造；旧前端只监听 `message`，不会再触发解析异常 |
| 端点位 | **删除** `GET /resource/message/close`；`GET /resource/message` 新增可选 Query `connectionId`；鉴权凭证由 Query/Header 双支持收敛为前端只用 Header | `openapi.baseline.json` / `permissions.baseline.json` 已重新生成（仅 `connectionId` 参数与 `/close` 两处差异） |
| 配置 `Message` | 新增 `MaxConnectionsPerUser`(10) / `RevalidateOnHeartbeat`(true) / `RevalidateIntervalSeconds`(300) | 全部有默认值 |
| 配置 `Xss` | `ExcludePaths` 移除 `/resource/message`（改端点级 `[SkipXss]`） | 行为收紧（预期） |
| 文档 | 本文档 v2；`backend/AGENTS.md` §推送与站内消息同步 | — |

---

## 6. 测试矩阵（交付判据，均已执行）

### 6.1 后端

| 测试文件 | 覆盖 | 结果 |
|---|---|---|
| `tests/RuoYi.IntegrationTests/SseClientLifecycleTests.cs`（新） | D1/D9/D11：关闭完成、关闭后写入不抛、并发不交错、请求中止不留半帧、写失败自动关闭、`id:` 帧、匿名流 | 8 例通过 |
| `tests/RuoYi.IntegrationTests/SseSessionConcurrencyTests.cs`（新） | D2/D8/S3：旧收尾不摘新会话、多标签并存、并发无残留、同标识并发重连、ABA、超限淘汰、撤销精确匹配 | 8 例通过 |
| `tests/RuoYi.IntegrationTests/PushSseTests.cs`（改） | 帧格式/`id:`、踢线与多标签、发布降级、主题回分发、撤销联动、心跳与复验、端点元数据 | 28 例通过 |
| `tests/RuoYi.IntegrationTests/WebPipelineTests.cs`（改） | S4：`/resource/message`、`/resource/message/box` 必须清洗，`/resource/oss/download` 豁免 | 通过 |
| `tests/RuoYi.ContractTests/PushRegistrationTests.cs`（新） | D4：关闭时端口回落空实现、不注册后台服务、`Enabled=false` | 3 例通过 |
| `tests/RuoYi.UnitTests/LogoutCommandHandlerTests.cs`（改） | S2：登出经 `IUserSessionManager`（含广播） | 通过 |

门禁结果：`ArchTests` 44 / `ContractTests` 39 / `UnitTests` 653 / `Modules.Demo.Tests` 22 /
`Modules.Workflow.Tests` 306 / 离线 `IntegrationTests` 192，全部通过；`dotnet build RuoYi.Net.slnx` 0 error。

### 6.2 前端

```powershell
Set-Location frontend/admin
npx eslint "src/utils/sse/**/*.ts" src/stores/notify.ts src/stores/auth.ts src/utils/message.ts   # 改动文件干净
pnpm typecheck      # 通过
pnpm test:unit      # 51 文件 / 354 例全部通过（含 sse 目录 28 例）
```

> 注：仓库既有 `pnpm lint` 存在 37 个与本改动无关的历史错误（如 `utils/helpers/tree.ts` 的非空断言），
> 与本次改动文件的 lint 结果无关，未顺手扩大 diff。

### 6.3 手工冒烟清单（需真实环境，逐条勾选）

1. 登录 → 通知铃铛有推送（发一条公告），弹窗与列表同时更新；
2. 同一浏览器开 2 个标签：两条标签**都**收到推送（D8）；
3. 标签 A 刷新页面：A 重连后仍收到推送，B 不受影响（D2/D8）；
4. 管理员"在线用户"强踢该用户：前端立刻提示并跳登录页（D3/S2）；
5. 点"退出登录"：DevTools 中 `/resource/message` 请求结束（`finished`），不再 pending（D1）；
6. 停掉 Redis：发公告仍成功（D5），接口返回正常，日志有 Warning；页面刷新后消息盒子仍有该公告；
7. `Message:Enabled=false` 启动：`/resource/message` 返回业务错误（HTTP 200 + `R` 错误体，不挂起），
   前端控制台只出现**一条**告警（提示语取 `R.msg`；后续退避重试不重复告警）（D4）；
8. DevTools 中 SSE 请求 URL **不含 JWT**，`Authorization` 头存在（S1）；
9. 与第 2 条配合：关闭标签 A 后，服务端连接数在下一次心跳周期内下降（`Message:MaxConnectionsPerUser` 未触发）；
10. 把 `Message:MaxConnectionsPerUser` 调成 2 后开 3 个标签：被淘汰的标签只提示"推送已暂停"且**不登出**，
    另外两个标签继续收推送、刷新页面即恢复（验证 `kicked` 不再触发登出）。

---

## 7. 风险与剩余 Backlog

| 风险 | 等级 | 缓解 |
|---|---|---|
| `fetch` 流式在极旧浏览器不可用（需 `ReadableStream`，Chrome 43+/Safari 10.1+） | 低 | 目标管理端浏览器基线远高于此；`EventSource` 无法带 Header，是 S1 的唯一替代路径 |
| 反代缓冲导致"连上但收不到帧" | 中 | 已设 `X-Accel-Buffering: no` + `Cache-Control: no-cache`；压缩白名单不含 `text/event-stream`（`Program.cs` 注释与实现一致）；部署文档需保持 `proxy_buffering off` |
| 退避最长 30s，故断网恢复后最坏 30s 才自愈 | 低 | 可接受；不需要额外 `online` 监听 |
| 连接数上限淘汰最早连接可能踢掉用户正在看的标签 | 低 | 默认 10 条，超限属异常使用；被踢端收到 `kicked` 与原因串 |
| 心跳复验增加 Redis 读 | 低 | 默认 300s/连接；异常不关连接；可整体关闭 |

**Backlog（本次不做，登记理由）**：

| 项 | 理由 |
|---|---|
| `Last-Event-ID` 服务端重放 | 消息模型不完整（LLM/在线消息不落库），前端补拉已覆盖 |
| 推送指标（`push.publish.failed` / `push.degraded` 计数） | 当前无指标消费方与看板，Warning 日志足够排障；上指标需与 OTel 导出配置一并对齐 |
| `sys_message.SendUserIds`（CSV）规范化为收件人关联表 | 影响消息盒子查询与历史数据迁移，独立议题 |
| 推送未读数下沉为服务端增量计数 | 前端本地计算量级可接受 |
| 把 `PushOptions` 上移 Contracts | 仅宿主消费，上移会扩大契约面 |
| SSE 走 HTTP/2 多路复用调优 / 长连接数压测 | 属容量工程，待真实在线数评估 |
| WebSocket 通道 | 源端默认关闭，不在本次范围 |

---

## 8. 附录：关键代码骨架

### A. 连接关闭语义（`SseClient`）

```csharp
public Task WaitForCloseAsync() => _closed.Task;

public void Close()
{
    _closed.TrySetResult();
    if (!_lifetime.IsCancellationRequested) _lifetime.Cancel();
}

public async Task CloseAsync(string? eventName, string? data)
{
    if (IsClosed) return;
    if (eventName is not null) await TryWriteAsync($"event: {eventName}\ndata: {data}\n\n");
    Close();
}

private async Task<bool> TryWriteAsync(string frame)
{
    if (IsClosed) return false;
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, _requestAborted);
    try
    {
        await _gate.WaitAsync(linked.Token);
        try
        {
            if (IsClosed) return false;
            await _response.WriteAsync(frame, linked.Token);
            await _response.Body.FlushAsync(linked.Token);
            return true;
        }
        finally { _gate.Release(); }
    }
    catch (Exception ex) when (ex is OperationCanceledException or IOException
                                   or ObjectDisposedException or InvalidOperationException)
    {
        Close();          // 写失败 ⇒ 连接作废，交给控制器收口
        return false;
    }
}
```

### B. 实例比对移除（`SseSessionManager`）

```csharp
private bool TryRemove(long userId, string connectionId, SseClient expected)
{
    if (!_sessions.TryGetValue(userId, out var perUser)) return false;
    if (!perUser.TryRemove(new KeyValuePair<string, SseClient>(connectionId, expected))) return false;
    if (perUser.IsEmpty)
        _sessions.TryRemove(new KeyValuePair<long, ConcurrentDictionary<string, SseClient>>(userId, perUser));
    return true;
}
```

### C. 心跳复验（Singleton → Scoped）

```csharp
await using var scope = _scopeFactory.CreateAsyncScope();
var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
var session = await tokens.LoadSessionAsync(client.Token, ct);   // 异常 → 记 Warning，保留连接
if (session is null || session.UserId != userId)
{
    if (TryRemove(userId, client.ConnectionId, client))
        await client.CloseAsync(PushFrame.RevokedEvent, RevokedPayload);
}
```

### D. 前端事件分派（`use-notify-sse.ts`）

```ts
onEvent(event) {
  if (event.event === 'kicked') return handlers.onKicked(parseCloseReason(event.data));
  if (event.event === 'revoked') return handlers.onRevoked();
  if (event.event !== 'message') return;
  const payload = parsePushPayload(event.data);   // 非 JSON → null，不抛
  if (payload) handlers.onMessage(payload);
}
```

---

## 9. 交付验证记录与补丁（v2.1）

验证方式：逐条比对 §1 缺陷清单、§3 线协议、§4 方案与代码，再跑全部门禁（后端 6 个套件 + 前端 `typecheck`/`eslint`/`test:unit`）
与 §6.3 所列语义的手工推演。门禁结果：ArchTests 44 / ContractTests 39 / UnitTests 653 / Modules.Demo 22 /
Modules.Workflow 306 / 离线 IntegrationTests 192（AGENTS.md 过滤器已含 3 个 SSE 测试类）、
前端 51 文件 354 例，全部通过，`dotnet build` 0 error。

### 9.1 已核实无误的部分

- D1/D9/D11：`SseClient` 关闭令牌 + `WaitForCloseAsync` 唯一退出点，写帧一律用联动令牌，写失败自动关闭；`StopAsync` 等待心跳任务。
- D2/D8/S3：会话表 `(userId, connectionId)` 两级字典、唯一移除通道 `TryRemove(KeyValuePair)`、先入表再关旧、按 `CreatedAt` 淘汰。
- D5：`PublishMessageAsync` 未就绪/失败均降级本节点投递，异常不外抛；`SysMessageService` 未被污染。
- D4：`Message:Enabled=false` 时端口回落 `NullPushSessionManager`、不注册后台服务、端点写头前抛业务异常（`PushRegistrationTests` 覆盖）。
- S2/S4/端点契约：登出走 `IUserSessionManager.RevokeByTokenAsync`（含广播）、SSE 端点 `[SkipXss]` + `[RateLimit]`、XSS 前缀豁免收窄、
  `/resource/message/close` 与 `seeConnectionClose`/`useSseMessage` 已下线、`openapi.baseline.json` 已重新生成（ContractTests 全绿）。

### 9.2 验证发现并已修复的缺陷

| 编号 | 问题（补丁前） | 影响 | 修复 |
|---|---|---|---|
| V1 | `connection.ts` 把"HTTP 200 + `R` 错误体"当成连接成功并无限退避重试 | D4 的"前端只出现一条告警"不成立；推送关闭/`clientid` 校验失败/建连限流时既无提示也误触发 `onReconnected` 反复补拉 | 校验 `content-type` 含 `text/event-stream`：否则取 `R.msg` **告警一次**、不触发 `onOpen`，按退避继续重试（限流与临时关闭可自愈） |
| V2 | `kicked` 一律按"账号在别处登录"处理 → 走完整登出 | ①同标识幂等替换（正常事件）会登出；②超出 `MaxConnectionsPerUser` 时撤销令牌，把该账号**全部标签 + 全部节点**一起踢下线 | 控制帧携带 `reason`（`parseCloseReason`）；只有 `revoked` 登出，`kicked`/`too-many-connections` 只停本页推送并停止重试（避免同标识互相顶替的重连风暴），超限才给用户可见提示 |
| V3 | `onReconnected` 依赖"上一次连接曾成功 open"，首次建连失败后恢复不补拉 | D7 在建连失败窗口仍然丢消息 | 以"已 open 过 或 本次发生过失败"判定重连 |
| V4 | 未落库消息（LLM/在线消息）的 `messageId` 为 `undefined`，被当作去重键 | 第二条起全部被 `mergeNotifications` 丢弃 | 新增 `createLocalNotificationId()` 生成本地唯一 ID（`notification.ts` 提供纯函数，可单测） |
| V5 | 主动登出时 SSE 仍在线，服务端 `session-revoked` 立刻回推本标签 | 登出过程中弹"登录状态已失效"提示，并嵌套触发一次登出（重复请求 + 重复跳转） | 新增 `sse/lifecycle.ts` 闸门：`authStore.logout` 在调用登出接口前先 `stopSseListening()`（其他标签仍由广播关闭） |
| V6 | `SseSessionConcurrencyTests` / `PushSseTests` 的测试客户端用随机或相同 `CreatedAt` | "超限淘汰最早连接"用例随机失败（实测复现 1 次），门禁不稳定 | 测试客户端默认 `CreatedAt` 改为按建连序号严格递增，淘汰用例不再依赖时钟与 `Task.Delay` |

> 说明：`createdAt` 相同（同一毫秒内建连）时 `OrderBy` 的淘汰对象不确定。生产连接数为个位数、
> 且毫秒级同刻建连属极端情况，故不改生产排序（保持"按建立时刻"语义），只把用例改为确定性数据。

### 9.3 与本方案无关但阻塞门禁的合并回退（已修复）

验证时 `dotnet build RuoYi.Net.slnx` 报 9 个 `CS1729`：合并提交 `79627d4` 把
"翻译缓存精确失效"（`e50a8a0`）在 `SysDeptCommands.cs` / `SysUserCommands.cs` 的改动覆盖掉了，
而 `RuoYi.UnitTests` 仍按含 `ITranslationCacheInvalidator` 的构造签名实例化。
已按 `e50a8a0` 原样恢复 5 个 Handler（`Update/DeleteSysDept`、`Update/Delete/UpdateProfileSysUser`）的依赖与失效调用，
门禁恢复全绿。该修复与 SSE 无逻辑交集，仅为让验证可执行。

### 9.4 未改动的已知限制（沿用 §7）

`Last-Event-ID` 服务端重放、推送指标、`SendUserIds` 规范化、HTTP/2 长连接压测均按 §7 保持不做。
`kicked` 语义变更后，"账号在别处登录"只由 `session-revoked`→`revoked` 表达（登录/强踢/停用/改密/令牌过期），
控制帧与登出的对应关系因此是 1:1 的，不再有交叉语义。
