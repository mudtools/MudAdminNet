# 登录用户管理安全修复与功能完善方案（auth-security-remediation-plan）

> 文档性质：技术设计（TDD）｜优先级：高
> 前置审查：基于对 `CurrentUserScopeMiddleware` / `CurrentUserAmbient` / `AuthenticationExtensions` / `TokenService` / `UserSessionManager` / `ClientIdCheckMiddleware` / `LoginUserBuilder` 等全链条代码审查（2026-11）。
> 复核修订（2026-11-20）：逐条比对当前代码后修正——S2 的 access 维度反向索引**已实现且有测试**（`TokenService.cs` `access_refresh:` 前缀 + `TokenServiceTests.cs`），S2 缺口收窄为仅 user 维度；S3 前端已全局携带 clientid（header + SSE query），删除 SkipPaths 豁免通道；S4.4 对应 ArchTests 规则**已存在**（`AuthorizationArchitectureTests`），从实施清单移除。
> 关联文档：`auth-hardening-plan.md`（会话治理既有设计）、`cutover-runbook.md`（双跑期约束）、`docs/§7.3`（密钥治理）。

---

## 1. 背景与目标

对登录用户管理功能（认证 → 会话 → 上下文 → 权限校验 → 会话治理）完成全链条审查后，结论是：**核心机制（AsyncLocal 作用域交接、JWT+Redis 双重校验、refresh 原子兑换、会话撤销 SSE 联动）设计健全、实现正确**，无需结构性重构。链条外围存在 3 个真实缺陷与若干低危加固项：

| 编号 | 问题 | 定级 | 根因 |
|---|---|---|---|
| S1 | X-Forwarded-For 伪造可绕过 IP 白名单、限流分区，并污染登录/操作日志 IP | 🔴 高危 | 三处手动解析 XFF 首段，无可信代理链概念 |
| S2 | 会话过期后孤儿 refresh 存活，重置密码无法使旧设备凭证失效（**仅 user 维度索引缺失**；access 维度反向键已实现） | 🟠 中危 | `RevokeByUserAsync` 只遍历会话令牌索引，无 user → refresh 反向索引 |
| S3 | clientid 缺失时静默放行，一致性校验成为可选防线 | 🟠 中危 | 缺失即跳过比对，弱于源端"必传"语义 |
| S4 | RevokeAsync TOCTOU 竞态 / ClientIdCheck fail-open / 注释失实 | 🟡 低危 | 详见 §6（原 S4.4 标注冲突检测已存在，移出） |

**目标**：在不触碰分层结构与既有契约的前提下，按 P0 → P1 → P2 顺序修复上述问题，每步独立交付、独立回滚，交付时全部门禁全绿。

**非目标**：不引入密码版本字段（S2 由 user 维度反向索引根治，密码版本方案改动面大收益重叠）；不改造 `LoginUser` 为只读视图（列入 backlog）；不调整 access/refresh 有效期（源端同语义）。

---

## 2. 方案总览与实施顺序

    实施顺序（每步一个独立可回滚的交付单元）：

    P0  S1  可信代理链 + 真实客户端 IP 收口     —— 纯表示层改动，无契约影响
    P1  S2  refresh user 维度反向索引           —— Infrastructure + Contracts 纯新增方法，无契约影响
    P1  S3  clientid 必传                       —— 表示层，无契约影响（黄金报文为对象序列化 diff，不发 HTTP 请求）
    P2  S4  低危加固项打包                      —— 注释/顺序/配置开关

依赖关系：P0 与 P1(S2) 无依赖可并行；P1(S3) 建议最后做（涉及前端联调验证）。

---

## 3. P0 — 可信代理链与真实客户端 IP 收口（S1）

### 3.1 现状与危害

全项目共 **三处** 手动解析 X-Forwarded-For 首段，客户端可直接伪造该头：

- `backend/hosts/RuoYi.Api/Context/HttpClientInfoAccessor.cs:18-28` — 污染 `LoginUser.Ipaddr`、登录日志、操作日志；
- `backend/hosts/RuoYi.Api/Middleware/ClientIdCheckMiddleware.cs:97-110` — **伪造头即命中 sys_client IP 白名单**；
- `backend/hosts/RuoYi.Api/Middleware/RateLimitMiddleware.cs:87-95` — 伪造不同 IP 即打散限流分区，绕过限流。

YARP 网关转发时将真实客户端 IP **追加**到 XFF 尾部，取首段仍为攻击者可控值；`Program.cs` 无 `UseForwardedHeaders`，全站无可信代理链概念。

### 3.2 设计

**原则：IP 解析唯一权威是 ASP.NET Core ForwardedHeaders 中间件；业务代码只读 `Connection.RemoteIpAddress`，一律禁止手动解析 XFF。**

1. 新增配置节 `Web:KnownProxies`（string[]，CIDR 或 IP，默认空数组 = 不信任任何代理）：

        "Web": {
          "HttpsRedirection": false,
          "KnownProxies": []          // 生产经 YARP 时填网关内网 IP/网段，如 "172.18.0.0/16"
        }

2. `Program.cs` 在 `UseExceptionHandler()` 之前（管道最前）条件启用：

        var forwardedHeaders = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
        };
        foreach (var proxy in 配置读取 Web:KnownProxies) { forwardedHeaders.KnownProxies.Add(IPAddress.Parse(proxy)); }
        // KnownProxies 为空时不启用中间件：直连场景 RemoteIpAddress 本就是真实 IP，XFF 头被忽略（不可伪造）
        if (forwardedHeaders.KnownProxies.Count > 0)
        {
            app.UseForwardedHeaders(forwardedHeaders);
        }

   注意：**必须显式构造 `ForwardedHeadersOptions`**，不使用 `services.Configure<ForwardedHeadersOptions>` 默认注册——默认 options 含 loopback 且 `KnownNetworks` 非空，会导致本机调试时信任任意 XFF。显式 options 的 `KnownNetworks.Clear()` 一并清空。

3. 三处解析统一收口：

| 文件 | 改动 |
|---|---|
| `HttpClientInfoAccessor.cs` | 删除 XFF 解析块，`Ip` 直接返回 `connection.RemoteIpAddress.ToString()` |
| `ClientIdCheckMiddleware.cs` | `ResolveClientIp` 删除 XFF 解析，直接用 `context.Connection.RemoteIpAddress`（`clientInfo.Ip` 兜底保留） |
| `RateLimitMiddleware.cs` | 同上 |

4. **双跑期兼容**：YARP（`gateways/RuoYi.Gateway`）默认透传/追加 XFF。Api 侧配置 `Web:KnownProxies` 为网关地址后，ForwardedHeaders 从右向左剥离已知代理，`RemoteIpAddress` 即真实客户端；未配置时（默认）XFF 被完全忽略，`RemoteIpAddress` 为网关 IP——限流按网关 IP 聚合（行为退化但**安全不退化**），生产部署文档需写明配置项。

### 3.3 验证

- 离线 IntegrationTests 新增 `ForwardedHeadersTests`：
  - 未配置 KnownProxies 时，携带 `X-Forwarded-For: 1.2.3.4` 的请求，`IClientInfo.Ip` 应为直连地址而非 1.2.3.4；
  - 配置 KnownProxies=127.0.0.1 时，XFF 尾段为真实 IP、首段为伪造值，解析结果应取尾段真实值。
- 手工冒烟：经 YARP 访问，确认登录日志 `ipaddr` 为浏览器真实 IP；伪造 XFF 首段不再影响 IP 白名单判定与限流分区。

---

## 4. P1 — refresh user 维度反向索引，根治孤儿 refresh（S2）

### 4.1 现状与根因（2026-11-20 复核修正）

**access 维度反向索引已实现**：`TokenService` 内 `ReverseKeyPrefix = "access_refresh:"`（accessToken → refreshToken，TTL 同步），`StoreRefreshTokenAsync` 写入、`RedeemRefreshTokenAsync` 兑换后清理、`RevokeAsync` 会话快照缺失时兜底定位（`TokenService.cs:117-137`），`IUserSessionManager.RevokeByTokenAsync` 的接口注释承诺已兑现，测试覆盖见 `TokenServiceTests.cs:82-117` 与 `UserSessionManagerTests.cs:232-242`。**本项无需任何改动。**

**user 维度索引缺失**（真实缺口）：`UserSessionManager.RevokeByUserAsync`（`UserSessionManager.cs:26-34`）只遍历会话令牌索引 `login_user_tokens:{userId}`：

- 会话自然过期后快照不存在，令牌索引（TTL 与会话同步）也已过期；
- refresh 记录（TTL 独立配置）仍存活，且无任何 user → refresh 的反向索引可供按用户清理；
- `RebuildAsync`（`UserSessionManager.cs:99-108`）只校验"用户存在且未停用"，不校验凭证新旧。

**攻击路径**：refresh 有效期配置长于会话（`TokenConstants` 默认 access 30 天 / refresh 60 天；当前 `appsettings.json` 两者均为 30 天，但 Redis 过期精度与部署配置差异仍可产生孤儿窗口，且源端语义 refresh 独立更长）→ 用户超过会话有效期未活动 → 会话与令牌索引过期、refresh 仍存活 → 管理员重置密码（`SysUserCommands.cs:427` 走 `RevokeByUserAsync`，只清得掉活会话）→ 失窃设备上的旧 refresh 仍可经 `/auth/refresh` 兑换 → `RebuildAsync` 放行 → 旧设备复活。"改密即时踢下线"在威胁模型内不完整。

### 4.2 设计

利用 `ICacheStore` 既有原语（SADD/SREM/SMEMBERS/GETDEL/DEL），**无需扩展缓存端口**。仅新增 user 维度反向索引：

**user 维度**：`refresh_tokens:{userId}`（SET，成员 = refreshToken，TTL 与 refresh 记录同步）

- `TokenConstants` 新增 `REFRESH_TOKENS_PREFIX = "refresh_tokens:"`（与既有 `LOGIN_USER_TOKENS_PREFIX` 同模式放 SharedKernel）；
- `TokenService.StoreRefreshTokenAsync`：写入 refresh 记录的同时 `SetAddAsync(UserRefreshIndexKey(userId), refreshToken, expiry)`；
- `TokenService.RedeemRefreshTokenAsync`（GETDEL 兑换成功后）：`SetRemoveAsync` 移除旧成员（轮换语义：旧 refresh 出索引，新 refresh 经 Store 入索引）；
- `ITokenService` **纯新增**方法 `RevokeRefreshTokenAsync(string refreshToken)`：GETDEL 删 refresh 记录 → 删 `access_refresh:` 反向键 → 移除 user 索引成员（签名纯新增，不破坏既有实现；`RevokeAsync` 内部复用该方法统一清理路径）；
- `UserSessionManager.RevokeByUserAsync`：在现有会话遍历之后，追加遍历 `refresh_tokens:{userId}`：逐成员调用 `tokenService.RevokeRefreshTokenAsync`（陈旧成员顺手清理，与现有索引清理同模式）。

**键成本**：每个活跃 refresh 新增 1 个 Redis 集合成员，量级 = 活跃会话数，可忽略。

**双跑期说明**：反向键为 .NET 侧私有键，Java 端（Redisson）不识别、不互操作，不影响双跑；相应地，Java 端签发会话的 refresh 不在本索引内，切流完成前 `RevokeByUserAsync` 对 Java 会话的清理语义与现状一致（由 Java 端自行治理），`cutover-runbook.md` 补充一行说明即可。

**refresh 轮换一致性核对**：`RefreshTokenCommandHandler` 轮换时旧 refresh 经 Redeem 出索引、新 refresh 经 Store 入索引，快照内 `RefreshToken` 字段同步更新（`AuthHandlers.cs:86-97`），`RefreshByUserAsync` 保留令牌三元组（`UserSessionManager.cs:75-77`）不触碰索引——各路径已闭环，无需额外改动。

### 4.3 验证

- **扩展现有测试**（不新建文件，避免与 `TokenServiceTests` / `UserSessionManagerTests` 重叠）：
  - `TokenServiceTests` 补用例：Store 后 user 索引含成员；Redeem 后成员移除；`RevokeRefreshTokenAsync` 清记录 + 双向键 + 索引成员；
  - `UserSessionManagerTests` 补用例：仅存孤儿 refresh（无会话）时 `RevokeByUserAsync` 后 `refresh_token:*` 与 user 索引全部清空。
- 集成冒烟：登录 → 等会话过期（测试用短 TTL 配置）→ 改密 → 用旧 refresh 调 `/auth/refresh` 应 401。

---

## 5. P1 — clientid 必传（S3）

### 5.1 现状

`AuthenticationExtensions.cs:114` 与 `ClientIdCheckMiddleware.cs:39` 均为 `!string.IsNullOrEmpty(headerClientId) && headerClientId != tokenClientId` —— 缺失即跳过，一致性校验成为可选防线。源端 `SecurityConfig` 拦截器对缺失 clientid 直接拒绝。

### 5.2 设计

**收敛到 `ClientIdCheckMiddleware` 单点强制**（`OnTokenValidated` 内的比对保留现状，作为纵深防御第二层，不重复强制）：

1. 已认证请求且 token 含 `clientid` claim 时：header 与 query 均未携带 clientid → 拒绝（HTTP 200 + `{"code":403, "msg":"客户端id不能为空"}`，文案对齐源端）；
2. 匿名请求（`IsAuthenticated != true`）与 token 无 clientid claim 的请求维持现有跳过逻辑不变。

**前端现状核对（2026-11-20）**：alova 实例已全局注入 `ClientID` header（`frontend/admin/src/utils/http/index.ts:107`，HTTP 头大小写不敏感），SSE URL 已追加 clientid query（`src/utils/message.ts:21`），`/resource/message/close`、`/resource/message/box` 走 alova 实例天然带头——**无需前端改动，无需豁免通道**（原方案的 `ClientCheck:SkipPaths` 属冗余设计，已删除；项目未发布，不存在需兼容的存量连接）。

> **2026-11-21 更新**：SSE 前端已改为 `fetch` 流式读取（`src/utils/sse/`），令牌走 `Authorization` 头、`clientid` 走 Query；
> `/resource/message/close` 已下线（客户端 abort + `RequestAborted` 收口）。详见 `sse-push-remediation-plan.md` v2。

**MCP 端点说明**：`Ai:McpAllowAnonymous=false`（默认）时 `/mcp` 要求认证，MCP 客户端（Streamable HTTP）支持自定义请求头，接入时需配置 `clientid` header；`Ai:McpAllowAnonymous=true` 时端点匿名，不受本改动影响。

### 5.3 验证与风险

- **契约门禁**：ContractTests 黄金报文为对象序列化 diff（不发 HTTP 请求），OpenAPI schema 不因本改动变化——**无基线风险**；
- 离线 IntegrationTests 新增 `ClientIdCheckMiddlewareTests` 用例：缺失拒绝、缺失但带 query 时以 query 为准（放行且一致）、携带不匹配值拒绝、匿名请求不受影响；
- 手工冒烟：plus-ui 登录、SSE 消息推送全流程回归。

---

## 6. P2 — 低危加固项（S4 打包）

| 项 | 位置 | 改动 | 说明 |
|---|---|---|---|
| S4.1 Revoke 顺序 fail-closed | `TokenService.RevokeAsync` | 读会话后**先删 refresh 记录再删会话**（P1(S2) 重构 `RevokeAsync` 复用 `RevokeRefreshTokenAsync` 时自然达成） | 缩小 TOCTOU 窗口：即使中途失败，refresh 已不可用（安全方向偏移）。彻底原子化需 Lua 脚本端口，成本高于收益，不做 |
| S4.2 fail-open 可配置 | `ClientIdCheckMiddleware.cs:51-56` | 新增 `ClientCheck:FailOpen`（默认 true 保持现状） | 策略读取失败时按开关决定放行或拒绝；配置了 IP 白名单的敏感 clientid 可设 false |
| S4.3 注释失实修正 | `PermissionAuthorizationFilter.cs:14` | "已由 JwtBearer OnTokenValidated 填充" → "已由 CurrentUserScopeMiddleware 写入环境值（OnTokenValidated 仅交接 Items）" | 防止维护者按错误注释在认证事件内读环境值 |
| ~~S4.4 标注冲突检测~~ | `tests/RuoYi.ArchTests` | **已存在，无需实施** | `AuthorizationArchitectureTests.匿名端点不得携带权限特性` 已覆盖 `[AllowAnonymous]` 与 `RequirePermission`/`RequireRole` 并存的检测（2026-11-20 复核确认） |
| S4.5 `RevokeByUserAsync` 遍历原子性 | `UserSessionManager.cs:26-34` | 不改 | 遍历期间并发 refresh 的新 token 漏撤概率极低且 refresh 有效期兜底（S2 修复后改密/停用场景已闭环），记录为已知限制 |

---

## 7. 测试与交付门禁

**每步交付必须全绿**（仓库无 CI，本地门禁即唯一把关）：

    dotnet build backend/RuoYi.Net.slnx
    dotnet test backend/tests/RuoYi.ArchTests
    dotnet test backend/tests/RuoYi.ContractTests
    dotnet test backend/tests/RuoYi.UnitTests           # 含 TokenServiceTests/UserSessionManagerTests 扩展用例
    dotnet test backend/tests/RuoYi.Modules.Demo.Tests
    dotnet test backend/tests/RuoYi.Modules.Workflow.Tests
    dotnet test backend/tests/RuoYi.IntegrationTests --filter "<离线清单 + ForwardedHeadersTests + ClientIdCheckMiddlewareTests>"

新增集成测试（`ForwardedHeadersTests`、`ClientIdCheckMiddlewareTests`）须同步加入 `backend/tools/gate.ps1` 的离线清单。

**分层合规自查**：本方案全部改动落在既有层内——配置模型与中间件在 `RuoYi.Api`（表示层）、`TokenConstants` 在 `SharedKernel`、`TokenService`/`UserSessionManager` 在 `Infrastructure`、`ITokenService.RevokeRefreshTokenAsync` 为 Contracts 纯新增方法（不破坏既有签名），不触碰 ArchTests 既有依赖方向。

**手工冒烟清单**（P0/P1 全部完成后）：

1. YARP 网关场景：登录日志 IP 为真实客户端 IP；伪造 XFF 无效；
2. plus-ui 登录 → SSE 接收消息 → 登出（SSE 收 revoked 即断）；
3. 改密后旧 refresh 兑换被拒；停用用户后全部凭证失效；
4. 不带 clientid 的已认证请求被拒；SSE 连接正常。

---

## 8. 风险与回滚

| 风险 | 影响 | 缓解 |
|---|---|---|
| P0：`Web:KnownProxies` 配置遗漏 | 生产经网关时 IP 显示为网关地址，限流按网关聚合（可用性退化，安全不退化） | 部署文档/`cutover-runbook.md` 明确配置项；配置错误不引入漏洞 |
| P1(S2)：Redis 键量增加 | 每活跃 refresh +1 集合成员 | 量级=活跃会话数，可忽略；TTL 自动回收 |
| P1(S3)：个别客户端不带 clientid | 升级后 403 | 前端已全局携带（header + SSE query）；MCP 客户端接入时配置 clientid header |
| P1(S2)：`ITokenService` 新增方法 | Contracts 接口变更 | 纯新增方法，所有既有实现（TokenService、测试替身）同步补充，无破坏性 |

**回滚**：四个交付单元相互独立，任一步出问题按单元 revert，不影响其余修复。P0 回滚 = 移除 `UseForwardedHeaders` 调用（三处 IP 收口代码可保留，行为退回直连语义）。

---

## 9. 工作量评估

| 单元 | 涉及文件数 | 复杂度 |
|---|---|---|
| P0（S1） | 4（Program.cs + 三处收口）+ 1 测试 + gate.ps1 清单 | 低 |
| P1（S2） | 4（TokenConstants/ITokenService/TokenService/UserSessionManager）+ 2 测试扩展 | 中 |
| P1（S3） | 1（ClientIdCheckMiddleware）+ 1 测试 + gate.ps1 清单 | 低 |
| P2（S4） | 3（RevokeAsync 顺序随 S2 达成 + FailOpen 开关 + 注释修正） | 低 |

全部完成后，建议在 `docs/auth-hardening-plan.md` 追加"v2 修订记录"章节引用本方案，保持文档索引一致性。