# 安装演示数据开关 — 实施方案

> 状态：已实施并完成全链路审计修复（2026-11-28）；§6.2 的 SQLite/本地 Redis 端到端结果为 2026-11-27 历史实测，本轮回归门禁结果见 §6.1
> 关联：`docs/install-wizard-prd.md`、`docs/install-hot-reload-plan.md`、`backend/AGENTS.md`（种子数据规范）
> 前置结论：项目未发布，不需要兼容存量库；默认值按「不勾选」。

## 0. 结论摘要

| 决策 | 内容 |
| --- | --- |
| 是否做 | 做。演示数据改为可选包，安装向导第 4 步勾选，**默认不勾** |
| 补装入口 | 做。管理端「系统工具 → 模块数据」新增「导入演示数据」，与「同步模块数据」同权限 `system:moduleSeed:sync` |
| 数据边界 | 平台元数据（菜单/字典/参数/客户端）与结构骨架（公司根部门、管理部门、超级管理员）**必装**；其余演示内容进演示包 |
| 运行期语义 | 演示数据**只种不修**：`Seeds:AutoSync` 的缺补同步永远不补演示数据，避免用户删了又被复活 |
| 顺带修复 | `LEAVE_APPLY` 单据规则此前缺失（安装完示例请假单新增即 500），随演示包一并落库 |

## 1. 现状盘点

### 1.1 必装（不动）

| 内容 | 依据 |
| --- | --- |
| 菜单/按钮、字典、参数、三端客户端 | 平台元数据，`InstallSeedData.Menus/DictTypes/DictData/Configs/Clients` |
| AI 内置提示词/助手/版本 | 产品资产，启动期 `AiAssetSeedService` 缺补 |
| 公司根部门 `XXX科技`、`深圳总公司`、`研发部门`（`AdminDeptId`） | 所有种子行的 `createDept`、管理员用户与管理员岗位所在部门 |
| 岗位 `ceo` | 管理员默认岗位（`SysUserPost`），用户列表/导出依赖 |
| 超级管理员角色与账号 | 安装第 5 步创建 |

> 关闭演示后仍保留「根公司 + 总公司 + 研发部门 + ceo 岗位 + admin」，这是可运行的最小骨架，不是演示内容。

### 1.2 演示（进演示包）

| 内容 | 数量 / ID | 归属 |
| --- | --- | --- |
| 部门：长沙分公司及下属 2 个部门、市场/测试/财务/运维 | 7 个（`1761000000000000102/0104~0109`） | 核心 |
| 岗位：项目经理/人力资源/普通员工 | 3 个（`1761200000000000002~04`） | 核心 |
| 角色：本部门及以下 / 仅本人 | 2 个（`1761300000000000003/4`） | 核心 |
| 账号：`test` / `test1`（密码 666666） | 2 个（`1761100000000000003/4`） | 核心 |
| 菜单：请假申请（示例）及其 5 个按钮 | 6 项（`1761400000000011638~1643`） | Workflow |
| 字典：请假类型 `leave_type` 及 7 条数据 | 1 类 + 7 条（`2102`、`2140~2146`） | Workflow |
| 示例流程 `demo_leave`（定义/节点/跳转） | 固定 ID，见 `WorkflowInstallSeedContributor.SeedDemoAsync` | Workflow |
| 单据规则 `LEAVE_APPLY`（请假申请单号） | 新增，见 §4.5 | 核心（`DemoDataSeeder`） |

## 2. 目标与非目标

**目标**

1. 安装时不勾选 → 上述演示内容一律不落库，且安装自检不把它们当"缺失"。
2. 安装时勾选 → 与现在体验一致（含可提交的示例请假单）。
3. 装完想补 → 管理端一键导入，幂等，可重复点击（只补缺，不覆盖用户改动）。
4. 用户删除演示数据后，**任何自动同步都不会复活它**。

**非目标**

- 不做"逐项开关"（部门/岗位/账号各一个开关），只做一个总开关，避免配置与测试矩阵爆炸。
- 不做"卸载演示数据"/一键清理。
- 不改平台元数据、不把演示内容塞进 `DeptScopeRoleId` 之外的授权路径。

## 3. 总体设计

### 3.1 给声明式种子加 `Demo` 标记

`MenuSeed` / `DictTypeSeed` / `DictDataSeed` 各加 `bool Demo = false`（追加到参数末尾，现有调用不受影响）。
`DeptSeed` / `PostSeed` 同样加 `Demo`。

标记只影响**是否落库**，不影响校验：`InstallSeedValidator` 仍对完整声明做 ID 段、父子、唯一性校验。

### 3.2 演示包的定义与写入

新增 `DemoDataSeeder`（`MudAdmin.Infrastructure/Install`），负责把演示数据一次性写入：

```text
SeedAsync(IFreeSql fsql, string trigger, CancellationToken ct)
  0) 获取进程内导入闸门；管理端补装由 DemoDataService 开启工作单元事务
  1) 演示组织：部门 → 岗位 → 角色 → 示例单据规则（缺则补）
  2) 演示声明式数据：ModuleSeedSynchronizer.SyncAsync(..., RunDemoData = true)
     → 演示菜单/字典（写入 + 授给「本部门及以下」「仅本人」）
     → 各模块 SeedDemoAsync（示例流程等模块自有表演示数据）
  3) 任一种子错误立即失败：不创建演示账号、不写成功标记；补装事务整体回滚
  4) 演示账号：test / test1（BCrypt，已存在保留原密码）
  5) 打标：sys_config `sys.install.demoData = true`
```

`IInstallSeedContributor` 新增默认实现的 `SeedDemoAsync`，把"模块自有表演示数据"从 `SeedAsync` 中拆出：

```csharp
/// 写入模块自有表的演示数据（示例流程、演示单据规则等）；默认无。
Task<string?> SeedDemoAsync(IFreeSql fsql, CancellationToken ct) => Task.FromResult<string?>(null);
```

Workflow 的实现：`demo_leave` 流程从 `SeedAsync` 移到 `SeedDemoAsync`。
`LEAVE_APPLY` 单据规则由**核心演示包**写入（`SysBillRule` 属核心 Domain，模块只允许引用 SharedKernel/Api.Contracts/Infrastructure.Abstractions，不能引用核心 Domain），编码常量 `InstallSeedCatalog.DemoLeaveBillRuleCode` 供模块测试对齐。

### 3.3 运行期同步永不补演示

`ModuleSeedSyncOptions` 新增 `RunDemoData`（默认 `false`）：

- 安装步骤：`RunDemoData = spec.DemoData`
- 启动自动补种 / 手工「同步模块数据」：恒为 `false`
- 演示导入接口：`RunDemoData = true`

`SyncAsync` 在落库前按开关过滤 `Demo` 行（菜单/字典），并在 `RunDemoData` 时调用各模块 `SeedDemoAsync`。
**不过滤注册表详情**：`sys_module_seed.detail` 仍记录完整声明（含演示菜单 ID），保证模块裁剪治理能覆盖演示菜单。

### 3.4 开关与持久化

| 位置 | 字段 | 说明 |
| --- | --- | --- |
| 请求 | `InstallExecuteBo.DemoData`（bool，默认 false） | 向导勾选 |
| 规格 | `InstallSpec.DemoData` | 安装期内部传递 |
| 状态文件 | `InstallState.DemoData` | `install-state.json`，供完成页/报告回显 |
| 状态文件 | `InstallState.DemoDataSeedStarted` | 当前数据库目标是否已开始执行演示种子；配置指纹重置步骤后仍保留，用于阻断不安全的演示开关回切 |
| 接口返回 | `InstallStatusVo.DemoData` | 安装时快照，供完成页/报告回显；事后补装不会改写该快照，当前是否已补装以 `sys_config` 结果标记为准 |
| 配置 | `sys_config: sys.install.demoData` = true/false | 演示写入结果与安装自检标记；补装成功改为 true，不是“是否允许导入”的权限闸门 |
| 安装报告 | `report.demoData` | 报告与 `install.log` 可见 |

不新增 `appsettings` 配置键，因此 **不需要** 改 `backend/config.manifest.json`。

同一数据库目标一旦开始执行演示种子，就不允许再从“开启演示”切回“关闭演示”：模块自有表演示数据无法由核心自检穷尽识别，安装会明确要求使用新库，避免残留数据被误报为干净安装。尚未开始 Seed 或切换到全新数据库目标时不受此限制。

### 3.5 安装流程时序（Seed 步骤）

```text
SeedBaseDataAsync(spec.DemoData)
  ├─ 部门/岗位/超管角色：只写结构骨架
  ├─ demoData ? DemoDataSeeder.SeedOrganizationAsync（演示部门/岗位/角色/示例规则）
  ├─ ModuleSeedSynchronizer.SyncAsync(RunDemoData: demoData)
  │    ├─ 菜单/字典/参数/客户端 + 角色授权
  │    └─ demoData ? 各模块 SeedDemoAsync（示例流程等）
SeedAdminAsync(spec.Admin, spec.DemoData)
  ├─ 按本次安装请求创建或更新超管 + 角色 + 默认岗位
  ├─ demoData ? test/test1
  └─ 写 sys_config sys.install.demoData = demoData
启动同步（运行期连接可用时，不要求已写安装标记） → Verify → 写安装完成标记
运行期连接不可用时：Verify → 写安装完成标记（保留 RequiresRestart），由重启后的 HostedService 补跑启动同步
```

勾选演示时，Seed 步骤摘要追加一段“演示数据：部门 7、岗位 3、角色 2、账号 2、示例流程 1、单据规则 1”。

### 3.6 安装自检（Verify）按实际派生

- 期望集合 = `BuildBundles(spec.DemoData)`，演示关闭时自动不含演示菜单/字典。
- 「仅本人」角色校验保持条件式（角色不存在则跳过）。
- 结尾文案不再硬编码“角色 1/3/4”，改为按实际存在的演示角色生成（关闭时只提“超级管理员授权完整”）。
- 新增断言：`sys_config sys.install.demoData` 与本次安装选择一致（防止"选了没落"或"没选却落了"）。

### 3.7 管理端导入入口

- 接口：`POST /system/module-seed/demo-data`，权限复用 `system:moduleSeed:sync`，`OperLog` 记为「导入演示数据」。
- 服务：`IDemoDataService.ImportAsync` → 工作单元事务 → `DemoDataSeeder.SeedAsync(fsql, "demo", ct)`；进程内闸门串行化重复导入，任一步失败整体回滚。
- 返回：`DemoDataResultVo`（部门/岗位/角色/账号/菜单/字典/授权/规则 各新增数 + 模块消息 + 是否已存在）。
- 前端：「系统工具 → 模块数据」工具栏新增「导入演示数据」按钮（二次确认），结果沿用现有 `Alert` 展示。

## 4. 文件级改造清单

### 4.1 契约（`MudAdmin.Api.Contracts`）

| 文件 | 变更 |
| --- | --- |
| `Dtos/Install/InstallDtos.cs` | `InstallExecuteBo.DemoData`；`InstallStatusVo` 末尾加 `bool DemoData = false` |
| `Dtos/System/ModuleSeedDtos.cs`（或新增） | `DemoDataResultVo` |

### 4.2 基础设施

| 文件 | 变更 |
| --- | --- |
| `Infrastructure.Abstractions/Install/InstallSeedRecords.cs` | `MenuSeed`/`DictTypeSeed`/`DictDataSeed` 加 `Demo`；`DeptSeed`/`PostSeed` 加 `Demo` |
| `Infrastructure.Abstractions/Install/IInstallSeedContributor.cs` | 加 `SeedDemoAsync` 默认实现 |
| `Infrastructure/Install/InstallSeedData.cs` | 演示部门/岗位打标；`DemoDataKey`/`DemoDataConfigId`/`DemoLeaveBillRuleId` 常量 |
| `Infrastructure/Install/InstallSeedCatalog.cs` | 新增 `DemoLeaveBillRuleCode`（与 Workflow 取号编码对齐） |
| `Infrastructure/Install/ModuleSeedSynchronizer.cs` | `ModuleSeedSyncOptions.RunDemoData`；`BuildBundles(bool includeDemo)`；落库前过滤；调用 `SeedDemoAsync` |
| `Infrastructure/Install/DemoDataSeeder.cs`（新） | 演示包写入（组织/声明式/账号/打标） |
| `Infrastructure/Install/DemoDataService.cs`（新） | `IDemoDataService` 实现（仅 import） |
| `Infrastructure/Install/InstallService.Seeding.cs` | 基础数据按开关过滤；管理员步骤按开关建演示账号；自检与摘要按开关派生 |
| `Infrastructure/Install/InstallService.Probes.cs` | `InstallSpec.DemoData`；`NormalizeSpec` |
| `Infrastructure/Install/InstallService.cs` | 状态映射、报告、Seed 步骤摘要 |
| `Infrastructure/Install/InstallStateStore.cs` | `InstallState.DemoData` |
| `Infrastructure/Install/InstallExtensions.cs` | 注册 `DemoDataSeeder` / `IDemoDataService` |

### 4.3 模块

| 文件 | 变更 |
| --- | --- |
| `Modules.Workflow/Install/WorkflowInstallSeedContributor.cs` | 请假菜单与 5 个按钮标 `Demo`；`leave_type` 字典标 `Demo`；`demo_leave` 移到 `SeedDemoAsync` |

### 4.4 API

| 文件 | 变更 |
| --- | --- |
| `hosts/MudAdmin.Api/Controllers/System/ModuleSeedController.cs` | 新增 `POST demo-data` |

### 4.5 演示数据 ID 段

演示专属行（非菜单/字典）统一使用

```
1761900000000000000 ~ 1761900000000000099   // 演示数据专用段（单据规则等）
```

首个使用者：`LEAVE_APPLY` 规则 `RuleId = 1761900000000000001`。
该段写入 `backend/AGENTS.md` 种子规范，禁止其它用途。

规则内容（与 `TestLeaveCodes.LeaveApplyRuleCode` 对应）：

| 字段 | 值 |
| --- | --- |
| RuleCode | `LEAVE_APPLY` |
| RuleName | 请假申请单号 |
| Category | `form`（字典 `bill_rule_category`） |
| Segments | `literal("QJ")` + `date("yyyyMMdd")` + `serial(width 4, start 1, step 1, reset daily)` |
| UniqueFlag | `Y` |
| Status | `0` |
| 计数器 `sys_bill_rule_sequence` | 同批写入（`current_value = start - step`）；**只有规则没有计数器时取号会报「计数器缺失」**，两者必须一起初始化 |

### 4.6 前端（`frontend/admin`）

| 文件 | 变更 |
| --- | --- |
| `src/views/_core/install/index.vue` | 第 4 步「确认并执行安装」加复选框「同时写入演示数据（试用/演示环境推荐）」默认 false；提交体加 `demoData`；完成页提示是否已写入 |
| `src/api/install/index.ts` | `ExecuteParams` 加 `demoData`；`InstallStatus` 加 `demoData` |
| `src/views/system/module-seed/index.vue` | 工具栏加「导入演示数据」按钮 + 结果展示 |
| `src/api/system/module-seed/index.ts` / `model.d.ts` | 新增 `demoDataImport()` 与 `DemoDataResult` |

### 4.7 文档

| 文件 | 变更 |
| --- | --- |
| `docs/install-wizard-prd.md` | FR-06 增加演示数据选项与默认值；FR-10 报告字段 |
| `backend/AGENTS.md` | 种子规范补「演示数据只经开关进入、不进缺则补管道」与演示 ID 段 |
| 根 `AGENTS.md` | 种子规范小节同步一句 |

## 5. 契约与门禁影响

| 门禁 | 影响 |
| --- | --- |
| `ContractTests`（OpenAPI 基线） | `InstallExecuteBo` / `InstallStatusVo` 结构变化属"新增属性"，门禁允许；`openapi.baseline.json` 未重生（该基线本身已落后于主干，重生会把无关漂移带进来） |
| `ContractTests.PermissionCatalogTests` | 动作清单多了 `ModuleSeedController.ImportDemoData` → `permissions.baseline.json` 必须重生（已重生，仅 +3 行） |
| `SeedPermissionCoverageTests` | 演示按钮权限码仍保留在声明中（只是标记 Demo），不会变成孤儿；无需改 |
| `WorkflowInstallSeedContributorTests` | 菜单/字典总数不变（本次只加标记），`SelfServiceMenuIds` 仍包含演示菜单 → 断言不变 |
| `ArchTests` | 演示包不引入跨层依赖，无需改 |

## 6. 测试与验证

### 6.1 自动化（已跑，全绿）

| 层级 | 用例 | 断言 |
| --- | --- | --- |
| 单测 | `ModuleSeedSynchronizerTests.关闭演示时不写入演示行且不调用模块演示种子` | 演示菜单/字典不落库、平台菜单正常、`SeedDemoAsync` 未被调用、注册表详情仍记录完整声明 |
| 单测 | `ModuleSeedSynchronizerTests.开启演示时写入演示行并授权且调用模块演示种子` | `RunDemoData:true` 写入演示行，「仅本人」角色拿到演示菜单，模块消息含示例流程 |
| 单测 | `DemoDataSeederTests.导入演示组织与账号应幂等且写入标记` | 首次 7/3/2/1 + 2 账号；二次全 0；标记 `true` |
| 单测 | `DemoDataSeederTests.完整导入应同时写入核心菜单与演示账号并幂等` | 完整导入同时落核心菜单与演示账号；重复导入不新增账号 |
| 单测 | `DemoDataSeederTests.并发导入应串行执行且只有首次真正写入账号` | 进程内闸门避免并发重复写入 |
| 单测 | `DemoDataSeederTests.模块种子失败时不得创建演示账号或写入成功标记` | 任一种子错误立即终止，不留下成功假象 |
| 单测 | `DemoDataSeederTests.补装服务在种子失败时应回滚且不得提交` | 补装工作单元失败时回滚且不提交 |
| 单测 | `DemoDataSeederTests.补装服务真实事务应回滚已写入的模块数据` | 使用真实 `UnitOfWorkManager` / `FreeSqlUnitOfWork` 与 SQLite，模块写入探针后抛错，回滚后探针不存在 |
| 单测 | `DemoDataSeederTests.只补建缺失计数器时也应计入导入统计` | 规则与计数器成对修复只计一条规则 |
| 单测 | `DemoDataSeederTests.关闭演示时应写入false标记` | 标记 `false`，且不写任何演示组织数据 |
| 单测 | `DemoDataSeederTests.示例请假单据规则应存在且可渲染单号` | 规则可渲染 `QJ202612010001`；计数器已初始化（`current_value = start - step`） |
| 模块测 | `WorkflowInstallSeedContributorTests.示例请假数据应标记为演示数据` | 请假菜单 6 项 + `leave_type` 字典全部 `Demo=true`，平台菜单/字典不受影响 |
| 契约 | `permissions.baseline.json` 重生 | 仅新增 `ModuleSeedController.ImportDemoData` 一条 |
| 前端 | `vue-tsc` / `eslint` / `prettier` / `stylelint`（改动文件） | 全部通过 |

2026-11-28 全量回归：后端 ArchTests / ContractTests / UnitTests / Demo / Workflow / AiKnowledge / 离线 IntegrationTests 均通过；前端 `typecheck`、`lint` 与 `test:unit` 均通过，数量与本轮实现同步详见 `docs/install-hot-reload-plan.md` §6.1。

### 6.2 手工矩阵（2026-11-27 历史实测：SQLite + 本地 Redis，真实进程不重启）

**A. 不勾选演示数据安装**

- 基础数据：部门 3、岗位 1、菜单 232、字典 21 类/82 条；自检写「未写入演示数据」「超级管理员授权完整（未写入演示角色）」；`demoData=false`、`requiresRestart=false`；用户数 1（无 test/test1）。
- 随后调 `POST /system/module-seed/demo-data`：部门 7、岗位 3、角色 2、示例规则 1、账号 2、菜单 6、字典类型 1、字典数据 7、授权 259；消息「请假示例流程已创建」。
- 再次导入：全部 0 新增，消息「请假示例流程已存在」。
- 业务端登录后 `POST /workflow/leave` → `200 QJ202611270001`（证明规则 + 计数器 + 示例流程形成闭环）。

**B. 勾选演示数据安装**

- 基础数据：部门 3 + 演示 7、岗位 1 + 演示 3、菜单 238、字典 22 类/89 条、授权 491；消息含「演示数据：部门 7 个、岗位 3 个、角色 2 个、示例单据规则 1 条；请假示例流程已创建」。
- 自检：「角色 1/3/4 授权完整、已写入演示数据」；`demoData=true`、`requiresRestart=false`。
- 不额外导入，直接业务端 `POST /workflow/leave` → `200 QJ202611270001`。

**C. 未复现风险项**：删除演示数据后重启不复活——由"运行期 `RunDemoData` 恒为 false"的代码路径保证，单测已覆盖（`关闭演示时不写入演示行`），未做破坏性手工验证。

### 6.3 审计复验（2026-11-28：隔离 SQLite + 本地 Redis）

- 第二套隔离安装未勾选演示数据：`report-2.json` 为 `status=installed`、`requiresRestart=false`、安装快照 `demoData=false`；`/health/ready` 的数据库与 Redis 均为 `Healthy`，管理员登录后进入分析页。
- 首次补装：部门 7、岗位 3、角色 2、演示账号 2、示例单据规则 1、菜单 6、字典类型 1、字典数据 7、授权 274；Workflow 提示「请假示例流程已创建」。
- 重复补装：`alreadyInstalled=true`，所有新增计数均为 0，Workflow 提示「请假示例流程已存在」。
- 补装后直接查询 SQLite，`sys_config:sys.install.demoData=true`。`/install/status.demoData` 仍为安装时的 `false`，这是第 3.4 节定义的状态快照，不是补装失败。
- 模块登记表展示完整种子声明（含演示声明）：Core 155 菜单/13 字典类型/42 字典数据，Workflow 98/9/47；与安装时实际落库数不同符合第 3.3 节约定。
- 管理端 `/ai/ai-knowledge` 实际加载知识库列表，未再出现「未找到对应组件」。
- 修复补装确认框等待 Vxe `commitProxy('query')` Promise 的问题：接口成功提示出现后确认操作即结束，登记表刷新不再阻塞弹窗关闭。内置浏览器标签页处于隐藏状态（`visibilityState=hidden`），CSS 离场动画时间不推进，连「取消」也停留在 `leave-active`；业务请求、成功提示、幂等结果和控制台均已验证，未把该环境限制误判为补装逻辑缺陷。

## 7. 风险与取舍

1. **演示菜单不进运行期注册表详情？** 保留完整声明，确保模块裁剪治理能停用演示菜单；仅落库时过滤。
2. **演示数据删了又点导入会回来**：这是显式操作，符合预期；自动同步不会。
3. **关闭演示后公司名仍是「XXX科技」**：属骨架命名，本期不改（另需"安装时填公司名"需求）。
4. **`sys.install.demoData` 是结果标记**，用于查询当前是否已补装与安装自检一致性核对，不作为“是否允许导入”的闸门；完成页/报告回显取安装状态快照。导入接口始终幂等可执行；用户删除演示行后自动同步不会复活，显式补装仍可恢复。
5. **单据规则必须"规则 + 计数器"成对初始化**：只插规则会在首次取号时报「计数器缺失」（本次实测踩到并修掉）。
