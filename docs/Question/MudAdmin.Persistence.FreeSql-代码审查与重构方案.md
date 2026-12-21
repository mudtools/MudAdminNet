# MudAdmin.Persistence.FreeSql 代码审查与重构方案

> 审查日期：2026-12-18
> 审查范围：`backend/framework/MudAdmin.Persistence.FreeSql`（154 个 `.cs` 文件，19,490 行，不含 `bin/`、`obj/`；其中 `Persistence/Repositories` 44 个、`ReadModels` 59 个）
> 审查维度：上帝类 / 模块化幻象 / 无架构意识 / 代码膨胀 / 架构腐化
> 审查方式：静态阅读 + 结合 `backend/AGENTS.md`（分层、CQRS、事务、事件、持久化硬约束）交叉核对。**本次只读审查，未修改任何源码，未执行构建/测试。**
> 结论定位：这是一次「审查 + 重构方案」交付。第二部分给出带 `file:line` 证据的问题清单，第三部分给出可落地、可分批交付的治理方案。
> 复核状态：2026-12-18 已完成三视角评审（高级程序员 / 系统架构师 / 质量保障），结论与修正见 **第七节**；原方案中相互冲突或重复造轮子的细节已就地回填。

---

## 一、总体结论

`MudAdmin.Persistence.FreeSql` 是 FreeSql 适配器层（事务引擎 / 仓储 / 读模型 / 发件箱收件箱 / 只读目录 / 数据权限）。整体工程素养**较高，且核心敏感面守得很稳**：

- **依赖方向干净**：`csproj` 仅引用 SharedKernel / Api.Contracts / Domain / Application / Infrastructure.Abstractions + FreeSql 系列包。读模型只引用 `Application.*`（Query 定义 / 端口）与 `Domain.*`（实体），**未发现任何跨适配器引用**（无 `using MudAdmin.Caching/Identity/Platform/Documents/Ai`）。分层边界未被破坏。
- **事务/事件正确性扎实**：`FreeSqlUnitOfWork` 对 `AsyncLocal` 环境槽的提交/回滚/卸载时序、发件箱"提交前入队、提交后派发、失败退避"链路实现严谨；`DomainEventOutboxDispatcher` 的租约抢占、无消费者跳过、死信处理均有完备注释与分支保护。
- **命名/日志合规**：日志统一走 `[LoggerMessage]` 源生成（`DomainEventOutboxDispatcher`、`FreeSqlUnitOfWork` 均有内部 `static partial class Log`），未发现 `logger.LogXxx(...)`；未见 `DateTime.Now/Today` 直接调用（AOP 层用注入的 `TimeProvider`）。
- **映射防御到位**：`FreeSqlEntityMappings.Map` 对"同实体/同表重复映射"启动即失败，`Validate` 校验表/列/主键齐全并比对可写属性数，把映射漂移提前到启动期——这是本层最好的设计之一。

但从**可维护性**看，存在**五类结构性问题**，且高度集中在少数"大文件/大方法"上：

1. **上帝类**：`SystemDirectory`（477 行 / 约 27 个 public 方法 / 横跨 6 张表）、`AiChatSessionStore`（563 行，数据访问与"上下文预算/压缩算法"混杂）、`SysUserQueryHandlers`（566 行 / 单文件 8 个 Handler + 一个 140 行工具类）。
2. **模块化幻象**：同一个"用户读取"语义散落在 `SysUserQueryHandlers` / `SysUserReader` / `SystemDirectory` 三处各自实现；读模型"一文件多 Handler"（部分文件 8~9 个 Handler）与仓库"一个 Handler 一文件"惯例相悖，拆分粒度全项目不统一。
3. **无架构意识**：`FindContextAsync`（13 参）、`PageAssignedAsync`（12 参）等以位置参数平铺多类数据；`UserQueries` 靠 `IFreeSql + ICurrentUser + IDataScopeService` 三件套在方法间穿梭。
4. **代码膨胀**：`else-if` 链几乎不存在（全层单文件峰值仅 2 处），但**"大方法 + 多分支大段复制 + 投影重复 + 样板重复"**突出——`AiUsageQueryHandler.Handle` 200 行、Model/User/Dept 三支逐行复制；`SysUserVo` 投影重复 5 次；44 个 Repository/Store 反复手写同样的空检查与 CAS 模板。
5. **架构腐化**：`AiChatSessionStore` 把"上下文窗口预算与摘要压缩"这一**业务算法下沉进持久化适配器**，越过"适配器只做数据访问"的边界；仓储 `UpdateAsync` 手写全字段 `.Set(...)` 清单，与实体字段强耦合、易漏改。

| 维度       | 风险等级 | 概况                                                                                                                                                                                                                                                                                                                    |
| ---------- | -------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 上帝类     | 🟠 中高  | `SystemDirectory`（477 行/27 方法/6 表，"上帝接口"实现）；`AiChatSessionStore`（563 行，访问+算法混装）；`SysUserQueryHandlers`（566 行/8 Handler+工具类）；`DomainEventOutboxDispatcher`（470 行，派发+清理）。`AiAgentRunStore`（411 行，状态机单一职责）、`ResourceGrantService`（293 行，单表内聚）**不判为上帝类** |
| 模块化幻象 | 🟡 中    | 用户读取三处分写（Handler/Reader/Directory）；读模型一文件 3~9 个 Handler 与"一 Handler 一文件"惯例冲突；字典读取三层（缓存/直读/管理端）边界未文档化                                                                                                                                                                   |
| 无架构意识 | 🟠 中高  | `FindContextAsync` 13 参、`PageAssignedAsync` 12 参；`UserQueries` 三件套长参数穿梭；`SystemDirectory` 多数方法长参数                                                                                                                                                                                                   |
| 代码膨胀   | 🟠 中高  | `AiUsageQueryHandler` 200 行三支复制；`SysUserVo` 投影 ×5；Page/Export 筛选链逐行重复；44 仓储空检查/`as array`/CAS 样板重复；唯一约束识别两处                                                                                                                                                                          |
| 架构腐化   | 🟡 中    | 预算/压缩算法下沉持久化层（越界）；仓储全字段 `.Set` 清单强耦合；横切样板未收敛。**依赖方向本身干净，无跨适配器引用**                                                                                                                                                                                                   |

> **量化澄清**：本层的问题**不是**"if/else 链膨胀"（`else if` 全层峰值仅 2，`switch` 除 `FreeSqlConfigurator` 的方言映射 8 处外几乎为 0）。膨胀形态是"单方法超长 + 多分支大段复制 + 投影/样板重复"。因此治理手段应是**抽方法、参数对象化、策略化、抽共享件**，而**不是**引入状态机/多态去消灭 else-if。

---

## 二、逐项问题清单

### 1. 上帝类（职责过载 / 方法过多 / 分支过密 / 同时操作多类数据）

#### 1.1 【高】`SystemDirectory` —— 477 行、约 27 个方法、横跨 6 张表的"只读目录巨兽"

`Directories/SystemDirectory.cs:20` 实现 `ISystemDirectory`，单类同时读取并关联 `sys_user`、`sys_role`、`sys_post`、`sys_dept`、`sys_user_role`、`sys_user_post` 六张表，public 方法从 `GetDeptsAsync`（25）一直到 `GetDeptLeaderId`（473）约 27 个。它还内嵌了**三类算法**：

- 部门树后代展开：`GetUserIdsByDeptIdsAsync`（294），`foreach` + 逐部门查祖先链（307-319）。
- 部门链路回溯：`GetDeptChainAsync`（430），`while` 游标循环（441-451）。
- 部门子树人数统计：`CountEnabledUsersByDeptIdsAsync`（328），先全量取部门祖先链再 `foreach` 内层 `Where` + `HashSet` 求和（347-358）。

这是**"上帝接口"驱动的上帝类**：接口按"目录"聚合了用户/角色/岗位/部门四类读取 + 若干关系查询 + 树算法，实现类只能全部堆在一个文件里。`if` 密度 22（全层并列第一），任何人改"部门人数统计"都要在 477 行里翻找。

**建议**：见方案 **P0-3**（按实体拆协作者 + 门面委派 + 树算法下沉）。

#### 1.2 【高】`AiChatSessionStore` —— 563 行，数据访问与"上下文预算/压缩算法"混装

`Persistence/Repositories/AiChatSessionStore.cs:17` 一个 Store 同时干三件不同层次的事：

- **数据访问**：会话/轮次/压缩记录的增删改查（`FindContextAsync` 25、`AppendTurnAsync` 111、`RollbackLastTurnAsync` 186、`ListAsync` 316、`GetTurnsAsync` 343…）。
- **上下文预算算法**：`SplitByBudget`（449-511）——从最新往旧累加、附件证据链保护、悬空 assistant 归并，约 60 行纯算法；`ResolveEffectiveBudget`（517-550）——触发比/目标水位/保底轮数。这两段与 FreeSql **毫无关系**，是纯业务规则。
- **序列化映射**：`ToHistoryMessage`、JSON 反序列化等。

`if` 密度 22（并列第一），`SplitByBudget` 内还有"倒序遍历 + 附件保护 `for` + 悬空 assistant `while`"三层嵌套。一个"存会话的表访问类"里塞进上下文窗口裁剪策略，是典型的职责过载。

**建议**：见方案 **P0-2**（算法上移 Application/Ai，Store 只保留数据访问原语）。

#### 1.3 【高·单文件多类】`SysUserQueryHandlers.cs` —— 566 行、单文件 8 个 Handler + 140 行工具类

`ReadModels/System/SysUserQueryHandlers.cs` 一个文件里放了 **8 个**独立的 `IQueryHandler` 类（分页/详情/下拉/按部门/授权回显/已分配/未分配/个人中心/导出）再加一个 `internal static class UserQueries`（418-566，140 行共享查询）。同类"多 Handler 大文件"普遍存在：

| 文件                                               | 内含 Handler 类数 | 行数 |
| -------------------------------------------------- | ----------------- | ---- |
| `ReadModels/System/SysUserQueryHandlers.cs`        | 9                 | 566  |
| `ReadModels/System/SysExcelExportQueryHandlers.cs` | 9                 | 234  |
| `ReadModels/System/AiAssetQueryHandlers.cs`        | 9                 | 362  |
| `ReadModels/System/AiSkillQueryHandlers.cs`        | 8                 | 298  |
| `ReadModels/System/SysDictQueryHandlers.cs`        | 7                 | 188  |
| `ReadModels/Ai/AiQuotaQueryHandlers.cs`            | 6                 | 353  |

本仓库对**工作流模块**的明文惯例是"查询处理器一个 Handler 一文件"（`backend/AGENTS.md` §扩展模块范式），但系统模块读模型普遍采用"一个实体一个文件、多 Handler 平铺"，两种粒度并存使"该按什么拆"无统一答案（详见 2.2）。

**建议**：见方案 **P2-8**（按 Handler/职责拆分大文件，统一为一种拆分公约）。

#### 1.4 【中】`DomainEventOutboxDispatcher` —— 470 行，"派发"与"清理"两个职责同仓

`Persistence/Outbox/DomainEventOutboxDispatcher.cs:25` 同时承担：

- **派发**：`DispatchAsync`（57）、`DispatchPendingAsync`（93）、`TryClaimAsync`（232）、`DispatchRowAsync`（249）、`MarkPublished/Dead/Failed`（352/372/391）、`ReleaseAsync`（343）。
- **清理**：`CleanupAsync`（150）、`PurgeOutboxAsync`（170）、`PurgeInboxAsync`（204）——**跨到收件箱 `sys_event_inbox` 表**。

派发是"在线/近实时"路径，清理是"后台保留期"路径，两者的触发者、失败语义、测试关注点完全不同，却挤在一类。`if` 密度 22（并列第一），另有 9 条日志 + 37 行日志定义。

**建议**：见方案 **P1-7**（拆派发器与清理器，共享行状态常量）。

> **澄清（避免误判）**：`AiAgentRunStore`（411 行）、`ResourceGrantService`（293 行）、`SysUserRepository`（242 行）行数较大，但职责单一（分别是"运行记录状态机"、"单表授权读写"、"单聚合仓储"），**不列为上帝类**。审查按"职责数 > 数据表数 ≈ 1"判定，而非纯行数。

### 2. 模块化幻象（拆分真实性 / 语义内聚）

#### 2.1 【中】"用户读取"语义散落三处，各写一遍投影

读取 `sys_user` 的逻辑至少分布在三个类，字段投影/筛选条件各写一份：

- `ReadModels/System/SysUserQueryHandlers.cs`：读模型（`SysUserVo` 投影在 Page 72-90、Options 172-181、ListByDept 198-212、PageAssigned 534-548、`UserQueries.LoadUserVoAsync` 438-461 **共 5 处**）。
- `ReadModels/System/SysUserReader.cs:11`：前置校验读侧（`ExistsInDeptAsync`/`CountByPostAsync`…）。
- `Directories/SystemDirectory.cs`：跨模块只读目录（`ListUsersAsync` 48、`GetUserNamesAsync` 146、`GetUserCodesAsync` 161…）。

三处都是"读 sys_user 并投影成某种 VO"，但投影字段集、筛选语义、数据权限是否叠加各不相同且无统一契约说明。表面"按层/按用途拆了文件"，实际**同一职责（用户读）的行为被碎片化散落**，改一处字段容易只改一漏二。

**建议**：见方案 **P1-4**（统一投影表达式 + 明确三者的职责边界并写入类型 `<summary>`）。

#### 2.2 【中】拆分粒度全项目不统一：一文件多 Handler vs 一 Handler 一文件

系统模块读模型普遍"一实体一文件、多 Handler 平铺"（见 1.3 表），工作流模块则"一 Handler 一文件"。前者在实体 Handler 少时内聚合理，但达到 8~9 个 Handler + 140 行工具类时（`SysUserQueryHandlers`）已不可维护。两种粒度的存在让"新增一个查询该放哪个文件"没有可遵循的规则，是模块化意图与落地不一致。

**建议**：见方案 **P2-8**，确立统一公约：单文件 Handler 数 ≤3 且总行 ≤300；超阈值按职责拆分。

#### 2.3 【低】字典读取三层，职责边界依赖口头约定

`Dictionaries/DictService.cs`（缓存优先读路径）、`ReadModels/System/SysDictDataReader.cs`（直读回填）、`ReadModels/System/SysDictQueryHandlers.cs`（管理端分页）三层都在读 `sys_dict_data`。分层本身合理，但"哪层负责缓存、哪层负责回填、哪层碰写仓储"只写在 `DictService` 的类注释里，跨层无类型级契约。属可接受但需显式化的边界。

**建议**：随 P1-4 统一在读侧类型 `<summary>` 标注职责（人工检查项）。

### 3. 无架构意识（方法签名冗长 / 跨模块数据靠长参数传递）

#### 3.1 【高】`AiChatSessionStore.FindContextAsync` —— 13 个参数

`Persistence/Repositories/AiChatSessionStore.cs:25-28`：

```csharp
public async Task<AiChatSessionContext?> FindContextAsync(long userId, string sessionId, string modelKey,
    long? agentId, long? agentVersionId, DateTime nowUtc, TimeSpan idleWindow, int maxTurns, int maxChars,
    string scopeKind, long scopeId, int maxTokens = 0, AiCompactionPolicy? compaction = null,
    CancellationToken ct = default)
```

这 12~13 个参数其实描述**两件事**：会话身份（userId/sessionId/agentId/agentVersionId/scopeKind/scopeId/modelKey）与**上下文预算**（nowUtc/idleWindow/maxTurns/maxChars/maxTokens/compaction）。按位置平铺 + 多个默认值，调用点极易错位，且与 3.3 的"参数对象化"诉求一致。

#### 3.2 【高】`UserQueries.PageAssignedAsync` —— 12 个参数（含裸 bool 开关）

`ReadModels/System/SysUserQueryHandlers.cs:503-506`：

```csharp
public static async Task<PageResult<SysUserVo>> PageAssignedAsync(IFreeSql fsql, ICurrentUser currentUser,
    IDataScopeService dataScope, PageQuery page, string? userName, string? status, string? phoneNumber,
    IReadOnlyList<long> userIds, bool restrictByRole, CancellationToken cancellationToken, bool exclude = false,
    string? keyword = null)
```

`restrictByRole`、`exclude` 两个裸 `bool` 相邻且语义相反（"只含"vs"排除"），调用方 `GetSysUserAllocatedPageQueryHandler`/`Unallocated`（245/263）只是反过来传 `exclude: true`。

#### 3.3 【中】`UserQueries` 静态类靠"三件套"长参数在方法间穿梭

`UserQueries`（418-566）几乎所有方法首参都是 `IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope`（如 `LoadAllRolesAsync` 487、`PageAssignedAsync` 503）。同一组"读取上下文"在每个方法签名里重复传递，正是"跨模块数据靠长参数传递而非合理对象"的典型——一个 `ReadScope(fsql, currentUser, dataScope)` 值对象即可收敛。

#### 3.4 【中】`SystemDirectory` 多方法长参数

`ListUsersInScopeAsync`（59）、`ListWorkflowUserOptionsAsync`（83）、`ListPostsAsync`（130）等把 `code/name/deptId/pageNum/pageSize/permissionKey/ct` 依次平铺，同类目录查询签名重复且冗长。

**建议**：见方案 **P0-1**（统一引入参数对象：`AiChatContextSpec`、`UserPageCriteria`、`ReadScope`）。

### 4. 代码膨胀（大方法 / 多分支复制 / 重复投影 / 重复样板）

#### 4.1 【高】`AiUsageQueryHandler.Handle` —— 200 行，三个维度分支逐行复制

`ReadModels/Ai/AiUsageQueryHandler.cs:30-241` 的 `Handle` 用 `if (dimension == Model) … else if (dimension == User) … else (Dept)` 三段（49-180），**每段几乎逐行复制**：同样先 `ParentRows().GroupBy(...)` 取 Calls/Duration，再 `Where(!Success).GroupBy(...)` 取失败数，再 `GroupBy` 取 ModelName，再 `ApplyFilters(Window()).GroupBy(...)` 取 token——唯一差别是分组键（`ModelKey` / `UserId` / `DeptId`）。三段合计约 130 行几乎同构的代码。`RawStat`（266）用一个"宽对象"承载三种维度键，`KeyOf`（220 再 switch 一次）拼字符串 key 又要三处对齐。

这是"多态缺失导致的控制流膨胀"的教科书案例：本该三份**策略**（`IModelDimensionAggregator`/`IUserDimensionAggregator`/`IDeptDimensionAggregator`）各实现一次，现在三份复制。

**建议**：见方案 **P1-5**（维度策略化 + 通用聚合骨架）。

#### 4.2 【高】`SysUserVo` 投影重复 5 处

`SysUserQueryHandlers.cs` 中把 `SysUser → SysUserVo` 的手写映射重复 5 次（Page 72-90、Options 172-181、ListByDept 198-212、PageAssigned 534-548、`LoadUserVoAsync` 438-461），每处字段集略不同但核心字段完全重复。`SysUserExportVo` 又在 `GetSysUserExportQueryHandler`（394-413）再手写一遍。

#### 4.3 【高】Page 与 Export 筛选链逐行重复

`GetSysUserPageQueryHandler.Handle`（27-60）与 `GetSysUserExportQueryHandler.Handle`（340-373）的 `WhereIf(...)` 筛选链**逐行相同**（UserId/UserName/NickName/Status/PhoneNumber/Keyword/BeginTime/EndTime + UserIds/ExcludeUserIds 解析 + DeptId 子树 + ApplyDataPermission）。两处任何筛选口径调整都要同步，否则"列表能查到的导出查不到"。

**建议**：4.2/4.3 见方案 **P1-4**（抽 `SysUserProjection.ToVo` 投影方法 + `SysUserFilter.Apply(select, filter)` 组装器）。

#### 4.4 【中】44 个 Repository/Store 重复样板

`Persistence/Repositories` 下 44 个类普遍重复三类样板：

- 空集合守卫 + 数组归一：`var idArray = ids as long[] ?? ids.ToArray(); if (idArray.Length == 0) return [];`——在 `SystemDirectory`、`SysUserRepository`、`SysRoleRepository` 等几乎所有方法中反复出现。
- CRUD 包装：每类各写一遍 `private ISelect<T> ScopedSelect() => fsql.Select<T>();` / `Insert()` / `Update()`（`SysUserRepository` 228-241、`SysRoleRepository` 215-228）。
- **CAS 更新手写全字段**：`SysUserRepository.UpdateAsync`（84-115）逐个 `.Set(a => a.Field, entity.Field)` 列全部 14 个字段再 `Where(Version==…)`；`SysRoleRepository.UpdateAsync`（84-110）同样。

#### 4.5 【中】"唯一约束冲突"识别两处复制且依赖数据库错误文案

- `FreeSqlUnitOfWork.IsUniqueConstraintViolation`（107-118）：沿 `InnerException` 链匹配 `"Duplicate entry"` / `"UNIQUE constraint failed"`。
- `AiAgentRunStore.IsUniqueConflict`（394-401）：匹配索引名 `"uk_ai_agent_run_run_key"` / `"run_key"` / `"UNIQUE constraint failed"` / `"Duplicate entry"`。

同一"唯一约束冲突"判定逻辑两份，且都靠**英文字符串匹配**（方言/驱动升级即可能失效，静默变"不识别"）。

#### 4.6 【中】`ResourceGrantService.EnsureSubjectsEnabledAsync` 三段重复

`ResourceGrantService.cs:258-292` 对 user / role / dept 三类主体各写一段"取 ids → 查启用集合 → 任一未命中则抛 `DomainException`"，三段结构完全相同，仅实体与文案不同。

#### 4.7 【中】深层嵌套

- `AiChatSessionStore.SplitByBudget`（449-511）：倒序累加 `for` + 附件证据链保护 `for` + 悬空 assistant `while` 三层。
- `SystemDirectory.CountEnabledUsersByDeptIdsAsync`（347-358）：`foreach` 内 `Where` + `ToHashSet` + `Sum`。

**建议**：4.4~4.6 见方案 **P1-6 / P2-9**（抽共享 helper/扩展 + 收敛唯一约束识别 + 模式化三类主体校验）。

### 5. 架构腐化（破坏结构连贯性 / 与既有约束冲突）

#### 5.1 【高】上下文预算/压缩算法下沉到持久化适配器，越过分层边界

`AiChatSessionStore.SplitByBudget`（449）与 `ResolveEffectiveBudget`（517）是**纯粹的上下文窗口裁剪业务规则**（触发比、目标水位、保底轮数、证据链保护），却实现在 FreeSql 适配器里。`backend/AGENTS.md` 明确"读侧端口/写仓储只做聚合加载/保存、读模型只做 ISelect→DTO"，业务算法应在 `Application.Ai`（该程序集已有 `AiUsageWindows` 等纯逻辑）。当前实现让"改压缩策略"必须改持久化层，也让算法无法脱离 FreeSql 单测。

**建议**：见方案 **P0-2**（抽 `IAiContextBudgetPlanner` 端口，算法实现落 Application/Ai，Store 只提供"读最近轮次 / 落摘要"原语）。

#### 5.2 【中】仓储 `UpdateAsync` 手写全字段清单，与实体强耦合

`SysUserRepository.UpdateAsync`（89-105）、`SysRoleRepository.UpdateAsync`（89-99）逐字段 `.Set(a => a.X, entity.X)`。实体新增一个业务字段时，若忘记在此补一行，**保存会静默丢弃该字段**（不报错）。这是"结构脆弱点"——虽为显式风格有意为之（避免 ORM 全量 UPDATE），但缺少"字段清单完整性"守护。

**建议**：见方案 **P1-6**（用 `IUpdate<T>.SetSource(entity)`/显式列白名单 + 一条 ArchTest/单测校验"实体可写业务字段 ⊆ 仓储 Set 清单"，把静默风险变门禁）。

#### 5.3 【中】横切样板未收敛，新增仓储必复制

4.4/4.5 的空检查、`as array`、唯一约束识别分散在各仓储/Store，缺少共享件。新增一个仓储时只能"找同类抄一遍"，与既有架构一致性靠人肉维持。

#### 5.4 【低】`FreeSqlConfigurator` 单文件含 3 个类 + 全局静态副作用

`Persistence/FreeSqlConfigurator.cs` 同文件容纳 `FreeSqlConfigurator`（27）、`AuditAop`（153）、`UtcAop`（214）三个职责类；`Build` 内 `SnowflakeId.Initialize()`（135）是进程级静态副作用，AOP 回调读 `CurrentUserAmbient.Current`（162，注释已承认"受控例外"）。这些是合理权衡，但建议至少把两个 AOP 拆到独立文件（`AuditAop.cs`/`UtcAop.cs`），降低单文件认知负担。

> **正面确认**：本层**没有**架构腐化级的依赖越界——读模型不引用其它适配器、仓储不注入 `IUnitOfWork`（符合 ArchTests 门禁）、未发现 `new JsonSerializerOptions`、未见 `DateTime.Now`。5.1 是"业务逻辑错位"，非"依赖违规"。

---

## 三、解决方案

> 原则：① 严守分层——业务算法回 Application，适配器只做数据访问；② 不引入泛型仓储（`backend/AGENTS.md` 明确禁止，会把 ORM 类型带回应用层），共享件用 `static` 扩展/内部 helper；③ 行为等价重构优先，公开契约（`ISystemDirectory`、`IAiChatSessionStore`、`IQueryHandler`）尽量保持不变或仅做"加法"；④ 每步以现有单测「不改断言、全绿」为回归红线。

### P0 · 高优先（越界纠正 + 参数对象化）

#### P0-1 参数对象化：`AiChatContextSpec`、`UserPageCriteria`、`ReadScope`

**问题**：3.1 / 3.2 / 3.3 / 3.4。

**设计**：

```csharp
// Contracts/Ai：会话上下文规格（身份 + 预算两段）
public sealed record AiChatContextSpec(
    long UserId, string SessionId, string ModelKey,
    long? AgentId, long? AgentVersionId, string ScopeKind, long ScopeId)
{
    public DateTime NowUtc { get; init; }
    public TimeSpan IdleWindow { get; init; }
    public int MaxTurns { get; init; }
    public int MaxChars { get; init; }
    public int MaxTokens { get; init; }
    public AiCompactionPolicy? Compaction { get; init; }
}
```

`IAiChatSessionStore.FindContextAsync(AiChatContextSpec spec, CancellationToken ct)` 单参 + CT。

```csharp
// ReadModels/System/Rbac：读侧上下文 + 分页条件（落地签名，按实际筛选需求扩充字段）
public readonly record struct ReadScope(IFreeSql Fsql, ICurrentUser CurrentUser, IDataScopeService DataScope);

public sealed record UserPageCriteria(
    PageQuery? Page = null, string? UserName = null, string? NickName = null, string? Status = null,
    string? PhoneNumber = null, string? Keyword = null, long? UserId = null,
    DateTime? BeginTime = null, DateTime? EndTime = null, long? DeptId = null, long? ExactDeptId = null,
    IReadOnlyList<long>? UserIds = null, IReadOnlyList<long>? ExcludeUserIds = null,
    IReadOnlyList<long>? RestrictedUserIds = null, UserRestrictMode Mode = UserRestrictMode.All);

public enum UserRestrictMode { All, Include, Exclude }
```

`PageAssignedAsync(ReadScope scope, UserPageCriteria criteria, CancellationToken ct)`——两个裸 `bool` 合并为显式 `UserRestrictMode`，"只含/排除/全部"语义自明。

**涉及文件**：`Persistence/Repositories/AiChatSessionStore.cs`、`ReadModels/System/SysUserQueryHandlers.cs`；新增 `AiChatContextSpec`（**`Application/Ai/Ports`**，与 `AiCompactionPolicy`/`IAiTokenCounter` 同处，契约层不承载策略）、`UserPageCriteria`/`ReadScope`（ReadModels）。
**迁移步骤**：① 新增记录类型；② 改被调用方法签名与内部取值（`spec.UserId`…）；③ 批量改调用点（生产仅 `MudAdmin.AI/Chat/Turns/AiHistoryAssembler.cs` 1 处 + 8 个 User Handler）；④ 同步 4 处测试装配（`AiChatSessionStoreTests`、`AiTests` 的 Fake 存储、`AiHistoryAssemblerTests`、`AiChatSessionStoreTests` 调用点）；⑤ 编译 + 单测。
**验证**：会话上下文读写、用户分页/已分配/未分配相关单测全绿。

#### P0-2 上下文预算/压缩算法上移 Application/Ai

**问题**：1.2 / 4.7 / 5.1。

**设计**（Store 保留"读原语 + 落库"，算法迁出）：

```
Application/Ai/
├─ AiContextBudgetPlanner.cs        // 纯算法：SplitByBudget / ResolveEffectiveBudget（无 FreeSql）
└─ Ports/IAiContextBudgetPlanner.cs // 输入(history DTO + 预算) → 输出(Kept/Dropped/ThroughSeq/Source)
```

`IAiChatSessionStore` 新增/保留**原语**方法：`LoadRecentTurnsAsync(scopeKey, maxTurns)` 返回 `AiChatHistoryRow[]`（DTO），`SaveSummaryAsync(...)`。`FindContextAsync` 内部改为：读原语 → `IAiContextBudgetPlanner.Split(...)` → 组装 `AiChatSessionContext`。算法不再依赖 `SysAiChatTurn` 实体，可直接单测。

**涉及文件**：`AiChatSessionStore.cs`（瘦身约 110 行）；新增 `Application/Ai/AiContextBudgetPlanner.cs`；planner 由 `AddMudAdminApplication`（ApplicationExtensions）注册为 Scoped，Persistence 侧不注册也不自建回退实例。
**迁移步骤**：① 新建 planner，把 `SplitByBudget/ResolveEffectiveBudget/CountTokens` 逻辑**原样平移**（改入参为 DTO）；② Store 改为调用 planner；③ 补 planner 单测（预算边界、证据链、悬空 assistant）；④ 全量回归。
**验证**：现有会话上下文相关单测**不改断言全绿**（行为等价红线）；新增 planner 边界单测。

#### P0-3 拆分 `SystemDirectory` 为按实体协作者 + 门面委派 + 树算法下沉

**问题**：1.1 / 3.4。

**设计**（保持 `ISystemDirectory` 对外签名不变，门面只委派，成员一行）：

```
Directories/SystemDirectory/
├─ SystemDirectory.cs        // 门面：实现 ISystemDirectory，全部一行委派
├─ UserDirectory.cs          // 用户类读取（ListUsers/GetUserNames/GetUserCodes/GetUserDeptIdMap/GetUserIdsByRoleIds/ByPostIds...）
├─ RoleDirectory.cs          // 角色类读取
├─ PostDirectory.cs          // 岗位类读取
└─ DeptDirectory.cs          // 部门类读取 + 树相关（委托 DeptTreeHelper）
Directories/DeptTreeHelper.cs // 祖先链展开/回溯/子树计数（纯算法，静态，可单测）
```

部门树算法（`GetUserIdsByDeptIdsAsync` 后代展开、`GetDeptChainAsync` 回溯、`CountEnabledUsersByDeptIdsAsync` 子树计数、`IsDescendant`）统一进 `DeptTreeHelper`：**迁移并扩展既有 `ReadModels/System/SysPostQueryHandlers.cs:161` 的 `internal static class DeptTree`**（提升为 `Directories/DeptTreeHelper` 或共享 internal 件），让 `SystemDirectory`/`SysPost`/`SysDept`/`SysUser` 查询共用同一套祖先链口径，消除"两套祖先链解析"隐患（详见 7.4-M2）。

**涉及文件**：`Directories/SystemDirectory.cs` 及新文件；无需改调用方（接口不变）。
**迁移步骤**：① 抽 `DeptTreeHelper`（先搬算法 + 单测）；② 按实体分四个协作者平移方法；③ 门面实现 `ISystemDirectory` 委派；④ 删旧文件；⑤ `dotnet build` + `MudAdmin.ArchTests`。
**验证**：`ISystemDirectory` 相关调用方（工作流设计器等）单测全绿；新增 `DeptTreeHelper` 祖先链/子树计数单测。

### P1 · 中优先（消除重复 / 策略化 / 抽共享件）

#### P1-4 统一用户投影与筛选组装，消除 5 处投影与 Page/Export 双写

**问题**：2.1 / 4.2 / 4.3。

**设计**：新增 `SysUserProjection.ToVo(SysUser)` 单一投影方法（含完整字段）与 `SysUserFilter.Apply(ISelect<SysUser>, UserPageCriteria)` 统一筛选+数据权限组装器；Page / Export / Options / ListByDept / PageAssigned 全部复用。`LoadUserVoAsync` 改调 `ToVo`。三处读用户（Handler / Reader / Directory）在类型 `<summary>` 显式写明职责，防再散落。

**涉及文件**：`ReadModels/System/SysUserQueryHandlers.cs`。
**验证**：列表/导出/下拉字段一致性单测（同一用户经 Page 与 Export 返回的核心字段相等）。

#### P1-5 `AiUsageQueryHandler` 维度策略化

**问题**：4.1。

**设计**：

```csharp
internal interface IUsageDimensionAggregator
{
    string Key(RawStat row);
    Task<IReadOnlyList<RawStat>> QueryBaseAsync(UsageQueryContext ctx, CancellationToken ct);
    // 失败数 / 模型名 / token 的补充查询走共享骨架
}
```

三个 Aggregator（Model/User/Dept）各自只实现"分组键与投影"差异，`Calls/Duration/失败数/ModelName/token` 的查询骨架抽到共享方法，消除三分支逐行复制。`KeyOf` 由 `aggregator.Key` 统一。`Handle` 预计从 200 行降至 ~70 行。

**涉及文件**：`ReadModels/Ai/AiUsageQueryHandler.cs` + 新增 3 个 Aggregator。
**验证**：model/user/dept 三维度看板返回口径单测（总调用数/token/失败数与改造前逐字段相等）。

#### P1-6 收敛仓储样板：`as array` 守卫、CAS 更新、唯一约束识别

**问题**：4.4 / 4.5 / 5.2 / 5.3。

**设计**（**不引入泛型仓储**，用扩展方法/内部 helper）：

```csharp
// Persistence/Shared/IdCollectionExtensions.cs
internal static class IdCollectionExtensions
{
    public static long[] Normalize(this IReadOnlyCollection<long>? ids); // null→[]、as array、去重可选
}

// 复用 SharedKernel/Utils/DbErrorUtils.cs（已有 MySQL/SQLite/PG/SQLServer 唯一冲突识别），
// 仅按需在 DbErrorUtils 增加可选 indexHint 以覆盖 AiAgentRunStore 的索引名判据。
// 禁止新建 UniqueConstraint，否则成为第三份副本（详见 7.4-M1）。

// Persistence/Shared/CasUpdate.cs：SetSource/列白名单 + Version CAS 的统一模板（可选）
```

`FreeSqlUnitOfWork` 与 `AiAgentRunStore` 改用 `DbErrorUtils.IsUniqueViolation`（`AiAgentRunStore` 的索引名判据并入可选 hint）；各仓储改用 `ids.Normalize()`；CAS 更新建议改用 `IUpdate<T>.SetSource(entity)` 或保留显式列但补"实体字段 ⊆ Set 清单"校验单测（见验收 4）。

**涉及文件**：`FreeSqlUnitOfWork.cs`、`AiAgentRunStore.cs`、各 `*Repository.cs`。
**验证**：唯一约束冲突相关单测（重复插入归并）、各仓储 CRUD 单测全绿。

#### P1-7 拆分 `DomainEventOutboxDispatcher` 为派发器 + 清理器

**问题**：1.4。

**设计**：`OutboxDispatcher`（派发状态机：Claim/Dispatch/Mark/Release）+ `OutboxCleaner`（`CleanupAsync`/`PurgeOutboxAsync`/`PurgeInboxAsync`）。中继 `DomainEventOutboxRelay` 分别调用二者。行状态常量（Pending/Published/Dead）抽 `DomainEventOutboxEntry` 已有常量复用，两类共享。

**涉及文件**：`Persistence/Outbox/DomainEventOutboxDispatcher.cs`、`DomainEventOutboxRelay.cs`、DI 注册。
**迁移步骤**：① 抽 `OutboxDispatcher`（Claim/Dispatch/Mark/Release/Backoff）与 `OutboxCleaner`（Cleanup/Purge\*）；② `DomainEventOutboxRelay` 分别注入二者；③ DI 注册两个 Scoped 类型；④ 把 `DomainEventOutboxTests` 中 `dispatcher.CleanupAsync()` 改为 `OutboxCleaner.CleanupAsync()`、派发断言留在 `OutboxDispatcher`（断言不动）。
**验证**：派发（成功/失败/死信/无消费者跳过）与清理（保留期/分批）单测分别覆盖。

### P2 · 低优先（文件瘦身 / 明细收敛 / 测试补强）

#### P2-8 拆分多 Handler 大文件，统一拆分公约

- `SysUserQueryHandlers.cs`：按职责拆为 `SysUserQueryHandlers.cs`（分页/详情/下拉/按部门）、`SysUserRoleUserQueryHandlers.cs`（授权角色/已分配/未分配）、`SysUserProfileQueryHandler.cs`（个人中心）、`SysUserExportQueryHandler.cs`（导出）+ `UserQueries`/`SysUserProjection` 共享件。命名空间与 Handler 全名不变。
- 对 9/8/7 个 Handler 的文件（`SysExcelExportQueryHandlers`、`AiAssetQueryHandlers`、`AiSkillQueryHandlers`、`SysDictQueryHandlers`）评估：超 300 行或 Handler 超 3 个即按职责拆。
- **公约**（写入团队约定/README）：单文件 Handler 数 ≤3、总行 ≤300；查询实现一个 Handler 一文件为默认。

#### P2-9 `ResourceGrantService` 主体校验模式化

`EnsureSubjectsEnabledAsync`（258-292）三段的"取 ids→查启用→未命中抛"抽成通用方法：

```csharp
private async Task EnsureEnabledAsync<T>(
    IReadOnlyList<long> ids, Func<IReadOnlyCollection<long>, CancellationToken, Task<IReadOnlyCollection<long>>> fetch,
    string errorMessage, CancellationToken ct);
```

#### P2-10 补强核心算法与投影测试

新增/补充：`AiContextBudgetPlanner`（预算边界/证据链/悬空 assistant）、`DeptTreeHelper`（祖先链/子树计数/脏环截断）、`SysUserProjection`+`SysUserFilter`（Page/Export 一致性）、三维度用量聚合（口径等价）、各仓储 CAS（版本冲突 0 行）、唯一约束识别，纳入 `MudAdmin.UnitTests`。

---

## 四、落地路线图

| 阶段    | 内容                                                                | 建议 PR 粒度     | 关键验证                                       |
| ------- | ------------------------------------------------------------------- | ---------------- | ---------------------------------------------- |
| 第 1 步 | P0-1 参数对象（`AiChatContextSpec`/`UserPageCriteria`/`ReadScope`） | 1~2 PR           | build + 会话/用户单测                          |
| 第 2 步 | P0-2 预算/压缩算法上移 Application/Ai                               | 1 PR（行为等价） | build + 会话上下文单测「零差异」+ planner 新测 |
| 第 3 步 | P0-3 拆 `SystemDirectory` + `DeptTreeHelper`                        | 1 PR（接口不变） | build + ArchTests + 目录调用单测               |
| 第 4 步 | P1-4 用户投影/筛选统一 + P1-6 仓储样板收敛                          | 1~2 PR           | build + 用户/仓储单测                          |
| 第 5 步 | P1-5 用量维度策略化 + P1-7 发件箱拆派发/清理                        | 1~2 PR           | build + 用量/发件箱单测                        |
| 第 6 步 | P2-8/9/10 文件拆分 + 模式化 + 测试                                  | 视情况合并多 PR  | build + UnitTests + gate                       |

**门禁要求**：每步收尾执行 `./tools/gate.ps1`（Fast）全绿；涉及适配器内部结构调整再跑 `dotnet test tests/MudAdmin.ArchTests`（分层/映射/时间/JSON/日志门禁）。行为等价重构（P0-2、P0-3）以"现有单测不改断言、全绿"为红线。

---

## 五、风险与约束

- **行为等价性**：P0-2/P0-3 是大范围搬移，必须"只搬不改逻辑"，用现有单测作回归网；任何算法优化单独成 PR，不混进搬移。
- **公开契约稳定**：`ISystemDirectory`、`IAiChatSessionStore`、`IQueryHandler` 的对外方法**尽量不变**（P0-1 会改签名，属必要变更，需同步全部实现方与调用点并补单测）；避免触发 `ContractTests` 黄金报文 diff。
- **禁止泛型仓储**：P1-6 的共享件必须是 `static` 扩展/内部 helper，**不得**引入 `IRepository<T>`，否则违反 `backend/AGENTS.md`（会把 ORM 类型带回应用层，且无法覆盖真实用例）。
- **分层红线**：业务算法（预算/压缩）只能去 `Application.Ai`，不得留在适配器；适配器只做 ISelect/CRUD/事务。
- **DI 与多宿主**：拆 `SystemDirectory`、发件箱时同步检查 DI 注册与 `MudAdmin.Api`/`JobWorker`/`AiWorker` 容器可解析。
- **注释合规**：新增 `<summary>` 遵循 G-1~G-5（无工单号/章节号/装饰线，日志走 `[LoggerMessage]`，中文）。
- **小步提交**：`SystemDirectory` 拆分按"部门→用户→角色→岗位"分步可独立回滚。

---

## 六、验收标准

1. `FindContextAsync`、`PageAssignedAsync` 参数数量降至 ≤3（以参数对象承载身份/预算/筛选），裸 `bool` 开关替换为显式枚举。
2. 上下文预算/压缩算法位于 `Application/Ai`（`AiContextBudgetPlanner`），`AiChatSessionStore` 不再包含分支裁剪算法；现有会话单测不改断言全绿。
3. `SystemDirectory` 门面成员全部一行委派，单文件行数 ≤120；部门树算法集中在 `DeptTreeHelper` 且有单测。
4. `SysUserVo` 投影仅一处实现（`SysUserProjection.ToVo`），Page 与 Export 走同一 `SysUserFilter`；新增一条"同一用户 Page/Export 核心字段相等"的单测。
5. `AiUsageQueryHandler.Handle` 三个维度不再各写一份查询骨架（改为策略聚合），三维度口径单测与改造前逐字段相等。
6. 唯一约束冲突识别仅一处实现并被 `FreeSqlUnitOfWork`/`AiAgentRunStore` 复用；仓储 `UpdateAsync` 字段清单有"实体可写业务字段 ⊆ Set 清单"的守护测试（或改用 `SetSource`）。
7. `./tools/gate.ps1` 全绿；`dotnet test tests/MudAdmin.ArchTests` 无回归；新增/补充单测覆盖上述算法与投影边界。

---

## 七、多维方案评审（2026-12-18 复核）

> 复核方式：对原文逐项做源码核对（行数/参数/调用点统计），并与 `backend/AGENTS.md`、`GodClassArchitectureTests`、现有单测交叉验证。本节给出三视角结论，并直接修正第三部分的落地细节（修正清单见 7.4）。

### 7.1 高级程序员视角（真实性 / 必要性 / 业务完整性 / 最优解）

**问题真实性：属实。** 抽查均为一手证据：

- `FindContextAsync` 确为 13 参（`AiChatSessionStore.cs:25`）；`PageAssignedAsync` 确为 12 参且含相邻反义裸 bool（`SysUserQueryHandlers.cs:503`）。
- `SysUserVo` 手写投影确为 5 处（Page 72-90 / Options 172-181 / ListByDept 198-212 / PageAssigned 534-548 / `LoadUserVoAsync` 438-461）；Page 与 Export 筛选链逐行同构。
- `AiUsageQueryHandler.Handle` 三分支确为同构复制（唯一差异是分组键与 key 拼接），`KeyOf` 再次 switch。
- `SystemDirectory` 477 行、`DomainEventOutboxDispatcher` 470 行、`AiChatSessionStore` 563 行均与原文一致。

**方案必要性：整体成立，但有两处「重复造轮子」需要修正。**

1. **唯一约束识别已有共享件**：`MudAdmin.SharedKernel/Utils/DbErrorUtils.cs` 已实现沿异常链的唯一冲突识别（覆盖 MySQL/SQLite/PostgreSQL/SQL Server）。P1-6 若新建 `UniqueConstraint` 即成第三份副本。→ 修正为**复用并扩展 `DbErrorUtils`**（增加可选 `indexHint`），`FreeSqlUnitOfWork`/`AiAgentRunStore` 改调它。
2. **部门树算法已有共享件**：`ReadModels/System/SysPostQueryHandlers.cs:161` 已有 `internal static class DeptTree`（`GetSelfAndChildIdsAsync`），`SystemDirectory`/`SysPost`/`SysDept` 查询都在用它或同义重写。P0-3 的 `DeptTreeHelper` 应**迁移并扩展既有 `DeptTree`**，统一祖先链口径，而不是新造平行算法。

**业务逻辑完整性（行为等价红线）：**

- `SplitByBudget` 的三个不变量必须原样平移：① 保底轮次内无条件保留（`kept.Count < minKeep`）；② 附件 user 消息证据链前移裁剪边界；③ 悬空 assistant 归入裁剪区。任何「顺手优化」都会改变摘要触发口径。
- `ResolveEffectiveBudget` 的 token 口径依赖 `IAiTokenCounter`（无计数器退化为字符数），planner 必须注入同一端口，否则单测与生产的 token 预算漂移。
- `SystemDirectory` 拆分时 `GetDeptLeaderId` 是**同步**契约（SpEL 求值），不得改成 async；`CountUsersByRoleIdsAsync`/`GetDeptLeaderIdsAsync` 保持传入顺序语义（`level:dept` 依赖顺序）。

**最优解评估：** 参数对象化 + 算法上移 + 按实体拆协作者是当前能力下的最优解；不建议引入状态机/多态去消灭 else-if（全层峰值仅 2，原文判断正确）。`FreeSqlConfigurator` 三类别拆（5.4）收益最低，可降级为可选。

### 7.2 系统架构师视角（闭环 / 兼容性）

- **前后端闭环**：本次改动不涉及 HTTP 契约（Controller/DTO/OpenAPI 分组不变），前端零改动；`ISystemDirectory` 保持签名即工作流模块与前端办理人选择无感 → `ContractTests` 黄金报文不受影响。
- **分层兼容**：P0-2 让 Persistence 适配器经 DI 依赖 Application 的 `IAiContextBudgetPlanner`，方向与「适配器实现应用端口」一致（Persistence 已引用 Application），不触发 `InfrastructureBoundaryTests`；算法离开适配器后满足「适配器只做数据访问」。
- **DI / 多宿主**：`AiChatSessionStore` 现由 `AddMudAdminPersistence` 注册为 Scoped；planner 已由 `AddMudAdminApplication` 注册为 Scoped（Persistence 不再自建回退实例），三个宿主均可解析。`SystemDirectory` 拆协作者后，DI 只需注册门面 `ISystemDirectory`，协作者由门面构造注入（避免多注册歧义）。
- **契约稳定性**：`IAiChatSessionStore.FindContextAsync` 属 Application 端口签名变更，影响面 = 1 个生产调用方（`MudAdmin.AI/Chat/Turns/AiHistoryAssembler.cs`）+ 4 处测试装配（`AiChatSessionStoreTests`、`AiTests` 的 Fake 存储、`AiHistoryAssemblerTests`），须同 PR 同步。`ISystemDirectory`/`IQueryHandler` 对外签名**不变**。
- **风险点**：`AiChatSessionStore` 在单测中手工 `new`（`new AiChatSessionStore(_fsql)`），新增 planner 依赖会破坏装配；应在测试中显式提供 planner（token 计数退化），而不是给生产构造加默认值（会违反「构造依赖必选」的既有门禁风格）。

### 7.3 质量保障视角（可落地测试）

**现有回归网盘点：**

| 改动           | 现有测试                                                             | 影响                                              |
| -------------- | -------------------------------------------------------------------- | ------------------------------------------------- |
| P0-1/P0-2 会话 | `AiChatSessionStoreTests`（Sqlite，562 行，覆盖重置/裁剪/压缩/审计） | 调用点机械适配，断言不动即回归网                  |
| P0-1 用户      | 无 `SysUserQueryHandlers` 直接单测（由接口/E2E 间接覆盖）            | 需补 Page/Export 一致性单测                       |
| P0-3 目录      | `DeptTree` 无独立单测；`ISystemDirectory` 由 Workflow 测试间接覆盖   | 需补 `DeptTreeHelper` 单测                        |
| P1-5 用量      | 无 Handler 直接单测（仅 Store/Records）                              | 需补三维度口径等价单测（Sqlite + DisplayOptions） |
| P1-7 发件箱    | `DomainEventOutboxTests` 直接构造 dispatcher 并调 `CleanupAsync`     | 拆分后改为 `OutboxCleaner`，原断言保留            |

**门禁缺口**：`GodClassArchitectureTests` 的单类型有效行预算只登记了 Install/Documents/Hosting/AIKnowledge 等切片，**本程序集没有行数预算条目**，因此 P2-8 的「≤300 行 / ≤3 Handler」公约当前无门禁守护（人工检查）。若要闭环，可在 `GodClassArchitectureTests` 增加 Persistence 切片预算登记（新增类型同步登记，符合该测试既有约定）。

**结论**：方案测试口径可落地，但需补齐上述 3 类新单测；建议把「行为等价」细化为「改造前先对典型输入记录输出快照，改造后逐字段比对」。

### 7.4 对原方案的修正清单（已回填至第三节）

| 编号 | 原方案                                | 修正                                                                                        |
| ---- | ------------------------------------- | ------------------------------------------------------------------------------------------- |
| M1   | P1-6 新建 `UniqueConstraint`          | 复用 `SharedKernel/Utils/DbErrorUtils`（扩展 `indexHint`），避免第三份副本                  |
| M2   | P0-3 新建 `DeptTreeHelper`            | 迁移并扩展既有 `ReadModels/System/SysPostQueryHandlers.cs` 的 `DeptTree`，统一口径          |
| M3   | `AiChatContextSpec` 放 `Contracts/Ai` | 放 `Application/Ai/Ports`，与 `AiCompactionPolicy`/`IAiTokenCounter` 同处，契约层不承载策略 |
| M4   | 未评估测试装配影响                    | 补充 P0-1/P0-2/P1-7 的测试装配清单（见 7.3）                                                |
| M5   | P2-8 公约无门禁                       | 明确标注「人工检查」或补 `GodClassArchitectureTests` 预算登记                               |

---

## 附录：量化数据（本层快照）

| 指标                                              | 数值                                                                                 |
| ------------------------------------------------- | ------------------------------------------------------------------------------------ |
| `.cs` 文件数（排除 bin/obj）                      | 154                                                                                  |
| 总行数                                            | 19,490                                                                               |
| `Persistence/Repositories` 文件数（仓储 + Store） | 44                                                                                   |
| `ReadModels` 文件数                               | 59                                                                                   |
| `if` 密度峰值（单文件）                           | 22（`AiChatSessionStore` / `DomainEventOutboxDispatcher` / `SystemDirectory` 并列）  |
| `switch/case` 峰值（单文件）                      | 8（`FreeSqlConfigurator` 方言映射，合理）                                            |
| `else if` 峰值（单文件）                          | 2（说明非 else-if 链膨胀）                                                           |
| 单文件最大行数                                    | 566（`SysUserQueryHandlers.cs`）                                                     |
| 单文件最多 Handler 类数                           | 9（`SysUserQueryHandlers` / `SysExcelExportQueryHandlers` / `AiAssetQueryHandlers`） |
| 跨适配器引用                                      | 0（`using MudAdmin.Caching/Identity/Platform/Documents/Ai` 均无命中）                |
| 时间/JSON/日志违规                                | 0（日志走 `[LoggerMessage]`，时钟走注入 `TimeProvider`）                             |

> 本报告为审查与方案文档，**未改动任何源码**；方案落地请按第四节路线图分 PR 执行。

---

## 八、实施进展（2026-12-18 回填）

按第四节路线图分步实施完毕，行为等价类改动均以「现有单测不改断言」为回归网。逐项状态：

| 任务                            | 状态   | 要点                                                                                                                                                                                                                                                                                                                                      |
| ------------------------------- | ------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| P0-1 参数对象化                 | 已完成 | `AiChatContextSpec` / `UserPageCriteria` / `ReadScope` 落地，调用点与测试装配同步                                                                                                                                                                                                                                                         |
| P0-2 预算/压缩上移              | 已完成 | `AiContextBudgetPlanner` 位于 `Application/Ai` 并由 `AddMudAdminApplication` 注册；三不变量原样平移；Store 构造不再自建 planner 回退实例；`AiChatSessionStoreTests` 显式注入 planner，断言未改全绿                                                                                                                                        |
| P0-3 SystemDirectory + DeptTree | 已完成 | 门面一行委派；目录/用户/岗位/菜单读路径的部门树统一到 `DeptTreeHelper`（迁移既有 `DeptTree` 并扩展祖先链口径）。带数据权限的 `SysDeptRepository.GetDescendantsAsync`（走 `ScopedSelect`）、带缓存的 `DataScopeService.GetDeptAndChildAsync`、方向相反的祖先链回溯 `ResolveDeptChainAsync` 保留独立实现，属有意的语义/性能差异，未强行合并 |
| P1-4 用户投影/筛选统一          | 已完成 | `SysUserProjection.ToVo` 单一实现，Page/Export 共用 `SysUserFilter`；新增 Page/Export/Options 一致性单测                                                                                                                                                                                                                                  |
| P1-5 用量维度策略化             | 已完成 | 三维度共用 `AggregateAsync`；核对确认 GroupBy 始终按次新建查询（改造前后均无复用实例，原文「修复复用污染」表述不确，已修正）；NULL 场景键归一到 `AiUsageScenes.Chat`；新增三维度口径单测（Sqlite + DisplayOptions，含子行只计 token、空场景降级）                                                                                         |
| P1-6 仓储样板收敛               | 已完成 | 唯一冲突识别统一到 `DbErrorUtils`（已有 `indexHint`，本次再补 SQL Server / Oracle 通用特征）；CAS 守护 + 实体可写字段覆盖门禁（`CasUpdateFieldCoverageArchitectureTests`）；Workflow 侧私有判重副本收口                                                                                                                                   |
| P1-7 发件箱拆分                 | 已完成 | `OutboxDispatcher` / `OutboxCleaner` 拆分并各自 DI 注册；原派发/清理断言保留                                                                                                                                                                                                                                                              |
| P2-8 大文件拆分                 | 已完成 | ReadModels 全量扫描：无 >300 行或 >3 Handler 的文件；`SysUser`/`AiAsset`/`AiSkill`/`SysDict`/`SysExcelExport`/`AiQuota`/`AiSession`/`SysBillRule`/`SysDept`/`SysMenu`/`SysOss`/`SysRole`/`GenTable`/`JobDiagnosis` 均按职责拆分，命名空间与 Handler 全名不变；共享投影/查询抽 internal 共享件                                             |
| P2-9 主体校验模式化             | 已完成 | `EnsureSubjectsEnabledAsync` 三段抽 `EnsureEnabledAsync(ids, errorMessage, fetch, ct)`                                                                                                                                                                                                                                                    |
| P2-10 测试补强                  | 已完成 | `AiContextBudgetPlanner`（边界/证据链/悬空 assistant）、`DeptTreeHelper`（祖先链/子树/环形脏数据）、`SysUserProjection` Page/Export 一致性、三维度用量聚合、CAS 三仓储与字段覆盖门禁、唯一约束识别均已纳入 `MudAdmin.UnitTests`                                                                                                           |

**收尾门禁（2026-12-18 收尾复跑，Fast 档）：**

- `./tools/gate.ps1`：build 0 error + ArchTests(285) + ContractTests(176) + 模块测试（AiKnowledge 679/3 跳过、Demo 28、DocumentLibrary 132、Workflow 1051）+ UnitTests(2633×2 框架，2 例环境跳过) + IntegrationTests(Fast, 595/1 跳过)，合计约 262s —— **全部门禁通过**。
- 说明：P2-8 的「≤300 行 / ≤3 Handler」当前仍为人工/脚本扫描口径，`GodClassArchitectureTests` 未新增 Persistence 切片预算登记（M5 保留）。

**二轮复验修补（2026-12-18，验收执行时落地）：**

| 发现                                                                                                                        | 处理                                                                                           |
| --------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------- |
| Store 构造残留 `planner ?? new AiContextBudgetPlanner(tokenCounter)` 回退，生产可能静默换算法                               | 删除回退，构造只依赖必选端口；顺带补会话列表单页上限 100                                       |
| planner 在 Persistence 装配处自注册                                                                                         | 移到 `AddMudAdminApplication`，回归「应用端口由应用装配注册」的分层方向                        |
| `UserQueries.PageAssignedAsync` 仍传独立 `PageQuery`，调用点重复组装                                                        | `PageQuery` 并入 `UserPageCriteria`，方法降为 3 参；`LoadAllRolesAsync` 散参收敛为 `ReadScope` |
| `DbErrorUtils` 缺 SQL Server / Oracle 文案；Workflow 另有一份私有判重                                                       | 补齐两个方言特征；`FlowTaskWriteCoordinator` 删私有副本改调共享工具                            |
| 个人中心 `DeptName = user.DeptName` 为无效中转（该列由 `[Translation]` 回填）                                               | 删除赋值，保留回填路径                                                                         |
| `GenDbTableListQueryHandler` 偏移 `(PageNum-1)*PageSize` 整型溢出，深页静默回首行                                           | 偏移按 long 计算并夹紧，页大小加上限（预存在缺陷，非本次重构引入）                             |
| `JobDiagnosisQueryHandler` 对 `List` 返回值再调 `.ToList()`                                                                 | 删除冗余调用（行为等价）                                                                       |
| `InstallRunnerTests.步骤耗时应落盘到步骤状态` 阈值与注入延迟同为 50ms，Windows 计时器偏差下随机翻红（复跑 3 次中 2 次失败） | 注入延迟提到 200ms、阈值降到 150ms，留出余量；连跑 5 轮稳定通过                                |

> 范围外同类提醒：`modules/DocumentLibrary/Core/ReadModels/DocumentQueryHandlers.cs` 的内存分页偏移有相同的溢出面，未纳入本次改动。
