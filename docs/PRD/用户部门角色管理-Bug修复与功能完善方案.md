# 用户 / 部门 / 角色管理：Bug 修复与功能完善方案（PRD）

- 文档版本：v1.1（评审修订）
- 编制日期：2026-12-21
- 评审日期：2026-12-21（产品 / 架构 / 程序 / QA 四视角，结论见 §0）
- 上游依据：[用户部门角色管理-功能验证分析报告](../Question/用户部门角色管理-功能验证分析报告.md)（2026-12-21）
- 决策前提：**项目未发布，无存量数据、无外部契约约束，不做兼容层与过渡态，允许一步到位重构。**
- 影响面：`frontend/admin` 为主，涉及共享包 `@mud/foundation`、`@mud/ui`（DeptTreeSelect）、`@mud/selectors` 消费方式不变；后端 `MudAdmin.Application` / `MudAdmin.Persistence.FreeSql` / `MudAdmin.Api` 对应用例与守卫；`home` / `app` 不改动。

---

## 0. 评审结论（v1.1 修订）

对 v1.0 逐条核对代码后，需求真实性、优先级与阶段划分均成立；但有 **3 处方案自相矛盾或不可实施**、**2 处后端现状与方案描述不符**、**若干测试落点缺失**，已在本章列出并同步修订 §3–§8。

### 0.1 四视角结论摘要

| 视角 | 结论 |
| --- | --- |
| 产品经理 | R1/R2/R3 为真实缺陷且属 P1；R4 补全已定义能力合理；R8/R9 口径调整方向正确。补充两点：①导入「更新」分支同样缺停用部门校验（原方案只覆盖新增分支）；②自我授权防护应同时覆盖 `ChangeSysUserStatus`（列表状态开关），否则接口直调可自我停用且无法自助恢复。 |
| 系统架构师 | 停用语义口径唯一、分层合规（守卫在 Application、端口在 Ports）。但 **R3 的「后端不改动 + 透传 status」不可行**：`/system/dept/list/exclude/{deptId}` 无 query 绑定；改为后端排除节点查询内部固定「仅正常」过滤，契约面与 OpenAPI 基线均不变。**R4 必须修前端请求形态**：`userAuthRoleUpdate` 现发 body，后端是 `[FromQuery]`（基线 `query:roleIds/query:userId`）。 |
| 高级程序员 | 删除两项冗余：①岗位路径无需改动——`SysPostCommands` 新增/换部门已显式拒绝停用部门；②`DeptTreeSelect` 的 `disabled`/`excludeDisabled` 透传本次无消费方（两处场景都只需过滤），不交付。新增一处去重要求：R9 与 `LoadAllRolesAsync` 同口径逻辑抽公共方法，避免第三份复制。 |
| 质量保障 | 主要落地风险是 **NSubstitute 陷阱**：把 `IsVisibleAsync` 换成 `IsUsableAsync` 后，所有未配置该成员的既有用例会拿到默认 `false` 而集体变红，须逐个补齐 mock 并新增反向用例。集成用例缺 MySQL/Redis 环境时必须 `Skip.If(...)`。 |

### 0.2 修订清单（已落入正文）

| 编号 | v1.0 问题 | 修订后 |
| --- | --- | --- |
| R2-3 | 只切换用户命令调用点 | 增加 `SysUserImport` **更新分支**的部门可用性校验（现仅数据范围，缺状态校验） |
| R2-5 | 表述「mock 由 IsVisibleAsync 调整为 IsUsableAsync」 | 明确 NSubstitute 未配置成员返回 `false`，须对所有相关 deptId 配置 `IsUsableAsync(...).Returns(true)` |
| R2-前端4 | 交付 `disabled` 透传 + `excludeDisabled` | 删除：`buildDeptTree` 已透传原始字段且两处场景只需过滤，无消费方的置灰能力不做 |
| R3-1 | `deptNodeInfo(deptId, params?)` 透传 status（后端不改动） | 改为 `GetSysDeptExcludeChildQueryHandler` 内部固定 `status = Normal`；前端 `deptNodeList(deptId)` 签名不变 |
| R3-3 | 「后端不改动」 | 修正为「后端仅改读模型过滤条件，不动路由/参数/响应结构，OpenAPI 基线不变」 |
| R4-后端3 | 仅补 `RoleIds` | 补 `RoleIds`；同时明确 `userAuthRoleUpdate` 由 body 改 query + `paramsSerializer: serializeQueryParams`，后端与基线不动 |
| R4-1/2 | 「同一组件（useVbenModal 挂载）两种形态复用」 | 明确拆分：内容组件 `auth-role-panel.vue`（prop `userId`，单实现）+ 路由页 `authRole.vue`（Page 壳）+ 用户行 `useVbenModal({ connectedComponent: 内容组件 })` |
| R9 | 「与 `LoadAllRolesAsync` 完全同口径」 | 明确抽出公共判定，禁止复制第三份 |
| R12 | 仅 Update / InsertAuth | 增加 `ChangeSysUserStatusCommand`；并明确判定顺序：先加载实体取现值，再于任何写入前拒绝 |
| §5.2 | 含 `SysPostCommands.cs` 改动 | 移除（现状已满足），仅保留回归测试 |
| §7 | 未覆盖 mock 陷阱与环境跳过 | 增加对应条目 |

---

## 1. 目标与非目标

### 1.1 目标

1. 修复验证报告中的全部确定性缺陷与不一致项（D1–D11），并闭环 §6「风险观察」中的自我授权边界。
2. 统一「停用即不可用」语义：停用部门不得作为用户归属、部门上级、新增子级入口的候选；同时保留列表筛选场景对历史数据的可见性。
3. 补全「分配角色」页面，激活已在种子菜单中定义、但被占位组件架空的产品能力，消除死代码。
4. 提升大组织下的可用性：角色分配列表可检索、直属上级改为可搜索的选择器、窄屏可用授权面板。
5. 收敛校验规则与类型契约：手机号等通用校验下沉共享包，前端类型与后端 DTO 对齐。

### 1.2 非目标（明确不做）

- 不新增权限码、不改菜单 ID 段与种子结构（沿用既有隐藏菜单 `user-auth/role/:userId`、`role-auth/user/:roleId`）。
- 不改 RBAC 域模型、会话机制、领域事件流、缓存键结构。
- 不给 `home` / `app` 增加用户/部门/角色管理页（三端定位如此，非缺陷）。
- 不重写 VxeGrid、弹窗框架、`role-auth-modal` 的分页签保存模型（已核对为闭环）。
- 不顺手做与本方案无关的 warning / 格式清理。

---

## 2. 需求清单（与验证报告缺陷映射）

| 编号 | 需求 | 来源 | 优先级 |
| --- | --- | --- | --- |
| R1 | 统一手机号校验规则，修正部门表单错误正则 | D1 | P1 |
| R2 | 停用部门不可作为用户归属（前后端双闸门） | D2 + 报告 §5 D2 | P1 |
| R3 | 停用部门不作为部门上级候选 / 新增子级入口 | D3 | P1 |
| R4 | 补全「分配角色」页面并接入用户行入口 | D4 + 报告 §6.1 | P2 |
| R5 | 角色分配已分配 / 未分配列表支持检索 | D5 | P2 |
| R6 | 直属上级选择器升级（可搜索、无截断） | D6 | P2 |
| R7 | 顶级部门可调整上级（顶层 ⇄ 子级双向） | D7 | P2 |
| R8 | 用户「角色必填」口径与后端对齐（允许无角色） | D8 | P3 |
| R9 | 角色候选接口剔除超管角色，做到所见即所得 | D9 | P3 |
| R10 | 补齐 `Role` 前端类型契约 | D10 | P3 |
| R11 | 窄屏下角色授权面板抽屉化 | D11 | P3 |
| R12 | 自我授权防护（非超管禁止修改本人角色/状态） | 报告 §6.1 | P2 |
| R13 | 通用校验下沉 `@mud/foundation`，消除多处各写一份 | 增强（服务 R1） | P3 |

---

## 3. 总体设计

### 3.1 「停用语义」统一（R2 / R3 的核心）

定义并保持唯一口径：

> **可用部门 = 当前用户数据权限可见 且 `Status == Normal`。**

落地方式：

- 后端新增仓储能力 `ISysDeptRepository.IsUsableAsync(deptId, ct)`（= 现有 `IsVisibleAsync` 的数据权限判定 + `Status == Normal`），并在应用层新增 `SysUserGuards.EnsureDeptUsableAsync(...)`。**不改动** `EnsureDeptDataScopeAsync`（岗位等既有路径若需切换，单独评估调用点，避免行为外溢）。实现上合并为单条查询（一次 SQL 同时带回状态与数据权限），不做两次往返。
- `EnsureDeptUsableAsync` **不对超管早退**（与 `EnsureDeptDataScopeAsync` 不同）：口径是「可见且正常」，超管同样受状态约束；数据权限部分复用现有逻辑。
- 前端数据源显式化：`getDeptTree(params?)` 支持 `status`；**归属场景**（用户表单、部门上级候选）固定传 `status: '0'`（只取正常部门）；**筛选场景**（用户列表左侧树）保持全量，用于查看历史数据。
- `DeptTreeSelect` / `buildDeptTree` **本次不改**：两处归属场景只需「候选里就没有停用部门」，过滤在后端数据源完成；`buildDeptTree` 已保留后端下发字段，未来真要做置灰再补消费侧能力（当前无消费方，不提前造）。

### 3.2 「分配角色」页面形态（R4）

- 后端能力、守卫、单测、OpenAPI 基线均已存在（`GET/PUT /system/user/authRole`、`InsertSysUserAuthCommandHandler`、`GetSysUserAuthRoleQueryHandler`），且种子菜单 `menu.system.userAssignRole`（隐藏）已指向 `system/user/authRole` 组件——**方向是补全，不是删除**。
- `views/system/user/authRole.vue` 从占位组件重构为真实页面：路由直达（隐藏菜单）+ 用户行「更多」内嵌弹窗两种形态复用同一组件（`useVbenModal` 挂载），避免两份实现。
- 页面结构：用户摘要（昵称/账号/部门）→ 全部正常角色多选列表（带关键词过滤、角色权限范围标签）→ 底部保存（提交整体替换）→ 成功后关闭并刷新调用方列表。
- 入口约束：本人与超管行不展示该入口（与「编辑」按钮一致）；后端兜底拒绝非超管修改本人（R12）。

### 3.3 选择器复用（R6）

- 直属上级从「一次性拉 1000 条的 Select」改为 `SelectorField`（`@mud/ui/business/selector`）+ 现有 `createUserSelectorSource()`，获得：按账号/姓名/手机号搜索、按部门分组、分页、水合回显、停用置灰（`disableInactive: true`）。
- 排除本人：`SelectorField` 已支持 `exclude-keys` prop（内部经 `SelectorQuery.excludeKeys` 下推），直接传当前编辑用户 ID 即可，无需改 `@mud/selectors` 契约。
- 参考实现：`dept-modal.vue` 的 `leader` 字段（同页已有先例）。

### 3.4 校验下沉（R13）

- 新增 `frontend/packages/foundation/src/core/utils/validators.ts`（纯函数，无环境依赖，符合共享包边界），至少导出：
  - `CHINESE_MOBILE_PATTERN`（`/^1[3-9]\d{9}$/`）与 `isChineseMobile(value)`；
  - `EMAIL_PATTERN` 与 `isEmail(value)`（供后续统一邮箱口径）。
- 经 `packages/foundation/src/core/index.ts` 导出（`./core` 入口已存在，无需改 `package.json` exports）。
- admin 侧 `user-modal.vue` / `dept-modal.vue` 引用共享正则；后续 home/app 可直接复用。

### 3.5 契约与基线

- `GetSysUserAuthRoleQueryHandler` 补返回 `RoleIds`（当前角色 ID 集合，供页面快速回填；`PostIds` 视页面是否展示岗位信息决定，本方案不展示岗位，暂不回传）。
- OpenAPI baseline 预期不变（仅补响应字段填充值，不改 schema）；若实现中调整了 query 参数形态则必须同步 `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` 并重跑 `tools/contract-gate.ps1`。
- `SystemConstants.Normal / Disable` 语义（`'0' / '1'`）全链路复用，不引入新常量。

---

## 4. 详细方案

### R1 统一手机号校验（P1）

**现状证据**
- `dept-modal.vue:83`：`pattern: /^1[3,4578]\d{9}$/`（字符类混入逗号，漏 6/9 号段）。
- `user-modal.vue:130`：`pattern: /^1[3-9]\d{9}$/`（正确口径）。

**方案**
1. 在 `@mud/foundation` 新增 `CHINESE_MOBILE_PATTERN = /^1[3-9]\d{9}$/`（R13 一并落地）。
2. `dept-modal.vue` 的 phone 规则改用共享常量；`user-modal.vue` 同步替换，两处口径唯一来源。
3. 文案沿用现有 i18n key（`pages.system.dept.phoneInvalid` / `pages.system.user.phoneInvalid`），不新增 key。

**验收标准**
- `166…` / `199…` 等 6/9 号段通过；`13,123456789`、`12345678901` 被拒。
- foundation 新增单测覆盖正则行为（正向 3 例、反向 3 例）。

### R2 停用部门不可作为用户归属（P1）

**现状证据（自前端到后端）**
- `api/system/user/index.ts:170-172` `getDeptTree()` 无参 → `SysUserController.cs:243-247` 原样透传 `status=null` → `SysDeptQueries.cs:37` 不过滤状态 → `tree-data.ts:77-134` 丢弃 `extra.disabled` → `user-modal.vue:449` 直接使用。
- 后端 `SysUserGuards.EnsureDeptDataScopeAsync`（`SysUserCommands.cs:68-79`）只做数据权限；`SysDeptRepository.IsVisibleAsync`（`SysDeptRepository.cs:62-67`）同样不校验状态。

**方案**
后端：
1. `ISysDeptRepository` 增加 `Task<bool> IsUsableAsync(long deptId, CancellationToken ct)`；实现 = `IsVisibleAsync` + 实体 `Status == Normal`（`SysDeptRepository`）。
2. `SysUserGuards` 增加 `EnsureDeptUsableAsync(...)`（超管同样适用，保证语义绝对一致；数据权限部分复用现有逻辑）。
3. 调用点替换：`SysUserCommands.cs:180`（新增用户）、`:246`（修改用户）改为 `EnsureDeptUsableAsync`；`SysUserImport.cs` **两个分支都改**——新增分支（现 `:104`）切为 `EnsureDeptUsableAsync`，更新分支补上同一校验（现仅 `EnsureDataScopeAsync`，缺状态校验，属本次发现的额外缺口）。
4. 岗位路径（`SysPostCommands.cs:32`、`:97`）**不改代码**：新增与「换部门」已显式 `Status == Normal` 校验（`部门停用，不允许新增岗位` / `部门停用，不允许选择`），口径已一致；仅补回归测试。
5. 单测同步：`SysUserCommandHandlerTests` / `SysUserImportCommandHandlerTests` / `SysPostCommandHandlerTests` 中对 `ISysDeptRepository` 的 mock 由 `IsVisibleAsync` 改为 `IsUsableAsync`。**NSubstitute 陷阱**：未显式配置的异步成员返回默认值 `false`，会导致所有「部门可见」用例集体变红；因此必须为每个相关 deptId（含 admin 用例）配置 `.Returns(true)`，并新增「可见但停用 → 拒绝」「不可见 → 拒绝」反向用例。

前端：
1. `getDeptTree(params?: { status?: string })` 支持透传（`api/system/user/index.ts`）。
2. `user-modal.vue` 部门选择器改为 `:api="() => getDeptTree({ status: '0' })"`，候选仅含正常部门。
3. 编辑态兜底：若 `formData.deptId` 不在候选中（历史停用部门），在表单顶部显示提示条（"原所属部门已停用，请重新选择"），`deptId` 必填规则会阻止提交；项目未发布，无需保留旧值。
4. `DeptTreeSelect` / `buildDeptTree` 不改（见 §3.1）。
5. 用户列表左侧筛选树**不改**（含停用部门用于筛选历史数据，语义正确）。

**验收标准**
- 新增/编辑用户时选择不到停用部门；直接调 API 传入停用 `deptId` 返回业务异常（"部门停用，不允许选择"）。
- 导入模板中含停用部门时，失败行的分析信息正确回显。
- 列表筛选、部门树本身仍能看到停用节点。

### R3 停用部门不作为上级候选 / 新增子级入口（P1）

**现状证据**
- `dept-modal.vue:93-96` `loadParentDeptTree()`：新增取 `deptList({})`、编辑取 `deptNodeList(deptId)`，两者均不含 status 过滤（`SysDeptQueryHandlers.cs:41-49` 排除节点 Handler 也不滤状态）。
- 后端约束已存在：新增要求父 `Normal`（`SysDeptCommands.cs:67-71`）、改上级要求新父 `Normal`（`:143-150`）——属"提交后才报错"的后置校验。

**方案**
1. 后端读模型：`GetSysDeptExcludeChildQueryHandler`（`SysDeptQueryHandlers.cs:41-49`）查询时固定叠加 `status = Normal`（复用 `SystemConstants.Normal`），使其返回「排除自身及后代且仅正常」的候选。**路由、参数名、响应结构均不变，OpenAPI 基线不受影响**；`api/system/dept/index.ts` 的 `deptNodeList(deptId)` 签名不变。
2. `dept/index.vue`：树表格行内「新增子级」按钮对 `row.status !== '0'` 的行禁用（或隐藏），避免必然失败的提交。
3. 后端写约束不动：新增要求父 `Normal`、改上级要求新父 `Normal` 已存在，保留为最后防线。

> v1.0 曾写「前端 `deptNodeInfo` 透传 `status` 且后端不改动」，两者矛盾：`/system/dept/list/exclude/{deptId}` 控制器未绑定任何 query 参数，透传无效；若前端改用 `deptList({ status: '0' })` 再自行剔除自身与后代，则会把祖先链判定复制到前端，与后端逻辑双份。故改为后端一次性过滤。

**验收标准**
- 新增/编辑部门时，上级候选树中不出现停用部门；停用部门行无「新增子级」入口。

### R4 补全「分配角色」页面（P2）

**现状证据**
- `authRole.vue:1-5` 占位组件；`api/system/user/index.ts:148-164` 两个封装注释"这个方法未调用过"；`user/index.vue:200-211`「更多」无入口；种子菜单 `InstallSeedData.cs:278` 已定义隐藏菜单 `分配角色`（`system/user/authRole`，权限 `system:user:edit`）。

**方案**
1. 组件拆分（单实现、两种宿主）：
   - `views/system/user/auth-role-panel.vue`（新增）：纯内容组件，prop `userId?: ID`；内部按 `userId ?? route.params.userId` 取目标用户，展示摘要 + 角色多选（`roles[].flag` 为已选）+ 顶部关键词过滤；保存调 `userAuthRoleUpdate`。**这是唯一实现**。
   - `views/system/user/authRole.vue`：路由页壳，`<Page>` 内渲染 `<AuthRolePanel :user-id="route.params.userId" />`（隐藏菜单直达）。
   - `user/index.vue`：`useVbenModal({ connectedComponent: AuthRolePanel })`，点击 `setData({ userId })` 打开。
   > 不把同一个 `.vue` 同时当路由页与 `connectedComponent`：`connectedComponent` 形态由外层 Modal 提供壳与关闭按钮，直接作路由渲染时没有 `BasicModal` 也没有页面布局，两种形态必然走向两份实现。
2. `user/index.vue`：
   - 「更多」菜单增加 `authRole` 项（权限码 `system:user:edit`，与「编辑」一致）；
   - 复用 `auth-role-panel.vue` 作为 `useVbenModal` 的 connectedComponent，点击后 `setData({ userId })` 打开；
   - 本人 / 超管行不渲染该入口（与 `index.vue:364-367` 的编辑入口条件保持一致）。
3. 后端：
   - `GetSysUserAuthRoleQueryHandler` 返回体补 `RoleIds`（`SysUserRoleUserQueryHandlers.cs:37`），页面回填直接使用，避免前端再算一遍差集；
   - `InsertSysUserAuthCommandHandler` 增加自我授权防护（见 R12）。
4. **前端请求形态对齐（必做）**：`userAuthRoleUpdate` 现为 `putWithMsg(url, { roleIds, userId })`（body），而后端是 `[FromQuery] long userId, [FromQuery] long[]? roleIds`（OpenAPI 基线记录 `query:roleIds` / `query:userId`）。改为 `putWithMsg(url, undefined, { params: { userId, roleIds }, paramsSerializer: serializeQueryParams })`；**不改后端、不改基线**。PUT 的 query 序列化不会自动补齐，必须显式传 `paramsSerializer`。
5. 清理 `api/system/user/index.ts` 中"这个方法未调用过"注释，并为两个封装补返回类型（`UserInfoResponse`）。
6. i18n：新增 `pages.system.user.authRoleTitle / authRoleSave / authRoleSuccess / authRoleEmpty` 等 key（zh-CN / en-US 同步），或最大化复用 `pages.system.role.*` 现有文案。

**验收标准**
- 从用户行「更多」→「分配角色」可完成勾选并保存；重新打开时回显正确。
- 通过隐藏菜单路由 `user-auth/role/:userId` 访问同样可用。
- 本人/超管行无入口；非超管直接调 PUT 接口改本人角色被拒。
- `getUserAuthRole` / `userAuthRoleUpdate` 有真实调用方，死代码清除。

### R5 角色分配列表检索（P2）

**现状证据**
- `role-assign/index.vue:224-230`、`role-assign/role-assign-drawer.vue:121-126` 均 `SearchForm :fields="[]"`；后端 `SysUserRoleUserQueryHandlers.cs:49-80` 已支持 `UserName / Status / PhoneNumber / Keyword`。

**方案**
1. 两侧 `SearchForm` 增加字段：`keyword`（账号/姓名/手机号，对应后端 `Keyword`）、`userName`（账号）、`status`（字典 `SYS_NORMAL_DISABLE`）；抽屉内可只保留 `keyword` + `status`。
2. 后端补齐 `NickName` 透传：`GetSysUserAllocatedPageQuery` / `GetSysUserUnallocatedPageQuery` 记录增加 `NickName`，Handler 构造 `UserPageCriteria` 时一并传入（当前只映射了 `UserName`，见 `SysUserRoleUserQueryHandlers.cs:54-58`、`:75-79`）。
3. 提交/重置事件沿用现有 `handleSearchSubmit` / `handleSearchReset` 模式，网格查询参数自动带上。

**验收标准**
- 已分配/未分配列表可按关键词、账号、状态过滤；结果与用户列表口径一致（共用 `SysUserFilterAssembler`）。
- 清空搜索后恢复全量分页。

### R6 直属上级选择器升级（P2）

**现状证据**
- `user-modal.vue:173-180` `setupManagerOptions()`：`userList({ pageNum: 1, pageSize: 1000 })` 后前端过滤停用与本人，存在静默截断。

**方案**
1. 移除 `managerOptions / managerLoading / setupManagerOptions` 与相关 `userList` 调用。
2. 模板改为 `SelectorField`：`source = createUserSelectorSource({ disableInactive: true })`，`:exclude-keys="[formData.userId]"`（编辑态排除本人），`mode="single"`，`:model-value="formData.managerId"`，`title` 使用 `pages.system.user.manager`（或就近 i18n key）。
3. 回填交由 SelectorField 的水合能力（`resolve` 已实现，见 `selectors/sources/user.ts:108-118`）。
4. 提交语义不变（`managerId` 为空表示无上级，后端 `EnsureManagerAsync` 已兼容）。

**验收标准**
- 组织规模 > 1000 时仍可搜索到任意正常用户；停用用户不可选；编辑态本人不出现在候选中且能正确回显既有上级。

### R7 顶级部门可调整上级（P2）

**现状证据**
- `dept-modal.vue:177-189` 上级 `FormItem` 带 `v-if="formData.parentId !== 0"`，顶层部门无法改为子部门；后端 `SysDeptCommands.cs:137-165` 已支持 `MoveTo` / `MoveToRoot` 双向迁移。

**方案**
1. 去掉 `v-if`，上级选择器始终展示；`allowClear` 且 placeholder 表达"不选择即为顶级部门"。
2. 表单提交前归一化：`parentId == null || parentId === '' → 0`（顶级）。
3. `initDeptSelect` 相应调整：`parentId === 0` 时不调用 `deptNodeList`，直接全量正常部门候选（与新增一致），保证顶层 ⇄ 子级切换时候选树正确重载。
4. `parentId` 校验放宽为"允许为空（=0）"，与后端 `body.ParentId ?? entity.ParentId` 的根修语义一致。

**验收标准**
- 编辑顶级部门可挂到任意正常部门之下；编辑子部门可清空上级回到顶层；提交后 `ancestors` 与后代祖级链正确（后端已保证）。

### R8 用户角色必填口径对齐（P3）

**现状证据**
- `user-modal.vue:132-138` `roleIds` 必填；后端 `FilterRolesAsync`（`SysUserCommands.cs:88-91`）允许空数组（仅"剔除超管后为空"才报错）。

**方案**
- 前端移除 `roleIds` 必填规则，placeholder/帮助文案说明"不选择角色的用户无任何菜单权限"；与后端允许无角色的口径一致。
- 后端不改。

**验收标准**
- 新建无角色用户可保存成功；编辑时清空全部角色可保存成功。

### R9 角色候选剔除超管角色（P3）

**现状证据**
- `GetSysRoleOptionsQueryHandler`（`SysRoleQueryHandlers.cs:86-108`）只按 `Status==Normal` + 数据权限过滤；`LoadAllRolesAsync`（`UserQueries.cs:63-76`）已有"非超管目标剔除超管角色"口径。
- 消费方共 6 处：`user-modal.vue:242`、`ResourceGrantEditor.vue:18,156`、`sensitive-term-modal.vue:10,124`、`business-app/scope-editor.vue:71`、`ai/quota/quota-subject-field.vue:95`、`workflow` 启动范围（测试 mock）。

**方案**
- `GetSysRoleOptionsQueryHandler` 返回前按 `currentUser.IsAdmin` 决定是否过滤 `SuperAdmin` 角色，与 `LoadAllRolesAsync` 完全同口径。
- 语义说明：资源授权 / 敏感词 / 业务范围 / 额度主体 / 用户授权等场景均不应把超管角色作为可授予对象；后端守卫（`FilterRolesAsync`、各授权命令的超管校验）本就拒绝该类提交，本次是让"所见即所得"。
- 去重：不在 `GetSysRoleOptionsQueryHandler` 再写一遍 `IsAdmin + SuperAdmin` 判定，直接在 `UserQueries` 抽一个公共方法（如 `FilterGrantableRoles`），与 `LoadAllRolesAsync:74-76` 共用同一份口径。
- 残余边界（明示）：**admin 新增用户时仍能在候选中看到超管角色**——这是既有口径（admin 可授超管），非缺陷；R9 只约束非超管可见性。
- 前端零改动；同步更新受影响单测 mock（如 `quota-subject-field.test.ts` 等中断言超管角色的用例）。

**验收标准**
- 非超管用户调用 `optionselect` 不返回超管角色；超管调用返回全部正常角色；上述 6 个消费方功能回归通过。

### R10 补齐 Role 类型契约（P3）

**现状证据**
- `api/system/role/model.d.ts:3-19` 无 `authorizedDomains`；`role/data.tsx:79` 使用 `row.authorizedDomains`（columns 为 `VxeGridProps['columns']`，行类型隐式 any，故 typecheck 不报）。

**方案**
- `Role` 增加 `authorizedDomains?: string[]`；后续可逐步为 VXE 列定义补充行泛型（本次不强求，避免扩大 diff）。

**验收标准**
- `pnpm --dir frontend/admin typecheck` 通过；`authorizedDomains` 有明确类型来源。

### R11 窄屏授权面板抽屉化（P3）

**现状证据**
- `role/index.vue:14` `AuthUserPanel` 带 `hidden ... xl:block`，窄屏完全不可用。

**方案**
- `< xl` 时在角色面板工具栏显示「授权用户」按钮，点击打开抽屉（antd `Drawer` 或 Vben drawer），内容直接渲染 `AuthUserPanel` 组件；抽屉关闭时保持 mitt 事件行为不变（`reset` 已有清空逻辑）。
- 桌面端布局不变。

**验收标准**
- 1280px 以下可通过抽屉查看/操作当前角色的已分配用户；1440px 及以上维持左右分栏。

### R12 自我授权防护（P2）

**现状证据**
- `InsertSysUserAuthCommandHandler`（`SysUserCommands.cs:408-414`）与 `UpdateSysUserCommand` 均未禁止修改当前登录用户自身角色；前端已隐藏编辑入口（`index.vue:364-367`），但缺后端纵深防御。

**方案**
- `InsertSysUserAuthCommandHandler`：`if (command.UserId == currentUser.UserId && !currentUser.IsAdmin) throw new ServiceException("不允许修改本人的角色")`，置于数据范围校验之后、任何写入之前。
- `UpdateSysUserCommand`：当目标为当前登录用户且当前用户非超管时，若 `body.RoleIds != null`（提交角色）或 `status` 相对库中现值发生变化，拒绝并提示；昵称/邮箱/手机等资料字段不受影响（个人中心走独立命令）。**判定顺序**：当前实现先把实体放在关联替换之后加载（`:274`），需提前到方法开头加载（或先取 `Status`），才能可靠比对"状态是否变化"，并在写操作前完成拒绝。
- `ChangeSysUserStatusCommand`：同样加自我状态防护（否则接口直调可自我停用，而个人中心无启用入口，只能靠管理员解救）。
- 目的：即使未来新增任何"改角色/改状态"入口，也无法自我提权或自我停用；超管不受限（其权限模型本身即最高）。
- 单测：`SysUserCommandHandlerTests` 增加两组拒绝用例。

**验收标准**
- 非超管用户以任意方式（接口直调）修改本人角色/状态均被拒；超管操作不受影响；他人之间的授权行为不受影响。

---

## 5. 改动清单总表

### 5.1 前端

| 文件 | 动作 | 关联 |
| --- | --- | --- |
| `packages/foundation/src/core/utils/validators.ts`（新增） | 手机号/邮箱校验纯函数 | R1/R13 |
| `packages/foundation/src/core/index.ts` | 导出 validators | R13 |
| `packages/foundation/src/core/utils/__tests__/validators.test.ts`（新增） | 单测 | R1 |
| `admin/src/views/system/dept/dept-modal.vue` | 正则在则替换；上级候选传 `status:'0'`；`parentId` 空值归一化与选择器常显 | R1/R3/R7 |
| `admin/src/api/system/dept/index.ts` | **不改**（`deptList` 已支持 `status`；`deptNodeList` 签名不变，过滤在后端读模型完成） | R3 |
| `admin/src/views/system/dept/index.vue` | 停用行禁用了「新增子级」 | R3 |
| `admin/src/views/system/user/user-modal.vue` | 部门 `:api` 传 `status:'0'`；手机号规则共享；`roleIds` 去必填；停用部门提示条；`managerId` 改 SelectorField | R1/R2/R6/R8 |
| `admin/src/api/system/user/index.ts` | `getDeptTree(params?)`；`userAuthRoleUpdate` 由 body 改 query（带 `paramsSerializer`）；补返回类型；清理"未调用过"注释 | R2/R4 |
| `admin/src/views/system/user/auth-role-panel.vue`（新增） | 分配角色内容组件（摘要 + 角色多选 + 保存），唯一实现 | R4 |
| `admin/src/views/system/user/authRole.vue` | 占位 → 路由页壳（Page + AuthRolePanel） | R4 |
| `admin/src/views/system/user/index.vue` | 「更多」加入口 + 挂载弹窗 + 本人/超管排除 | R4 |
| `admin/src/api/system/role/model.d.ts` | `Role` 补 `authorizedDomains?: string[]`（`:3-19`） | R10 |
| `admin/src/views/system/role-assign/index.vue` | SearchForm 字段（keyword/userName/status） | R5 |
| `admin/src/views/system/role-assign/role-assign-drawer.vue` | SearchForm 字段（keyword/status） | R5 |
| `admin/src/views/system/role/index.vue` | 窄屏抽屉 + 按钮 | R11 |
| `admin/src/views/system/user/user-search.vue` 等既有检索 | 复用，无改动 | R5 |

### 5.2 后端

| 文件 | 动作 | 关联 |
| --- | --- | --- |
| `Persistence/.../Repositories/Rbac/SysDeptRepository.cs` + `Application/.../Ports/ISysDeptRepository.cs` | 新增 `IsUsableAsync`（可见 + Normal） | R2 |
| `Application/System/Rbac/SysUserCommands.cs` | 新增 `EnsureDeptUsableAsync`；Add/Update 调用点切换；Update 提前加载实体并加自我修改防护；`ChangeSysUserStatus` 加自我状态防护 | R2/R12 |
| `Application/System/Rbac/SysUserImport.cs` | 新增分支切 `IsUsableAsync`；更新分支补同一校验 | R2 |
| `ReadModels/System/Rbac/SysDeptQueryHandlers.cs` | 排除节点 Handler 固定叠加 `status = Normal`（不动路由/契约） | R3 |
| `ReadModels/System/Rbac/SysUserRoleUserQueryHandlers.cs` | 授权角色 Handler 补 `RoleIds`；allocated/unallocated 构造 criteria 补 `NickName` | R4/R5 |
| `Application/System/Rbac/SysUserQueries.cs` | `GetSysUserAllocatedPageQuery` / `GetSysUserUnallocatedPageQuery` 记录加 `NickName` | R5 |
| `ReadModels/System/Rbac/UserQueries.cs` | 抽公共方法供 optionselect 与授权回显共用的「可授予角色」判定 | R9 |
| `ReadModels/System/Rbac/SysRoleQueryHandlers.cs` | optionselect 剔除非超管可见的超管角色（复用公共判定） | R9 |

### 5.3 测试

| 工程 | 动作 | 关联 |
| --- | --- | --- |
| UnitTests | `SysUserCommandHandlerTests`（IsUsableAsync mock、自我授权拒绝）、`SysUserImportCommandHandlerTests`、`SysPostCommandHandlerTests` 同步 | R2/R12 |
| UnitTests / 前端 vitest | foundation 正则单测；角色候选相关用例按新口径更新 | R1/R9 |
| ContractTests | 复核 `openapi.baseline.json`（预期不变；若变则同步基线并跑 contract-gate） | R4 |
| IntegrationTests | 停用部门写入拒绝用例；操作日志 `/authRole` 推断用例保持 | R2/R4 |

---

## 6. 实施计划与门禁

| 阶段 | 内容 | 出口标准 |
| --- | --- | --- |
| M1（P1） | R1、R2、R3 | 后端 `backend/tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿 |
| M2（P2） | R4、R5、R6、R7、R12 | 同上；`authRole` 页面手测通过；契约基线复核 |
| M3（P3/增强） | R8、R9、R10、R11、R13 | 动了共享包（foundation/ui），追加 `pnpm gate`（含 boundaries） |

执行要求：
- 每阶段独立提交，禁止把 P1 修复与 P3 优化混在一个提交里（便于回滚与评审）。
- 后端改动遵守 `backend/AGENTS.md`：命令类操作继续标 `ITransactionalCommand`；日志只用 `[LoggerMessage]`；不新增裸读配置。
- 前端共享包改动后必须跑 `pnpm check:boundaries`；依赖版本一律走 `pnpm-workspace.yaml` catalog。

---

## 7. 测试与验收策略

1. **单元 / 组件测试**
   - `validators.test.ts`：手机号正则正反例。
   - `EnsureDeptUsableAsync`：可见但停用 → 拒绝；不可见 → 拒绝；可见且正常 → 放行。
   - `InsertSysUserAuthCommandHandler`：非超管改本人 → 拒绝；改他人 → 放行；超管改本人 → 放行。
   - `DeptTreeSelect`：本次不改，不新增组件测试（仅回归既有用例）。
2. **集成测试**
   - 用户新增/编辑/导入三条路径对停用部门的拒绝；错误信息可回显。
   - 部门新增/改上级对停用父部门的拒绝（既有用例应继续通过——后端约束未变，本次只是让前端不再给非法候选）。
3. **契约测试**：OpenAPI 基线比对；本方案仅补响应字段填充值、不改路由与参数形态，预期基线不变（若实现中产生 schema 差异则同步更新基线并重跑契约门禁）。
4. **手工 / E2E 回归重点**
   - 分配角色页面两种进入方式（行内弹窗、隐藏菜单路由）。
   - 角色分配列表搜索、抽屉选人、批量授权幂等。
   - 窄屏抽屉与桌面分栏。
   - 角色候选口径变化后的 5 个业务消费方（资源授权、敏感词、业务应用、AI 额度、工作流启动范围）。
5. **Mock 与环境陷阱（实施前必读）**
   - `ISysDeptRepository` 的 mock 由 `IsVisibleAsync` 改为 `IsUsableAsync` 后，**未配置的调用返回 `false`**：所有依赖「部门可见」的现有用例会集体变红。改造时逐用例补齐 `.Returns(true)`，不要依赖默认值。
   - 集成测试缺 MySQL/Redis 环境时必须 `Skip.If(...)` 显式跳过，禁止用 `if (!ready) return;` 冒充通过。
   - R9 需同步检查前端单测中断言「超管角色出现」的用例（如额度主体字段），按新口径更新期望值。

---

## 8. 风险与回滚

| 风险 | 影响 | 缓解 |
| --- | --- | --- |
| 角色候选剔除超管角色影响 5 个消费方 | 中：若某场景确实需要向超管角色授权，会看不到该选项 | 语义上后端守卫本就拒绝此类提交；上线前逐一走查消费方并在测试中断言；如需例外，另开需求按场景放宽（不改全局口径） |
| 停用部门校验导致"编辑历史用户"被迫改部门 | 低：项目未发布、无存量数据 | 前端提示条 + 必填校验自然阻止误提交；如未来有存量数据再补"只读展示 + 强制迁移"流程 |
| `IsUsableAsync` 增加一次实体加载 | 低：单次额外查询 | 与 `IsVisibleAsync` 合并实现（一次查询同时取状态与可见性），避免两次往返 |
| 窄屏抽屉与 mitt 事件生命周期 | 低：抽屉卸载重挂可能丢选中态 | 复用现有 `reset` 事件与 `roleId` 状态；抽屉内组件不做额外缓存 |
| Mock 替换引发既有用例集体变红 | 中：NSubstitute 未配置成员默认 `false`，回归时容易误判为代码缺陷 | 改造前先把所有相关 deptId 的 `IsUsableAsync` 配置为 `true`，再新增反向用例；提交前跑完整门禁而非只跑新用例 |
| 方案范围蔓延 | 中 | 严格执行 §1.2 非目标；每阶段独立提交，便于按需回退 |

回滚方式：所有改动为增量式、按需求编号组织，可单条回退；无数据库结构变更、无种子 ID 变更、无配置键新增，回滚无残留。

---

## 9. 附录：验证报告条目 → 方案映射

| 验证报告条目 | 方案 |
| --- | --- |
| D1 手机号正则错误 | R1 |
| D2 停用部门可被选为用户归属 | R2 |
| D3 上级候选含停用部门 | R3 |
| D4 分配角色视图缺失 / 死代码 | R4 |
| D5 角色分配无搜索 | R5 |
| D6 直属上级截断 | R6 |
| D7 顶级部门不可改上级 | R7 |
| D8 roleIds 必填口径 | R8 |
| D9 超管角色可见可勾 | R9 |
| D10 Role 类型缺字段 | R10 |
| D11 窄屏授权面板 | R11 |
| §6.1 自我授权边界 | R12 |
| 增强（校验一致性） | R13 |

---

*方案完*
