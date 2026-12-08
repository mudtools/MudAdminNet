# 业务应用缺陷修复与能力完善方案

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v1.0 |
| 编制日期 | 2026-12-08 |
| 文档定位 | 基于 `PRD-18-业务应用功能验证与前后端链路分析-v1.0` 的修复与重构实施方案 |
| 适用阶段 | 项目未发布；不兼容旧数据、不保留过渡代码，允许一次到位重构 |
| 目标读者 | 产品经理、后端、前端、测试、架构评审 |
| 关联基线 | `backend/AGENTS.md`、`docs/需求说明-02-组织机构权限架构.md`、现有业务应用实现与 ContractTests |

* * *

## 摘要

- **P0 修复**：批量删除统一为 `DELETE /{ids}` 原子接口；菜单归属改为“顶级业务根完整子树”模型；允许草稿保存空菜单并删除。
- **P1 收口**：已发布应用冻结菜单结构；可见范围与负责人保存/发布强校验；批量删除按可删除规则预筛。
- **P2 完善**：`/my` 拆分 DTO 并只返回可进入应用；详情 query/edit 任一权限；菜单根选择器；归档生命周期；搜索与未保存提示。
- **架构落点**：Domain 不变量 + Application 纯策略/Guard + Persistence 读模型 + Contracts DTO + 前端薄消费，不新增架构层。
- **交付节奏**：迭代 A 完成 P0/P1，迭代 B 完成归档与体验完善；无数据迁移，开发/测试库重建。

---

## 一、背景与目标

### 1.1 背景

`PRD-18` 验证确认：业务应用主链路（建档 → 可见范围 → 菜单挂载 → 发布 → 我的应用 → 动态路由）在正常场景可运行，但存在以下确定性问题：

-   批量删除前后端契约不一致，功能不可用；
-   业务应用菜单归属只做“节点级”校验，跨应用父目录会导致发布成功但入口不可达；
-   有菜单的草稿无法在 UI 清空菜单，删除闭环不可达；
-   发布态只在发布瞬间校验，后续可被菜单删除、停用、改父级、清空等操作破坏；
-   可见范围与负责人只校验数量/正数，不校验目标实体有效性；
-   `/my` 返回契约与业务端首页“无入口”分支不一致；
-   权限组合、菜单树展示、搜索能力、生命周期收口等存在体验缺口。

### 1.2 本轮目标

1.  **闭环 P0 缺陷**：批量删除、菜单归属、草稿清空与删除。
2.  **建立发布态不变量**：已发布应用必须始终拥有至少一个完整有效入口和至少一个有效可见范围。
3.  **统一前后端契约**：删除、菜单归属、我的应用 DTO 与权限口径一次对齐。
4.  **简化菜单归属模型**：把“节点级归属”提升为“顶级业务根完整子树归属”，从模型上消灭跨应用父目录。
5.  **完善产品能力**：菜单根选择器、搜索、状态筛选、归档生命周期、错误提示与测试门禁。

### 1.3 非目标

-   不引入“跨应用共享目录”能力。若未来需要共享导航目录，应单独引入共享目录模型并同步改造路由过滤规则。
-   不做业务应用版本快照、灰度发布、回滚、审批流。
-   不做菜单多语言内容翻译；仅维护 i18nKey。
-   不做历史数据迁移脚本；开发/测试库直接重建。

* * *

## 二、关键产品决策（本方案默认口径）

| 编号 | 决策 | 理由 |
| --- | --- | --- |
| D1 | **业务应用菜单归属单元 = 顶级业务根（ParentId=0 的 M/C）及其完整子树**。一个顶级根至多归属一个应用。 | 与当前“目录也参与应用归属 + 路由按应用过滤”的实现方向一致，从模型上消除跨应用父目录。 |
| D2 | **已发布应用冻结菜单结构**。需调整菜单根、菜单状态、父级、路径、组件、域、移动标记，必须先下架。 | 让“已发布 ⇒ 有有效入口”的不变量可持续成立，避免在菜单侧做复杂的自动回退/自动下架。 |
| D3 | **批量删除全部成功或全部失败**。任一应用不满足“草稿 + 无菜单”即整体拒绝，并返回具体应用名称。 | 与领域规则一致，避免部分成功导致用户对结果认知不清。 |
| D4 | **允许保存空菜单集合**。草稿可无菜单；已发布应用禁止清空；菜单清空后即可删除空草稿。 | 解决 P0-3 删除死循环；发布校验继续作为最后门槛。 |
| D5 | **`/my` 只返回“可进入”的应用**，并拆分为独立 DTO；业务端首页删除不可达的“无菜单”分支。 | 产品语义更直接：卡片出现即代表可进入；避免 `canEnter=false` 的歧义。 |
| D6 | **新增 `archived`（已归档）状态**：已下架应用可归档，归档可恢复为已下架；编码永久保留，不物理删除。 | 收口“下架后永久占据列表”的生命周期问题，同时保持编码永久唯一。 |
| D7 | **可见范围目标与负责人强校验**：角色/部门/用户必须存在且启用，负责人必须存在。 | 防止发布出“无人可见”的应用，避免脏数据长期存在。 |
| D8 | **开发/测试数据直接重建**：不写数据修复脚本；通过重新初始化或测试库重建获得符合新不变量的数据。 | 项目未发布，避免为过渡数据增加长期代码负担。 |
| D9 | **前端只消费后端算出的菜单根与入口，不在前端推导归属链**。 | 归属一致性只有一个权威实现，避免前后端两套规则漂移。 |

> 如果产品坚持“多个应用共享同一个顶级目录”，需要改为“目录为共享导航、应用只拥有 C 菜单”的模型，并同步修改 `EntryAccessReader`、`GetRoutersQueryHandler` 的路由过滤规则。本方案不做该分支。

* * *

## 三、目标模型与不变量

### 3.1 术语

| 术语 | 定义 |
| --- | --- |
| 业务根 | `domain=biz`、`menuType ∈ {M,C}`、`parentId=0` 的菜单节点。 |
| 应用子树 | 业务根及其全部 M/C 后代（按钮不参与归属判定，但继承边界）。 |
| 应用菜单集合 | 归属某应用的业务根集合；其并集展开后即为该应用拥有的全部 M/C 节点。 |
| 有效入口 | 某个 C 菜单：状态正常、路径非空、完整祖先链均为正常业务目录、且整条链归属同一应用。 |
| 归属冲突 | 某节点祖先或后代属于另一个应用；或节点位于另一应用子树内部。 |
| 结构字段 | `menuType/parentId/path/component/domain/businessAppId/mobile/status/isFrame/queryParam/isCache` 等影响路由与归属的字段。 |

### 3.2 核心不变量

| 编号 | 不变量 |
| --- | --- |
| I1 | 每个业务根至多归属一个业务应用；其子树内所有 M/C 节点归属同一应用。 |
| I2 | 任一业务应用拥有的菜单集合，必须是若干完整业务根子树的并集；不存在“只拥有子节点、不拥有祖先”的形态。 |
| I3 | 已发布应用必须满足：至少一个有效入口 + 至少一个有效可见范围。 |
| I4 | 已发布应用的菜单结构冻结；只允许修改名称、图标、排序、权限标识、备注等非结构字段。 |
| I5 | 可见范围的 Role/Dept/User 目标必须存在且状态正常；All 合法；负责人必须为存在的正常用户。 |
| I6 | 只有 `draft` 且无 M/C 菜单的应用允许物理删除；`published/offline/archived` 均不物理删除。 |
| I7 | 业务根之外的通用业务菜单（未归属任何应用）保持整棵子树均未归属；不允许出现“未归属菜单挂在应用目录下”。 |
| I8 | 所有归属判定由服务端单一策略实现；前端菜单根接口只做展示与选择，不自行推导父子归属。 |

### 3.3 状态机

```text
                        发布（有效入口 + 有效范围）
        draft ─────────────────────────────────────▶ published
          │                                            │
          │ 物理删除（仅无菜单草稿）                    │ 下架
          ▼                                            ▼
      [已删除]                                      offline
                                                       │
                                            归档       │      恢复
                                    ┌──────────────────┘◀──────────────┐
                                    ▼                                  │
                                 archived ─────────────────────────────┘

```

### 3.4 状态 × 操作矩阵

| 操作 | draft | published | offline | archived | 说明 |
| --- | --- | --- | --- | --- | --- |
| 查看 | ✅ | ✅ | ✅ | ✅ |  |
| 修改基础信息 | ✅ | ✅ | ✅ | ❌ | 归档后只读，需先恢复 |
| 修改可见范围 | ✅ | ✅ | ✅ | ❌ | 发布态不得清空且需有效目标 |
| 配置菜单 | ✅ | ❌ | ✅ | ❌ | 发布态必须先下架 |
| 发布 | ✅ | ❌ | ✅ | ❌ | 归档需先恢复为下架 |
| 下架 | ❌ | ✅ | ❌ | ❌ |  |
| 归档 | ❌ | ❌ | ✅ | ❌ | 新增 |
| 恢复 | ❌ | ❌ | ❌ | ✅ | 归档 → 下架 |
| 物理删除 | ✅\* | ❌ | ❌ | ❌ | \*仅无 M/C 菜单 |

* * *

## 四、架构改造设计

> 约束：保持既有 DDD + CQRS + 端口适配器结构；Application 不引用 FreeSql；读模型在 `Persistence.FreeSql/ReadModels`；写命令标 `ITransactionalCommand`；控制器只做薄编排；所有写操作 `[OperLog]`；分区/分层以 `backend/AGENTS.md` 为准。

### 4.1 领域层（MudAdmin.Domain/System）

#### 4.1.1 `SysBusinessApp`

建议新增/调整以下领域行为：

```csharp
// 发布：把“有效入口”纳入领域不变量，而不是只由 Handler 兜底
public void Publish(int usableMenuCount, bool hasValidEntry)
{
    // 已发布 / 非法状态校验
    // usableMenuCount <= 0 -> “至少一个可用业务菜单”
    // !hasValidEntry -> “至少一个目录链完整的有效入口”
    // _scopes.Count == 0 -> “至少一个可见范围”
    Status = SysBusinessAppStatuses.Published;
}

// 通用编辑门槛：归档后只读，必须先恢复
public void EnsureEditable()
{
    if (Status == SysBusinessAppStatuses.Archived)
        throw new DomainException("已归档业务应用请先恢复为已下架，再进行编辑");
}

// 菜单结构编辑门槛：发布态冻结；归档态只读
public void EnsureMenusEditable()
{
    EnsureEditable();
    if (Status == SysBusinessAppStatuses.Published)
        throw new DomainException("已发布业务应用请先下架，再调整菜单");
}

// 可见范围：已发布应用不得清空
public void ReplaceScopes(IEnumerable<SysBusinessAppScope> scopes)
{
    var normalized = ...;
    if (Status == SysBusinessAppStatuses.Published && normalized.Count == 0)
        throw new DomainException("已发布业务应用至少保留一个可见范围");
    ...
}

// 生命周期收口
public void Archive()
{
    if (Status != SysBusinessAppStatuses.Offline)
        throw new DomainException("只有已下架应用可以归档");
    Status = SysBusinessAppStatuses.Archived;
}

public void Restore()
{
    if (Status != SysBusinessAppStatuses.Archived)
        throw new DomainException("只有已归档应用可以恢复");
    Status = SysBusinessAppStatuses.Offline;
}

```

`SysBusinessAppStatuses` 增加：

```csharp
public const string Archived = "archived";

```

> `SysBusinessAppScope.Normalize` 保持不变（类型、ScopeId>0、去重）；目标实体有效性由应用层 Guard 在保存/发布前校验。

#### 4.1.2 `SysMenu`

保持 `AssignToBusinessApp`、`InheritDomainBoundary` 现有职责，但补强：

-   `ConfigureDomain` 在应用已归属时切到 `admin` 会清空 `BusinessAppId`，必须在用例层拒绝（否则会留下应用子树中的“断根”）。
-   新增/调整菜单的父级、域、应用归属时，由应用层 `SysMenuOwnershipGuard` 统一校验，不在领域层跨聚合查询。
-   `IsRouteContainer()` 可维持私有；策略层使用轻量记录，不直接依赖实体。

### 4.2 应用层（MudAdmin.Application/System）

#### 4.2.1 新增端口：`ISysMenuCompositionReader`

位置：`Application/System/Ports/ISysMenuCompositionReader.cs`  
实现：`Persistence.FreeSql/ReadModels/System/SysMenuCompositionReader.cs`

职责：一次加载业务域全部 M/C 节点，供归属策略、发布校验、菜单写保护、菜单根查询共用，避免 N 次父链查询。

```csharp
public sealed record SysMenuCompositionNode(
    long MenuId,
    long ParentId,
    string MenuType,
    string Domain,
    string Status,
    long? BusinessAppId,
    string? Path,
    string? Component,
    bool Mobile);

public interface ISysMenuCompositionReader
{
    /// <summary>加载 domain=biz 的全部目录/菜单节点（含停用节点，供归属与入口校验）。</summary>
    Task<IReadOnlyList<SysMenuCompositionNode>> LoadBizRouteContainersAsync(CancellationToken ct = default);
}

```

> 不返回按钮；按钮归属通过 `InheritDomainBoundary` 与父节点保持一致。

#### 4.2.2 新增纯策略：`SysBusinessAppMenuCompositionPolicy`

位置：`Application/System/SysBusinessAppMenuCompositionPolicy.cs`  
要求：**纯内存、无 I/O、无 FreeSql**，便于单元测试覆盖全部边界。

核心 API 建议：

```csharp
public static class SysBusinessAppMenuCompositionPolicy
{
    // 展开业务根为完整子树 ID 集（含根自身）
    public static IReadOnlySet<long> ExpandRootSubtrees(
        IEnumerable<long> rootIds,
        IReadOnlyList<SysMenuCompositionNode> nodes);

    // 计算目标归属：新增/解除/冲突
    public static MenuOwnershipPlan BuildOwnershipPlan(
        long appId,
        IReadOnlyCollection<long> desiredRootIds,
        IReadOnlyList<SysMenuCompositionNode> nodes);

    // 校验已发布/待发布应用的入口链是否完整且同属一个应用
    public static bool HasValidEntry(
        long appId,
        IReadOnlyList<SysMenuCompositionNode> nodes);

    // 校验全量归属闭包（祖先/后代同属）
    public static IReadOnlyList<string> ValidateOwnershipClosure(
        long appId,
        IReadOnlyList<SysMenuCompositionNode> nodes);

    // 计算某节点的完整子树（菜单删除/发布态冻结判断）
    public static IReadOnlySet<long> SubtreeOf(
        long menuId,
        IReadOnlyList<SysMenuCompositionNode> nodes);
}

```

`MenuOwnershipPlan` 记录：

```csharp
public sealed record MenuOwnershipPlan(
    IReadOnlyList<long> AssignMenuIds,     // 本次需要赋给应用的 M/C
    IReadOnlyList<long> UnassignMenuIds,    // 本次需要解除归属的 M/C
    IReadOnlyList<string> Errors);          // 空表示合法

```

校验规则：

1.  `desiredRootIds` 中每个 ID：
    -   必须存在、`MenuType ∈ {M,C}`、`Domain=biz`、`ParentId=0`；
    -   若根当前未归属本应用且状态非正常 → 拒绝“停用业务根不能新分配给应用”；
    -   若根已被其他应用归属 → 拒绝；
    -   子树内任一 M/C 已被其他应用归属 → 拒绝；
    -   子树内若存在“未归属节点挂在本应用子节点下”的脏结构 → 拒绝并列出节点。
2.  目标集合默认按完整子树展开，调用方不能只提交子节点。
3.  旧归属中不在目标集合的节点，按完整子树整体解除。
4.  若应用当前拥有的节点中存在“祖先未归属/归属其他应用”，或“目录下存在未归属/归属其他应用的后代”，视为归属闭包不成立（脏数据），保存时拒绝并提示重建数据。

#### 4.2.3 新增 Guard：`SysBusinessAppScopeGuard`

位置：`Application/System/SysBusinessAppScopeGuard.cs`

依赖既有端口：

-   `ISysRoleRepository.GetByIdsAsync`
-   `ISysDeptRepository.GetByIdsAsync`
-   `ISysUserRepository.GetByIdsAsync` / `GetAsync`

职责：

```csharp
public sealed class SysBusinessAppScopeGuard(
    ISysRoleRepository roles,
    ISysDeptRepository depts,
    ISysUserRepository users)
{
    // 校验负责人存在且状态正常
    public Task EnsureOwnerValidAsync(long ownerUserId, CancellationToken ct);

    // 校验可见范围目标：Role/Dept/User 必须存在且启用；All 无需校验
    public Task EnsureScopesValidAsync(
        IReadOnlyCollection<SysBusinessAppScope> scopes,
        CancellationToken ct);
}

```

校验口径：

-   `Role`：角色存在、`Status == Normal`、未被逻辑删除。
-   `Dept`：部门存在、`Status == Normal`。
-   `User`：用户存在、`Status == Normal`。
-   `All`：无需目标校验；与其它范围并存时保持现状（但可在前端提示“已包含全部用户”）。
-   失败信息需列出无效类型与 ID，例如：`可见范围中的角色 12 不存在或已停用`。

> 不把角色/部门/用户查询塞进 Domain；跨聚合校验放应用层 Guard，符合端口适配器边界。

#### 4.2.4 新增 Guard：`SysMenuOwnershipGuard`

位置：`Application/System/SysMenuOwnershipGuard.cs`

依赖：`ISysMenuCompositionReader`、`ISysBusinessAppRepository`。

职责：

```csharp
public sealed class SysMenuOwnershipGuard(
    ISysMenuCompositionReader composition,
    ISysBusinessAppRepository apps)
{
    // 菜单新增：父节点归属必须与 body.BusinessAppId 一致；应用根只能建在 ParentId=0
    public Task EnsureAddAllowedAsync(SysMenuBo body, CancellationToken ct);

    // 菜单修改：结构字段变化时，保持父子同属；已发布应用禁止结构变更
    public Task EnsureUpdateAllowedAsync(SysMenu entity, SysMenuBo body, SysMenu? parent, CancellationToken ct);

    // 菜单删除/级联删除：若影响已发布应用的任何 M/C 节点，整体拒绝
    public Task EnsureDeleteAllowedAsync(IReadOnlyCollection<long> menuIds, CancellationToken ct);
}

```

规则：

1.  **新增**
    -   `ParentId=0`：允许未归属根；若 `BusinessAppId` 指定，必须是正常应用（仅 draft/offline）且自动成为该应用根。
    -   `ParentId>0` 且父节点已归属应用：强制子节点归属同一应用（忽略/校验请求中的 `BusinessAppId`），父应用为 published/archived → 拒绝。
    -   `ParentId>0` 且父节点未归属：请求不得指定 `BusinessAppId`（否则形成“未归属父下的应用子节点”）。
    -   按钮：不参与归属校验，按父节点继承。
2.  **修改**
    -   非结构字段变更：允许。
    -   结构字段变更：
        -   节点已归属应用：新父必须位于同一应用子树（或同为顶级根），否则拒绝；
        -   节点未归属：新父必须也未归属；
        -   所属应用为 `published`：拒绝结构变更；为 `archived`：拒绝全部编辑（归档只读）。
    -   域名从 biz 改为 admin：若节点已归属或子树内存在应用归属，拒绝。
3.  **删除/级联删除**
    -   计算受影响节点的完整子树（含根）。
    -   任一节点归属的应用状态为 `published` 或 `archived` → 整体拒绝，提示“应用 X 已发布/已归档，请先下架或恢复”。
    -   若子树跨应用归属（脏数据）→ 拒绝。
4.  **按钮同步**
    -   父节点归属、域、移动标记变化时，继续同步直属按钮的 `InheritDomainBoundary`；批量调整时按变更节点逐个同步。

#### 4.2.5 命令与查询调整

| 类型 | 变更 |
| --- | --- |
| 修改 | `DeleteSysBusinessAppCommand`：签名由单 ID 改为 `long[] Ids`；批量、事务、全量校验后统一删除。 |
| 新增 | `ArchiveSysBusinessAppCommand(long Id, int? Version)`、`RestoreSysBusinessAppCommand(long Id, int? Version)`。 |
| 修改 | `UpdateSysBusinessAppMenusCommand`：Body 改为 `RootMenuIds`；Handler 加载组合树 → `SysBusinessAppMenuCompositionPolicy` 生成计划 → 校验 → 统一写入。 |
| 修改 | `Add/UpdateSysBusinessAppCommandHandler`：注入 `SysBusinessAppScopeGuard` 校验负责人与可见范围；Update 在领域行为前调用 `entity.EnsureEditable()`（archived 拒绝编辑）。 |
| 修改 | `PublishSysBusinessAppCommandHandler`：使用组合策略判定有效入口；注入 ScopeGuard 重新校验范围；调用 `entity.Publish(count, hasValidEntry)`。 |
| 修改 | `DeleteSysBusinessAppCommandHandler`：支持多 ID，先全部校验 `EnsureDeletable`，再删除；任一失败不产生任何写入。 |
| 新增 | `GetSysBusinessAppMenuRootsQuery`：返回业务根列表（归属、状态、子树统计、是否含有效入口），供菜单配置弹窗使用。 |
| 修改 | `GetSysBusinessAppPageQuery`：新增 `IncludeArchived` 过滤位；`GetSysBusinessAppQuery` 详情不变。两者响应补充 `RootMenuIds`；移除管理端 `CanEnter/Entry`。 |
| 修改 | `GetMySysBusinessAppsQuery`：只返回可进入应用，返回 `SysMyBusinessAppVo`（Entry 必填）；入口筛选增加“祖先链同属应用”校验。 |

#### 4.2.6 命令 Handler 伪代码

**菜单归属替换**

```csharp
public async ValueTask<object?> Handle(UpdateSysBusinessAppMenusCommand command, CancellationToken ct)
{
    var entity = await repository.GetAsync(command.Id, ct)
                 ?? throw new ServiceException("业务应用不存在，无法配置菜单");
    entity.MarkExpectedVersion(command.Body.Version);
    entity.EnsureMenusEditable(); // 发布态直接拒绝

    var nodes = await composition.LoadBizRouteContainersAsync(ct);
    var plan = SysBusinessAppMenuCompositionPolicy.BuildOwnershipPlan(
        entity.Id, command.Body.RootMenuIds, nodes);

    if (plan.Errors.Count > 0)
        throw new ServiceException(string.Join("；", plan.Errors));

    // 先解除旧归属，再赋新归属；按钮边界同步
    await ApplyOwnershipAsync(plan, ct);

    if (!await repository.UpdateAsync(entity, ct))
        throw new ConcurrencyConflictException();
    return null;
}

```

**发布**

```csharp
var entity = ...;
entity.MarkExpectedVersion(command.Version);

await scopeGuard.EnsureScopesValidAsync(entity.Scopes, ct);
var nodes = await composition.LoadBizRouteContainersAsync(ct);
var usable = nodes.Count(n => n.BusinessAppId == entity.Id
    && n.Status == Normal && n.Domain == Biz);
var hasValidEntry = SysBusinessAppMenuCompositionPolicy.HasValidEntry(entity.Id, nodes);

entity.Publish((int)usable, hasValidEntry);

if (!await repository.UpdateAsync(entity, ct)) throw new ConcurrencyConflictException();

```

**批量删除**

```csharp
var ids = command.Ids.Distinct().ToArray();
if (ids.Length == 0) return null;

var entities = await repository.GetByIdsAsync(ids, ct);
if (entities.Count != ids.Length)
    throw new ServiceException("存在已删除或不存在的业务应用，请刷新后重试");

foreach (var entity in entities)
{
    var menuCount = await menuReader.CountBusinessAppMenusAsync(entity.Id, false, ct);
    entity.EnsureDeletable((int)menuCount); // 任一失败即抛，事务回滚
}

foreach (var entity in entities)
{
    if (await repository.DeleteAsync(entity.Id, ct) == 0)
        throw new ServiceException("应用状态已变化，请刷新后重试");
}

return null;

```

### 4.3 持久化层（Persistence.FreeSql）

#### 4.3.1 新增读模型

`ReadModels/System/SysMenuCompositionReader.cs`：

-   一次查询 `sys_menu`：`domain=biz && menu_type in (M,C)`，返回 `SysMenuCompositionNode`。
-   不做 N+1 父链查询；由 Application 纯策略在内存中建树。
-   数据量级：菜单通常数百条，单次加载可接受；后续如过千再考虑缓存。

#### 4.3.2 查询 Handler 调整

`ReadModels/System/SysBusinessAppQueryHandlers.cs`：

1.  `GetSysBusinessAppPageQueryHandler` / `GetSysBusinessAppQueryHandler`
    -   `Map` 移除 `CanEnter/Entry`；
    -   `FillAsync` 增加 `RootMenuIds`：取归属本应用且 `ParentId == 0` 的 M/C。
2.  `GetMySysBusinessAppsQueryHandler`
    -   返回 `SysMyBusinessAppVo`；
    -   入口筛选：`candidate.BusinessAppId == app.Id` 且 `Policy.IsEntryChainOwnedBy(candidate, app.Id)`；
    -   只返回有入口的应用；
    -   保持原有“已发布 + 可见范围 + 角色菜单交集”逻辑。
3.  新增 `GetSysBusinessAppMenuRootsQueryHandler`
    -   查询所有 `ParentId=0`、`domain=biz`、M/C 的根；
    -   统计每个根的 M/C 后代数、移动入口数；
    -   返回 `BusinessAppId`、`Status`、`MenuCount`、`MobileMenuCount`、`HasValidEntry`（可选）。
4.  `/my` 入口路径仍使用 `SysBusinessAppEntryResolver`，但增加同属校验，形成纵深防御。

#### 4.3.3 仓储

`ISysBusinessAppRepository` 增加：

```csharp
Task<IReadOnlyList<SysBusinessApp>> GetByIdsAsync(
    IReadOnlyCollection<long> ids, CancellationToken ct = default);

```

`SysBusinessAppRepository` 实现：

-   批量加载应用（不含 scopes 也可，删除校验只需要状态/Code/名称）；
-   `UpdateAsync` 保持现有版本 CAS；
-   `DeleteAsync` 的 app 删除语句增加 `status == Draft` 条件并返回受影响行数；Handler 对 0 行抛错。事务内先删 scopes 再删 app，任一应用失败整体回滚；
-   显式映射无需改表结构；`status` 仅为字符串，新增 `archived` 不需要 DDL。

### 4.4 API 契约与控制器

#### 4.4.1 接口变更清单

| 操作 | 旧契约 | 新契约 | 说明 |
| --- | --- | --- | --- |
| 列表 | `GET /system/business-app` | 增加 `includeArchived` 查询位；响应增加 `rootMenuIds` |  |
| 详情 | `GET /system/business-app/{id}` | 不变；响应增加 `rootMenuIds`；权限改为 query 或 edit | P2-3 |
| 菜单根 | 无 | `GET /system/business-app/menu-roots` | 新增 |
| 新增 | `POST /system/business-app` | 不变 |  |
| 修改 | `PUT /system/business-app/{id}` | 不变 |  |
| 配置菜单 | `PUT /system/business-app/{id}/menus` | Body 改为 `{ rootMenuIds:[], version }` | 重构 |
| 发布 | `POST /system/business-app/{id}/publish` | 不变 |  |
| 下架 | `POST /system/business-app/{id}/offline` | 不变 |  |
| 归档 | 无 | `POST /system/business-app/{id}/archive` | 新增 |
| 恢复 | 无 | `POST /system/business-app/{id}/restore` | 新增 |
| 删除 | `DELETE /system/business-app/{id}` | `DELETE /system/business-app/{ids}`（逗号分隔） | P0-1 |
| 我的应用 | `GET /system/business-app/my` | 不变；响应改为 `SysMyBusinessAppVo[]`（entry 必填） | D5 |

#### 4.4.2 控制器调整

`SysBusinessAppController`：

-   `[HttpDelete("{ids}")]`：`[FromRoute] string ids` → `IdListUtils.ParseLongIds` → `DeleteSysBusinessAppCommand(parsed)`；`TargetRouteKey = "ids"`。
-   `GET /system/business-app` 增加 `[FromQuery] bool includeArchived = false`，与 `SysBusinessAppBo.Status` 一起传入分页查询。
-   `[HttpGet("menu-roots")]`：`[RequirePermission("system:business-app:edit")]`，返回根列表。
-   `[HttpPost("{id:long}/archive")]`、`[HttpPost("{id:long}/restore")]`：权限复用 `system:business-app:publish`，使用 `SysBusinessAppVersionBo`。
-   `GetInfo` 权限：`[RequirePermission("system:business-app:query", "system:business-app:edit")]`（`RequirePermission` 默认任一权限）。
-   所有新增端点补 `[OperLog]`：中文动作名、Target、TargetRouteKey。

#### 4.4.3 DTO 调整

`MudAdmin.Api.Contracts/Dtos/System/SysBusinessAppDtos.cs`：

```csharp
// 管理端视图：移除 CanEnter/Entry
public class SysBusinessAppVo
{
    ...
    public IReadOnlyCollection<long> MenuIds { get; set; } = [];
    public IReadOnlyCollection<long> RootMenuIds { get; set; } = [];
    public IReadOnlyList<SysBusinessAppScopeVo> Scopes { get; set; } = [];
}

// 我的应用视图：入口必填
public class SysMyBusinessAppVo
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public SysBusinessAppEntryVo Entry { get; set; } = new();
}

// 菜单归属入参：只提交业务根
public class SysBusinessAppMenusBo
{
    public IReadOnlyCollection<long> RootMenuIds { get; set; } = [];
    public int? Version { get; set; }
}

// 菜单根视图
public class SysBusinessAppMenuRootVo
{
    public long MenuId { get; set; }
    public string MenuName { get; set; } = string.Empty;
    public string Status { get; set; } = "0";
    public long? BusinessAppId { get; set; }
    public string? BusinessAppName { get; set; }
    public bool Mobile { get; set; }
    public int MenuCount { get; set; }
    public int MobileMenuCount { get; set; }
    public bool HasValidEntry { get; set; }
}

```

> `SysBusinessAppEntryVo` 保留，作为 `SysMyBusinessAppVo.Entry` 的类型。

#### 4.4.4 契约与权限基线

-   更新 `tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json`：
    -   DELETE 路径由 `{id}` 改 `{ids}`；
    -   新增 menu-roots/archive/restore；
    -   DTO schema 变化（RootMenuIds、SysMyBusinessAppVo、移除 CanEnter）。
-   更新 `permissions.baseline.json`：详情权限从单一 query 变为 query/edit 任一；新端点复用 publish/edit/remove。
-   运行 `./tools/contract-gate.ps1 -UpdateBaseline` 生成差异，人工审查后提交；不得直接手改 JSON 规避检查。
-   新增控制器端点必须已在 OpenAPI `system` 分组内。

### 4.5 前端管理端改造

#### 4.5.1 API 层

`frontend/admin/src/api/system/business-app/index.ts`：

-   `businessAppRemove(ids: IDS)`：显式 `ids.join(',')`，与后端 `{ids}` 对齐。
-   新增 `businessAppMenuRoots()`。
-   新增 `businessAppArchive` / `businessAppRestore`。
-   `businessAppUpdateMenus` 参数改为 `{ id, rootMenuIds, version }`。
-   `myBusinessApps` 若管理端无消费可删除，或保留给后续应用市场；建议删除死代码与对应测试。

`model.d.ts`：

-   管理端 `BusinessApp` 增加 `rootMenuIds?: ID[]`，移除 `canEnter/entry`。
-   新增 `BusinessAppMenuRoot`。

#### 4.5.2 列表页 `index.vue`

-   批量删除：
    -   计算 `canBatchDelete = checkedRows.length > 0 && checkedRows.every(r => r.status === 'draft' && (r.menuIds?.length ?? 0) === 0)`；
    -   按钮 `:disabled="!canBatchDelete"`，tooltip 说明不可删除原因；
    -   确认后调用修正后的批量接口；
    -   删除成功后清理所有勾选。
-   操作列：
    -   “配置菜单”仅在 `status !== 'published'` 可用；已发布时禁用并提示“请先下架”；
    -   删除仍仅草稿且无菜单可用；
    -   新增归档/恢复按钮：
        -   `offline` 显示“归档”；
        -   `archived` 显示“恢复”；
        -   `archived` 行隐藏编辑/配置/发布。
-   搜索：增加“应用编码”输入；保留名称、状态；状态选项增加 `archived`。
-   状态 Tag：增加 archived（灰色/默认）。
-   列表默认过滤：`status` 为空且 `includeArchived=false` 时排除 `archived`；显式选择 `status=archived` 时只返回归档应用；其它状态值按精确匹配。菜单管理页加载应用名称/状态字典时传 `includeArchived=true`，避免归档应用显示为 `#id`。

#### 4.5.3 应用表单 `app-modal.vue`

-   基础字段与范围编辑保持。
-   已发布应用允许修改名称/描述/负责人/可见范围；但：
    -   清空范围时前端提示“已发布应用必须保留至少一个可见范围”；
    -   提交仍以后端为准。
-   已归档应用只读（按钮仅恢复），不打开编辑弹窗或全部禁用。
-   错误提示依赖 HTTP 层统一展示；保留 console 记录。

#### 4.5.4 菜单配置弹窗 `menus-modal.vue`（重点重构）

**数据源**：改为调用 `GET /system/business-app/menu-roots`，不再调用 `menuList`，避免依赖 `system:menu:list` 权限与全量菜单数据。

**UI 结构**：

-   顶部说明：归属以“顶级业务根”为单位，勾选后整棵子树归属本应用；保存后未勾选的旧根全部解除。
-   根列表（表格或列表）：
    -   根名称、状态、M/C 数量、移动入口数；
    -   归属：本应用 / 其他应用（禁用）/ 未归属（可选）。
-   勾选规则：
    -   本应用根默认勾选；
    -   其他应用根禁用并显示“已归属 {应用名}”；
    -   未归属但停用的根禁用并提示“请先启用该根菜单”；
    -   允许零勾选保存（D4）；保存前若为零，提示“保存后该应用将没有可用入口，发布前需重新配置”。
-   提交：`{ rootMenuIds, version }`；成功刷新列表。
-   移除 `selectMenuRequired` 硬拦截；i18n 文案改为警告而非阻断。
-   移除原 `buildTree`、`disabledIds`、`handleCheck` 的复杂节点级逻辑，显著降低维护成本。
-   增加 `useBeforeCloseDiff` 未保存变更确认（P2-7）。

#### 4.5.5 菜单管理页 `menu-drawer.vue` / `index.vue`

-   `businessAppId` 保持只读展示，但需：
    -   选择父菜单后，根据父节点归属回显应用；
    -   新增子菜单时，若父节点已归属应用，表单显示“将继承应用 X”的说明；
    -   后端强制继承，前端不把 `businessAppId` 作为可编辑字段提交。
-   菜单管理页复用现有 `businessAppList` 结果建立 `appId → status` 映射（必要时增加轻量应用状态查询），抽屉据此判断归属应用当前状态。
-   已发布/已归档应用子树内的菜单：
    -   结构字段（父级、类型、路径、组件、域、移动标记、状态）置灰；
    -   顶部提示“所属应用已发布/已归档，如需调整请先下架或恢复”；
    -   名称、图标、排序、权限标识、备注可编辑（仅 published；archived 全部只读）。
-   删除：
    -   单删/级联删除前若命中已发布或已归档应用，提示“请先下架/恢复该应用”；后端同样拒绝。
-   菜单树数据补充 `businessAppId`、`domain` 与应用状态，供父级选择回显。

#### 4.5.6 业务端首页 `home`

`frontend/home/src/api/system/business-app.ts`：

```ts
export interface BusinessAppEntry {
  menuId: string;
  menuName?: string;
  path: string;        // /my 只返回可进入应用，path 必填
  component?: string;
  mobile: boolean;
}

export interface MyBusinessApp {
  id: string;
  code: string;
  name: string;
  description?: string;
  entry: BusinessAppEntry;
}

```

`dashboard/index.vue`：

-   `apps: MyBusinessApp[]`；
-   删除 `canEnter` 判断与“无菜单”禁用分支；
-   `openApp` 仍保留 `router.resolve` 兜底（防止前端路由未加载完成）；
-   应用卡片按钮始终可用；空列表显示统一空态。

#### 4.5.7 i18n 与权限

新增/调整 key（zh-CN / en-US）：

-   `archived` 已归档 / Archived
-   `archive` 归档 / Archive
-   `restore` 恢复 / Restore
-   `menuRootsTitle`、`menuRootsAlert`、`menuRootAssignedOther`、`menuRootDisabled`、`menuRootZeroWarning`
-   `publishedMenusFrozen` “已发布应用请先下架再调整菜单”
-   `batchDeleteIneligible` “选中项包含不可删除应用”
-   `deleteIneligible` 等。

权限码不新增：

-   菜单根查询复用 `system:business-app:edit`；
-   归档/恢复复用 `system:business-app:publish`；
-   批量删除复用 `system:business-app:remove`。

#### 4.5.8 其他缺陷收口与体验修复

- **删除并发保护**：仓储删除 SQL 增加 `status = draft` 条件，并校验受影响行数；若应用在读取后被并发发布，删除影响 0 行 → 事务失败并提示刷新。无需在删除接口引入版本数组。
- **新增编码并发**：`AddSysBusinessAppCommandHandler` 捕获数据库唯一约束冲突，转换为“应用编码已存在，请刷新后重试”的 `ServiceException`，避免并发新增穿透为 500。
- **负责人/范围用户选项**：`user-options.ts` 与列表 `loadOwnerNames` 改为按 ID 分批（每批 ≤100）加载，或单次上限提升到 500；避免超过 100 个负责人/用户范围时显示 `#id`。
- **状态别名清理**：移除前端 `statusMeta.online`（后端不存在该状态）。
- **死代码清理**：管理端未被消费的 `myBusinessApps` API 删除；如保留需在注释中说明未来用途，避免误判为当前功能。
- **搜索补齐**：列表增加 `code` 输入；后端已支持 `code/name/status/keyword`，无需新增查询字段。
- **入口查询参数**：本轮不扩展 `EntryVo.Query`；`/my` 入口仍按 `entry.path` 跳转。若后续需要“入口自带筛选参数”，单独在 Entry DTO 增加 `query` 并在首页跳转时合并。

### 4.6 种子与配置

-   本轮不新增配置键，不触发 `config.manifest.json` 变更。
-   菜单种子 `InstallSeedData` 不新增业务应用菜单；现有种子无 `BusinessAppId`，无需调整。
-   新增 i18n 资源后运行前端 `pnpm test:unit` 与 `pnpm lint`。
-   如后续新增演示业务应用，必须按“顶级根子树”模型提供 Demo 菜单，并登记演示 ID 段。

* * *

## 五、实施工作包（Work Packages）

> 建议拆为 3 个可独立验收的工作包；P0 必须先行，P1 与 P2 跟随。

### WP1：领域与策略基座（P0/P1 共用）

**改动文件**

-   `backend/framework/MudAdmin.Domain/System/SysBusinessApp.cs`
-   新增 `backend/framework/MudAdmin.Application/System/Ports/ISysMenuCompositionReader.cs`
-   新增 `backend/framework/MudAdmin.Application/System/SysBusinessAppMenuCompositionPolicy.cs`
-   新增 `backend/framework/MudAdmin.Application/System/SysBusinessAppScopeGuard.cs`
-   新增 `backend/framework/MudAdmin.Application/System/SysMenuOwnershipGuard.cs`
-   新增 `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysMenuCompositionReader.cs`

**验收**

-   纯策略单测覆盖：根子树展开、跨应用冲突、缺失祖先、停用根、有效入口链、发布态冻结判断。
-   `dotnet test tests/MudAdmin.ArchTests` 全绿（Application 无 FreeSql、Domain 无上层引用）。

### WP2：应用命令与 API 契约（P0/P1）

**改动文件**

-   `backend/framework/MudAdmin.Application/System/SysBusinessAppCommands.cs`
-   `backend/framework/MudAdmin.Application/System/SysBusinessAppQueries.cs`
-   `backend/framework/MudAdmin.Application/System/SysBusinessAppValidators.cs`
-   `backend/framework/MudAdmin.Application/System/SysMenuCommands.cs`（接入 OwnershipGuard）
-   `backend/framework/MudAdmin.Application/System/Ports/ISysBusinessAppRepository.cs`
-   `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/SysBusinessAppRepository.cs`
-   `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysBusinessAppQueryHandlers.cs`
-   `backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysBusinessAppDtos.cs`
-   `backend/hosts/MudAdmin.Api/Controllers/System/SysBusinessAppController.cs`
-   Contract/权限基线

**验收**

-   `DELETE /system/business-app/1,2` 可用；混合非法项整体失败且无写入。
-   `PUT /{id}/menus` 只接受 `rootMenuIds`；跨应用父目录被拒绝。
-   已发布应用 `PUT /{id}/menus` 被拒绝。
-   `/my` 返回 `SysMyBusinessAppVo[]`，入口路径可在 `getRouters` 结果中找到。
-   新端点全部有 `[OperLog]`、OpenAPI 分组与权限基线。

### WP3：管理端前端改造（P0/P1/P2）

**改动文件**

-   `frontend/admin/src/api/system/business-app/index.ts`、`model.d.ts`
-   `frontend/admin/src/views/system/business-app/index.vue`
-   `frontend/admin/src/views/system/business-app/app-modal.vue`
-   `frontend/admin/src/views/system/business-app/menus-modal.vue`
-   `frontend/admin/src/views/system/business-app/business-app-search.vue`
-   `frontend/admin/src/views/system/business-app/data.ts`
-   `frontend/admin/src/views/system/menu/menu-drawer.vue`、`menu/index.vue`
-   i18n 资源

**验收**

-   批量删除按钮按可删除规则启用；请求 URL 正确。
-   菜单配置弹窗按“业务根”选择；可保存零根；已发布不可打开。
-   已发布应用子树在菜单管理页结构字段置灰；删除命中时提示先下架。
-   搜索可按编码；状态筛选含归档。
-   `pnpm --dir admin typecheck`、`pnpm lint`、`pnpm --dir admin test:unit` 通过。

### WP4：业务端首页改造（P1）

**改动文件**

-   `frontend/home/src/api/system/business-app.ts`
-   `frontend/home/src/views/dashboard/index.vue`
-   相关单测 `frontend/home/src/views/dashboard/index.test.ts`

**验收**

-   首页只展示可进入应用；无 `canEnter`/“无菜单”分支。
-   入口跳转仍能处理路由未加载的兜底错误。
-   `pnpm --dir home test:unit` 通过。

### WP5：归档生命周期（P2，可独立验收）

**改动文件**

-   Domain `SysBusinessAppStatuses` 与 `Archive/Restore`
-   Commands/Controller/DTO
-   前端列表状态、按钮、i18n
-   查询默认排除 archived

**验收**

-   `offline → archived → offline` 合法；其它状态转换被拒绝。
-   归档不出现在默认列表与 `/my`；可筛选查看。
-   归档保留编码，不能物理删除。

### WP6：测试与门禁收尾

-   新增/更新单元、集成、契约、前端测试。
-   执行：
    
    ```powershell
    dotnet build MudAdmin.slnx
    dotnet test tests/MudAdmin.ArchTests
    dotnet test tests/MudAdmin.ContractTests
    dotnet test tests/MudAdmin.UnitTests
    dotnet test tests/MudAdmin.IntegrationTests --filter "Category=Component"
    ./tools/gate.ps1
    pnpm lint
    pnpm typecheck
    pnpm test:unit
    
    ```
    
-   交付前全绿；不修无关 warning。

* * *

## 六、测试计划

### 6.1 后端单元测试

新增 `BusinessAppMenuCompositionPolicyTests`（纯内存）：

| 用例 | 预期 |
| --- | --- |
| 单根完整子树展开 | 返回根+全部 M/C 后代 |
| 根下含其他应用子节点 | 返回归属冲突错误 |
| 只提交子节点、不提交根 | 拒绝“必须提交完整业务根” |
| 停用根新分配给应用 | 拒绝 |
| 已发布应用调整菜单 | `EnsureMenusEditable` 抛 DomainException |
| 有效入口链（根目录 + C） | `HasValidEntry=true` |
| 祖先目录归属其他应用 | `HasValidEntry=false` |
| 父目录缺失/停用 | `HasValidEntry=false` |
| 跨应用全量闭包校验 | 返回冲突节点清单 |
| 归档/恢复状态转换 | 合法/非法均覆盖 |

更新 `SysBusinessAppPublishVisibilityTests`：

-   构造器适配新命令签名；
-   新增“发布后菜单调整被拒”；
-   新增“批量删除全成功/全失败”；
-   新增“范围中的停用角色发布被拒”；
-   新增“负责人不存在被拒”；
-   保留原 All/Role/Dept/User 可见性、移动入口、下架消失用例。

新增 `SysMenuOwnershipGuardTests`：

-   在应用根下新增子菜单自动继承归属；
-   在未归属目录下新增带 `BusinessAppId` 菜单被拒；
-   移动菜单跨应用到其他根被拒；
-   删除已发布应用子树的菜单被拒；
-   级联删除包含已发布应用节点被拒；
-   修改已发布应用菜单的名称允许、路径被拒。

### 6.2 后端集成测试（Category=Component）

-   发布应用 → `/my` 返回入口 → `GetRoutersQuery` 生成的路由中存在该路径；
-   两个应用分别拥有独立业务根，互不串路由；
-   下架 → `/my` 为空、路由消失；
-   归档 → 默认列表与 `/my` 不可见；
-   批量删除后数据库无应用与范围残留。

### 6.3 契约测试

-   更新 OpenAPI 基线，校验：
    -   DELETE 路径参数名为 `ids`；
    -   `PUT /{id}/menus` 请求体为 `rootMenuIds`；
    -   `/my` 响应 schema 为 `SysMyBusinessAppVo`；
    -   新增 menu-roots/archive/restore；
    -   权限映射与控制器注解一致。
-   黄金报文：补充 `/my` 响应样例与菜单根响应样例。

### 6.4 前端测试

`frontend/admin/src/api/__tests__/business-app.test.ts` 扩充：

-   `businessAppRemove(['1','2'])` 请求 `/system/business-app/1,2`；
-   `businessAppUpdateMenus` 请求体为 `{ rootMenuIds, version }`；
-   `businessAppMenuRoots` 请求 `/system/business-app/menu-roots`；
-   `businessAppArchive/Restore` 路径与 body。

组件/视图测试（如现有测试设施支持）：

-   批量删除按钮禁用逻辑；
-   菜单配置零根保存；
-   已发布应用“配置菜单”禁用；
-   归档/恢复按钮显隐。

### 6.5 手工 E2E 清单

1.  新建应用 A/B，分别选择两个独立业务根，发布。
2.  用只有 A 权限的用户登录业务端，仅看到 A，点击进入正确页面。
3.  在 A 已发布状态下尝试调整其菜单 → 管理端禁用 + 直接 API 被拒。
4.  下架 A → 调整菜单（增/删根）→ 重新发布。
5.  草稿 C 配置一个根 → 清空根 → 保存 → 删除成功。
6.  勾选两个可删除草稿批量删除成功；混入已发布应用时整体失败且列表无变化。
7.  将可见范围改为已停用角色 → 保存/发布被拒，提示角色 ID。
8.  下架 → 归档 → 默认列表隐藏 → 筛选归档可见 → 恢复为下架。

* * *

## 七、验收标准（Given / When / Then）

### AC-1 批量删除

-   Given 选中 2 个“草稿且无菜单”的应用  
    When 点击批量删除并确认  
    Then 两个应用及其范围记录全部删除，列表刷新。
-   Given 选中项包含已发布或有菜单的应用  
    When 点击批量删除  
    Then 按钮禁用；若绕过前端直接调用，后端整体拒绝且无任何删除。

### AC-2 菜单归属

-   Given 业务根 R 已归属应用 A  
    When 应用 B 的配置菜单弹窗打开  
    Then R 显示“已归属 A”且不可选；强行提交 `rootMenuIds=[R]` 返回明确错误。
-   Given 应用 A 拥有根 R 及后代 C  
    When 发布 A 且用户有 A 的可见范围与角色授权  
    Then `/my.entry.path` 能在业务端动态路由中解析并成功进入。

### AC-3 草稿清空与删除

-   Given 草稿应用配置了一个业务根  
    When 在菜单配置弹窗取消全部勾选并保存  
    Then 保存成功（提示“将没有可用入口”）；随后可删除该应用。

### AC-4 发布态冻结

-   Given 应用已发布  
    When 调用菜单配置接口或修改其子树结构字段/删除菜单  
    Then 返回“请先下架”；下架后相同操作成功。

### AC-5 可见范围与负责人

-   Given 范围包含不存在/停用的角色、部门或用户，或负责人不存在  
    When 保存应用或发布  
    Then 返回具体无效项；不产生已发布但无人可见的应用。

### AC-6 我的应用契约

-   Given 用户对某已发布应用有可见范围但无角色菜单授权  
    When 请求 `/my`  
    Then 不返回该应用（只返回可进入应用），首页不出现不可点击卡片。

### AC-7 归档生命周期

-   Given 应用已下架  
    When 归档  
    Then 状态为 archived，默认列表与 `/my` 不显示；恢复后回到 offline，编码不变。
-   Given 应用为 archived  
    When 尝试编辑、配置菜单、发布或删除  
    Then 被拒绝，仅允许恢复。

### AC-8 权限

-   Given 角色只有 `system:business-app:edit`  
    When 打开编辑弹窗  
    Then 详情接口可访问（query 或 edit 任一），弹窗正常加载。

### AC-9 门禁

-   Given 完成全部改动  
    When 执行 `./tools/gate.ps1`、`pnpm lint`、`pnpm typecheck`、`pnpm test:unit`  
    Then 全部通过，无新增架构/契约违规。

* * *

## 八、风险、取舍与回滚

| 风险 | 影响 | 应对 |
| --- | --- | --- |
| 顶级根独占模型限制“多应用共享同一导航目录” | 产品形态受限 | 已在 D1 明确；如未来需要共享目录，单独设计并改路由过滤；本轮不做 |
| 发布态冻结导致改路径/组件必须先下架 | 操作步骤增加 | 在 UI 明确提示；非结构字段仍可在线修改；避免运行态不一致 |
| 批量删除全有或全无，用户需先清理非法项 | 交互稍重 | 按钮预筛 + 错误列出具体应用名；比部分成功更可预测 |
| 契约基线大改 | ContractTests 红灯 | 使用 `contract-gate.ps1 -UpdateBaseline` 生成差异并人工审查；一次性提交 |
| 开发库存在旧归属脏数据 | 新策略会拒绝保存 | 按 D8 重建开发/测试库；不写兼容代码；上线前初始化即可 |
| 菜单根接口新增权限耦合 | 仅有 edit 的角色可配置 | 明确“配置菜单”本身就需要 edit；菜单根查询复用 edit，不额外要求 menu:list |
| 前端弹窗重写引入回归 | 配置菜单不可用 | 增加 API 测试与手工 E2E；保留加载失败/空态处理 |

**回滚策略**：项目未发布，按 Git 分支/提交回滚；无数据迁移脚本。若已产生开发数据，直接重建数据库并重新安装种子。

* * *

## 九、工作量与排期建议

| 工作包 | 后端 | 前端 | 测试 | 备注 |
| --- | --- | --- | --- | --- |
| WP1 领域/策略/端口 | 3-4 人日 | — | 1-2 人日 | 纯策略优先 TDD |
| WP2 命令/查询/API/契约 | 4-5 人日 | — | 2 人日 | 含批量删除、范围校验、DTO |
| WP3 管理端 | — | 5-6 人日 | 2 人日 | 菜单根弹窗重写是大头 |
| WP4 业务端首页 | — | 1 人日 | 0.5 人日 | DTO 对齐 |
| WP5 归档生命周期 | 1-2 人日 | 1-2 人日 | 1 人日 | 可独立拆分 |
| WP6 门禁/回归 | 1 人日 | 1 人日 | 2-3 人日 | 全量 gate |

**建议节奏**：

-   迭代 A（必须）：WP1 + WP2 + WP3 的 P0/P1 部分 + WP4 + WP6，完成 P0/P1 验收。
-   迭代 B（完善）：WP5 + 搜索/未保存提示/菜单管理体验 + 全量 E2E。

按 1 名后端 + 1 名前端 + 0.5 名测试估算，迭代 A 约 2 周，迭代 B 约 1 周。

* * *

## 十、文件变更总览

### 10.1 后端

| 类型 | 文件 |
| --- | --- |
| 修改 | `framework/MudAdmin.Domain/System/SysBusinessApp.cs` |
| 新增 | `framework/MudAdmin.Application/System/Ports/ISysMenuCompositionReader.cs` |
| 新增 | `framework/MudAdmin.Application/System/SysBusinessAppMenuCompositionPolicy.cs` |
| 新增 | `framework/MudAdmin.Application/System/SysBusinessAppScopeGuard.cs` |
| 新增 | `framework/MudAdmin.Application/System/SysMenuOwnershipGuard.cs` |
| 修改 | `framework/MudAdmin.Application/System/SysBusinessAppCommands.cs` |
| 修改 | `framework/MudAdmin.Application/System/SysBusinessAppQueries.cs` |
| 修改 | `framework/MudAdmin.Application/System/SysBusinessAppValidators.cs` |
| 修改 | `framework/MudAdmin.Application/System/SysMenuCommands.cs` |
| 修改 | `framework/MudAdmin.Application/System/Ports/ISysBusinessAppRepository.cs` |
| 修改 | `framework/MudAdmin.Application/System/Ports/ISysMenuReader.cs`（移除/迁移旧校验方法） |
| 新增 | `framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysMenuCompositionReader.cs` |
| 修改 | `framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysBusinessAppQueryHandlers.cs` |
| 修改 | `framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysMenuReader.cs` |
| 修改 | `framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/SysBusinessAppRepository.cs` |
| 修改 | `framework/MudAdmin.Api.Contracts/Dtos/System/SysBusinessAppDtos.cs` |
| 修改 | `hosts/MudAdmin.Api/Controllers/System/SysBusinessAppController.cs` |
| 修改 | `tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` |
| 修改 | `tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json` |
| 新增 | `tests/MudAdmin.UnitTests/FrontendSplit/BusinessAppMenuCompositionPolicyTests.cs` |
| 新增 | `tests/MudAdmin.UnitTests/FrontendSplit/SysMenuOwnershipGuardTests.cs` |
| 修改 | `tests/MudAdmin.UnitTests/FrontendSplit/SysBusinessAppPublishVisibilityTests.cs` |
| 修改 | `tests/MudAdmin.IntegrationTests/...`（业务应用路由闭环） |

### 10.2 前端

| 类型 | 文件 |
| --- | --- |
| 修改 | `frontend/admin/src/api/system/business-app/index.ts` |
| 修改 | `frontend/admin/src/api/system/business-app/model.d.ts` |
| 修改 | `frontend/admin/src/views/system/business-app/index.vue` |
| 修改 | `frontend/admin/src/views/system/business-app/app-modal.vue` |
| 修改 | `frontend/admin/src/views/system/business-app/menus-modal.vue` |
| 修改 | `frontend/admin/src/views/system/business-app/business-app-search.vue` |
| 修改 | `frontend/admin/src/views/system/business-app/data.ts` |
| 修改 | `frontend/admin/src/views/system/menu/menu-drawer.vue` |
| 修改 | `frontend/admin/src/views/system/menu/index.vue` |
| 修改 | `frontend/home/src/api/system/business-app.ts` |
| 修改 | `frontend/home/src/views/dashboard/index.vue` |
| 修改 | `frontend/admin/src/api/__tests__/business-app.test.ts` |
| 修改 | `frontend/home/src/views/dashboard/index.test.ts` |
| 修改 | `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/businessApp.json` |

### 10.3 文档

| 类型 | 文件 |
| --- | --- |
| 新增 | `docs/PRD/PRD-19-业务应用缺陷修复与能力完善方案-v1.0.md` |
| 关联 | `docs/PRD/PRD-18-业务应用功能验证与前后端链路分析-v1.0.md` |

* * *

## 十一、交付检查清单

-   \[ \] 业务根完整子树模型已在后端策略、发布校验、菜单写保护、菜单根查询、前端弹窗五处一致落地。
-   \[ \] 批量删除 `{ids}` 契约前后端一致，全部成功或全部失败。
-   \[ \] 草稿可保存空菜单并删除；发布态不可清空菜单。
-   \[ \] 已发布应用菜单结构冻结，菜单管理页与 API 双向拦截。
-   \[ \] `/my` 仅返回可进入应用，DTO 拆分完成，首页无死分支。
-   \[ \] 可见范围与负责人保存/发布强校验。
-   \[ \] 归档/恢复状态机完整，默认列表排除归档。
-   \[ \] 详情接口 query/edit 任一权限可访问。
-   \[ \] OpenAPI、权限基线、黄金报文已更新并审查。
-   \[ \] ArchTests / ContractTests / UnitTests / 离线 IntegrationTests / 前端 lint/typecheck/test:unit 全绿。
-   \[ \] 开发/测试数据已按新模型重建，无旧归属脏数据。