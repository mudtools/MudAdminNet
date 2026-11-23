# 模块化种子数据治理与安装种子完善方案

> **修订（2026-11-23）**：基础设施拆分已落地，文中"模块引用 RuoYi.Infrastructure / 类型位于 Infrastructure 目录"等表述为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准。

> 视角：产品经理 + 系统架构师
> 状态：P0 / P1 / P2 已实施（跨方言冒烟工具已交付，SQL Server/PostgreSQL/Oracle 实库执行需对应测试环境）
> 已定决策（不再讨论）：种子数据**单一数据源**，全部以 C# 类实例声明；**不采用、不交付种子 SQL 语句**；种子数据须与源端 Java 项目保持**数据语义与 SQL 落库兼容**。
> 关联文档：[install-wizard-prd.md](./install-wizard-prd.md)、[module-refactor-plan.md](./module-refactor-plan.md)、[dotnet10-migration-plan.md](./dotnet10-migration-plan.md)、[permission-matrix.md](./permission-matrix.md)

---

## 1. 背景

安装向导当前的种子数据集中在核心安装包 `RuoYi.Infrastructure/Install`，同时维护了一批 `db/seeds/*.sql` 副本。随着模块化推进，暴露出两类问题：

1. **核心反向依赖模块知识**：核心安装包硬编码了工作流菜单、工作流字典、“仅本人”角色的自助菜单范围，以及按模块名剪枝菜单树的逻辑。每新增一个模块，核心安装包要改多处。
2. **种子双源与方言不兼容**：`db/seeds` 下的脚本只适用于 MySQL（`NOW()`、多行 `VALUES`），而安装向导承诺支持 MySQL / SQL Server / PostgreSQL / Oracle / SQLite；脚本与代码种子内容重复且已经开始漂移。

本次方案在“单一数据源 + 类实例种子”的约束下，完成缺陷修复、种子归属重构与配套能力完善。

---

## 2. 问题与缺陷清单（评估结论）

| 编号 | 问题 | 证据 | 影响 |
| --- | --- | --- | --- |
| B1 | 新装库缺少“任务调度”菜单及 4 个按钮权限 | `db/seeds/menu_job.sql` 未纳入安装种子，`InstallSeedData.Menus` 中无 `1761400000000018000~18004` | 非超管角色无 `monitor:job:*` 权限，任务调度页不可达 |
| B2 | 核心安装包持有工作流专属知识 | `InstallSeedData.WorkflowDirId / WorkflowDictTypes / WorkflowDictData / SelfServiceMenuIds`、`GetMenus(bool includeWorkflow)`、`IsModuleEnabled("Workflow")` | 核心与模块耦合，新增模块必须改核心；模块裁剪逻辑靠手工剪枝 |
| B3 | 模块贡献的菜单若晚于角色授权落库，将漏授 | 当前授权在菜单插入后立即用 `menuSeeds` 全量计算（`InstallService.Seeding.cs`） | 模块化后角色 1/3 看不到模块菜单，属功能性缺陷 |
| B4 | 种子存在 SQL 副本且仅 MySQL 可用 | `db/seeds/*.sql`（4 个文件）使用 `NOW()`、多行 `VALUES` | 与“安装支持 5 种数据库”冲突；双源漂移 |
| B5 | 安装自检只校验少量计数 | `VerifyInstallAsync` 只判菜单数、岗位数、超管授权数、管理员、安装标记 | 模块种子、字典、参数缺失不会被发现，安装“假成功” |
| B6 | 安装完成后启用模块不会补种子 | 种子只在安装步骤执行，`ModuleAssemblies` 变化不触发补种 | 存量库新增模块后菜单/字典/参数永久缺失 |
| B7 | 无模块级种子版本与升级语义 | 仅有全局 `sys.install.version` | 升级包无法判断“哪些模块种子需要补”，也无法输出分模块报告 |
| B8 | 工作流字典沿用 `2100` 小号段且无冲突保护 | `WorkflowDictTypes` ID 为 `2100~2103`，与核心 `17616...` 段无统一分配表 | 未来模块若复用同段会主键冲突 |
| B9 | 文档仍把 SQL 种子当作交付物 | `AGENTS.md`、`permission-matrix.md`、`dotnet10-migration-plan.md`、`cutover-runbook.md`、`workflow-frontend-migration-plan.md` 等 | 运维/实施按文档执行 SQL，违背单一数据源 |
| B10 | 模块启用判定靠程序集名子串匹配 | `IsModuleEnabled` 使用 `Name.Contains(moduleName)` | 命名相近的模块可能误判，属于健壮性缺陷 |

---

## 3. 目标、原则与范围

### 3.1 目标

1. 种子数据**只有一份来源**：C# 类实例（代码即种子），由安装向导 / 同步入口通过 FreeSql 落库。
2. 模块专属种子**归属模块**：菜单、字典、参数、模块自有表数据由模块声明；核心只负责编排、校验、落库与授权。
3. 安装在一套代码下**跨 5 种数据库方言**工作，不依赖任何方言 SQL。
4. 种子**幂等可重放**：重复安装/同步不产生重复行；默认只补缺、不覆盖用户数据。
5. 安装后可**安全补种**：后启用模块或升级包能把缺失的种子补进存量库。

### 3.2 原则

- **表归核心，内容归模块，策略归核心**：`sys_menu` / `sys_dict_*` / `sys_config` 的结构、写入规则、默认授权策略仍由核心系统能力负责；模块只声明“我需要哪些数据行”。
- **模块不得直写系统表**：ArchTests 禁止模块依赖 `RuoYi.Domain / RuoYi.Application`，`SysMenu` 等实体位于 Domain，因此模块不能自行构造实体落库；必须走“声明数据 → 核心统一落库”。
- **不做破坏性同步**：默认只 `INSERT` 缺失行，不 `UPDATE` / `DELETE` 既有行；确需修正时由版本化升级任务显式处理。
- **语义兼容优先于实现一致**：主键、`dict_type/dict_value`、`config_key`、`perms` 与源端 Java 保持一致；落库方式可以不同。
- **不在交付物中出现种子 SQL**：`db/seeds/*.sql` 全部迁入代码后删除（git 历史保留）；`db/quartz/QRTZ_*.sql` 属于结构 DDL，不在本方案范围内。

### 3.3 非目标

- 不调整任何业务表结构（除 P2 可选的种子注册表）。
- 不重命名与 Java/前端兼容的配置键、字典类型、权限串、菜单 ID。
- 不建设通用数据库迁移框架（如 Flyway/Liquibase），只做应用内幂等种子。
- 不引入通用“授权 DSL”，模块只声明自助菜单范围，其余授权仍在菜单管理界面完成。

---

## 4. 总体设计

### 4.1 数据所有权模型

| 数据 | 归属 | 说明 |
| --- | --- | --- |
| 部门 / 岗位 / 角色 / 管理员 / 演示账号 / 默认客户端 | 核心 | 与具体业务模块无关 |
| 系统管理、系统监控、系统工具、日志、在线用户、缓存、文件、客户端、代码生成等菜单与按钮 | 核心 | 系统能力自带 |
| 调度（`monitor:job:*`）菜单与按钮 | 核心 | Quartz 调度是核心基础设施，不是独立模块；直接进核心种子，不再单独维护 `menu_job.sql` |
| 工作流分类 / 表达式 / 菜单 / 按钮 / 字典 / 请假示例流程 | Workflow 模块 | 通过贡献契约声明 |
| `sys.account.*`、`sys.user.initPassword` 等核心参数 | 核心 | 与账号体系绑定 |
| 模块专属参数（如未来的 `workflow.*`） | 对应模块 | 键名保持兼容，不因归属调整而重命名 |

> 判定规则：**谁定义这套词汇/入口，谁拥有内容**；系统表本身永远归核心。

### 4.2 扩展契约（Infrastructure.Install）

模块可引用 `RuoYi.Infrastructure`（现有 `WorkflowInstallSeedContributor` 已采用该方式），因此契约保留在 `RuoYi.Infrastructure.Install`，避免把 FreeSql 依赖带入 Contracts。

```csharp
/// <summary>模块种子贡献者：声明数据 + 负责模块自有表。</summary>
public interface IInstallSeedContributor
{
    /// <summary>模块名，与 ModuleAssemblies 程序集名精确匹配（不再使用子串匹配）。</summary>
    string ModuleName { get; }

    /// <summary>编排顺序（小者先）。用于父级依赖与报告排序。</summary>
    int Order { get; }

    /// <summary>声明式数据：由核心统一写入系统表并参与授权计算。</summary>
    ModuleSeedData GetSeedData();

    /// <summary>模块自有表种子（分类/表达式/示例流程等），必须幂等。</summary>
    Task<string?> SeedAsync(IFreeSql fsql, CancellationToken cancellationToken);
}

/// <summary>模块声明的种子数据集合。</summary>
public sealed record ModuleSeedData(
    IReadOnlyList<MenuSeed> Menus,
    IReadOnlyList<DictTypeSeed> DictTypes,
    IReadOnlyList<DictDataSeed> DictData,
    IReadOnlyList<ConfigSeed> Configs,
    IReadOnlyCollection<long> SelfServiceMenuIds);
```

- `MenuSeed / DictTypeSeed / DictDataSeed / ConfigSeed` 由 `internal` 改为 `public`，字段不增加数据库专属信息。
- `GetSeedData()` 必须是**纯函数**：不查库、不读环境、不产生副作用。
- `SeedAsync` 保留现有语义（返回可读摘要），失败抛异常由安装步骤统一包装。
- 不新增 Contracts 层接口：模块已允许引用 Infrastructure，避免为纯数据契约引入不必要的跨层跳跃。

### 4.3 两阶段编排

```
① 收集：核心种子 + 已启用模块的 GetSeedData()（按 Order）
        ↓
② 校验：MenuId 全局唯一、ParentId 必须存在于最终集合、字典值唯一、
        ConfigKey 唯一、模块 ID 段不越界；perms 重复仅告警（多入口共享权限码是合法用法）
        ↓
③ 落库：菜单 → 字典类型 → 字典数据 → 参数（复用现有 FreeSql 实体插入）
        ↓
④ 授权：角色 1 / 3 = 全部菜单；角色 4 = 所有模块 SelfServiceMenuIds ∪ 核心自助范围
        ↓
⑤ 模块自有表：逐个调用 contributor.SeedAsync（顺序 = Order）
        ↓
⑥ 自检：核心计数 + 分模块计数 + 关键权限点存在性
```

设计要点：

- **授权必须在全部菜单收集完成后计算**，修复 B3；不再使用“插入后立即按当前列表授权”的写法。
- 核心不再出现 `GetMenus(bool includeWorkflow)` 与 `IsModuleEnabled("Workflow")` 的业务分支；是否启用只由 `ModuleAssemblies` 决定是否注册该 contributor。
- 模块菜单的父级若指向核心目录，使用 `InstallSeedData` 暴露的公共菜单 ID 常量（如 `SystemDirId`、`MonitorDirId`），禁止在模块中写裸数字。
- 所有写入仍走现有 `SysMenu / SysDictType / SysDictData / SysConfig` 实体，由 FreeSql 生成对应方言 SQL。

### 4.4 幂等与主键规范

| 数据类型 | 幂等键 | 说明 |
| --- | --- | --- |
| 菜单 / 按钮 | `MenuId` | 保持与 Java 对齐的固定 ID |
| 字典类型 | `DictId` + `DictType` | 先按 ID 判存在，再校验类型名冲突 |
| 字典数据 | `DictType + DictValue` | 不依赖 `DictCode`，避免模块自增段冲突 |
| 参数 | `ConfigKey` | 键即身份 |
| 模块自有表 | 各模块业务键 | 由 contributor 自行保证 |

ID 段分配表（本方案冻结，新增模块按此登记）：

| 段位 | 用途 |
| --- | --- |
| `17614000000000001xx` ~ `...16xx` | 核心菜单/按钮（Java 对齐） |
| `17614000000000116xx`、`...118xx` | Workflow 菜单/按钮/表达式 |
| `1761400000000018xxx` | 调度菜单/按钮 |
| `1761400000000019xxx` | 核心新增权限点（公告导出、缓存清除） |
| `1761400000000020xxx` 起 | 新模块菜单，每模块 1000 个 |
| `17616 0000 0000 0001xx` | 核心字典类型/数据 |
| `2100~2151` | Workflow 字典（沿用既有值，禁止其他模块复用） |
| `17616 0000 0000 0002xx` 起 | 新模块字典 |
| `17617 00000000000001xx` | 核心参数 |
| `176170000000000001xx` 起 | 新模块参数 |

> 段位归属在代码中的表达：核心段由 `InstallSeedIdRanges` 定义；沿用既有段的模块（Workflow 的
> `1761400000000011500~12000` 与 `2100~2200`）由模块自己通过 `IInstallSeedContributor.IdRange` 声明，
> 核心 `Install` 命名空间不再出现任何模块名分支；未声明 `IdRange` 的模块一律落到新模块段并在校验中告警。

### 4.5 授权模型

- 角色 1（超级管理员）、角色 3（本部门及以下）默认获得**全部核心 + 模块菜单**，与源端“超管全量”一致。
- 角色 4（仅本人）获得核心自助范围 ∪ 各模块 `SelfServiceMenuIds`，用于演示账号开箱可用。
- 授权仍按 `(RoleId, MenuId)` 去重后插入，重复同步不产生重复行。
- 模块不得自行写 `sys_role_menu`。

### 4.6 “数据 SQL 兼容”的落地定义

本方案中的 SQL 兼容包含三层，均需在验收中体现：

1. **语义兼容**：种子行的主键、层级、`perms`、`dict_type/dict_value`、`config_key` 与源端 `ry_vue.sql` / `ry_workflow.sql` 一致，存量 Java 库与 .NET 新装库可对账。
2. **方言兼容**：落库统一经 FreeSql 实体完成，MySQL / SQL Server / PostgreSQL / Oracle / SQLite 均由 Provider 生成 SQL；代码中禁止出现 `Provider` 分支或方言函数。
3. **交付物不含种子 SQL**：`db/seeds/*.sql` 在内容迁入代码后删除；如需排障对账，只提供**只读**差异报告（P2 可选），不产出可执行 SQL 文件。

---

## 5. 数据迁移清单

| 数据 | 现状 | 目标 | 动作 |
| --- | --- | --- | --- |
| 核心菜单/按钮（系统、监控、工具、日志、在线、缓存、文件、客户端、代码生成） | `InstallSeedData` | 不变 | 仅把 `SystemDirId` 等改为 `public` 供模块引用 |
| 调度菜单/按钮（`1761400000000018000~18004`） | 仅 `db/seeds/menu_job.sql` | 核心 `InstallSeedData` | 类实例化纳入菜单种子；删除 SQL |
| 核心新增权限点（公告导出、缓存清除） | 已在 `InstallSeedData` | 不变 | 删除 `menu_permission_extras_mysql.sql` |
| 工作流菜单/按钮（`11616/11618` 两棵子树） | `InstallSeedData` | `WorkflowInstallSeedContributor.GetSeedData()` | 迁出并从核心删除 |
| 工作流字典（`2100~2151`） | `InstallSeedData.WorkflowDict*` | Workflow contributor | 迁出；ID 段冻结 |
| 工作流自助菜单范围 | `InstallSeedData.SelfServiceMenuIds` | Workflow contributor | 迁出，核心只做并集 |
| 工作流分类/表达式/请假示例流程 | Workflow contributor | 不变 | 保持幂等补齐逻辑 |
| 核心参数（验证码、注册、OSS 预览、初始密码、安装版本） | `InstallSeedData.Configs` | 不变 | 安装标记仍最后写 |
| 部门/岗位/角色/演示账号/默认客户端 | `InstallSeedData` | 不变 | 不改 ID、不改密码策略 |
| Quartz 建表脚本 | `db/quartz/*.sql` | 保留 | 结构 DDL，不属于种子 |
| `db/seeds/*.sql` | 4 个文件 | 删除 | 内容全部迁入代码后删除，git 历史保留 |

---

## 6. 缺陷修复项

| 编号 | 修复方案 | 验收 |
| --- | --- | --- |
| B1 | 调度菜单/按钮迁入核心菜单种子；安装自检断言 `monitor:job:list/trigger/pause/resume` 存在 | 全新安装后，角色 1/3 的 `getRouters` 可见“任务调度”，4 个按钮权限存在 |
| B2 | 工作流菜单/字典/自助范围迁出核心；删除 `GetMenus(bool)` 与 `WorkflowDict*` 拼接 | 核心 `Install` 命名空间不再出现 `Workflow` 字样；模块禁用时不产生任何工作流行 |
| B3 | 改为“先收集全部菜单，再统一授权”的两阶段编排 | 模块菜单与核心菜单同样出现在角色 1/3 的授权行中 |
| B4 | 删除 4 个种子 SQL；所有种子改为类实例经 FreeSql 落库 | 仓库 `db/seeds` 目录为空（或删除）；5 种数据库均可完成安装种子步骤 |
| B5 | 自检增加：每个已启用模块的种子计数、字典类型/数据计数、参数计数、关键 `perms` 存在性；安装报告分模块输出 | 人为删掉一条模块菜单/字典后重装，自检能报错并给出模块名 |
| B6 | 新增“模块种子同步”能力：启动时或管理端触发，按缺补种（详见 F3） | 存量库加入 Workflow 程序集后重启/触发同步，工作流菜单与字典补齐 |
| B7 | 种子报告与同步逻辑引入模块级版本（P2 落 `sys_module_seed` 注册表） | 报告可区分每个模块的种子版本与最近同步时间 |
| B8 | 冻结 ID 段分配表；安装前做跨模块 ID/字典值/参数键冲突校验 | 构造两个模块声明同一菜单 ID，安装直接失败并指出模块 |
| B9 | 同步更新 `AGENTS.md` 与各文档中的 SQL 种子引用 | 全仓检索 `db/seeds` 仅剩历史文档说明或零引用 |
| B10 | `IsModuleEnabled` 改为程序集名精确匹配；contributor 以 `ModuleName` 精确匹配注册 | 命名相近模块（如 `Demo` 与 `DemoExtra`）不再互相误启用 |

---

## 7. 功能完善项

### F1 声明式模块种子契约（P1）

- 按 4.2 扩展 `IInstallSeedContributor`，新增 `Order` 与 `GetSeedData()`。
- 核心安装步骤重写为两阶段编排（4.3），保留现有步骤 key 与错误包装（`InstallStepException`）。
- 安装报告新增 `seedModules` 明细：模块名、菜单/字典/参数新增数量、自有表摘要、错误信息。

### F2 安装自检分模块化（P1）

- `VerifyInstallAsync` 从“计数 > 0”升级为“核心基线 + 模块贡献校验”。
- 校验项：菜单存在、父级存在、字典值齐全、关键权限点存在、角色 1/3 授权覆盖全部菜单、模块自有表关键行存在。

### F3 模块种子同步（P2）

- 触发方式：
  - 应用启动后检测“已启用但从未同步”的模块，自动执行一次缺补（可通过 `Seeds:AutoSync` 关闭，默认开启）；
  - 管理端提供“同步模块数据”入口，输出与安装报告同构的结果。
- 约束：只插入缺失行；不更新、不删除；数据库不可用时降级为告警日志，不阻塞启动。
- 审计：统一写应用日志；不做操作日志（无登录用户上下文）。

### F4 种子注册表与升级语义（P2）

- 新增 `sys_module_seed`（CodeFirst 映射，归属 Infrastructure）：
  `module_name`、`seed_version`、`applied_at`、`detail`（JSON 摘要）。
- 用途：报告、版本比较、升级提示；**不是**幂等的前提（幂等仍由“缺补”保证）。
- 版本变化时只执行受控新增；需要修改既有行时，由显式升级任务处理，并在文档中登记。

### F5 冲突校验与对账（P2）

- 安装/同步前校验：菜单 ID 唯一、父级存在、字典值唯一、参数键唯一、模块 ID 段归属。
- 可选只读对账工具 `tools/seed-diff`：对比“代码种子”与“已安装库”，输出差异报告（控制台/JSON），**不生成 SQL**。

### F6 规范文档化（P1）

- 在 `AGENTS.md` 增加“种子数据规范”小节：单一数据源、模块贡献方式、ID 段分配、禁止 SQL 种子。
- 更新 `install-wizard-prd.md` 的数据范围与步骤说明，明确模块种子由模块声明。

---

## 8. 分期实施计划

### P0：功能缺口修复（可独立交付）

1. 调度菜单/按钮类实例化进核心种子（修复 B1）。
2. 删除 `menu_job.sql`、`menu_permission_extras_mysql.sql`（后者内容已在核心种子中）。
3. 安装自检补充调度权限点断言（修复 B5 的核心部分）。
4. 更新 `AGENTS.md`、`permission-matrix.md`、`dotnet10-migration-plan.md` 中对应 SQL 引用（B9 的 P0 部分）。

**交付门禁**：ArchTests / UnitTests / 离线 IntegrationTests 全绿；SQLite 全新安装后调度菜单与权限完整。

### P1：模块化种子重构（本方案主体）

1. 扩展契约（`Order` + `GetSeedData()`，记录类型转 `public`）。
2. 安装步骤改为两阶段编排；授权计算移至收集之后（修复 B2、B3）。
3. 工作流菜单/字典/自助范围迁入 `WorkflowInstallSeedContributor`；删除核心中的工作流常量与剪枝逻辑。
4. 删除 `workflow_dict_mysql.sql`、`workflow_demo_leave_mysql.sql`；同步文档（B4、B9）。
5. 安装报告与自检分模块输出（F2）。

**交付门禁**：SQLite 全流程安装；MySQL 实库安装；模块禁用/启用两种形态；重复安装零重复；ArchTests 无新增豁免。

### P2：升级与治理能力（已实施）

1. 模块种子同步入口（F3）与 `sys_module_seed` 注册表（F4）。
   - `ModuleSeedSynchronizer.SyncAsync` 为唯一写入路径（安装 / 启动 / 手工共用）；
   - 启动自动补种 `ModuleSeedSyncHostedService`，`Seeds:AutoSync` 默认开启，未安装/数据库不可用时仅告警；
   - 管理端 `GET /system/module-seed/list`、`POST /system/module-seed/sync`（权限 `system:moduleSeed:list/sync`），页面 `system/module-seed`；
   - 注册表记录 `module_name/seed_version/applied_at/detail`，`detail` 含声明数量与菜单 ID。
2. 冲突校验强化 + 只读对账工具（F5）。
   - 新增菜单/字典/参数 ID 段归属校验与跨模块权限码告警（`InstallSeedIdRanges`）；
   - `backend/tools/SeedDiff`：只读对比代码种子与目标库，输出控制台/JSON，退出码 0/1/2，不生成 SQL。
3. 模块卸载/裁剪后的菜单治理。
   - 本次未启用的已登记模块，其菜单统一置为停用（`status=1`）并保留数据；`Seeds:DisableOrphanedMenus` 可关闭。
   - 停用动作在 `sys_module_seed.disabled` 打标；模块重新启用后的下一次同步把该模块**声明的**菜单恢复为
     `status=0`（不触碰用户自建菜单），因此“裁剪→重新启用”闭环可逆。
4. 跨方言安装冒烟。
   - `backend/tools/SeedSmoke`：指定 provider + 一次性测试库，建表后连续执行两遍种子并断言第二遍零新增；
   - 已在 SQLite + Workflow 模块实跑通过（2026-11-20 复测：154 菜单、16 字典类型、68 字典数据、5 参数、321 授权，第二遍全 0）；
   - SQL Server / PostgreSQL / Oracle 需在具备实例的环境按同一命令执行（工具已支持三种 provider）。

---

## 9. 验收标准（DoD）

1. **单源**：仓库内不存在种子 SQL；`db/seeds` 删除；代码是唯一来源（由 `backend/tests/RuoYi.ArchTests/SeedDataArchitectureTests.cs` 守护）。
2. **新装完整**：全新库安装后，核心 + 已启用模块的菜单、字典、参数齐全；`admin/test/test1` 可登录；工作流请假示例可发起并审批。
3. **幂等**：种子步骤连续执行两次，行数与内容不变。
4. **授权正确**：角色 1/3 拥有全部菜单授权行；角色 4 仅拥有核心自助范围 ∪ 模块自助范围；`workflow:task:edit` 等关键按钮可用。
5. **模块裁剪**：移除 Workflow 程序集后安装，库中无任何工作流菜单/字典/分类/流程数据。
6. **存量补种**：已安装库加入模块后触发同步，只新增缺失行，用户改过的菜单名称/排序不被覆盖。
7. **方言**：种子步骤不出现方言分支；至少在 SQLite 与 MySQL 完成端到端，其余三种完成种子步骤冒烟。
8. **门禁**：ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests 全绿。

---

## 10. 风险与应对

| 风险 | 影响 | 应对 |
| --- | --- | --- |
| 动到既有主键导致存量库冲突 | 安装失败或数据错乱 | 冻结 Java 对齐 ID；新模块只用新段；安装前做全局冲突校验 |
| 授权范围调整导致演示账号不可用 | 开箱体验退化 | 自助范围由模块显式声明；安装 E2E 覆盖 test1 全流程 |
| 启动自动补种被误认为“篡改数据” | 客户信任风险 | 默认只补缺；提供 `Seeds:AutoSync` 开关；日志与报告可追溯 |
| 模块贡献顺序不稳定 | 父级缺失、授权漏项 | `Order` 显式排序；父级与 ID 校验失败即中止安装 |
| 文档与代码再次漂移 | 运维执行错误 | 文档引用改为代码路径；门禁中加入“禁止新增 `db/seeds/*.sql`”检查（P2） |
| 模块自有表种子与系统表种子不在同一事务 | 部分失败后状态不一致 | contributor 必须幂等；失败重跑即可收敛；报告记录已应用模块 |

---

## 11. 影响面清单

**代码**

- `backend/src/RuoYi.Infrastructure/Install/InstallSeedData.cs`：拆分核心/模块内容，公开核心菜单 ID 常量，补调度菜单。
- `backend/src/RuoYi.Infrastructure/Install/IInstallSeedContributor.cs`：扩展 `Order`、`GetSeedData()`。
- `backend/src/RuoYi.Infrastructure/Install/InstallService.Seeding.cs`：两阶段编排、授权重算、分模块报告与自检。
- `backend/src/RuoYi.Infrastructure/Install/InstallService.cs`：contributor 注入与排序。
- `backend/modules/RuoYi.Modules.Workflow/Install/WorkflowInstallSeedContributor.cs`：迁入菜单/字典/自助范围。
- `backend/modules/RuoYi.Modules.Workflow/WorkflowModule.cs`：注册顺序（如需要）。
- P2 新增：`Infrastructure/Install/ModuleSeedSynchronizer.cs`、`Domain/System/SysModuleSeed.cs` 及映射。

**数据与文档**

- 删除：`db/seeds/menu_job.sql`、`menu_permission_extras_mysql.sql`、`workflow_dict_mysql.sql`、`workflow_demo_leave_mysql.sql`。
- 更新：`AGENTS.md`、`docs/install-wizard-prd.md`、`docs/permission-matrix.md`、`docs/dotnet10-migration-plan.md`、`docs/cutover-runbook.md`、`docs/workflow-frontend-migration-plan.md`、`docs/ga-blockers-remediation-plan.md`。

**测试**

- `tests/RuoYi.UnitTests`：种子合并/授权/冲突校验单测。
- `tests/RuoYi.Modules.Workflow.Tests`：工作流贡献数据完整性。
- `tests/RuoYi.IntegrationTests`：SQLite 全新安装、重复种子、模块禁用/启用、缺补同步。

---

## 12. 实施顺序与回滚

- 顺序：P0 → P1 → P2，每期独立可交付、可回滚。
- 回滚：P0/P1 均为**加法为主**；回滚 = 恢复代码与文档，已插入的种子行可保留（幂等设计下不影响旧版本运行）；同步能力可通过配置关闭。
- 数据安全：禁止任何自动 `DELETE` 种子行，也禁止覆盖种子行的内容字段（名称 / 排序 / 权限码 / 字典值 / 参数值，用户改动必须保留）；唯一允许的自动 `UPDATE` 是模块裁剪治理对 `sys_menu.status` 的启停（`1` 停用、重新启用时回 `0`）。涉及存量内容修正时必须走版本化升级任务并在报告与文档中登记。

---

## 13. 落地核验与修订（2026-11-20）

对 P0/P1/P2 全链路复核后补充的修订（均已落地并通过门禁）：

| 编号 | 发现 | 处理 |
| --- | --- | --- |
| V1 | 核心 `InstallSeedValidator` 硬编码 `Workflow` 段位分支，违反 B2「核心 Install 命名空间不再出现模块分支」 | 段位改由模块 `IInstallSeedContributor.IdRange` 声明（Workflow 在模块内声明 11500~12000 / 2100~2200），核心只保留核心段与默认模块段 |
| V2 | 模块被裁剪后菜单停用，但重新启用模块时只补缺不恢复 `status`，菜单永久不可见（功能缺陷） | 新增 `sys_module_seed.disabled` 标记与 `RestoreModuleMenusAsync`：重新启用后恢复该模块声明的菜单为 `status=0`，不触碰用户自建菜单 |
| V3 | 分模块结果 `applied` 用全局错误数判定：任一模块失败会让所有模块显示“未应用” | 按模块记录自有表种子的执行结果与失败原因，`applied`/`message` 逐模块输出 |
| V4 | `EnsureDictTypes/EnsureConfigs` 用 C# 默认（区分大小写）集合比对，与 MySQL 默认排序规则不一致，跨方言幂等判定可能漂移 | 字典类型名、参数键统一按忽略大小写判定 |
| V5 | 安装自检缺字典数据、关键权限点与“仅本人”角色授权校验；安装报告无 F1 要求的 `seedModules` 明细 | 自检补齐三类断言；`InstallState.SeedModules` 持久化并写入报告 |
| V6 | 核心菜单 ID 常量 `internal`，模块挂载核心目录只能写裸数字（与 §4.3 设计要点冲突） | `InstallSeedCatalog` 暴露 `SystemDirMenuId` / `MonitorDirMenuId` / `ToolDirMenuId` |
| V7 | 种子菜单 `monitor/job/index`（任务调度）没有对应前端页面，菜单指向不存在的组件（B1 只补了权限点，页面不可达） | 新增 `frontend/admin/src/views/monitor/job/` 与 `api/monitor/job`：执行器列表、手动触发、按分组暂停/恢复 |
| V8 | 模块种子管理页依赖未注册的 `a-*` 全局组件（仓库未启用按需导入，仅 `AButton`/`ActionButton` 全局），页面实际渲染为空白；且声明了 `modules` 明细却未渲染 | 重写为 `Page + VxeGrid` + 显式导入 antdv 组件；渲染逐模块结果，告警/错误分级展示 |
| V9 | 前端仍有两处注释引用已删除的 `db/seeds/workflow_demo_leave_mysql.sql`（B9 残留） | 改为引用 `WorkflowInstallSeedContributor` |
| V10 | §10 计划中的「禁止新增 `db/seeds/*.sql`」门禁始终未实现 | 新增 `ArchTests.SeedDataArchitectureTests`：`db/seeds` 不得存在，`db` 下只允许 `db/quartz` 的 DDL |
| V11 | `tools/SeedSmoke` 造的角色键（`dept_scope`/`self_scope`）与真实种子（`test1`/`test2`）不一致，冒烟环境失真 | 对齐真实种子键 |

核验结论：单源、两阶段编排、授权重算、分模块自检、启动补种、注册表、孤儿菜单治理、只读对账工具均已实现；
`db/seeds` 目录已删除，仓库无种子 SQL。测试覆盖见 `tests/RuoYi.UnitTests/Install/`（校验/同步/幂等/停用/恢复）、
`tests/RuoYi.Modules.Workflow.Tests`（模块声明与权限码一致性）、`tests/RuoYi.ArchTests`（交付形态门禁）。
跨方言实库执行仍依赖 `backend/tools/SeedSmoke --provider <mysql|sqlserver|postgresql|oracle|sqlite>` 在对应环境跑。
