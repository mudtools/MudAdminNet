# 鉴权与授权模块加固方案（auth-hardening-plan）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

> 适用范围：`backend/` 鉴权链（JWT + Redis 会话 + refresh）与授权链（功能权限 + 数据权限）。
> 上位约定：`backend/AGENTS.md` 分层/CQRS/事务硬约束；冲突时以本文细则为准。
> 交付门槛：四套门禁全绿（ArchTests / UnitTests / Modules.Demo.Tests / 离线 IntegrationTests），新增测试随各阶段落地。
> 无数据库 Schema 变更：全部新增状态存 Redis；`UseAutoSyncStructure(false)` 不变。

## 1. 目标

1. 鉴权链保证「JWT 校验与会话校验作用于同一凭证」，refresh 单次使用原子化，权限撤销即时生效。
2. 授权链保证「停用即收权」「数据范围按实际授予菜单的角色计算」「非法数据范围默认拒绝」。
3. 为上述不变量建立测试防护：认证事件层、令牌服务、权限装配、数据范围解析全部有直接测试。

## 2. 处置总表

| 编号 | 缺陷                                                         | 最终规则                                                        | 阶段 | 核心测试                                        |
| ---- | ------------------------------------------------------------ | --------------------------------------------------------------- | ---- | ----------------------------------------------- |
| A1   | 两处 token 提取不一致（Cookie 失效 / Query+Header 身份混淆） | 提取一次、全链复用（§3.1）                                      | P0   | AuthenticationExtensionsTests                   |
| A2   | refresh 兑换 GET→REMOVE 非原子，可重放                       | `ICacheStore.TakeAsync`（GETDEL）原子兑换（§3.2）               | P1   | TokenServiceTests                               |
| A3   | 停用/改密/改角色后在线会话不失效、快照不刷新                 | 用户→令牌索引 + `IUserSessionManager` 同步撤销/刷新（§3.3）     | P1   | UserSessionManagerTests + 命令钩子断言          |
| A4   | access 过期后 refresh 必然失败，长 TTL 形同虚设              | refresh 以 refresh 记录为准，会话缺失按 UserId 重建快照（§3.4） | P1   | RefreshTokenCommandHandlerTests                 |
| A5   | 匿名放行仅靠控制器记得标 `[Authorize]`，无门禁               | FallbackPolicy 默认要求认证 + ArchTests 门禁（§3.5）            | P0   | ArchTests + 匿名端点回归                        |
| A6   | `RequireRole` 缺 ALL 模式（源 `@SaCheckRole(mode=ALL)`）     | 特性补 `Mode`，过滤器与 Checker 支持 HasAllRoles（§3.6）        | P1   | PermissionFilterTests 扩展                      |
| A7   | 超管判定双来源（`IsSuperAdmin` vs Checker 内嵌 roleKey）     | 唯一来源 `LoginUser.IsSuperAdmin`，Checker 纯集合化（§3.7）     | P1   | PermissionCheckerTests + SensitivePipelineTests |
| A8   | `CurrentUserScopeMiddleware` 注释机制描述错误                | Items 交接 + 请求起点写入 Ambient（§3.8）                       | P2   | CurrentUserScopeMiddlewareTests                 |
| A9   | 强踢/登出后已建立 SSE 连接继续收推送                         | 撤销广播 `session-revoked`，SSE 按令牌关闭（§3.9）              | P2   | PushSseTests 扩展                               |
| B1   | 权限装配不过滤停用角色/菜单                                  | 装配仅取启用角色与启用菜单（§4.1）                              | P0   | LoginUserBuilderTests                           |
| B2   | `DataScopeRoleMap` 退化为全权限→全角色，数据范围越权         | 权限码→实际授予该菜单的角色子集（§4.2）                         | P0   | LoginUserBuilderTests                           |
| B3   | 未知 data_scope 回退放行（fail-open）；注释与实现相反        | 逐角色条件 OR 合成，非法编码该角色条件恒假（§4.3）              | P1   | DataPermissionExtensionsTests                   |
| B4   | CUSTOM 只取首角色部门，多角色并集丢失；混合范围取最宽近似    | 同 B3 逐角色 OR 合成，精确对齐源并集语义（§4.3）                | P1   | DataPermissionExtensionsTests                   |
| B5   | `DEPT_AND_CHILD` 分支 `DeptId!.Value` 空引用 500             | 无部门用户该角色条件恒假（§4.3）                                | P1   | DataPermissionExtensionsTests                   |
| B6   | `GetDeptAndChildAsync` 每次全表拉部门                        | HybridCache + 全局版本号失效（§4.4）                            | P2   | DataScopeServiceTests                           |

## 3. 鉴权侧设计

### 3.1 A1 令牌提取单一事实来源

`AuthenticationExtensions`（`hosts/RuoYi.Api/Authentication/AuthenticationExtensions.cs`）：

- `OnMessageReceived`：`ExtractToken`（Query → Header → Cookie，去 Bearer 前缀）结果写入 `HttpContext.Items[TokenConstants.AUTHENTICATION]`，再赋 `context.Token`。
- `OnTokenValidated`：**只从 Items 读取** rawToken，删除现有 Header→Query 重提取逻辑。JWT 签名/有效期校验与 Redis 会话校验、clientid 校验从此作用于同一凭证；Cookie 通道恢复可用。
- `OnTokenValidated` 校验通过后把 `LoginUser` 交接在 `HttpContext.Items[TokenConstants.LOGIN_USER_KEY]`，由 `CurrentUserScopeMiddleware` 在请求作用域起点写入 `CurrentUserAmbient`（§3.8）。不在认证事件内直接写 AsyncLocal：异步方法内的写入不会上溯到调用方，下游管道读不到。
- `ExtractToken` 保持 public（`AuthController.Logout` 复用），顺序与前缀语义不变。
- clientid 一致性校验逻辑不变（头存在且与 claim 不一致即 Fail），因凭证统一后自然对齐。claim 从 `context.Principal.FindFirst` 读取、`JwtSecurityToken` 强转仅作兜底：.NET 10 JwtBearer 默认 `JsonWebTokenHandler`，`SecurityToken` 是 `JsonWebToken` 而非 `JwtSecurityToken`，直接强转得 null 会误杀所有带 clientid 头的请求（冒烟实测缺陷，已修复并补 JsonWebToken 形态回归测试）。

### 3.2 A2 refresh 原子兑换

- `ICacheStore`（`Api.Contracts/Caching/ICacheStore.cs`）新增：

  ```csharp
  /// <summary>原子读取并删除（GETDEL 语义）；key 不存在返回 null</summary>
  Task<T?> TakeAsync<T>(string key, CancellationToken ct = default);
  ```

- `RedisService`（`Infrastructure/Caching/RedisService.cs`）实现：等价 Lua 原子脚本（脚本内 `GET`+`DEL`）+ 现有反序列化约定。不用原生 `GETDEL`/`StringGetDeleteAsync`：该命令 Redis 6.2+ 才有，本地冒烟环境 Redis 5.0.14 报 `ERR unknown command`；Lua 脚本在 5.x/6.x/7.x 语义一致且同样原子。
- `TokenService.RedeemRefreshTokenAsync` 改为单次 `TakeAsync`；并发双兑换仅一方拿到记录。
- 测试用 Fake 缓存同步实现 `TakeAsync`（字典移除即返回）。

### 3.3 A3 会话即时撤销与快照刷新

**令牌索引**（Redis，无新表）：

- 键 `login_user_tokens:{userId}`（SET，成员为 accessToken）。
- `TokenService.SaveSessionAsync` 追加 SADD 并刷新索引 TTL ≥ 会话 TTL；`RemoveSessionAsync`/`RevokeAsync` 追加 SREM。
- `ICacheStore` 增补集合三方法（对应源 RedisUtils setCacheSet 语义）：`SetAddAsync` / `SetRemoveAsync` / `SetMembersAsync`。

**新端口** `IUserSessionManager`（`Api.Contracts/Auth/`，实现 `Infrastructure/Identity/UserSessionManager`）：

```csharp
public interface IUserSessionManager
{
    /// <summary>撤销用户全部会话与 refresh（停用/改密/删除）</summary>
    Task RevokeByUserAsync(long userId, CancellationToken ct = default);

    /// <summary>重建用户全部会话的权限快照，保留 Token/RefreshToken/ExpireTime（授权变更）</summary>
    Task RefreshByUserAsync(long userId, CancellationToken ct = default);

    /// <summary>撤销持有指定角色的全部用户会话（角色停用/删除）</summary>
    Task RevokeByRoleAsync(long roleId, CancellationToken ct = default);

    /// <summary>刷新持有指定角色的全部用户快照（角色菜单/数据范围变更）</summary>
    Task RefreshByRoleAsync(long roleId, CancellationToken ct = default);
}
```

实现依赖 `ICacheStore`（索引）+ `ITokenService` + `IFreeSql`（sys_user / sys_user_role）+ `ILoginUserBuilder`（重建快照）。按角色操作先查 `sys_user_role` 得用户集再逐用户执行。

**命令钩子**（Application 层 Handler 注入端口，仓储保存成功后同步调用）：

| 命令                                                                                                                | 动作                             |
| ------------------------------------------------------------------------------------------------------------------- | -------------------------------- |
| ChangeSysUserStatus（停用）/ DeleteSysUser / ResetSysUserPwd / ChangeSysUserPwd                                     | `RevokeByUserAsync`              |
| UpdateSysUser（部门/角色变更）/ InsertSysUserAuth / CancelSysUserAuth / CancelAllSysUserAuth / SelectAllSysUserAuth | `RefreshByUserAsync`（目标用户） |
| UpdateSysRolePermission / UpdateSysRole（数据范围变更）                                                             | `RefreshByRoleAsync`             |

角色停用/删除不挂 `RevokeByRoleAsync` 钩子：源端语义下「角色已分配用户则禁止停用/删除」的前置校验使该路径不可达（挂了即死代码）；端口能力保留，供未来放开前置校验时使用。启用用户不撤销（ChangeSysUserStatus 仅停用分支触发）。

时序规则：Redis 操作不参与数据库事务，在 Handler 内仓储保存后调用。事务回滚时撤销已发生——方向 fail-safe（用户重新登录即可），接受；刷新类操作最坏短暂反映未提交授权，提交后下一次刷新纠正。不采用领域事件异步路径：outbox 中继延迟会破坏「停用即收权」的即时性。

### 3.4 A4 refresh 兑换语义

`RefreshTokenCommandHandler`（`Application/Auth/AuthHandlers.cs`）最终规则：

1. `TakeAsync` 兑换 refresh 记录，失败 → `NotLoginException("刷新令牌无效或已使用")`。
2. `LoadSessionAsync(info.AccessToken)` 命中 → 沿用会话快照轮换（现有逻辑）。
3. 会话缺失（access 已过期）→ 按 `info.UserId` 查 `SysUser`：不存在或停用 → `NotLoginException("登录已过期，请重新登录")`；否则 `ILoginUserBuilder.BuildAsync` 重建**新鲜快照**后轮换。`RefreshTokenExpiresSeconds` 自此真实生效，且刷新顺带纠正快照陈旧。
4. 轮换顺序保持：删旧会话 → 存新会话 → 存新 refresh（A3 索引随 SaveSession/RemoveSession 自动维护）。

依赖调整：Handler 增注 `IFreeSql` 违反 Application 禁 ORM——重建能力收口到 `IUserSessionManager` 新增方法 `Task<LoginUser?> RebuildAsync(long userId, string? clientKey, CancellationToken ct)`，Handler 只依赖端口。

### 3.5 A5 默认认证 + 门禁

- `AuthenticationExtensions.AddAuthorization` 改为：

  ```csharp
  services.AddAuthorization(options =>
      options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
  ```

- 匿名端点显式 `[AllowAnonymous]` 清单（落地时逐一核对）：AuthController 的 login/logout/refresh/register/binding、CaptchaController、ResourceCodeController、`/health`（已有）；开发态 `MapOpenApi`/`MapScalarApiReference` 追加 `.AllowAnonymous()`。OSS 静态文件走中间件不受影响；SSE 已 `[Authorize]`。
- ArchTests 新增门禁：标注 `[AllowAnonymous]` 的 Action/Controller 不得同时携带 `RequirePermissionAttribute`/`RequireRoleAttribute`（防"匿名+权限特性"静默放行组合）。

### 3.6 A6 RequireRole ALL 模式

- `RequireRoleAttribute`（`SharedKernel/Web`）增 `PermissionMode Mode { get; set; } = PermissionMode.Any`。
- `PermissionChecker` 增 `HasAllRoles`（纯集合 ALL 语义）。
- `PermissionAuthorizationFilter` 角色分支按 `attr.Mode` 分派 Any/All。
- `GenTemplates` 若生成角色特性模板，同步支持 Mode 参数。

### 3.7 A7 超管判定唯一来源

- `PermissionChecker.HasAnyRole` 移除内嵌 `SUPER_ADMIN` roleKey 放行，三个方法均为纯集合逻辑（`*:*:*` 通配属权限集合语义，保留）。
- 超管豁免统一由调用点先判 `LoginUser.IsSuperAdmin`：
  - `PermissionAuthorizationFilter` 已有早退，不变。
  - `SensitiveConverter`（`Api/Serialization/Json/SensitiveConverter.cs:71`）角色/权限判定前补 `user.IsSuperAdmin` 豁免，保持超管脱敏豁免行为不变。
- `LoginUser.IsSuperAdmin` 三条件规则不变，为全系统唯一来源。

### 3.8 A8 上下文作用域中间件

最终机制：认证事件（OnTokenValidated）把 `LoginUser` 交接在 `HttpContext.Items[TokenConstants.LOGIN_USER_KEY]`；`CurrentUserScopeMiddleware` 在请求作用域起点读取 Items 并写入 `CurrentUserAmbient`（AsyncLocal 随 ExecutionContext 向下流动，下游过滤器/AOP/持久化回调可读），`finally` 中 `Clear()` 收口。不在认证事件内直接写 AsyncLocal——异步方法内的写入不会上溯到 await 调用方，下游管道读不到（实测证实）。中间件必须位于认证/授权之后、防重复提交与操作日志之前。

### 3.9 A9 撤销联动 SSE

- `UserSessionManager` 撤销路径经 `IPubSubBus`（`Api.Contracts/Caching`）发布主题 `session-revoked`，载荷 `{ userId, token }`（逐令牌）。
- `SseSessionManager`（Api/Push）订阅该主题，按 (userId, token) 关闭匹配连接；跨节点经 Redis 广播天然覆盖。
- `IPushSessionManager` 增 `CloseByTokenAsync(long userId, string token)`；`NullPushSessionManager` 空实现。

## 4. 授权侧设计

### 4.1 B1 权限装配状态过滤

`LoginUserBuilder`（`Infrastructure/Identity/LoginUserBuilder.cs`）最终规则：

- 角色查询追加 `r.Status == SystemConstants.NORMAL`（del_flag 由全局过滤器负责）。
- 菜单权限查询追加菜单 `m.Status == NORMAL`，且关联角色限定为上述启用角色集。
- `isAdmin`：`userId == SUPER_ADMIN_USER_ID` 或**启用**角色含 superadmin roleKey；停用的 superadmin 角色不再授予 `*:*:*`。
- `Roles` / `RolePermission` / `DataScopeRoleMap` 全部基于启用角色集构建。
- 与 GetRouters 的停用角色过滤（`SysMenuQueryHandlers.cs:117`）语义对齐：前端菜单与 API 权限同进同退。

### 4.2 B2 DataScopeRoleMap 精确映射

构建规则改为「权限码 → 实际授予该菜单的角色子集」：

- 查询启用角色的 `sys_role_menu × sys_menu`（perms 非空、菜单启用），按 `perms` 分组聚合 roleId。
- 超管：数据权限整体豁免（`IsAdmin` 早退），映射可置空。
- 效果：角色 A（持 `system:user:list`，SELF）+ 角色 B（不持该菜单，ALL）→ 该权限码仅 A 参与，范围 SELF，越权消除。

### 4.3 B3/B4/B5 数据范围逐角色 OR 合成

`DataPermissionExtensions`（`Infrastructure/Persistence/DataPermission`）重构为源 PlusDataPermissionHandler 的精确语义：

**参与角色**：`DataScopeRoleMap[permissionKey]`（命中且非空）；未命中回退用户全部角色（装配已过滤停用）；无角色 → 不拦截（与源一致）。

**逐角色条件**（每个参与角色独立生成，角色间 OR）：

| DataScope                 | 条件                                                                     |
| ------------------------- | ------------------------------------------------------------------------ |
| ALL(1)                    | 恒真 → 整体短路，不拦截                                                  |
| CUSTOM(2)                 | `dept IN GetRoleCustomAsync(roleId)`；空集 → 恒假                        |
| DEPT(3)                   | `dept = user.DeptId`；DeptId 为 null → 恒假                              |
| DEPT_AND_CHILD(4)         | `dept IN GetDeptAndChildAsync(user.DeptId)`；DeptId 为 null → 恒假（B5） |
| SELF(5)                   | `userCol = user.UserId`                                                  |
| DEPT_AND_CHILD_OR_SELF(6) | 部门子树 OR 本人                                                         |
| 空/非法编码               | 该角色条件恒假（fail-closed，B3）                                        |

**实现要点**：

- 异步预取：参与角色中 CUSTOM 的部门集、子树部门集各查一次（子树按 user.DeptId 去重），随后同步合成表达式。
- 复用现有 `ContainsIn` / `Equal` / `DeptAndChildOrSelf` / `ExpressionRebinder`；新增恒假/恒真与 `OrElse` 合成辅助。
- `ApplyDeptDataPermissionAsync`（仅部门列模板）同步改造：SELF 与非法编码该角色条件恒假、DEPT_AND_CHILD_OR_SELF 退化为部门子树，其余语义同上。
- 删除 `ResolveScope` 的 min-scope 近似与错误注释；「取最严格」表述废止，最终规则即上表逐角色 OR。
- 超管/匿名早退不变。

### 4.4 B6 部门子树缓存

`DataScopeService.GetDeptAndChildAsync`：

- HybridCache 缓存，键含全局版本号 `datascope:dept:ver`（`ICacheStore.GetAsync<long>`）。
- 部门写命令（Add/Update/Delete SysDept）成功后 `IncrementAsync("datascope:dept:ver")`——版本递增即整体失效，无需逐祖先链精确逐出。
- `GetRoleCustomAsync` 为单表索引查询，不缓存。

## 5. 新增/变更构件清单

| 构件                                                                   | 位置                                      | 动作                                                  |
| ---------------------------------------------------------------------- | ----------------------------------------- | ----------------------------------------------------- |
| `ICacheStore.TakeAsync/SetAddAsync/SetRemoveAsync/SetMembersAsync`     | Api.Contracts/Caching                     | 新增方法                                              |
| `RedisService`                                                         | Infrastructure/Caching                    | 实现上述方法（GETDEL / SADD / SREM / SMEMBERS）       |
| `IUserSessionManager`                                                  | Api.Contracts/Auth                        | 新增端口（含 `RebuildAsync`）                         |
| `UserSessionManager`                                                   | Infrastructure/Identity                   | 新增实现；`InfrastructureExtensions` 注册 Scoped      |
| `TokenService`                                                         | Infrastructure/Identity                   | 索引维护 + TakeAsync 兑换                             |
| `AuthenticationExtensions`                                             | Api/Authentication                        | Items 单一提取 + FallbackPolicy                       |
| `RefreshTokenCommandHandler`                                           | Application/Auth                          | 会话缺失重建路径                                      |
| `LoginUserBuilder`                                                     | Infrastructure/Identity                   | 状态过滤 + 精确映射                                   |
| `DataPermissionExtensions`                                             | Infrastructure/Persistence/DataPermission | 逐角色 OR 合成                                        |
| `DataScopeService`                                                     | Infrastructure/Persistence/DataPermission | 版本化缓存                                            |
| `RequireRoleAttribute` / `PermissionChecker`                           | SharedKernel                              | Mode / HasAllRoles / 去内嵌超管                       |
| `PermissionAuthorizationFilter` / `SensitiveConverter`                 | Api                                       | 角色 Mode 分派 / 超管豁免收口                         |
| `IPushSessionManager` / `SseSessionManager` / `NullPushSessionManager` | Contracts/Push、Api/Push、Infrastructure  | CloseByTokenAsync + 撤销订阅                          |
| 系统命令 Handler（§3.3 表）                                            | Application/System                        | 注入 `IUserSessionManager` 钩子                       |
| `GenTemplates`                                                         | Application/Tool                          | 核对无影响：模板不生成角色特性/数据权限调用，无需改动 |

分层核对：新端口全部落 Contracts；Application 不出现 ORM/Redis 类型；`UserSessionManager` 在 Infrastructure 内使用 IFreeSql 合规；宿主无新增装配以外的改动。

## 6. 测试计划

### 6.1 新增测试文件

| 文件                              | 套件                                                            | 关键用例                                                                                                                                                                               |
| --------------------------------- | --------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `TokenServiceTests`               | UnitTests                                                       | claims 对齐；TakeAsync 单次兑换（并发双取仅一方成功）；Revoke 清会话+refresh+索引；SaveSession 维护索引                                                                                |
| `RefreshTokenCommandHandlerTests` | UnitTests                                                       | 轮换后旧会话失效；refresh 重放拒绝；会话缺失按 UserId 重建；停用/不存在用户拒绝                                                                                                        |
| `LogoutCommandHandlerTests`       | UnitTests                                                       | 无令牌幂等；Revoke 调用                                                                                                                                                                |
| `UserSessionManagerTests`         | UnitTests                                                       | 按用户/角色撤销与刷新；快照保留 Token/RefreshToken/ExpireTime；索引缺失容错                                                                                                            |
| `PermissionCheckerTests`          | UnitTests                                                       | Any/All 权限与角色；`*:*:*` 通配；纯集合语义（无内嵌超管）                                                                                                                             |
| `DataPermissionExtensionsTests`   | UnitTests                                                       | 逐角色 OR：CUSTOM 并集、混合范围并集、非法编码恒假、null DeptId 恒假、超管/匿名豁免、仅部门列模板退化；表达式编译后对内存对象断言（IDataScopeService 用替身）                          |
| `LoginUserBuilderTests`           | UnitTests（SQLite 临时库，复用 FlowEngineSqliteTests 基建模式） | 停用角色不授权；停用菜单不授权；停用 superadmin 角色非超管；DataScopeRoleMap 按菜单归属；超管通配                                                                                      |
| `DataScopeServiceTests`           | UnitTests（SQLite）                                             | 祖级链子树；自定义部门；版本递增后缓存失效                                                                                                                                             |
| `AuthenticationExtensionsTests`   | IntegrationTests（离线）                                        | ExtractToken 顺序与前缀；OnTokenValidated 与 OnMessageReceived 同凭证（含 Cookie-only 成功、Query+Header 不同值不再错位）；会话缺失 Fail；clientid 不一致 Fail；OnChallenge 200+401 体 |
| `CurrentUserScopeMiddlewareTests` | IntegrationTests（离线）                                        | 正常/异常路径结束后 Ambient 为 null                                                                                                                                                    |

### 6.2 扩展既有测试

- `PermissionFilterTests`：All 权限模式、RequireRole ALL/Any、超管全通、通配权限、多特性叠加。
- `SysRoleUserMenuTests`：§3.3 各命令钩子断言（替身 `IUserSessionManager` 验证 Revoke/Refresh 调用与参数）；GetRouters 停用角色过滤。
- `SensitivePipelineTests`：超管豁免收口后行为不变回归。
- `PushSseTests`：撤销主题触发连接关闭。
- `ArchTests`：AllowAnonymous 与权限特性互斥门禁。
- 离线 IntegrationTests 过滤清单（AGENTS.md 命令）追加 `AuthenticationExtensionsTests|CurrentUserScopeMiddlewareTests`。

## 7. 实施顺序与验收

**P0（安全阻断项）**：A1 → B1 → B2 → A5。每项随附测试；完成后四套门禁全绿。
**P1（语义完备项）**：A2 → A3 → A4 → B3/B4/B5 → A6 → A7。A3 索引与端口先行，命令钩子随后；B3 重构与 DataPermissionExtensionsTests 同提交。
**P2（体验与性能项）**：A8 → A9 → B6 → 模板同步。

每阶段验收：

1. `dotnet build RuoYi.Net.slnx` 0 error（不修无关 warning）。
2. 四套门禁全绿；新增测试全部通过且覆盖处置表对应行。
3. 手工冒烟（本机 Aspire 或 Api + MySQL/Redis）：登录 → 带权限请求 → 停用角色后原令牌立即 401 → refresh 轮换 → 登出后 refresh 不可用。

兼容性说明：

- 会话键前缀与 LoginUser 序列化约定不变，网关双跑期 Java 侧不受影响；新增 Redis 键（令牌索引、版本号、撤销主题）均为增量。
- FallbackPolicy 上线前必须完成 §3.5 匿名清单核对，漏标即 401——以离线集成测试 + 冒烟覆盖。
- 前端无契约变更（错误码/响应体约定不变），无需前端改动。

## 8. 执行状态（2026-11-19 回写）

**全部任务已完成**，四套门禁全绿：ArchTests 36 / UnitTests 330 / Modules.Demo.Tests 22 / 离线 IntegrationTests 83（过滤清单含 AuthenticationExtensionsTests、CurrentUserScopeMiddlewareTests、SensitivePipelineTests、RepeatSubmitMiddlewareTests）。在线冒烟六项判据全部通过（见本节末执行记录）。

| 编号     | 状态          | 落地载体                                                                                                                 |
| -------- | ------------- | ------------------------------------------------------------------------------------------------------------------------ |
| A1       | ✅ 完成       | AuthenticationExtensions Items 单一提取 + LoginUser Items 交接；AuthenticationExtensionsTests                            |
| A2       | ✅ 完成       | ICacheStore.TakeAsync（GETDEL）+ RedisService 实现；TokenServiceTests                                                    |
| A3       | ✅ 完成       | 令牌索引 SET + UserSessionManager + 命令钩子；UserSessionManagerTests、SysSessionHookTests                               |
| A4       | ✅ 完成       | RefreshTokenCommandHandler 会话缺失经 RebuildAsync 重建；RefreshTokenCommandHandlerTests                                 |
| A5       | ✅ 完成       | FallbackPolicy + 匿名清单核对 + ArchTests 互斥门禁；匿名端点回归                                                         |
| A6       | ✅ 完成       | RequireRoleAttribute.Mode + HasAllRoles + 过滤器分派；PermissionFilterTests 扩展                                         |
| A7       | ✅ 完成       | Checker 纯集合化 + SensitiveConverter 超管豁免收口；PermissionCheckerTests、SensitivePipelineTests                       |
| A8       | ✅ 完成       | CurrentUserScopeMiddleware 改为 Items→Ambient 请求起点写入（§3.8）；CurrentUserScopeMiddlewareTests                      |
| A9       | ✅ 完成       | session-revoked 主题逐令牌广播 + SseSessionManager 订阅关闭；PushSseTests 扩展、UserSessionManagerTests 广播断言         |
| B1       | ✅ 完成       | LoginUserBuilder 启用角色/菜单过滤；LoginUserBuilderTests                                                                |
| B2       | ✅ 完成       | DataScopeRoleMap 权限码→授予角色子集；LoginUserBuilderTests                                                              |
| B3/B4/B5 | ✅ 完成       | DataPermissionExtensions 逐角色 OR 合成（ResolveScope 删除）；DataPermissionExtensionsTests                              |
| B6       | ✅ 完成       | DataScopeService 版本化 HybridCache + 部门写命令递增版本；DataScopeServiceTests、SysDeptPostCommandHandlerTests 版本断言 |
| 模板同步 | ✅ 核对无影响 | GenTemplates 不生成角色特性/数据权限调用，无需改动                                                                       |

实施偏差（均已融入上文最终规则）：

1. **A1 范围扩大**：实测 AsyncLocal 在异步认证事件内写入不上溯到调用方，故增加 LoginUser 经 Items 交接、中间件请求起点写入 Ambient 的机制（§3.1/§3.8），A8 由"改注释"升级为实际机制修正。
2. **A3 角色撤销钩子未挂接**：角色停用/删除被「已分配用户禁止」前置校验阻断，钩子不可达，按死代码不落地（§3.3）；`RevokeByRoleAsync` 端口能力与测试保留。
3. **A9 撤销载荷**：`SessionRevoked(UserId, Token)` record 落 `Api.Contracts/Push`，主题常量 `TokenConstants.SESSION_REVOKED_TOPIC`。

手工冒烟（需本机 MySQL/Redis 或 Aspire，亦可用 SQLite + 本地 Redis，命令与判据）：

```powershell
dotnet run --project hosts/RuoYi.Api   # 或 dotnet run --project hosts/RuoYi.AppHost
```

1. 登录拿 access/refresh → 带 access 请求受权限接口 → 200 且数据符合数据范围。
2. 停用该用户（或改密/删除）→ 原 access 立即 401；已建立的 SSE 连接收到 `event: message data: revoked` 后关闭。
3. 用旧 refresh 兑换 → 成功一次且轮换出新 refresh；同一旧 refresh 二次兑换 → 拒绝（单次使用）。
4. access 过期场景（会话 TTL 由 `Auth:AccessTokenExpiresSeconds` 控制，环境变量 `Auth__AccessTokenExpiresSeconds=5` 调短模拟；`Jwt` 节同名键只影响 JWT 自身 exp）→ refresh 兑换仍成功且快照为重建的新鲜权限。
5. 登出 → 会话与 refresh 均失效，refresh 兑换拒绝。
6. 部门增/改/删后 → 数据范围子树查询立即反映新结构（版本号失效）。

### 8.1 冒烟执行记录（2026-11-19，SQLite + 本地 Redis 5.0.14）

**结果：六项判据 29/29 全部通过。**

环境与方法：

- 建库播种：`backend/tools/SmokeSeed`（临时工具，不在 slnx）复用 `AddRuoYiInfrastructure` 取原始 `IFreeSql`，按 Api 同一套显式实体映射 `SyncStructure` 建表，播种部门 100/101/102、用户 admin/smoke(200,部门101)/smoke2(201,部门102)、角色 2（DataScope=4 本部门及以下）、菜单 1000（system:user:list）、客户端。
- Api 启动（SQLite 临时 PackageReference 冒烟后已移除）：

  ```bash
  FreeSql__Provider=sqlite FreeSql__ConnectionString="Data Source=.../tools/SmokeSeed/smoke.db" \
  Outbox__RelayEnabled=false ApiDecrypt__Enabled=false ASPNETCORE_URLS=http://127.0.0.1:5000 \
  dotnet run --project hosts/RuoYi.Api
  ```

- 脚本：`tools/SmokeSeed/out/smoke.mjs`（判据 1/2/3/5/6，19 项断言）；`smoke4.mjs`（判据 4，10 项断言，Api 追加 `Auth__AccessTokenExpiresSeconds=5 Jwt__AccessTokenExpiresSeconds=5` 重启）。

| 判据                               | 结果     | 关键证据                                                                                                           |
| ---------------------------------- | -------- | ------------------------------------------------------------------------------------------------------------------ |
| 1 登录→权限请求→数据范围           | ✅ 4/4   | smoke 仅见 userId=200；admin 见全部 3 用户                                                                         |
| 2 停用→立即 401 + SSE revoked      | ✅ 4/4   | 停用后原令牌即 401；SSE 收 `event: message / data: revoked`                                                        |
| 3 refresh 单次使用 + 轮换          | ✅ 3/3   | 兑换轮换成功；旧 refresh 重放 401「刷新令牌无效或已使用」                                                          |
| 4 access 过期→refresh 重建新鲜快照 | ✅ 10/10 | TTL=5s 过期后原令牌 401；过期后新增菜单并授权角色 2，refresh 重建的 scope/getInfo 权限含新权限码 smoke:fresh:check |
| 5 登出→会话与 refresh 均失效       | ✅ 3/3   | 登出后 access 401、refresh 兑换拒绝                                                                                |
| 6 部门写→子树缓存版本失效          | ✅ 5/5   | 预热仅见 200；新增子部门+用户后同一会话立即见新子树用户                                                            |

判据 4 时序要点：角色授权命令会即时刷新在线会话（`RefreshByRoleAsync`），故权限变更必须安排在会话过期**之后**，才能证明重建走 `RebuildAsync` 读新鲜 DB 快照而非沿用旧会话。

冒烟发现并已修复的两个真实缺陷（修复后四套门禁重跑全绿 36/330/22/83）：

1. **clientid 校验误杀全部带 clientid 头的请求**：.NET 10 JwtBearer 默认 `JsonWebTokenHandler`，`SecurityToken as JwtSecurityToken` 恒为 null → claim 读空 → 一致性校验必 Fail。改为从 `context.Principal` 读 claim（§3.1），补 JsonWebToken 形态一致/不一致回归测试 2 条（离线集成 81→83）。离线测试此前直接构造 `JwtSecurityToken` 未能暴露。
2. **Redis 5.x 无 GETDEL**：本地 Redis 5.0.14 兑换 refresh 报 `ERR unknown command GETDEL`。`TakeAsync` 改为等价 Lua 原子脚本（§3.2），单次使用原子性不变。
## 9. v2 修订记录（2026-11-20，auth-security-remediation-plan）

本方案 v1 落地后，对登录用户管理全链条（认证 → 会话 → 上下文 → 权限校验 → 会话治理）的复审结论与增量修复记录在 **`docs/auth-security-remediation-plan.md`**（独立 TDD，按 P0 → P1 → P2 交付），核心机制（AsyncLocal 作用域交接、JWT+Redis 双重校验、refresh 原子兑换、会话撤销 SSE 联动）经复核无需结构性重构。v2 增量与本方案的关系：

| 增量项 | 对本方案的修订                                                                 |
| ------ | -------------------------------------------------------------------------------- |
| S1 可信代理链 | IP 解析唯一权威收口为 ForwardedHeaders 中间件（`Web:KnownProxies`），本方案涉及的 IP 消费方（登录日志/操作日志/限流分区）一律改读 `Connection.RemoteIpAddress` |
| S2 refresh user 维度反向索引 | §3.3 `RevokeByUserAsync` 补齐 user → refresh 索引遍历，改密/停用对"会话已过期的离线设备"同样即时失效；`ITokenService` 纯新增 `RevokeRefreshTokenAsync` |
| S3 clientid 必传 | §3.1 的 clientid 一致性比对保留为纵深防御第二层，单点强制收敛到 `ClientIdCheckMiddleware`（缺失即 403，对齐源端"必传"语义） |
| S4 低危加固 | `RevokeAsync` 改为先删 refresh 再删会话（fail-closed 顺序）；策略读取失败按 `ClientCheck:FailOpen` 可配置；§3.1 注释失实同步修正 |

新增回归测试：`ForwardedHeadersTests`、`ClientIdCheckMiddlewareTests`（离线 IntegrationTests，已入 `tools/gate.ps1` 清单）；`TokenServiceTests`/`UserSessionManagerTests` 扩展 user 维度索引用例。双跑期边界（`refresh_tokens:*` 为 .NET 侧私有键，Java 端不互操作）见 `cutover-runbook.md`。
