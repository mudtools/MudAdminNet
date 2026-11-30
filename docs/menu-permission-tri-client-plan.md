# 菜单与角色权限三端适配方案

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v2.1（2026-11-28，v2.0 实施后复核复验并修复 6 处缺陷，见 §7.2） |
| 文档状态 | 代码已落地：后端五套测试 + 前端 lint/typecheck/test:unit 全绿；仅剩浏览器/真机验收（M5） |
| 文档定位 | 三端拆分后菜单管理与角色权限管理的现状诊断、方案修订与实施计划 |
| 产品依据 | `docs/frontend-split-implementation-plan.md` v2.2（F0~F4 已落地，三端已拆分） |
| 技术基线 | .NET 10 + FreeSql；Vue 3.5 + pnpm workspace（admin / home / app + 9 共享包） |
| 适用约束 | 项目未发布，不兼容旧数据，无过渡开关，一步到位重构 |
| 读者 | 产品、架构、前后端、测试 |

---

## 0. 审查结论（v2.0）

### 0.1 四视角结论

| 视角 | 结论 | 本文档采取的修订 |
| --- | --- | --- |
| 产品经理 | **问题真实存在，但 v1.0 高估了 APP 的改造收益**。核心痛点确认两条：① 管理员无法执行"只授业务端"这类最常见授权（授权树混排、保存即全量覆盖）；② 业务端/APP 会话持有管理域权限码，越权面扩大。APP "动态路由"在原生 App 场景收益为零（新增页面本来就要发版），真正的产品价值是**入口按授权裁剪** | 按域分 Tab 授权保留并简化为一级三页签；APP 目标从"动态注册路由"改为"菜单驱动的入口目录 + 深链可解释性"（D2 修订） |
| 系统架构师 | **权限码按域装配是唯一正确的收敛点，但 v1.0 在两条关键链路上与代码不符**：① `getRouters` 端点被 `[ClientAccess("admin,biz","pc")]` 与 app 客户端 `access_path` **双重拒绝**，APP 侧"后端已就绪"不成立；② 写侧补目录祖先与读侧 `ExpandWithAncestors` 重复，且会破坏 `menuCheckStrictly` 语义。另外拆分两个接口后**乐观锁 version 会互相打架**，v1.0 未处理 | 新增 B8（端点与 access_path 双放行）、D7（写侧不做祖先闭包）、D8（两接口回传新 version，前端逐页签保存） |
| 高级程序员 | 无新增架构分层，改造全部落在既有端口/适配器边界内。发现 **4 处冗余/死代码**必须先清理，否则新接口会与旧代码并存：`PUT /system/role/permission` 与前端未被调用的 `roleDataScope`、`SysRoleBo.MenuIds/DeptIds` 三用途重载、`AddSysRoleCommandHandler` 里永远为空的 `ReplaceMenusAsync`、`GET /system/menu/treeselect` 无消费方 | 新增 B9（死路径清理）；`SysRoleBo` 拆为 `SysRoleMenusBo` / `SysRoleDataScopeBo`；前端 `roleSetPermissions` 删除、`roleDataScope` 重新启用 |
| 测试 | 具备六层测试骨架（backend 5 套 + 前端 vitest），但**缺 APP 端路由/权限测试目录**与**授权弹窗组件测试**；v1.0 的测试项未覆盖"两个页签交叉保存的版本 CAS"与"跨域提交" | §8 补齐：跨域提交 601、双页签交叉保存、APP 入口映射、深链别名、`hasPermission` 通配 |

**总体判定**：v1.0 的问题诊断成立、决策方向正确，但存在 9 处与代码不符的描述与 3 处设计缺陷，已按本文档修订；修订后方案可行、必要，且是当前架构下的最优解（否决项见 §6）。

### 0.2 v1.0 事实性错误（已核实）

| # | v1.0 描述 | 代码事实 | 影响 |
| --- | --- | --- | --- |
| E1 | 菜单抽屉"上级菜单下拉树 `treeselect` 不支持按域过滤" | 抽屉实际调 `menuList()`（`GET /system/menu/list`）再 `listToTree`；`treeselect` 在 admin 内**零调用**（`views/system/menu/menu-drawer.vue:147`，`api/system/menu/index.ts:69`） | B2 优先级下降为契约对齐；F3 改用已支持 `domain` 的 `list` |
| E2 | "菜单列表支持 `domain/businessAppId/mobile` 筛选" | 后端 `list` 支持，**前端搜索表单只有 `status/visible`**（`views/system/menu/menu-search.vue:14-28`） | 新增问题 P1-5：混合域列表无法按端筛 |
| E3 | `BizMenu` 定义在 `home/src/router/biz-menu-to-routes.ts` | 实际在 `home/src/api/core/menu.ts:3-24`，且声明了 RouterVo **从不返回**的 `menuId/menuName/menuType/parentId` | 契约漂移证据成立，F4 目标更明确 |
| E4 | admin `Menu` 与 home `BizMenu` 是"同一接口两套类型" | 实为三类：DB 实体 `Menu`（菜单管理页）、admin `api/core/menu.ts#Menu`、home `BizMenu`；重复只在后两者 | F4 只统一路由菜单契约，不合并 DB 实体 |
| E5 | "后端 `FilterAppRoutes` 已就绪，仅前端未消费" | `FilterAppRoutes` 已实现（`SysMenuQueryHandlers.cs:231-251`），但端点标注 `[ClientAccess("admin,biz","pc")]`（`SysMenuController.cs:30`），且 app 客户端 `AccessPath` 不含 `/system/menu/getRouters`（`InstallSeedData.cs:500-501`）——**请求到不了 Handler** | 新增 B8：端点与种子双放行 |
| E6 | 会话快照"按 userId+clientId 键存" | 快照按 **access token** 存；`login_user_tokens:{userId}` 只是 token 集合索引（`UserSessionManager.cs:80-123`） | 描述修正，不影响方案 |
| E7 | "数据权限随菜单授权同接口提交" | 弹窗已是"菜单权限/数据权限"两个 Tab，但保存仍是单一 `PUT /system/role/permission`；前端 `roleDataScope`（`/system/role/dataScope`）无调用点 | 确认 D6 必要，且要清死代码（B9） |
| E8 | "按域替换时服务端补齐同域目录祖先" | 读侧 `getRouters` 已 `includeAncestorDirs: true` + `ExpandWithAncestors`；写侧补祖先会产生冗余行，并让 `menuCheckStrictly=true` 的回显多出父节点 | 删除该要求（D7） |
| E9 | 未提及拆分接口后的乐观锁 | 两接口都要 CAS 同一角色 `version`（`SysRoleCommands.cs:222`） | 新增 D8：接口回传新 version，前端逐页签保存并回写 |

### 0.3 决策变更（相对 v1.0）

| # | v1.0 | v2.0 | 理由 |
| --- | --- | --- | --- |
| D2 | APP 消费 `getRouters` 动态生成路由与导航 | **APP 消费 `getRouters` 只驱动"入口目录 + 深链校验"，路由保持静态** | 原生 App 增页必须发版，动态路由无增量收益；后端菜单 `component`（`workflow/task/taskWaiting`）与 APP 页面（`/tasks/:kind`）语义不同，硬做映射层只会增加脆弱环节。菜单真正的价值是**按角色/应用裁剪入口** |
| D6 | 拆两接口，未定义返回与版本处理 | 保留拆分，**两接口均返回新 `version`**，前端保存后回写 | 避免第二页签保存必撞 CAS |
| D7 | 写侧补齐目录祖先 | **写侧不补祖先**，只做域一致性校验 | 读侧已闭包；写侧补祖先与 `menuCheckStrictly` 冲突 |

---

## 1. 决策记录

| # | 决策 | 结论 | 依据 |
| --- | --- | --- | --- |
| D1 | 角色与端的关系 | **角色保持全局，不加 Domain 字段**；授权界面按域分页签，服务端按域裁剪树、按域替换授权 | 一个角色可跨端使用；拆角色实体会迫使同一个"系统管理员"建两份并按端分配，管理成本高于收益 |
| D2 | APP 导航策略 | **入口目录驱动，路由静态**：登录后调 `getRouters`（`deviceType=app` 已由 `FilterAppRoutes` 剪枝），把 `mobile=true` 的叶子菜单映射为首页工作区入口与深链许可集；底部 Tab「首页/消息/我的」与 `tasks/:kind`、`task-detail` 等平台路由保持静态 | 见 §0.3；同时解决 `mobile` 标记"维护后无效果"的悬空语义 |
| D3 | 权限码集合 | **按端过滤**：会话装配权限码时只取当前客户端所属域菜单的 `perms` | 权限码是接口鉴权真相源；业务端持有 admin 域权限码属于越权面扩大 |
| D4 | 数据权限 | 保持角色级 `DataScope`，**不引入端维度** | 数据权限约束"看哪些数据"，与"从哪个端看"正交 |
| D5 | 授权存储 | `sys_role_menu` **不加域字段**，域真相源为 `sys_menu.domain` | 避免冗余列与双真相源 |
| D6 | 接口形态 | 菜单授权与数据权限**拆两个接口**，菜单授权必带 `domain`，两者均回传新 `version` | 原单接口混合两类语义，分域后数据权限无法归属某个页签 |
| D7 | 目录闭包 | **只在读侧做**（`getRouters` 的 `ExpandWithAncestors`），写侧不补祖先 | 重复逻辑且破坏 `menuCheckStrictly` 回显 |
| D8 | 授权弹窗结构 | 一级三页签「管理端菜单 / 业务端菜单 / 数据权限」，**每页签独立保存** | 避免二级 Tab 嵌套；避免"一次提交半成功" |

---

## 2. 现状梳理

### 2.1 功能清单（产品视角，已核对代码）

| 功能 | 现状 | 缺口 |
| --- | --- | --- |
| 菜单管理（admin `system/menu`） | 抽屉含"所属域（admin/biz）、业务应用（只读）、APP 入口"表单项；按钮继承父菜单域（`SysMenu.InheritDomainBoundary`） | 列表搜索无域筛选；上级菜单树跨域可选项不隔离，靠保存报错兜底 |
| 角色管理（admin `system/role`） | CRUD、状态、内置保护、用户分配 | 列表/详情无"已授权端"信息 |
| 角色菜单授权（`role-auth-modal`） | 一棵混合全端菜单树（`roleMenuTreeselect` 不裁剪域）+ 一次全量提交 `PUT /system/role/permission` | **核心缺口**：无法按端勾选；误勾/漏勾不可见 |
| 角色数据权限 | `DataScope` 六档 + 自定义部门树，与菜单授权同接口提交 | 与菜单授权耦合 |
| 登录与路由下发 | 三端独立 clientId；`getRouters` 以 token `clientid` → `sys_client.domain` 为真相源；biz 域叠加应用发布/可见范围；app 再按 `Mobile` 剪枝 | 路由隔离已成立，**`getInfo` 的 `permissions` 仍是全端并集** |
| 权限标识校验 | `[RequirePermission]` + `PermissionAuthorizationFilter`；`[ClientAccess]` 域/设备/路径校验 | 权限码一层不按端隔离 |
| APP 端导航 | 全静态路由 + 写死宫格；不调 `getRouters`；`hasPermission` 纯 `includes`，无超管通配 | `mobile` 标记零效果；超管在 APP 内看不到受控入口；站内信深链不可跳转 |
| 跨端切换 | `/auth/entry/ticket|exchange` 60 秒一次性票据，兑换时实时判权 | 兑换重建会话仍为全端并集（随 D3 修复） |

### 2.2 关键数据流

**会话装配**（`MudAdmin.Identity/LoginUserBuilder.cs`）：

```
登录/会话刷新/票据兑换 → ILoginUserBuilder.BuildAsync(user, clientId, deviceType)
  → 启用角色 → 角色关联的启用菜单 → perms 全量并集（当前无 domain 条件）
  → LoginUser.MenuPermission / DataScopeRoleMap（按 access token 存快照）
```

- `getInfo` 直接读快照（`Persistence.FreeSql/ReadModels/Auth/GetUserInfoQueryHandler.cs`）；
- `PermissionChecker` 用 `MenuPermission` 做接口鉴权，超管 `*:*:*`；
- `RefreshByRoleAsync` → `RefreshByUserAsync` → `RebuildAsync(userId, session.ClientKey)`（`UserSessionManager.cs:133-150`）；
- 票据兑换 `sessionManager.RebuildAsync(payload.UserId, policy.ClientId)`（`EntryExchangeHandler.cs:64-70`）。
- 三条重建路径全部经 `BuildAsync`，`clientKey` 实为 **clientId**（`LoginTokenIssuer.cs:41-45` 同时赋 `ClientId/ClientKey = clientId`）。

**路由下发**（`SysMenuQueryHandlers.cs:80-134`）：

```
getRouters → clientid → ClientPolicy.RequireEnabled（缺失/停用一律拒绝）→ domain
  → biz 域：可见业务应用集合（已发布 + Scope）
  → MenuQueries.LoadAsync(..., domain, visibleBusinessApps, includeAncestorDirs: true)
  → deviceType=app：FilterAppRoutes（Mobile=true 种子 + 目录闭包，空则 []）
  → BuildDomainTree → BuildRouters（含 domain/businessAppId/mobile）
```

**前端消费**：

| 端 | 路由来源 | domain 过滤 | 权限码 |
| --- | --- | --- | --- |
| admin | `getRouters` → `backMenuToVbenMenu`（`router/access.ts:25`） | **无**，仅守卫事后 403（`guard.ts:170-172`） | `v-access:code`（`@mud/shell`） |
| home | `getRouters` → `bizMenuToRoutes`（`router/biz-menu-to-routes.ts:34`） | 有（`domain !== 'biz'` 跳过）+ 守卫双保险 | 同上 |
| app | 静态路由（`router/index.ts:5-87`） | 无 | `session.hasPermission`（`controller.ts:168-170`，无通配） |

### 2.3 问题清单

| 级别 | 问题 | 位置 | 影响 |
| --- | --- | --- | --- |
| **P0-1** | 权限码集合不按端过滤，且 `accessCodes` 持久化到 localStorage | `LoginUserBuilder.cs:49-66`；`packages/stores/src/access.ts:72-74` | 越权面扩大；接口安全仅剩 accessPath 单点兜底 |
| **P0-2** | 角色授权树混合全端菜单，无法按端勾选，保存即全量覆盖 | `SysMenuQueryHandlers.cs:53-73`；`role-auth-modal.vue:89-150` | 无法执行"只授业务端"；误授不可见 |
| **P1-1** | 授权树/上级菜单树与列表的域口径不一致 | `GetRoleMenuTreeSelectQuery`（无 Domain）、`GetSysMenuTreeSelectQuery`（无 Domain，且无消费方） | 同一页面树与列表口径不一致 |
| **P1-2** | admin 路由生成无 domain 过滤，防御弱于 home | `admin/src/router/access.ts:25` | 后端过滤失效/菜单配错域时，biz 菜单直接进 admin 路由表与侧栏 |
| **P1-3** | APP 与 `mobile` 标记脱节：端点与 access_path 双门禁拒绝 app，前端零消费 | `SysMenuController.cs:30`；`InstallSeedData.cs:500-501`；`app/src/router/index.ts` | 菜单维护动作对 APP 无效；APP 入口不能按角色裁剪 |
| **P1-4** | `session.hasPermission` 无超管通配 | `app/src/session/controller.ts:168-170` | 超管在 APP 内被权限码拦截，与 PC 两端不一致 |
| **P1-5** | 菜单管理列表无域筛选（后端 `list` 已支持 `domain`，前端未传） | `views/system/menu/menu-search.vue` | 混合域列表难以维护，易改错域 |
| **P1-6** | 站内信深链跨端不通：后端写 PC 路径 `/workflow/task/taskWaiting`，APP 只认 `/tasks/wait` | `WorkflowConstants.cs:190-194`；`app/src/native/deep-link.ts:29-31` | APP 点消息无跳转，也无解释文案 |
| **P2-1** | 路由菜单契约三套（admin `Menu`、home `BizMenu` 含幻影字段） | `admin/src/api/core/menu.ts:30-45`；`home/src/api/core/menu.ts:3-24` | 字段漂移风险，无共享契约 |
| **P2-2** | clientId 硬编码散落四处 | `admin/src/api/core/auth.ts:161-162`、`home/src/config.ts:1-28`、`admin/src/router/guard.ts:18`、`app/src/config.ts:3` | 改 clientId 需多点同步 |
| **P2-3** | 跨端兑换重建会话不重算权限集合 | `EntryExchangeHandler.cs:64-70` | 随 P0-1 修复自然解决，需测试锁定 |
| **P2-4** | 冗余/死代码：`roleDataScope` 无调用、`SysRoleBo.MenuIds/DeptIds` 三用途重载、新增角色时 `ReplaceMenusAsync` 恒空、`treeselect` 无消费方 | 见 §0.2 E1/E7 | 拆分接口后与旧代码并存，双真相源 |

> 实施状态：上表 P0/P1/P2 已全部随 §7 闭环（P2-3 由 P0-1 修复自然解决）；`treeselect` 按 B2 保留并补 `domain` 参数（源契约 1:1，不删端点）。v2.1 复核在 P2-4（死代码）与前端行为上补修 6 项，见 §7.2。

---

## 3. 目标模型

```text
sys_client(mud-admin-2026→admin/pc · mud-biz-2026→biz/pc · mud-app-2026→biz/app)
        │ clientid（token claim，已验签）
        ▼
ILoginUserBuilder.BuildAsync(user, clientId, deviceType)
        │ clientId → IClientPolicyReader → domain；菜单查询加 m.Domain == domain
        ▼
LoginUser.MenuPermission（本端集合）· DataScopeRoleMap（本端集合）· 超管恒 *:*:*
        │
        ├── getInfo：permissions = 本端权限码
        ├── 接口鉴权：RequirePermission(本端权限码) + ClientAccess(域/设备/路径) 双保险
        └── getRouters：本端路由（现状保持，APP 亦放行）

sys_role（全局）─→ sys_role_menu（无域字段；域真相源 sys_menu.domain）
        │
        ▼ 授权弹窗一级三页签，各自加载域裁剪树、各自保存
PUT /system/role/menus      { roleId, domain, menuIds, menuCheckStrictly, version } → version
PUT /system/role/data-scope { roleId, dataScope, deptCheckStrictly, deptIds, version } → version
```

要点：

1. **权限码按端过滤是安全边界，不是展示优化**。装配入口唯一收敛在 `LoginUserBuilder`：注入 `IClientPolicyReader`，用 `clientId` 解析 `domain`；登录、会话刷新、票据兑换、refresh 重建四条路径天然一致。解析不到客户端（已删除/停用）时按"无法装配"处理（返回 null → 会话刷新走撤销），**不得回退 admin**。
2. **按域替换授权**：删除该角色在目标域菜单上的关联，插入本次勾选集合；另一域不受影响。域一致性由服务端强校验（提交集合含域外菜单 → 601），不依赖前端。
3. **写侧不补祖先**：`getRouters` 已按 `ExpandWithAncestors` 补齐可导航目录；写侧补祖先会产生冗余行并与 `menuCheckStrictly` 回显冲突（D7）。
4. **权限码零新增**：两个新端点沿用 `system:role:edit`。

---

## 4. 后端改造清单

| # | 改造 | 位置 | 说明 |
| --- | --- | --- | --- |
| B1 | `ILoginUserBuilder.BuildAsync` 参数更名 `clientKey`→`clientId`；注入 `IClientPolicyReader`；菜单查询加 `m.Domain == domain`；`DataScopeRoleMap` 同步只取本域；超管 `*:*:*` 不变 | `MudAdmin.Identity/LoginUserBuilder.cs` | 客户端解析失败返回 null（会话刷新→撤销）；参数语义即 token 里的 clientid |
| B2 | `GetSysMenuTreeSelectQuery` 增加 `Domain`，透传 `LoadAsync` | `Application/System/SysMenuQueries.cs`、`ReadModels/System/SysMenuQueryHandlers.cs`、`SysMenuController.Treeselect` | 与 `list` 口径对齐（端点当前无消费方，仅契约一致性） |
| B3 | `GetRoleMenuTreeSelectQuery` 增加 `Domain`（必填），树与 `checkedKeys` 均按域裁剪；缺失/非法域直接拒绝（不得退化为全端混排树） | 同上 + `ISysMenuReader.GetRoleMenuIdsAsync(roleId, menuCheckStrictly, domain)` | 授权弹窗每页签一次调用；服务端强校验见 §7.2 R1 |
| B4 | 拆接口：`PUT /system/role/menus`（`SysRoleMenusBo`）、`PUT /system/role/data-scope`（`SysRoleDataScopeBo`）；删除 `PUT /system/role/permission` 与 `UpdateSysRolePermissionCommand`；两接口返回 `R<int>`（新 version） | `SysRoleController.cs`、`SysRoleCommands.cs`、`SysRoleDtos.cs` | 均为 `ITransactionalCommand`；授权后仍 `RefreshByRoleAsync` |
| B5 | `ISysRoleRepository.ReplaceMenusAsync(roleId, domain, menuIds)`：只删目标域关联后插入 | `SysRoleRepository.cs` | `sys_menu.domain` 为真相源，关联表不加列 |
| B6 | 域一致性校验：`ISysMenuReader.CountInDomainAsync(menuIds, domain)`，数量不符 → `ServiceException("包含不属于该域的菜单")` | `SysMenuReader.cs`、`SysRoleCommands.cs` | 防前端越域提交 |
| B7 | 角色端投影：`SysRoleVo.AuthorizedDomains`（列表 + 详情），分页后一条聚合查询 | `SysRoleQueryHandlers.cs` | 产品可见性：角色服务于哪端一目了然 |
| B8 | APP 放行：`getRouters` 标注 `[ClientAccess("admin,biz","pc,app")]`；app 客户端种子 `AccessPath` 增加 `/system/menu/getRouters` | `SysMenuController.cs`、`InstallSeedData.cs` | 两道门禁都要放行，否则 APP 请求到不了 Handler |
| B9 | 死路径清理：`AddSysRoleCommandHandler` 删除恒空的 `ReplaceMenusAsync`；`SysRoleBo` 删除 `MenuIds/DeptIds` | `SysRoleCommands.cs`、`SysRoleDtos.cs` | 前端新增角色从不提交 menuIds（`role-modal.vue` 无该字段） |
| B10 | 契约基线：`MUDADMIN_CONTRACT_UPDATE=1` 重写 `openapi.baseline.json`，人工审查（删除 `/system/role/permission`、新增两端点与 `AuthorizedDomains`）；`PermissionCatalogTests` 无新增权限码 | `tests/MudAdmin.ContractTests/Baselines` | 允许新增、禁止变更；删除端点需显式审查 |

---

## 5. 前端改造清单

| # | 端/包 | 改造 | 说明 |
| --- | --- | --- | --- |
| F1 | admin | `role-auth-modal` 改为一级三页签（管理端菜单 / 业务端菜单 / 数据权限），每页签独立数据源与独立保存；保存成功后回写 `version`；关闭前对未保存页签提示（按页签脏标记，见 §7.2 R2） | 树已单域，不再需要"所属域"列徽标（单域树里是噪音） |
| F2 | admin | `backMenuToVbenMenu` 前置过滤 `menu.domain !== 'admin'`，与 home 对齐 | 消除 P1-2 |
| F3 | admin | 菜单抽屉上级树按当前表单域拉取（`menuList({ domain })`，切域重载）；菜单列表搜索增加"所属域" | 复用后端既有 `list?domain=`，零后端改动 |
| F4 | contracts | 新增 `RouteMenu`/`RouteMeta` 契约，admin `api/core/menu.ts` 与 home `api/core/menu.ts` 同步引用；home 删除幻影字段 `menuId/menuName/menuType/parentId` | DB 实体 `Menu` 保持在 admin，不合并 |
| F5 | foundation | 新增 `CLIENT_IDS`（admin/biz/app）与 `MENU_DOMAINS`（admin/biz）常量出口，替换四处硬编码 | 顺带修 `admin/src/runtime-storage.ts` 使用未定义的 `VITE_APP_VERSION` |
| F6 | app | 登录后调 `getRouters`，把 `mobile=true` 叶子按显式映射表（`workflow/task/taskWaiting→/tasks/wait` 等）转为首页工作区入口；未映射入口不进宫格但保留权限判断；失败给出错误态与重试 | 路由保持静态；平台 Tab 固定 |
| F7 | app | `session.hasPermission` 补超管通配（`*:*:*`、角色 `superadmin`） | 与 PC `use-access` 对齐 |
| F8 | app | `mobileDeepLink` 增加 PC→APP 路径别名表；未命中返回 `undefined` 并由消息页给出"该消息在当前端不可打开"提示 | 对齐 home 深链失效语义 |
| F9 | home | 无结构性改动；契约（F4）与常量（F5）随包替换 | 保留现有双保险 |

---

## 6. 明确不做

- 不给 `SysRole`/`sys_role_menu` 加域字段（D1/D5）。
- 不为 APP 建第三个菜单域：继续 `biz` 域 + `Mobile` 标记 + `deviceType=app` 剪枝。
- **不做 APP 动态路由注册**（D2 修订）：原生端增页必须发版，动态路由无收益，且会引入"后端 component → APP 页面"的脆弱映射层。
- 不在前端做权限码再过滤：端过滤只发生在服务端装配处，前端照单消费。
- 写侧不补目录祖先（D7）。
- 不引入新权限码（两接口沿用 `system:role:edit`）。
- 不合并 DB 实体 `Menu` 与路由菜单契约（E4）。

---

## 7. 分阶段实施（M1~M4 已落地，M5 剩余人工验收）

### M1 后端：权限码按端过滤（安全核心）

- [x] B1 `LoginUserBuilder` 按域装配；四条重建路径验证（登录 / `RefreshByUserAsync` / `EntryExchangeHandler` / `RefreshTokenCommandHandler`）。
- [x] 单测（`LoginUserBuilderTests`，Sqlite 真实映射 + `IClientPolicyReader` 替身）：同一用户 admin/biz 双端装配后 `MenuPermission` 各只含本域权限码；`DataScopeRoleMap` 同步；超管 `*:*:*`；客户端未登记/停用 → 返回 null。

**退出**：业务端会话不含任何 admin 域权限码；`UnitTests`/`ArchTests` 全绿。

### M2 后端：授权接口分域

- [x] B2/B3 树查询域参数；B4 接口拆分；B5 按域替换；B6 域校验；B7 角色端投影；B9 死路径清理。
- [x] 单测（`SysRoleDomainAuthorizationTests` + `SysRoleUserMenuTests`）：按域替换不影响另一域；跨域提交 601；`roleMenuTreeselect?domain=` 树与 checkedKeys 均只含目标域；数据权限在非"自定义"档位清空部门；两接口回传新 version；内置角色保护沿用。
- [x] B10 契约基线重写 + `OpenApiContractTests.角色授权接口应为按域拆分的两个端点` 守护用例。

**退出**：`dotnet test`（Arch/Contract/Unit/Demo/Workflow + 离线集成）全绿。

### M3 admin 前端：分域授权与双保险

- [x] F1/F2/F3/F4/F5。
- [x] 单测：`router/access.test.ts`（biz 菜单及其子节点不进 admin 路由表）、`role/auth-payload.test.ts`（非自定义档位清空、关联模式补父、独立模式原样）。

**说明**：admin 未引入 `@vue/test-utils`，弹窗三页签交互不做组件挂载测试，改由"提交载荷纯函数单测 + 浏览器验收"覆盖。

**退出**：admin 可完成"只授业务端"授权且另一域不被误清；`pnpm lint + typecheck + test:unit` 全绿。

### M4 APP 入口目录

- [x] F6/F7/F8 + 后端 B8（端点 `[ClientAccess("admin,biz","pc,app")]` + app 种子 `access_path` 放行 `getRouters`）。
- [x] 测试：`workspace-entries.test.ts`（映射/未映射告警/非 Mobile 跳过/同页去重/空授权）、`deep-link.test.ts`（PC 路径别名 + 未映射拒绝）、`session-controller.test.ts`（超管通配与逐项判断）、`messages-view.test.ts`（深链未命中给出提示且不跳转，见 §7.2 R3）。

**退出**：APP 首页入口由角色授权驱动；无权限入口不出现；消息点击可解释。

### M5 收口

- [x] 后端全量套件 + 前端 `pnpm lint` + `typecheck` + `test:unit` 本地全绿（2026-11-28 复验，见 §7.2）。
- [ ] 浏览器/真机验收：admin 分域授权 → biz 登录只见业务菜单与权限码 → APP 登录只见授权入口 → 跨端票据切换权限集合各自正确。
- [x] 回填本文件勾选状态。

---

## 7.1 实施记录与偏差（2026-11-27）

| 项 | 说明 |
| --- | --- |
| B1 落点 | `LoginUserBuilder` 注入 `IClientPolicyReader`，用 `clientId` 解析域；解析失败返回 null（会话刷新路径据此撤销）。参数由 `clientKey` 更名 `clientId`，`LoginUser.ClientKey` 仍存 clientId（历史语义）。 |
| B4 接口 | `PUT /system/role/menus` → `R<int>`；`PUT /system/role/data-scope` → `R<int>`；旧 `/permission` 与 `UpdateSysRolePermissionCommand` 已删除。`SysRoleBo.MenuIds/DeptIds` 一并删除（改由 `SysRoleMenusBo` / `SysRoleDataScopeBo`）。 |
| B5 域替换 | `ReplaceMenusAsync(roleId, domain, menuIds)`：先取该域菜单 ID 集合，再按 `roleId + 域内菜单` 删除，随后插入；不补祖先（D7）。 |
| B6 域校验 | `ISysMenuReader.CountInDomainAsync` 取代原 `CountExistingAsync`（唯一调用点已随接口拆分迁移），错误文案"包含不存在、已删除或不属于该域的菜单"。 |
| B7 投影 | `SysRoleVo.AuthorizedDomains`，列表与详情共用 `SysRoleDomainProjection.FillAsync`（单条聚合查询，无 N+1）。 |
| B9 清理 | 新增角色不再写 `sys_role_menu`（前端从未提交 menuIds）；`roleSetPermissions`、`roleDataScope` 死方法删除，数据权限改走 `roleSetDataScope`。 |
| F1 UX | 一级三页签，每个页签内嵌"保存本页签"按钮；弹窗底部确认仅关闭，未保存改动由 `useBeforeCloseDiff` 提示（v2.1 起比较函数改为按页签脏标记，见 §7.2 R2）。 |
| F4 契约 | 新增 `@mud/contracts` 的 `RouteMenu`/`RouteMenuMeta`；admin 的 `Menu` 扩展它并收窄必填字段，home 的 `BizMenu` 改为别名并删除幻影字段（`menuId/menuName/menuType/parentId`）与失效的 `menuType === 'F'` 判断。 |
| 基线 diff | `openapi.baseline.json` 重写时顺带纳入此前已存在但基线缺失的条目（`POST /system/module-seed/demo-data`、`DemoDataResultVo`、`InstallExecuteBo.demoData` 等）。这些属"允许新增"范围，非本次接口变更；一并纳入是为消除基线落后于代码的漂移。 |
| 未覆盖 | 浏览器/真机端到端验收（M5 第二项）需在具备 MySQL/Redis 的环境执行；本次本地仅完成自动化门禁。 |

---

## 7.2 v2.0 复核发现与修复（2026-11-28）

复核口径：逐条比对 §4 后端清单与 §5 前端清单的落点、读写链路闭环、门禁实际执行结果。B1~B10 / F1~F9 主体均已落地，以下 6 处属"文档声称已完成但行为不符"的缺陷，本次全部修复。

| # | 缺陷 | 影响 | 修复 |
| --- | --- | --- | --- |
| R1 | `roleMenuTreeselect` 的 `domain` 声明可空，缺省时静默返回**全端混排树** | 与 B3"必填"不符：直连接口或漏传参数的客户端仍可绕过"按域勾选"，P0-2 的核心问题会被重新打开 | `GetRoleMenuTreeSelectQueryHandler` 校验 `domain ∈ {admin, biz}`，否则 `ServiceException("菜单所属域非法")`；用例 `授权树缺少或非法域应拒绝`（null / 空串 / mobile） |
| R2 | 授权弹窗用**整表单快照 + 保存后 `markInitialized()`** 判断未保存改动 | ① 仅切换页签（懒加载回填勾选集合）就被判定"有未保存改动"，正常关闭也弹确认；② 保存 A 页签后整体基线被重置，B 页签的真实改动不再提示，直接丢失 | 改为**按页签脏标记**（管理端菜单 / 业务端菜单 / 关联模式 / 数据权限各一笔）：`MenuSelectTable` 新增 `change` 事件，仅在用户勾选、全选、切换关联时上报，回显与程序化设置不上报；保存只清理本页签（关联模式随菜单页签落库） |
| R3 | F8 只做了 PC→APP 路径别名，未映射消息点击后**静默无反应** | 与 F8"由消息页给出'该消息在当前端不可打开'提示"不符 | 消息页在解析失败且消息带路径时 `showToast('该消息在当前端不可打开')`；新增 `messages-view.test.ts` 用例（断言提示且不跳转） |
| R4 | APP 首页"客户端"单元格仍硬编码 `mud-app-2026` | F5（clientId 常量收敛）遗漏点，改 clientId 需多点同步 | 改用 `APP_CLIENT_ID`（`@/config`） |
| R5 | `role-modal.vue` 仍以 `menuIds: []` / `deptIds: []` 随基础信息提交 | B9 残留：后端已删除这两个字段，前端保留死字段易被误读为"编辑角色会清空授权" | 删除字段定义与默认值，表单只提交基础信息 + `version` |
| R6 | `pnpm lint` 实际未通过：`role/data.tsx` JSX 属性顺序报错 1 处、4 个文件 prettier 偏差 | 与 M5"lint 全绿"不符，门禁形同失效 | 修正 `Tag` 属性顺序；按 prettier 格式化 `admin/src/api/system/{menu,role}/index.ts`、`role-auth-modal.vue`、`app/src/workspace/entries.ts` |

复核确认无误的部分：B1 按域装配（登录 / `RefreshByUserAsync` / 票据兑换 / refresh 四条重建路径均经 `BuildAsync`，未登记或停用客户端返回 null→撤销）、B4 两接口均回传新 version、B5 只删目标域关联、B6 域校验文案、B7 列表与详情共用单次聚合查询、B8 端点与 app 种子双放行、B10 契约基线（旧 `/permission` 已消失）、F2 递归域过滤、F3 上级树按域重载 + 列表域筛选、F4 契约统一（home 幻影字段已删）、F6 入口映射与去重、F7 超管通配。

门禁结果（2026-11-28）：后端 `UnitTests` 1270 / `ArchTests` 83 / `ContractTests` 119 / `Modules.Demo.Tests` 27 / `Modules.Workflow.Tests` 762 / 离线 `IntegrationTests` 257 全绿；前端 `pnpm lint` 0 error、`pnpm typecheck` 全包通过、`pnpm test:unit` 各包通过（admin 297 / app 71 / home 56 / packages 汇总 288）。

> 本地 `pnpm test:unit` 以默认并发执行时，多个子包会同时清理同一 vitest 缓存目录而触发沙箱的批量删除拦截（`SAFE_DELETE_BULK_CONFIRM_REQUIRED`），属环境限制而非用例失败；串行 `pnpm -r --workspace-concurrency=1 test:unit` 可全绿复现。

---

## 8. 测试方案

| 层次 | 必测项 | 执行 |
| --- | --- | --- |
| 单元（后端） | 按域装配 / 按域替换 / 域校验 601 / 树域裁剪 / 授权树域参数必填 / 超管不变 / 数据权限独立 / 两接口版本回传 | `dotnet test tests/MudAdmin.UnitTests` |
| 契约 | 新端点 OpenAPI 增量、删除端点守护、权限目录无新增 | `dotnet test tests/MudAdmin.ContractTests` |
| 架构 | 分层依赖、种子权限覆盖 | `dotnet test tests/MudAdmin.ArchTests` |
| 单元/组件（前端） | admin 路由域过滤（含递归子节点）、数据权限提交载荷（非自定义清空/关联补父/独立原样）、APP 入口映射与去重、深链别名、深链未命中提示、`hasPermission` 通配 | `pnpm test:unit` |
| 集成（离线） | 会话刷新后按端重算、票据兑换目标端权限 | AGENTS.md 离线清单 |
| 浏览器/真机 | 三端登录 → 授权变更 → 在线会话即时刷新（`RefreshByRoleAsync`） | 人工验收 |

必测异常：

- 业务端用户直接调用 admin 治理接口：权限码 403（不再仅靠 accessPath）。
- 业务端用户在授权接口提交 admin 域 `menuIds`：601。
- admin 页签保存后 biz 页签授权保持原样（反向亦然）；连续保存两页签不触发版本冲突。
- 同一角色双端在线会话，授权变更后各自按本域刷新。
- APP：未映射菜单不进宫格；`getRouters` 失败显示错误与重试；深链未命中给出解释。
- `accessCodes` 持久化内容只含本端权限码。

---

## 9. 风险与控制

| 风险 | 控制 |
| --- | --- |
| 按域过滤后，历史"跨域复用同一 perms"导致某端接口失权 | 写侧：同一权限码可跨域存在但语义独立；实施前用权限目录扫描（`PermissionCatalogTests` 基线）核对 perms 归属，发现跨域复用即拆码或调整种子 |
| 按域替换需 join `sys_menu` 取域，事务与性能 | 授权为低频治理操作；`ITransactionalCommand` 内先查后写，删除限定 roleId + domain 子查询 |
| 两接口分别 CAS 同一角色 version | 接口回传新 version，前端每次保存后回写；集成测试覆盖连续保存 |
| 分页后角色端投影 N+1 | 分页结果一次聚合查询（`role_id IN (...)` join `sys_menu`）按角色分组 |
| 接口拆分遗漏调用方 | 全仓 grep 旧路径；契约基线强制 diff；未发布无兼容负担，直接删除旧端点 |
| APP 入口映射表遗漏新菜单 | 未命中入口不渲染但记 `console.warn`；种子核对 `Mobile=true` 菜单（`workflow/task/*`）逐项确认 |
| 契约统一（F4）引发 admin/home 类型回归 | 两端路由测试覆盖 + `pnpm check:boundaries` 与产物检查 |
