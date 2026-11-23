# 组织机构 / 用户 / 角色权限修复与功能完善方案（system-rbac-remediation-plan）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

> 文档性质：技术设计（TDD）｜优先级：高
> 前置审查：基于对 `SysDeptController` / `SysPostController` / `SysRoleController` / `SysUserController` 及其 Application/Domain/Infrastructure 全链条代码审查（2026-11），问题编号沿用审查报告（A=高危安全、B=中危、C=功能缺陷）。
> 复核修订（2026-11-20）：逐条比对当前代码后修正——**A2 降级为高危→中危**（`BcryptPasswordService.Verify` 对空口令返回 false，空密码账号是死账号、无法登录，原文"可直接登录"结论错误）；**B4 缺口收窄**（`SysPostRepository` 的 Get/Update/Delete 已在仓储层叠加数据权限，不存在 IDOR，真实缺口仅为 Add 无 DeptId 可见性校验 + Delete 静默跳过）；**W1 补目标用户数据范围校验**（原方案只堵角色侧，非超管仍可给不可见用户授可见角色）；**W2 对齐源端语义**（Password 为 null → 回退 initPassword 是主路径而非双保险）；**W5 实体特性方案因违反 Domain 禁 ORM 门禁改为 FluentApi + Ado DDL 兜底**；**W6 种子参数 ID 段修正为核心段内顺延**（1761700000000000007 起）。
> 实施进度（2026-11-20）：**W1-W9 全部工作包已落地，全量门禁全绿**（ArchTests 39 / ContractTests 36 / UnitTests 571 / Demo 22 / Workflow 282 / 离线集成 157；前端 typecheck + test:unit 305 通过，lint 既有错误与本次改动无关）。契约基线两处预期变更均已重生成并审查 diff：W9-C9（importTemplate 权限码）、W8（4 Bo + 4 Vo schema 新增 version 字段）。实施中的设计修正已回写：§5.2（岗位 Update 无需改动，仓储已拦）、§6.2（新父级校验收窄到迁移分支内，避免与级联启用冲突）、§7.2（FreeSql 全局过滤器同样作用于 Delete，物理删除须 DisableGlobalFilter）、§9-W8（仓储 CAS 对齐代码生成模板范式"0 行返回 false + Handler 抛 ConcurrencyConflictException"；分层 CAS 语义——编辑主链强 CAS / 行内操作弱 CAS）。**B7 修复后 AGENTS.md"更新必须乐观锁 CAS"约定在系统四实体上真实成立。**
> 关联文档：`auth-security-remediation-plan.md`（认证/会话层整改，与本方案无重叠——本方案 B8 密码错误计数经核对未见于 `auth-hardening-plan.md`，属新增项）；`module-refactor-plan.md`（分层范式）；`cutover-runbook.md`（双跑期约束）。
> 前提约束：项目未发布，无存量数据兼容负担，修复可一步到位，不设兼容层。

---

## 1. 背景与目标

对组织机构（部门/岗位）、用户、角色及权限配置功能完成端到端审查后，结论是：**主干链路（CQRS 用例、内置保护、会话即时联动、权限码门禁、数据范围 SQL 注入）复刻完整、结构清晰**，无需结构性重构。但存在 1 个可利用的高危漏洞、9 个中危缺口与若干低危项：

| 编号 | 问题 | 定级 | 根因 | 位置 |
|---|---|---|---|---|
| A1 | `authUser/selectAll` 等系列可越权授予/取消超管角色（权限提升） | 🔴 高危 | Handler 无角色数据范围校验、无超管角色剔除、无目标用户数据范围校验；注释声称"控制器前置完成"但控制器未做 | `SysRoleCommands.cs:243-310` |
| A2 | 可创建空密码死账号；重置/修改密码无强度校验，空串可变相锁号 | � 中危 | `Hash(body.Password ?? "")` 无兜底无校验；登录侧 `Verify` 拒绝空口令故死账号无法登录（原审查误判为可直接登录，降级） | `SysUserCommands.cs:159,291`、`BcryptPasswordService.cs:23` |
| B1 | 部门迁移无环检测，可形成祖先环 | 🟠 中危 | 仅拦 `parentId == deptId`，不查新父级是否为后代 | `SysDeptCommands.cs:83-86` |
| B2 | 部门修改 ParentId 缺省按 0：唯一性漏检、误导性权限报错、新父级不存在静默丢弃迁移 | 🟠 中危 | `body.ParentId ?? 0` 而非取库中现值 | `SysDeptCommands.cs:78,101-118` |
| B3 | 部门新增无数据权限校验；级联启用祖先越权写放大 | 🟠 中危 | Add Handler 无 `EnsureDataScopeAsync` | `SysDeptCommands.cs:24-53,129-139` |
| B4 | 岗位 Add 无 DeptId 可见性校验；批量删除不可见 ID 静默跳过 | 🟠 中危 | 仓储层 Get/Update/Delete 已叠加数据权限（非 IDOR，原审查结论有误），缺口仅剩 Add 与 Delete 语义 | `SysPostCommands.cs:19-41,85-106`、`SysPostRepository.cs:73-120` |
| B5 | 角色菜单授权不校验 MenuIds 存在性 | 🟠 中危 | `ReplaceMenusAsync` 直插 | `SysRoleCommands.cs:192` |
| B6 | 唯一性仅靠先查后插（TOCTOU），无数据库唯一索引兜底 | 🟠 中危 | 映射中均为普通索引 | `EntityMappings.System.cs` |
| B7 | 四实体更新无乐观锁 CAS，违背 AGENTS.md 约定 | 🟠 中危 | 实体无 Version 列，裸 `WHERE id` | 各仓储 `UpdateAsync` |
| B8 | 密码错误计数未实现，账号锁定名存实亡，unlock 端点空转 | 🟠 中危 | `PWD_ERR_CNT_KEY` 只有删除无递增 | `PasswordAuthStrategy.cs` |
| C 系列 | 状态归一化宽松、个人资料会话不刷新、EditPermission 无防重、导入绕过校验、岗位挂无效部门、删除部门不清理 sys_role_dept 等 | 🟡 低危 | 见 §10 | 各处 |

**目标**：按 P0 → P1 → P2 → P3 顺序修复，每个工作包独立交付、独立回滚、配套测试；交付时五套门禁全绿。

**非目标**：不改造数据权限为全局拦截器（现有显式调用模式已有测试覆盖，改拦截器属大重构收益不成比例）；不引入密码复杂度策略引擎（对齐源端长度规则即可）；不修改既有权限码与路由契约（ContractTests 基线不动，除 W8 乐观锁显式声明外）。

---

## 2. 方案总览与实施顺序

    实施顺序（每步一个独立可回滚的交付单元）：

    P0  W1  authUser 系列越权收口（A1）        —— Application 层守卫复用，无契约影响
    P1  W2  密码链路补强（A2）                 —— Validator + initPassword 兜底，无契约影响（A2 复核降级后由 P0 移入 P1，工作量小可与 W1 同批交付）
    P1  W3  岗位/部门写路径数据权限收口（B4/B3）—— Application 层守卫复用
    P1  W4  部门迁移健壮性（B1/B2）            —— Handler 内校验重排，无契约影响
    P2  W5  唯一索引兜底 + 墓碑清理（B6）       —— 映射 + 仓储，DDL 自动同步
    P2  W6  密码错误计数与账号锁定（B8）        —— Infrastructure/Identity
    P2  W7  角色菜单授权存在性校验（B5）        —— Application + Reader 端口
    P2  W8  乐观锁 CAS（B7）                   —— 跨契约与前端联动，可独立迭代
    P3  W9  低危功能缺陷打包（C 系列）          —— 各处小改

依赖关系：W1/W2/W4 无依赖可并行；W3 依赖 W1 的守卫模式（无代码依赖，仅风格对齐）；W5 的墓碑清理依赖 W3 中岗位 Delete 语义定稿；W8 涉及前端联调，建议最后或单独排期；其余无依赖。

---

## 3. P0-W1 — authUser 系列越权收口（A1）

### 3.1 现状与危害

三个 Handler 均只拦"不允许修改当前用户角色"，其余校验全部缺失：

- `SelectAllSysUserAuthCommandHandler`（`SysRoleCommands.cs:286-310`）：持有 `system:role:edit` 的普通管理员调 `PUT /system/role/authUser/selectAll?roleId=<超管角色ID>&userIds=<他人>` 即可给任意用户授予 superadmin 角色——**完整权限提升链**。Java 源端此端点有 `checkRoleDataScope`，属移植遗漏；注释"角色数据范围校验由控制器前置完成"与实现不符。
- `CancelSysUserAuthCommandHandler` / `CancelAllSysUserAuthCommandHandler`（`SysRoleCommands.cs:243-283`）：可越权剥夺任意用户（含其他管理员）的任意角色，构成收权 DoS；对靠 superadmin roleKey 判定的超管可被去权。
- **目标用户侧同样无校验**（复核补充）：非超管（数据范围=本部门）可对**不可见用户**授予自己可见的角色——横向提权不可见用户。用户侧三条授权路径（`InsertSysUserAuthCommandHandler` 等）均有目标用户数据范围校验（`SysUserGuards.EnsureDataScopeAsync`），角色侧 authUser 系列是唯一不对称缺口。

注意：**不能依赖数据范围校验隐式拦截超管角色**——若普通管理员同时持有 ALL 范围角色，`CountVisibleAsync` 会放行，必须显式拒绝。

### 3.2 设计

统一前置守卫（三个 Handler 各自调用，保持 CQRS Handler 自包含风格，不引入新过滤器）：

1. **角色存在性**：`repository.GetAsync(roleId)` 为 null → `ServiceException("角色不存在或不可见")`（防枚举：不存在与不可见同文案）；
2. **超管角色保护**：加载到的角色 `IsSuperAdmin && !currentUser.IsAdmin` → `ServiceException("不允许操作超级管理员角色")`（与 `SysRoleGuards.EnsureAllowedAsync` 语义对齐；注意现有 `EnsureAllowedAsync` 签名收 `SysRoleBo`，authUser 命令无 Bo，**需新写按 roleId 加载判断的变体**，不能直接复用）；
3. **角色数据范围**：复用既有 `SysRoleGuards.EnsureDataScopeAsync(repository, currentUser, [roleId], ct)`（`SysRoleCommands.cs:76-87`），零新代码；
4. **目标用户数据范围**（复核新增）：`ISysUserRepository` 新增 `CountVisibleAsync(IReadOnlyCollection<long>)`（对齐 `ISysRoleRepository` 既有模式，一次批量查询），数量与请求不符 → `ServiceException("没有权限访问用户数据")`；超管放行；
5. 修正 `SelectAllSysUserAuthCommandHandler` 的失实注释为"数据范围校验在本 Handler 内完成"。

抽取私有静态方法 `SysRoleGuards.EnsureAuthOperableAsync(ISysRoleRepository, ISysUserRepository, ICurrentUser, long roleId, long[] userIds, CancellationToken)` 封装上述四步（角色存在性 + 超管保护 + 角色数据范围 + 目标用户数据范围），三个 Handler 一行调用。

**对齐说明**：源端仅做 `checkRoleDataScope`（角色侧）；本方案额外加超管角色显式拒绝与目标用户数据范围校验，与用户侧 `FilterRolesAsync` 的超管剔除（`SysUserCommands.cs:92-99`）及 `InsertSysUserAuthCommandHandler` 的目标用户校验保持体系一致——用户侧三条授权路径已防提权，角色侧此前是唯一缺口。

### 3.3 验证（UnitTests）

`SysRoleUserMenuTests` 新增 `SelectAll_CancelAuth` 用例组：

- 非超管对超管角色 SelectAll → 拒绝且 `AddRolesAsync` 未被调用；
- 非超管对不可见角色 SelectAll/Cancel/CancelAll → 拒绝；
- 非超管对可见角色但目标用户不可见 SelectAll/CancelAll → 拒绝；
- 角色不存在 → 拒绝；
- 超管对可见角色与可见用户 SelectAll → 放行且会话刷新被调用；
- 操作自己（既有用例语义回归）→ 仍拒绝。

---

## 4. P1-W2 — 密码链路补强（A2）

### 4.1 现状与危害

- 新增用户：`SysUserBoValidator` 不校验 Password，`AddSysUserCommandHandler:159` 对空串做 BCrypt 哈希落库。**复核修正**：登录侧 `BcryptPasswordService.Verify`（`BcryptPasswordService.cs:23`）对空 `providedPassword` 直接返回 false，空密码账号是**死账号**（无法登录），不构成可利用的登录漏洞——原审查"空密码可直接登录"结论有误，据此 A2 由高危降级为中危。真实危害：死账号功能缺陷 + 与导入路径行为不一致（`SysUserImport.cs:45-48` 有 initPassword 兜底）。
- `ResetSysUserPwdCommandHandler:291`：无 Validator、无强度校验，可将任意用户密码重置为空串（变相锁号）或 1 位弱口令。
- `ChangeSysUserPwdCommandHandler:400-429`：仅"旧密码正确 + 新旧不同"，可设 1 位密码。

### 4.2 设计

1. **Validator 补规则**（对齐源端 `SysUserBo` 语义：`@Size(min=5, max=20)` 对 null 不生效、对空串生效）：
   - `SysUserBoValidator` 新增：Password **非 null** 时长度 5-20（null 放行——Add 场景缺省走 initPassword 回退，见第 2 点；空串/越界拒绝）；
   - 新增 `SysUserPwdBoValidator`（挂 `ResetSysUserPwdCommand` / `ChangeSysUserPwdCommand`）：Password 非空、长度 5-20（重置/改密场景无回退路径，必须显式提交）。
2. **initPassword 兜底（主路径，非双保险）**：对齐源端 `insertUser`——Password 为 null/空白时回退 `sys.user.initPassword`。将 `SysUserImport.cs:33-48` 的读取逻辑抽为公共方法（`Application/System` 内静态类，如 `SysUserPasswordDefaults.GetAsync(ISysConfigRepository...)`），`AddSysUserCommandHandler` 在 Password 空白时调用。**注意**：若 Validator 对 Add 场景强制非空，此回退永不触发；必须保留"null → 回退"通道才是源端语义（新增用户可不填密码、以初始密码登录）。
3. **领域不变量**：`SysUser.ResetPassword` 已拒绝空哈希（既有测试覆盖），无需改动；`BcryptPasswordService.ContainsInvalidChar`（`BcryptPasswordService.cs:33`，从未被调用）直接**删除**，避免维护无消费方的死代码。
4. **登录侧不改动**：`Verify` 拒绝空口令的行为是合理的纵深防御，保留；防线主建在写入侧。

### 4.3 验证（UnitTests）

- 新增用户不传密码 → 落库哈希为 initPassword 的哈希；
- 新增用户传空串/长度 <5 或 >20 的密码 → Validator 拒绝；
- 重置/修改密码为空或长度越界 → 拒绝；
- 既有"修改密码旧密码错误应拒绝"用例回归。

---

## 5. P1-W3 — 岗位/部门写路径数据权限收口（B4/B3）

### 5.1 现状与危害

**复核修正**：原审查称"岗位写操作全链无数据权限（IDOR）"**结论有误**——`SysPostRepository` 的 `GetAsync`/`GetByIdsAsync`/`UpdateAsync`（`SysPostRepository.cs:75` 前置 `IsVisibleAsync`，不可见返回 false）/`DeleteAsync`（L108 叠加 `ApplyPermissionsAsync` 过滤可见 ID）**已在仓储层防 IDOR**，不存在"按 ID 修改/删除不可见岗位"的越权。真实缺口为：

- 岗位 Add：无 DeptId 可见性校验——非超管可在不可见部门下建岗位（新建岗位因 dept_id 不可见对自己也不可见，危害有限，但与 `AddSysUserCommandHandler` 的 `EnsureDeptDataScopeAsync` 体系不一致）；同时无"部门存在且未停用"校验（C5）。
- 岗位 Delete：不可见 ID 被 `DeleteAsync` 静默跳过（L108-114 过滤后仅删可见行），调用方无部分失败感知。
- 岗位 Update：不可见时 `GetAsync` 返回 null → 报"岗位不存在，无法修改"（GetAsync 已叠加权限过滤），文案可接受，**无需改动**。
- 部门：Add 不校验 ParentId 可见性，非超管可在任意（含不可见）父部门下建子部门；级联启用祖先（`SysDeptCommands.cs:129-139`）会越权启用不可见部门。

体系不一致的准确描述：岗位防护在仓储层、用户/部门/角色在 Application 层（Guards）——本包将岗位 Add 缺口补到 Application 层与体系对齐，仓储层既有防护保留（纵深防御）。

### 5.2 设计

**岗位**：

1. `AddSysPostCommandHandler`：前置 `SysUserGuards.EnsureDeptDataScopeAsync(deptRepository, currentUser, body.DeptId)`（同程序集 internal 可见，直接复用，零新代码；第三处复用出现时再评估抽共享类）；同时补"新部门存在且未停用"校验（C5，一并落地避免二次触碰）；
2. `DeleteSysPostCommandHandler`：`GetByIdsAsync` 返回数量 ≠ 请求 ID 数 → `ServiceException("没有权限访问岗位的数据或岗位不存在")`（fail-fast，替代静默跳过）；
3. Update 不改动（见 5.1）。

**部门**：

4. `AddSysDeptCommandHandler`：在父部门存在性校验后追加 `EnsureDataScopeAsync(deptRepository, currentUser, parentId)`（部门可见性，非超管拦截）；
5. 级联启用祖先：启用前逐祖先校验 `IsVisibleAsync`，不可见则跳过该祖先并记 Warning 日志。语义损失可接受——"停用父级下存在启用子级"的不变量已由 Update 停用前置校验（`SysDeptCommands.cs:87-97`）保证，正常流程不会出现"需启用不可见祖先"的场景，此分支仅防御脏数据；
6. `DeleteSysDeptCommandHandler` 校验顺序调整：数据范围校验（`SysDeptCommands.cs:195-198`）**移到占用校验之前**，消除"先泄露占用信息再报权限错误"的探测面，并与 Update 的"权限最先"顺序对齐。

### 5.3 验证（UnitTests）

- 非超管在不可见部门下 Add 岗位 → 拒绝；Add 岗位挂停用/不存在部门 → 拒绝；
- 批量删除含不可见 ID → 拒绝且不删任何行；
- 非超管在不可见父部门下 Add 部门 → 拒绝；
- 非超管删除不可见部门 → 权限错误（而非占用信息）；
- 级联启用含不可见祖先 → 跳过且不抛异常；
- 既有全部用例回归（`SysDeptPostCommandHandlerTests` 中 mock 的 `IsVisibleAsync` 需补返回值）。

---

## 6. P1-W4 — 部门迁移健壮性（B1/B2）

### 6.1 现状与危害

`UpdateSysDeptCommandHandler`（`SysDeptCommands.cs:60-159`）：

- **B2**：`parentId = body.ParentId ?? 0`（L78）——客户端漏传 ParentId 时：唯一性校验在错误父级（0）下执行（漏检真实父级下重名）；非超管误触 `EnsureDataScopeAsync(0)` 报误导性权限错误；超管则走迁移分支且 `GetAsync(0)=null` 静默丢弃迁移（L105-107），请求"成功"但父级未变。
- **B1**：仅拦 `parentId == deptId`（L83-86），把 A 移到其后代 B 下形成祖先环——ancestors 语义崩坏，树构建/exclude 排除/数据范围子树查询全部失真，仅靠 depth<32 渲染保护兜底。
- 迁移分支不校验新父部门状态，可把部门移入停用父级（与 Add 的"父级必须正常"不对称）。

### 6.2 设计

Handler 内校验顺序重排（无契约影响，纯 Application 层；**实施修正**：新父级的存在性/停用/环检测收窄到**迁移分支内**执行——若对全部更新一律校验父级状态，会误拒"不改父级 + 启用子级 + 级联启用停用父级"的既有合法场景，与级联启用功能直接冲突）：

    数据范围校验（不变，最先）
      → 加载聚合 GetAsync(deptId)（提前；null → "部门不存在，无法修改"）
      → parentId = body.ParentId ?? entity.ParentId        ← B2 根修：缺省取库中现值
      → parentId == deptId → 拒绝（既有）
      → 同父级名称唯一（此时 parentId 已是正确值，B2 唯一性漏检自然修复）
      → 停用前置校验（不变）
      → 迁移分支（entity.ParentId != parentId）：
          · 新父级数据范围（parentId=0 挂根时非超管自然被拒，行为不变）
          · parentId != 0 且 GetAsync(parentId) == null → ServiceException("上级部门不存在")   ← 静默丢弃改显式报错
          · newParent.Status != NORMAL → 拒绝"部门停用，不允许选择"（对齐 Add 语义）
          · ParseAncestors(newParent.Ancestors).Contains(deptId) → 拒绝"不能将部门移动到自身或其子部门下"   ← B1 环检测
          · parentId == 0 → 领域行为 MoveToRoot()（新增；原实现静默丢弃挂根迁移）
          → Rebase 后代祖级链（不变）
      → UpdateDetails / 落库 / 级联启用 / 缓存失效（不变）

环检测说明：`ancestors` 链检查一次 `GetAsync` 即可完成（新父级已在手），无需 `GetDescendantsAsync` 全量查询；`ParseAncestors` 已有容错实现与测试。对历史脏数据已形成的环，本修复不自动矫正（检测到时拒绝写入即可），数据修复另走运维脚本。

### 6.3 验证（UnitTests）

- 修改不传 ParentId → 使用库中现父级，唯一性校验在真实父级下执行（构造同名兄弟部门断言拒绝）；
- 迁移到不存在的父级 → 显式报错（非静默成功）；
- 迁移到停用父级 → 拒绝；
- 迁移到直接子部门 / 深层后代 → 拒绝；
- 既有 `MoveTo`+`RebaseAncestors` 领域测试回归。

---

## 7. P2-W5 — 唯一索引兜底与墓碑清理（B6）

### 7.1 现状与危害

账号/角色名/权限字符/岗位编码/部门同父级重名的唯一性全部依赖应用层先查后插，并发窗口可落重复数据；映射中 `idx_sys_user_user_name`、`idx_sys_role_role_key` 均为普通索引，`sys_post` 无任何索引（源端 MySQL DDL 有 `uk_post_code`，CodeFirst 同步不会创建）。重复账号直接破坏登录语义。

### 7.2 设计

**难点**：直接加唯一索引与逻辑删除冲突——已删除行（del_flag='1'）仍占用唯一键，导致"删除后无法重建同名账号"的功能缺陷（源端 `uk_post_code` 即有此已知问题）。

**方案**：复合唯一索引 `(业务列, del_flag)` + 插入前墓碑清理：

1. **映射声明**（`EntityMappings.System.cs`，DDL 经 `UseAutoSyncStructure(true)` 自动同步）：

   | 表 | 唯一索引 | 覆盖缺陷 |
   |---|---|---|
   | sys_user | `(user_name, del_flag)` | 重复账号 |
   | sys_role | `(role_key, del_flag)` | 重复权限字符 |
   | sys_post | `(post_code, del_flag)` | 重复岗位编码（对齐源端 uk_post_code 语义） |
   | sys_dept | `(parent_id, dept_name, del_flag)` | 同父级重名部门 |

   FreeSql 唯一性声明按 3.5 API 落地，**注意分层约束（复核修正）**：原备选"实体加 `[Index("uk_...", IsUnique = true)]` 特性"**不可行**——该特性来自 `FreeSql.DataAnnotations`，加在 Domain 实体上违反"Domain 禁止 ORM"的 ArchTests 门禁。落地路径按优先级（**实施结论**：FluentApi `Index` 无唯一重载、无 `UniqueIndex` 方法，已按路径 ② 落地为 `Infrastructure/Install/UniqueIndexInstaller`，挂载于 `ModuleSeedSyncHostedService` 种子补种之前，数据库不可用时只记日志不阻断启动）：
   ① FluentApi `a.Index(name, fields)` 若 3.5 支持唯一声明（查 `IFluentApi` 是否有 isUnique 参数/`UniqueIndex` 方法）则在 `EntityMappings.System.cs` 声明；
   ② 若 FluentApi 不支持，在启动种子补种流程（`ModuleSeedSyncHostedService`）内追加 Ado 幂等 DDL（MySQL `ALTER TABLE ... ADD UNIQUE INDEX` 前查 information_schema / SQLite `CREATE UNIQUE INDEX IF NOT EXISTS`），集中在 Infrastructure 内一个安装步骤方法；
   实现时以实际 API 为准，映射 Validate 启动校验兜底。

2. **墓碑清理**：各仓储新增 `PurgeDeletedAsync(业务键)`——插入前物理删除同业务键且 `del_flag='1'` 的行。在 Add Handler 的 `ExistsByXxx` 检查前调用。墓碑行本就是已删除数据，物理清理不损失有效审计（操作日志另有留存）。**实施修正**：原文"FreeSql 全局过滤器仅作用于 Select，`Delete<SysPost>().Where(...)` 物理删除可行"断言**有误**——FreeSql 全局过滤器同样作用于 Delete，`Where(DelFlag == "1")` 会被 DelFlag 过滤器叠加 `DelFlag == "0"` 后恒不匹配；物理删除必须显式 `DisableGlobalFilter()`（四处仓储实现均已带，实库测试验证）。

3. **冲突兜底**：`ExistsByXxx` 先查后插保留（友好错误文案）；并发漏网时在 `FreeSqlUnitOfWork.CommitAsync` 捕获数据库唯一冲突（MySQL "Duplicate entry" / SQLite "UNIQUE constraint failed"，沿异常链识别），回滚后转 `ServiceException("数据已存在，请勿重复提交")`（`GlobalExceptionFilter` 统一出口）。

4. **sys_user 补充**：`phone`/`email` 不加唯一索引（源端亦无，且空值多行会冲突），维持应用层校验。

### 7.3 验证

- UnitTests：墓碑清理后同名重建成功（Sqlite 实库，参照 `DataPermissionExtensionsTests` 的实库测试模式）；
- 并发插入唯一键冲突 → 友好错误（集成测试可选，Sqlite 串行模式下难模拟，允许以异常转换单测代替）；
- 既有唯一性用例全部回归；
- 手工冒烟：`dotnet run --project hosts/RuoYi.Api` 启动时 CodeFirst 自动建索引，`SHOW INDEX` 核对四表。

---

## 8. P2-W6 — 密码错误计数与账号锁定（B8）

### 8.1 现状与危害

`PWD_ERR_CNT_KEY` 全库只有删除逻辑（`SysUserCommands.cs:360` 的 unlock、`SysLogCommands.cs:79` 的登录成功清理），无递增/锁定——暴力破解无速率限制（仅剩端点限流这一层），`/system/user/unlock` 端点空转，账号锁定功能名存实亡。

### 8.2 设计

对齐源端 `SysPasswordService` 语义，参数走 `sys_config`（复用既有配置读取端口，与 `sys.user.initPassword` 同模式）：

1. **参数**：`sys.account.maxRetryCount`（默认 5）、`sys.account.lockTime`（默认 10，分钟）。种子数据按《种子数据规范》以 C# 实例补入核心 `InstallSeedData`（**复核修正**：核心参数已用至 `1761700000000000006`，新增参数从 `1761700000000000007` 顺延，核心段上限 `CoreConfigEnd = 1761700000000000100`——原文"1761700000000000100 起"是模块参数段起点，写错段）。
2. **计数与锁定**（`PasswordAuthStrategy` 密码校验处）：
   - 校验前：`pwd_err_lock:{userName}` 存在 → `UserException("密码输入错误 {maxRetryCount} 次，帐户锁定 {lockTime} 分钟")`；
   - 校验失败后：`IncrementAsync(pwd_err_cnt:{userName})`，达到阈值 → 写锁定键（TTL = lockTime 分钟）+ 删计数键；
   - 校验成功后：删计数键（既有 `SysLogCommands.cs:79` 路径保留，双保险）。
3. **unlock 端点激活**：`UnlockSysUserCommand` 现有"删计数键"扩展为"删计数键 + 删锁定键"；同时补 `EnsureAllowed`（超管用户保护）与 `EnsureDataScopeAsync`（目标用户可见性）——修复审查发现的越权点。
4. **键设计**：`CacheConstants` 新增 `PWD_ERR_LOCK_KEY = "pwd_err_lock:"`；TTL 与锁定时长同步，无需后台清理任务。

**分层落点**：计数逻辑在 `PasswordAuthStrategy`（Infrastructure/Identity），配置读取经 Contracts 端口，不触碰分层边界。

### 8.3 验证

- UnitTests：连续失败 N-1 次后第 N 次仍可尝试、第 N 次失败后锁定；锁定期内正确密码也拒绝；unlock 后可登录；
- 既有 `UnlockSysUserCommand` 相关与登录用例回归；
- 手工冒烟：连续输错密码观察锁定提示，unlock 端点解锁后恢复。

---

## 9. P2-W7 / W8 — 菜单授权校验与乐观锁（B5/B7）

### W7 角色菜单授权存在性校验（B5）

`UpdateSysRolePermissionCommand` 在 `ReplaceMenusAsync` 前校验 `body.MenuIds` 全部存在于 `sys_menu`（含逻辑删除过滤）：`ISysMenuReader` 新增 `CountExistingAsync(IReadOnlyCollection<long>)`，数量不符 → `ServiceException("包含不存在或已删除的菜单")`。**不做可见性校验**——授权者持有的 `system:role:edit` 已是功能权限边界，叠加数据可见性会破坏"数据范围受限但功能权限完整"的管理员给角色授权的合理场景（源端同样不校验，此处仅堵脏数据）。

验证：授权含不存在菜单 ID → 拒绝；既有会话刷新钩子用例回归。

### W8 乐观锁 CAS（B7）

**现状**：四实体均无 Version 列，`UpdateAsync` 裸 `WHERE id` 全字段 SET，并发修改丢更新无检测，违背 AGENTS.md"更新必须乐观锁 CAS"约定。

**设计**（跨契约与前端，独立排期；2026-11-20 实施前调研后细化为落地方案）：

**架构对齐调研结论**：
- `ConcurrencyConflictException` **已存在**（`SharedKernel/Exceptions/ConcurrencyConflictException.cs`，默认文案"数据已被他人修改，请刷新后重试"，映射 `HttpStatus.WARN`(601)，继承 `ServiceException`）——`GlobalExceptionFilter` 的 `ServiceException e => (e.Code, e.Message)` 分支自动覆盖，**过滤器零改动**；
- 代码生成模板（`GenTemplates.cs`）已有 CAS 范式：仓储 `Set(Version, next).Where(PK && Version == current)` 0 行**返回 false**，Handler `if (!UpdateAsync) throw new ConcurrencyConflictException()`；模板 Bo **刻意排除** version 列（模块生成代码走"加载版本"弱 CAS）——系统模块仓储/Handler 写法与模板对齐，避免两套范式；
- 前端四页编辑表单**全部走详情接口取数**（`findUserInfo`/`roleInfo`/`deptInfo`/`postInfo`）：user/dept/post 表单 `...record` 全量展开自动回传（详情返回 version 即零改动），role 两处表单为白名单式赋值需显式加 version。

**落地设计**：

1. **并发实体基类**：新建 `ConcurrencyEntity : LogicalDeleteEntity`（SharedKernel/Domain）——`int? Version { get; set; } = 1` + 领域行为 `MarkExpectedVersion(int?)`（null/<1 抛 `DomainException("数据版本缺失或非法，请刷新后重试")`）。四实体改继承 `ConcurrencyEntity`（不动 `LogicalDeleteEntity` 本身，避免 SysClient/SysOssConfig 等无关表被加列）。
2. **映射**：`EntityMappings.System.cs` 四实体各加 `version` 列（`IsNullable(false)`，Position 排业务列后）；DDL 由 CodeFirst 自动加列，默认值 1。
3. **仓储 CAS**（四仓储 `UpdateAsync`，对齐模板范式）：`Set(Version, current+1).Where(PK && Version == current)`，0 行返回 false，成功后 `entity.Version = current+1`。岗位仓储保留 `IsVisibleAsync` 前置检查（false = 不可见，与冲突区分）。同步修正 `SysPostRepository` 头部"sys_post 无 Version 列（不做 CAS）"过时注释。
4. **Handler 分层 CAS 语义**（关键设计，实施修正）：
   - **编辑主链**（UpdateSysUser/UpdateSysRole/**UpdateSysRolePermission**/UpdateSysDept/UpdateSysPost）：加载聚合后 `entity.MarkExpectedVersion(body.Version)` → **强 CAS**（期望版本来自客户端提交，检测"表单停留期间他人已修改"）；对应 Validator 补 `Version` 必传（≥1）；
   - **行内操作**（changeStatus/resetPwd/级联启用祖先/Rebase 后代/个人资料）：不调 `MarkExpectedVersion`，以加载时版本为期望 → **弱 CAS**（防并发窗口丢更新，与模板语义一致），前端零改动——原文"不做弱化通道"约束的是**编辑主链**不得缺省跳过；行内操作无表单概念，弱 CAS 是设计语义而非弱化通道；
   - Handler 的 `if (!UpdateAsync)` 分支统一改抛 `ConcurrencyConflictException()`（对齐模板；原"操作失败"文案无法区分冲突与不可见）。
5. **Bo/VO 与投影**：`SysUserBo`/`SysRoleBo`/`SysDeptBo`/`SysPostBo` 加 `int? Version`；`SysUserVo`/`SysRoleVo`/`SysDeptVo`/`SysPostVo` 加 `int? Version`；**仅四个详情 Handler 投影带出 Version**（编辑表单数据来源），列表投影不加（控制契约面；JSON 忽略 null，列表响应不含该字段）。
6. **前端**（最小改动）：`role-modal.vue` 白名单赋值处加 `version: record.version`；`role-auth-modal.vue` formData 加 `version: record.version`；`user-modal.vue`/`dept-drawer.vue`/`post-drawer.vue` 零改动（`...record` 展开自动回传）；TS 模型接口（User/Role/Dept/Post）补 `version?: number`。
7. **契约影响**：OpenAPI schema 变更（4 Bo + 4 Vo 加 version）→ `RUOYI_CONTRACT_UPDATE=1` 重生成基线并审查 diff；黄金报文含详情响应需同步核对。
8. **AGENTS.md**：落地后"更新必须乐观锁 CAS（WHERE version = 期望值）"约定真实成立，无需修订表述。

**风险与缓解**：
- 前端漏传 version（编辑主链）→ Validator 必传拦截（601 明确文案），不做缺省跳过；
- 既有单测的 Update 用例未传 version → 补 `Version = 1`（MarkExpectedVersion 兜底前移到 Validator，测试数据显式化）；
- mock `UpdateAsync.Returns(false)` 的既有用例 → 断言从"操作失败"改为冲突异常文案。

**验证**：
- 领域测试：`MarkExpectedVersion` null/0/负数抛 `DomainException`、合法值赋值；
- 仓储实库（Sqlite，参照 `SysUniqueIndexTombstoneTests` 模式）：版本匹配更新成功且 Version 递增；版本不匹配返回 false 且数据未变；
- Handler 单测：编辑主链传过期 version → `ConcurrencyConflictException`；行内操作不传 version 正常更新；
- 五套门禁 + 契约基线更新（diff 逐行审查：预期仅 version 字段）。

---

## 10. P3-W9 — 低危功能缺陷打包（C 系列）

| 项 | 位置 | 改动 | 说明 |
|---|---|---|---|
| C1 状态归一化严格化 | `SysRole.cs:153-156`、`SysUser.cs:193-200` | `ApplyStatus`/`ChangeStatus` 仅接受 "0"/"1"，其余抛 `DomainException("状态值非法")` | 传 "abc" 静默启用账号的隐患；领域测试补非法值用例 |
| C2 个人资料会话刷新 | `SysUserCommands.cs:369-397` | Handler 尾部 `sessionManager.RefreshByUserAsync` | 昵称/头像改后即时生效，与 Update 主链行为一致 |
| C3 EditPermission/ChangeStatus 防重 | `SysRoleController.cs:82-97` | 补 `[RepeatSubmit]` | 与 Add/Edit 对齐 |
| C4 导入校验补齐 | `SysUserImport.cs:100-141` | Insert 分支补 `EnsureDeptDataScopeAsync`；行级手机/邮箱格式复用 Validator 正则 | 消除与 AddSysUserCommand 的双重标准 |
| C5 岗位挂无效部门 | `SysPostCommands.cs` | Add/Update 校验 DeptId 对应部门存在且未停用（随 W3 一并落地） | 依赖 W3 的部门校验基建 |
| C6 删除部门清孤儿引用 | `DeleteSysDeptCommandHandler` | 删除前清理 `sys_role_dept` 中该 deptId 的引用（`ISysRoleRepository` 或专用端口） | 防自定义数据范围残留孤儿 ID |
| C7 级联启用可见性 | `SysDeptCommands.cs:129-139` | 随 W3 一并落地 | 见 §5.2 |
| C8 失实注释修正 | `SysRoleCommands.cs:285`、`DataPermissionExtensions.cs:14` | 随对应工作包修正（"控制器前置完成"、"DisableDataPermission 逃生口"均不存在） | 防维护者按错误注释行事 |
| C9 ImportTemplate 权限码 | `SysUserController.cs:87-92` | 补 `[RequirePermission("system:user:import")]` | 与同控制器风格一致；**契约基线需更新**（权限目录新增项，`RUOYI_CONTRACT_UPDATE=1`） |
| C10 Redis 递增时机 | `SysDeptCommands.cs:50,142,202` | 不改 | 事务提交前递增仅产生"多余失效"（安全方向偏移），Redis 故障回滚写事务属合理 fail-closed，记录为已知行为 |

---

## 11. 测试补强（对应审查发现的测试空白）

本方案各工作包自带用例（见各节"验证"），另补以下体系性空白——**优先级随对应工作包交付，不单独立项**：

| 空白 | 补强方式 | 归属 |
|---|---|---|
| authUser 系列零测试 | §3.3 用例组 | W1 |
| 数据范围拒绝分支（现有用例全走 IsAdmin 放行） | 各 Guards 的 `IsVisible=false`/`CountVisibleAsync` 不匹配拒绝用例 | W1/W3 各带 |
| 读模型权限接线零测试 | `SysUserQueryHandlers`/`SysRoleQueryHandlers` 分页 Handler 的权限列接线冒烟（Sqlite 实库 + mock ICurrentUser，断言不可见行不出现） | W3 附带（用户/角色两处，部门/岗位复用同模式） |
| 用户导入零测试 | 部门名反查、updateSupport 分支、行级失败累计、C4 校验 | W9-C4 |
| 仓储可见性实现无测试 | `IsVisibleAsync`/`CountVisibleAsync` Sqlite 实库用例 | W3 附带 |
| GetUserInfo/GetRouters 无测试 | 快照来源断言（mock LoginUser）+ 路由按角色过滤（Sqlite 实库） | 列入 backlog（非本方案缺陷修复范围，防扩散） |

---

## 12. 测试与交付门禁

**每个工作包交付必须全绿**（仓库无 CI，本地门禁即唯一把关）：

    dotnet build backend/RuoYi.Net.slnx
    dotnet test backend/tests/RuoYi.ArchTests
    dotnet test backend/tests/RuoYi.ContractTests          # W8/W9-C9 需 RUOYI_CONTRACT_UPDATE=1 重基线并审查 diff
    dotnet test backend/tests/RuoYi.UnitTests
    dotnet test backend/tests/RuoYi.Modules.Demo.Tests
    dotnet test backend/tests/RuoYi.Modules.Workflow.Tests
    dotnet test backend/tests/RuoYi.IntegrationTests --filter "<既有离线清单>"

**分层合规自查**：全部改动落在既有层内——Guards/Validator/Handler 在 `RuoYi.Application`（禁止引入 ORM/Redis）、`SysRoleGuards.EnsureAuthOperableAsync` 为 Application 内静态方法、墓碑清理在仓储实现（Infrastructure）、密码计数在 `PasswordAuthStrategy`（Infrastructure/Identity，经 Contracts 端口读配置）、唯一索引在 EntityMappings（Infrastructure）、种子参数在 `InstallSeedData`（Infrastructure/Install）。不触碰 ArchTests 既有依赖方向，不新增跨模块引用。

**契约影响清单**（仅两处，其余工作包零契约影响）：W8（Bo 增加 version 字段 → OpenAPI schema + 黄金报文）、W9-C9（权限目录新增 `system:user:import` 于 importTemplate）。

**手工冒烟清单**（P0/P1 完成后）：

1. 普通管理员（数据范围=本部门）尝试 selectAll 授权超管角色 → 拒绝；
2. 新增用户不填密码 → 以初始密码可登录、空密码不可登录；
3. 普通管理员按 ID 修改/删除不可见岗位 → 拒绝；
4. 部门迁移到自身后代 → 拒绝；漏传 ParentId 修改部门 → 父级不变、唯一性校验正确；
5. 前端管理页全功能回归（部门树、岗位、角色授权、用户管理四页）。

---

## 13. 风险与回滚

| 风险 | 影响 | 缓解 |
|---|---|---|
| W1 越权收口收紧既有用法 | 数据范围受限管理员的合法授权操作被拒 | 与源端 `checkRoleDataScope` 语义一致，源端验证过的行为；拒绝文案明确提示原因 |
| W2 密码长度规则 | 存量短密码用户改密时被拒 | 项目未发布无存量；登录不受影响（仅写入侧校验） |
| W5 唯一索引上线 | 既有脏数据（重复行）导致建索引失败 | 项目未发布无存量数据；`UseAutoSyncStructure` 建索引失败会启动报错，属期望的 fail-fast |
| W5 墓碑清理物理删除 | 已删除行的痕迹消失 | 墓碑行本为已删数据；操作日志（sys_oper_log）保留删除痕迹 |
| W6 锁定误伤 | 用户连续 CapsLock 输错被锁 10 分钟 | 参数可配（sys_config 管理页可调）；unlock 端点提供即时解锁 |
| W8 契约基线更新 | 基线 diff 掩盖其他意外变更 | 单独提交基线文件，diff 逐行审查（仅 version 字段与 importTemplate 权限码两处预期变更） |
| W8 前端漏传 version | 编辑保存全部报冲突 | Validator 必传校验 + 前端四页表单同步改造，联调冒烟覆盖 |

**回滚**：九个工作包相互独立，任一出问题按包 revert。W5 回滚 = 移除映射中的唯一索引声明（墓碑清理代码可保留，行为退化为现状）；W6 回滚 = 还原 `PasswordAuthStrategy`（unlock 端点的键清理可保留，无副作用）。

---

## 14. 工作量评估

| 工作包 | 涉及文件数 | 复杂度 | 配套测试 |
|---|---|---|---|
| P0-W1 authUser 越权 | 3（SysRoleCommands.cs + ISysUserRepository/SysUserRepository 的 CountVisibleAsync）+ Guards 抽取 | 低 | +6 用例 |
| P1-W2 密码链路 | 3（Validator×2/Import 抽取/Handler）+ 删除死代码 | 低 | +4 用例 |
| P1-W3 岗位/部门数据权限 | 2（SysPostCommands/SysDeptCommands；岗位 Update 无需改动，复核后简化） | 中 | +6 用例 |
| P1-W4 部门迁移 | 1（SysDeptCommands.cs 重排） | 中 | +4 用例 |
| P2-W5 唯一索引 | 4（EntityMappings/三仓储墓碑方法）+ 异常转换 | 中 | +2 用例 + 冒烟 |
| P2-W6 密码锁定 | 4（CacheConstants/PasswordAuthStrategy/Unlock/种子参数） | 中 | +4 用例 |
| P2-W7 菜单校验 | 2（Reader 端口 + Handler） | 低 | +1 用例 |
| P2-W8 乐观锁 | 5 后端 + 前端四页表单 + 契约基线 | 高 | +2 用例 + 基线审查 |
| P3-W9 低危打包 | 约 8 处小改 | 低 | 各 1-2 用例 |

**建议排期**：W1（P0）立即交付 → W2+W3+W4（P1，可并行）→ W5/W6/W7（P2 并行）→ W8 单独迭代（前后端联动）→ W9 随近旁工作包搭车或收尾打包。

全部完成后，在本文档头部追加"复核修订记录"（参照 `auth-security-remediation-plan.md` 格式），并同步更新 `AGENTS.md` 中"更新必须乐观锁 CAS"约定与实现的对应关系（W8 落地后该约定即真实成立）。