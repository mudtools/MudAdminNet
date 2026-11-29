# 工作流发起中心与发起权限方案

- 版本：**v1.0（2026-11-28）**
- 定位：把「发起流程」从一个硬编码业务页面，改造成「当前用户可发起流程」的统一入口，并补齐"谁能发起哪些流程"的配置能力。
- 前置约束：**项目尚未发布，不保留兼容层、不做双写与灰度**；表结构由 FreeSql CodeFirst 直接重建，旧菜单/旧路由一次改到位。
- 事实基线：后端已具备 `GET /workflow/form/startable`、`GET /workflow/form/startable/{definitionId}`、`POST /workflow/form/start`；管理端已有完整发起中心（`frontend/admin/src/views/workflow/start/index.vue`）；业务端「发起流程」被硬映射到请假表单页。

---

## 0. 结论摘要

| 决策 | 内容 |
|---|---|
| 需求定性 | 合理，且属于**实现债**：能力已在管理端存在，业务端是占位实现 |
| 发起范围 | 新增 `flow_start_scope` 关联表，按 **全员 / 角色 / 部门（含子部门）/ 用户 / 流程分类** 授权；未配置时按全局策略兜底（默认仅超管） |
| 业务表单流程 | `startable` 同时返回「内置表单」与「业务表单」两类，VO 增加 `formType`/`formPath`；前端按类型分流：内置→原地渲染，业务→跳业务页并携带 `definitionId` |
| 菜单收敛 | 左侧只保留「发起流程 / 我发起的 / 我的待办 / 我的已办 / 我的抄送」；高频业务下沉到工作台卡片，不再按流程铺菜单 |
| 渲染器 | 管理端 `form-render.vue` + `form-runtime.ts` 下沉到 `@mud/workflow`，管理端改薄壳，业务端复用 |
| 权限点 | 发起类端点统一 `workflow:task:start`（从 `workflow:task:edit` 拆出）；新增 `workflow:definition:scope` 配置发起范围 |
| 硬门禁 | 业务端 clientId 白名单必须放行 `/workflow/form/startable`、`/workflow/form/startable/*`、`/workflow/form/start`，否则接口 403 |

---

## 1. 问题与目标

### 1.1 现状问题

| 编号 | 问题 | 证据 |
|---|---|---|
| P1 | 业务端「发起流程」= 请假表单，用户点「发起」看到的是"请假申请" | 菜单 1678 component `workflow/start/index`；`frontend/home/src/router/access.ts:27-30` 指向 `LeaveStartView`；该组件字段硬编码 |
| P2 | 发起列表只含内置表单流程，业务表单流程（如请假）不进列表 | `ReadModels/FlowFormQueryHandlers.cs:187` 只收 `FormType == TypeInternal` |
| P3 | 发起无范围控制，所有持有 `workflow:task:edit` 的人看到同一份列表 | `ReadModels/FlowFormQueryHandlers.cs:146-241` 无角色/部门过滤 |
| P4 | 业务端调不到发起能力 | `InstallSeedData.cs:492-501` 白名单只有 `/workflow/form/upload` |
| P5 | 每新增一个业务表单流程就要新增菜单/重新授权，APP 菜单栏会被流程占满 | `WorkflowInstallSeedContributor.cs:78`（请假示例）即为该模式的产物 |

### 1.2 目标

1. 业务端「发起流程」= 统一发起中心：列出「我有权发起」的流程（内置表单 + 业务表单），选中后按类型分流。
2. 流程发起范围可按 分类 / 角色 / 部门（含子部门）/ 用户 配置，支持"先按分类批量放开、再按定义微调"。
3. 菜单只承载"任务域"，不承载"业务单据"；高频流程以工作台卡片直达。
4. 管理端与业务端共用同一套发起中心与表单渲染器，避免两套行为。

### 1.3 非目标

- 不改审批链路、设计器、字段权限运行时。
- 不做流程"收藏/使用记录"的云端同步（沿用本地存储，与管理端一致）。
- 不做流程门户、跨租户共享、流程市场。
- 不在本期实现 APP 端在线表单渲染（见 §5.6 取舍）。

---

## 2. 产品方案

### 2.1 信息架构（菜单收敛）

左侧菜单（Biz 域「我的任务」）：

| 菜单 | 说明 | 变化 |
|---|---|---|
| 发起流程 | 统一发起中心 | 保留，替换内容 |
| 我发起的 | 实例列表 | 不变 |
| 我的待办 | 待办列表 | 不变 |
| 我的已办 | 已办列表 | 不变 |
| 我的抄送 | 抄送列表 | 不变 |
| 请假申请（示例） | Demo 数据 | 保持 Demo，生产不写入 |

规则：

- **不再为每个可发起流程新增菜单**。新增流程只做「发布定义 + 绑定表单 + 配置发起范围」。
- 需要独立入口的业务系统（如财务报销门户），以**工作台应用卡片**或消息深链进入，不占左侧菜单。
- 工作台新增「常用流程」区：取本地最近使用（最多 6 个），无记录时按分类取前 6。点击内置表单流程 → 发起中心并预选；点击业务表单流程 → 业务页面。

### 2.2 发起中心交互

| 区域 | 内容 |
|---|---|
| 左侧 | 搜索（流程名/编码/表单名）；分组：搜索结果 / 常用（本地频次 Top3）/ 最近（本地时间 Top3，排除常用）/ 各分类 |
| 右侧·未选中 | 流程卡片列表：流程名、分类、表单名、版本、类型标识（在线表单/业务页面） |
| 右侧·已选中（内置表单） | 业务标题（必填，≤1000）+ 通用表单渲染 + 发起；草稿本地保存 |
| 右侧·已选中（业务表单） | 流程说明 + 「前往业务页面填写」按钮（携带 `definitionId`、`flowCode`） |
| 空态 | 「暂无可发起的流程」，附「联系管理员配置流程与发起范围」；超管显示「去配置发起范围」 |
| 异常 | 定义在列表打开后被下线/挂起：提交时报错并回到列表刷新 |

排序：服务端按分类 + 定义更新时间返回，前端分组后按 `flowName` 本地排序；常用/最近完全由本地存储决定（key 沿用管理端 `workflow:start:usage` / `workflow:start:last`，业务端独立 namespace）。

### 2.3 业务表单流程如何进列表（核心）

系统里存在两种发起模式，必须同时覆盖：

| 模式 | 判定 | 表单来源 | 发起调用 |
|---|---|---|---|
| 内置在线表单 | 申请节点绑定 `WorkflowFormBindingKind.Online`，且 `flow_form.form_type=0` | `flow_form_version.form_content`（rule JSON） | `POST /workflow/form/start` |
| 业务表单 | 申请节点绑定 `WorkflowFormBindingKind.Business`，`flow_form.form_type=1` + `form_path` | 业务页面（Vue 路由） | `POST /workflow/task/startWorkFlow`（贡献 `businessId`） |

产品规则：

1. `startable` 两类都返回，VO 带 `formType`（0 内置 / 1 业务）与 `formPath`（仅业务表单）。
2. 内置表单：前端调 `startable/{definitionId}` 取发布版 schema，原地渲染。
3. 业务表单：前端不取 schema，跳 `formPath`，并带 `definitionId` 与 `flowCode`；业务页自行完成校验、落业务表、再发起。
4. 如果业务表单流程希望"在发起中心直接填"，正确做法是把它重做成内置在线表单，而不是在发起中心内嵌业务页面。
5. 业务表单页必须支持 `definitionId` 入参（指定版本），未传时回落到页面默认流程编码——保证多版本/多定义共存时不发错流程。

选择标准（给实施与产品评审用）：

- 用内置表单：字段以录入/审批为主，无复杂联动计算，不需要独立业务表与后续业务动作。
- 用业务表单：需要业务表落库、编号生成、跨模块联动、金额/额度校验、二次提交（如请假销假）。

### 2.4 空态、异常与移动端

- 无可发起流程不等于无权限页面：显示空态而非 403，避免用户以为系统故障。
- 定义失效：列表项可点击但提交时明确提示"该流程已下线，请联系管理员"。
- 移动端（APP）：列表复用同一接口；**业务表单流程可跳转（若该业务页有移动端路由），内置在线表单提示"请在电脑端发起"**。原因：`@form-create/antdv-next` 是桌面组件，APP 使用 Vant，强行引入会破坏移动端边界与包体。

---

## 3. 发起权限模型

### 3.1 主体与范围

支持五种授权主体，采用"**并集**"判定：任一规则命中即可发起。

| `scope_type` | 含义 | `scope_id` | `definition_id` |
|---|---|---|---|
| 1 | 全员 | 0 | 具体定义 |
| 2 | 角色 | 角色 ID | 具体定义 |
| 3 | 部门（含子部门） | 部门 ID | 具体定义 |
| 4 | 用户 | 用户 ID | 具体定义 |
| 5 | 流程分类（含子分类） | `flow_category.category_id` | **0**（分类级） |

- 分类级规则作用于该分类**及其子分类**下的全部定义（`flow_category.ancestors` 前缀匹配）。
- 定义级显式规则与分类级规则**取并集**：管理员可先按分类批量放开，再给个别定义追加人。
- 不支持"排除某角色"（YAGNI；需要隔离时改为白名单收敛）。

### 3.2 数据模型

新增关联表 `flow_start_scope`（与 `sys_role_menu` 同构，**物理删除**，便于复合唯一索引）：

| 列 | 类型 | 说明 |
|---|---|---|
| `id` | bigint | 主键（雪花） |
| `definition_id` | bigint | 流程定义 ID；分类级规则为 0 |
| `scope_type` | int | 1 全员 / 2 角色 / 3 部门 / 4 用户 / 5 分类 |
| `scope_id` | bigint | 主体 ID；全员为 0 |
| `create_by` / `create_time` / `create_dept` | — | 审计字段 |

索引：

- `uk_flow_start_scope (definition_id, scope_type, scope_id)` 唯一
- `idx_flow_start_scope_subject (scope_type, scope_id)`

领域对象：`backend/modules/MudAdmin.Modules.Workflow/Domain/FlowStartScope.cs`（`IEntity` 而非逻辑删除实体），常量 `FlowStartScopeTypes`。

映射登记：`Persistence/WorkflowEntityMappings.cs` 的 `Configure` 内新增 `EntityMappings.Map<FlowStartScope>(...)`；唯一索引在 `Infrastructure/Install/UniqueIndexInstaller` 登记（与 `flow_form.form_code` 同法）。

### 3.3 匹配算法（读侧）

输入：`LoginUser`（UserId / DeptId / Roles / IsAdmin）、配置 `Workflow:StartScope:UnconfiguredPolicy`。

```
1. IsAdmin → 全部已发布且激活的定义可见，结束。
2. 组装本人主体集合：
   - (1, 0) 全员
   - (2, roleId) for Roles
   - (3, deptId) + (3, ancestorDeptId) for 本人部门及其全部祖先
   - (4, userId)
3. 一次查出命中的 scope 行，拆成：
   - directDefinitionIds（definition_id > 0）
   - categoryIds（scope_type = 5）
4. 分类展开：取这些分类及其子分类下的定义 ID 集合。
5. visibleDefinitions = directDefinitionIds ∪ 分类展开集合
6. 对"既无定义级规则、也无分类级规则"的定义：
   - policy = AdminOnly → 不可见
   - policy = Everyone  → 可见
7. 再与"已发布 + 激活"取交集，返回列表。
```

实现约束：

- 部门与祖先：复用 `IDataScopeService.GetDeptAndChildAsync`（`backend/framework/MudAdmin.Persistence.FreeSql/Persistence/DataPermission/DataScopeService.cs:30-53`，已带 HybridCache 10 分钟 + 版本键）。因需"本人的祖先部门"而非"子部门"，读侧另加 `GetAncestorDeptIds`，同样走缓存与版本键。
- 结果集缓存：`workflow:startscope:{userId}:{deptId}`，TTL 5 分钟，写配置时按 `workflow:startscope:ver` 版本键失效。
- 数据量假设：定义规模为百级，允许内存过滤；不做 SQL 级联查询，避免 `Category` 为字符串 id 造成的隐式转换。

### 3.4 默认策略与超管

新增配置 `Workflow:StartScope:UnconfiguredPolicy`：

| 值 | 语义 | 适用 |
|---|---|---|
| `AdminOnly`（默认） | 未配置范围的定义仅超管可见 | 安全默认，强制管理员显式授权 |
| `Everyone` | 未配置范围的定义对所有持有 `workflow:task:start` 的人可见 | 小团队/内部系统，减少配置成本 |

- 超管（`ICurrentUser.IsAdmin`）恒可见、恒可发起，不受规则限制。
- 安装种子：示例流程（Demo）写入「全员」规则，保证演示时列表非空。

### 3.5 配置界面

两个入口，复用同一接口：

1. **流程定义列表行操作 → 发起范围**（单定义）：抽屉内三个页签（角色 / 部门 / 成员）+ 「全员」开关。
2. **流程分类树行操作 → 发起范围**（分类级，批量）：同样的抽屉，但写入 `definition_id=0`、`scope_type=5`。

交互约束：

- 保存为全量替换（先删后插，事务内），不做增量 PATCH。
- 抽屉内展示"当前生效范围"的合并结果（直接规则 + 分类继承），只读提示"继承自 XX 分类"。
- 未配置时明确提示当前走 `UnconfiguredPolicy` 的效果（仅超管可见 / 全员可见）。

---

## 4. 后端改造

### 4.1 领域与持久化

| 文件 | 改动 |
|---|---|
| `Domain/FlowStartScope.cs` | 新增实体 + `FlowStartScopeTypes` 常量 |
| `Domain/FlowCategory.cs` | 复用现有 `Ancestors` 做分类子树判定，不改结构 |
| `Persistence/WorkflowEntityMappings.cs` | 新增 `flow_start_scope` 映射与两个索引 |
| `Infrastructure/Install/UniqueIndexInstaller` | 登记唯一索引 `uk_flow_start_scope` |

`FlowDefinition` **不加**范围字段：范围是独立授权数据，与会随时间变化的审计属性分开，避免定义表膨胀与并发写。

### 4.2 读侧重构（startable）

文件：`backend/modules/MudAdmin.Modules.Workflow/ReadModels/FlowFormQueryHandlers.cs`

`GetStartableFormDefinitionsQueryHandler` 调整：

1. 候选集：`IsPublish == Published && ActivityStatus == Active && DelFlag != "1"`（保持）。
2. 表单解析：`WorkflowFormBinding.ResolveForStart(applyNode)` 后分两支：
   - Online 且表单 `IsPublish == Published && FormType == TypeInternal` → `formType=0`；
   - Business 且 route 非空 → `formType=1`，`formPath = route`；同时带出表单库中 `form_type=1` 的名称/分类（若有）。
3. 范围过滤：取 §3.3 的 `visibleDefinitionIds` 与候选集取交集。
4. 返回排序：`categoryName` → `flowName`（服务端不再引入新排序字段）。

`StartableDefinitionVo`（`Dtos/FlowFormDtos.cs:188-219`）新增：

```csharp
public int FormType { get; set; }        // 0 内置在线表单；1 业务表单
public string? FormPath { get; set; }    // formType=1 时的业务路由，如 /workflow/leave
```

`GET /workflow/form/startable/{definitionId}` 行为不变：业务表单仍返回"该流程绑定业务表单"的错误提示（前端按 `formType` 不会再调它）。

新增查询：`GetFlowStartScopeQuery(definitionId)` → 返回直接规则列表 + 继承的分类规则（只读，供配置抽屉回显）。

### 4.3 命令侧

文件：`Application/FlowStartScopeCommands.cs`（新增）

| 命令 | 语义 |
|---|---|
| `SaveFlowStartScopeCommand(definitionId, scopes[])` | 全量替换某定义的直接规则；事务内删旧插新；写后失效 `workflow:startscope:ver` |
| `SaveFlowCategoryStartScopeCommand(categoryId, scopes[])` | 全量替换某分类的规则 |

校验：

- `definition_id > 0` 时必须是存在且未删除的定义；
- `scope_type` ∈ {1..4} 时 `scope_id` 必须存在（角色/部门/用户存在且启用）；
- `scope_type = 5` 时 `definition_id` 必须为 0；
- 同一请求内 `(scope_type, scope_id)` 去重。

### 4.4 控制器与 DTO

| 端点 | 权限 | 说明 |
|---|---|---|
| `GET /workflow/form/startable` | `workflow:task:start` | 发起列表（权限变更） |
| `GET /workflow/form/startable/{definitionId}` | `workflow:task:start` | 内置表单 schema |
| `POST /workflow/form/start` | `workflow:task:start` | 在线表单发起 |
| `POST /workflow/task/startWorkFlow` | `workflow:task:start` | 业务表单发起 |
| `GET /workflow/definition/{definitionId}/start-scope` | `workflow:definition:scope` | 读范围 |
| `PUT /workflow/definition/{definitionId}/start-scope` | `workflow:definition:scope` | 存范围 |
| `GET /workflow/category/{categoryId}/start-scope` | `workflow:definition:scope` | 读分类范围 |
| `PUT /workflow/category/{categoryId}/start-scope` | `workflow:definition:scope` | 存分类范围 |

门禁要求（上一轮已落地的约束）：

- 所有查询端点必须动作级 `[OperLog(..., BusinessType.Query, Action = "...")]`；
- 授权类写端点使用 `BusinessType.Grant`；
- 每个权限码都必须在种子按钮中存在，否则 `SeedPermissionCoverageTests` 失败。

DTO：

```csharp
public sealed class FlowStartScopeBo
{
    public bool AllUsers { get; set; }              // 等价于 scope_type=1（互斥于其余集合）
    public IReadOnlyList<long> RoleIds { get; set; } = [];
    public IReadOnlyList<long> DeptIds { get; set; } = [];
    public IReadOnlyList<long> UserIds { get; set; } = [];
}

public sealed record FlowStartScopeVo(
    long DefinitionId, long CategoryId, bool AllUsers,
    IReadOnlyList<long> RoleIds, IReadOnlyList<long> DeptIds, IReadOnlyList<long> UserIds,
    IReadOnlyList<InheritedScopeVo> Inherited);
```

### 4.5 权限点与种子

文件：`Install/WorkflowInstallSeedContributor.cs`

| 改动 | 说明 |
|---|---|
| 菜单 1678「发起流程」`perms` | `workflow:task:edit` → `workflow:task:start` |
| 新增按钮 `workflow:definition:scope` | 挂在「流程定义」菜单下（`WorkflowProcessDirId=11701` 子树），ID 取段内未占用的 `11688` |
| `SelfServiceMenuIds` | 同步加入新按钮所在菜单（若需自助角色可用发起能力） |
| Demo 定义 | 为 `demo_leave` 写入「全员」范围规则 |

权限基线：

- `backend/tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json` 需更新；
- `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` 因新增端点与新字段更新（人工审查 diff）；
- `backend/tests/MudAdmin.Modules.Workflow.Tests/SeedPermissionCoverageTests.cs` 会校验新权限码有对应按钮。

### 4.6 客户端白名单

文件：`backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs:492-501`（`WorkflowTaskAccessPath`，biz/app 共用）

追加：

```
/workflow/form/startable
/workflow/form/startable/*
/workflow/form/start
```

同时按需追加 `/workflow/form/category/tree`（若发起中心要展示表单分类树；当前分类名已随列表返回，可暂不加）。

同步修改 `backend/tests/MudAdmin.IntegrationTests/ClientIdCheckMiddlewareTests.cs` 的共享路径断言。

### 4.7 配置键

新增 `Workflow:StartScope:UnconfiguredPolicy`：

- 默认值写入 `backend/appsettings.Shared.json`；
- 登记 `backend/config.manifest.json` 的 `Workflow` 节（`ArchTests.ConfigManifestArchitectureTests` 双向校验）；
- 启动自检 `ConfigConsistencyValidator` 校验取值 ∈ {`AdminOnly`, `Everyone`}，非法值按 Error 拒绝启动。

---

## 5. 前端改造

### 5.1 渲染器下沉（前置）

把管理端现有实现迁到 `frontend/packages/workflow`：

| 源 | 目标 |
|---|---|
| `admin/src/views/workflow/start/index.vue` | `packages/workflow/src/views/start/FlowStartCenter.vue` |
| `admin/src/views/workflow/components/form-render.vue` | `packages/workflow/src/views/start/FormRender.vue` |
| `admin/src/views/workflow/components/form-runtime.ts` | `packages/workflow/src/views/start/form-runtime.ts` |
| `admin/src/views/workflow/components/rule-schema.ts`（字段白名单） | 同上目录 |

约束：

- `@form-create/antdv-next` 作为**动态 import**，不进入首屏包；依赖写入 `frontend/pnpm-workspace.yaml` 的 `catalog:`，`packages/workflow/package.json` 引用 `catalog:`。
- 共享包禁止 `import.meta.env` 与 `@/` 别名（AGENTS.md 边界规则），配置经 props/context 注入。
- `packages/workflow` 只被 home 与 admin 使用；**APP 与 mobile-ui 不得依赖** `@mud/workflow/views`。

管理端保持 URL 与行为不变：`admin/src/views/workflow/start/index.vue` 改为薄壳，挂 `FlowStartCenter`，并保留既有的 API 注入与本地存储 key。

### 5.2 管理端新增「发起范围」配置

- 流程定义列表（`admin/src/views/workflow/definition/`）行操作新增「发起范围」，打开抽屉。
- 抽屉组件：`admin/src/views/workflow/definition/start-scope-drawer.vue`，三页签（角色树/部门树/成员选择）+ 全员开关；保存调 `PUT /workflow/definition/{id}/start-scope`。
- 分类树（表单库/流程分类页）行操作同理，写分类级规则。

### 5.3 业务端发起中心

| 改动 | 文件 |
|---|---|
| 新增页面薄壳 | `frontend/home/src/views/workflow/start/index.vue` |
| 路由映射改指向共享组件 | `frontend/home/src/router/access.ts`：`sharedPages['workflow/start/index.vue'] = FlowStartCenter` |
| 支持 `?definitionId=` 预选 | 页面读 query，列表加载后按 id 选中 |
| 业务表单分流 | 列表项 `formType === 1` 时右侧显示「前往业务页面填写」，点击 `router.push({ path: formPath, query: { definitionId, flowCode, from: 'start-center' } })` |

跳转安全（复用现有实现，勿重写）：

- `normalizeBusinessFormPath`（`frontend/home/src/views/workflow/task/business-form.ts:15-21`）拒绝 `\`、控制字符、`//`；
- `router.resolve` 后必须命中真实路由且不是 `FallbackNotFound`；
- 目标路由 `meta.domain` 必须是 `biz`（参照 `frontend/home/src/views/messages/deep-link.ts:44-56`）。

### 5.4 业务表单页接收 `definitionId`

以请假为例：

- `frontend/packages/workflow/src/views/leave/LeaveStartView.vue` 增加可选 prop `definitionId?: number`；
- `frontend/packages/workflow/src/core/leave.ts:38-48` 的 `buildLeaveStartRequest` 改为：`definitionId` 优先，未传时回落 `flowCode: LEAVE_FLOW_CODE`；
- 业务端请假页（`home/src/views/workflow/leave/index.vue`）从 query 读取 `definitionId` 并透传。

服务端兜底：`POST /workflow/task/startWorkFlow` 已校验"定义存在 + 已发布 + 激活 + businessId 必填 + 同 businessId 无并行实例"，无需新增校验；`definitionId` 非法时按现有错误返回。

### 5.5 工作台「常用流程」

- 位置：`frontend/home/src/views/dashboard/index.vue`，在「我的应用」上方新增一块 Card。
- 数据：调用 `startable` 取列表，与本地 `workflow:start:usage` 取交集排序，最多 6 个；无本地记录时取列表前 6。
- 点击：`formType=0` → `/task/start?definitionId=x`；`formType=1` → `formPath?definitionId=x&flowCode=y`。
- 加载失败时整块隐藏，不阻塞工作台其它内容。

### 5.6 APP 端

- `frontend/app` 复用 `GET /workflow/form/startable`，用 `mobile-ui` 卡片渲染。
- 内置表单流程：卡片置灰并提示「请在电脑端发起」。
- 业务表单流程：仅当 `formPath` 在 APP 路由表内可跳转，否则提示「请前往电脑端」。
- 理由：在线表单渲染依赖 `@form-create/antdv-next`（桌面组件），引入会违反 APP 不依赖 PC UI 包的边界规则。

---

## 6. 契约要点

### 6.1 `GET /workflow/form/startable` 响应（新增字段）

```json
[
  {
    "definitionId": 900001,
    "flowCode": "demo_leave",
    "flowName": "请假流程",
    "category": "100",
    "version": "1",
    "formId": 12,
    "formName": "请假申请单",
    "formType": 1,
    "formPath": "/workflow/leave",
    "formCategoryName": "人事类",
    "fieldPermissions": null
  }
]
```

### 6.2 业务表单跳转参数

| 参数 | 必填 | 说明 |
|---|---|---|
| `definitionId` | 是 | 指定流程定义（含版本），业务页据此发起 |
| `flowCode` | 否 | 可读性/兜底 |
| `from` | 否 | 固定 `start-center`，用于埋点与返回 |

### 6.3 范围配置响应

`GET /workflow/definition/{definitionId}/start-scope` 返回直接规则与继承规则两部分；前端抽屉只编辑直接规则，继承部分只读展示。

---

## 7. 测试与门禁

| 层 | 用例 |
|---|---|
| UnitTests（Workflow 模块） | 范围匹配：全员 / 角色命中 / 角色未命中 / 部门含子部门 / 祖先部门 / 用户 / 分类含子分类 / 定义级与分类级并集 / 未配置 + AdminOnly / 未配置 + Everyone / 超管恒可见 |
| UnitTests | 保存范围：全量替换、去重、跨域主体校验（分类级必须 `definition_id=0`） |
| Modules.Workflow.Tests | `startable` 过滤：已发布+激活、内置表单已发布、业务表单非空路由、未发布不回、挂起不回、无表单绑定不回、范围外不回 |
| ArchTests | 新端点动作级 `[OperLog]` 声明；配置键登记；权限码有种子按钮 |
| ContractTests | OpenAPI 基线（新增 4 端点 + 2 字段）、权限基线（新增 1 权限码、1 权限码改名） |
| IntegrationTests | 业务端 clientId 可访问 `/workflow/form/startable`；admin 越权仍被拦截 |
| 前端（home） | 列表渲染/搜索/分组；业务表单点击跳转带参；空态；`definitionId` 预选 |
| 前端（admin） | 薄壳迁移后原用例不回归；范围抽屉保存/回显 |
| 手工冒烟 | 新建流程 → 绑定内置表单 → 只授某角色 → 该角色可见可发起、他人不可见；业务表单流程出现在列表并能跳转发起；工作台卡片可直达 |

---

## 8. 分期与工作量

| 批次 | 内容 | 人日 | 依赖 |
|---|---|---|---|
| P0 | 白名单放行 + `startable` 返回 `formType/formPath` + 业务端发起中心（复用管理端渲染器，先只做内置表单） | 3.0 | 渲染器下沉 |
| P1 | 发起范围：表/领域/读侧过滤/配置端点/种子权限/管理端抽屉 | 3.5 | P0 |
| P2 | 业务表单分流跳转 + 业务页 `definitionId` + 工作台常用流程 + 菜单收敛 | 2.0 | P1 |
| P3 | APP 列表（只读 + 跳转提示）、范围配置分类级批量 | 1.5 | P2 |

合计约 10 人日。P0 完成后即可解决"发起流程=请假"的直接问题；P1 完成后才具备"按人授权"。

---

## 9. 风险与取舍

| 风险 | 处置 |
|---|---|
| 范围收紧后用户看不到流程，误判为故障 | 默认策略可切 `Everyone`；空态文案指向管理员；超管恒可见；保存配置后立即失效缓存 |
| 业务表单跳转被构造越权路径 | 服务端受信下发 `formPath`；前端强制 `normalizeBusinessFormPath` + 域校验 + 404 兜底；发起仍受服务端定义与权限校验 |
| 渲染器下沉导致共享包体积变大 | `@form-create/antdv-next` 动态 import；`packages/workflow` 只在 PC 端使用；APP 不引入 |
| 分类级与定义级规则语义复杂 | 固定为并集；抽屉内展示"直接 + 继承"两段，只读展示继承来源 |
| 权限码改名影响既有角色 | 项目未发布，安装种子直接给自助角色新权限码；不做双权限兼容 |
| 部门范围性能 | 复用 `DataScopeService` 的 HybridCache + 版本键；`startable` 结果按用户缓存 5 分钟 |
| 定义量增长后内存过滤变慢 | 当前百级可接受；超过 1000 条时改为"先按主体查 scope 行 → 再按 id 集合查定义"，查询形态已按此设计，无需改表 |

---

## 10. 验收清单

- [ ] 业务端「发起流程」不再直接显示请假表单，而是可发起流程列表（含搜索/分类/常用/最近）。
- [ ] 列表中同时出现内置表单流程与业务表单流程，类型标识清晰。
- [ ] 点击业务表单流程跳到对应业务页，并携带 `definitionId`；提交后实例的流程定义与所选一致。
- [ ] 未配置发起范围时，默认仅超管可见（`AdminOnly`）；切 `Everyone` 后所有持 `workflow:task:start` 的人可见。
- [ ] 按角色/部门（含子部门）/用户/分类配置后，仅命中主体可见；分类级规则对子分类生效。
- [ ] 超管在任何配置下都能看到并发起全部流程。
- [ ] 业务端 clientId 可调用 startable/start；管理端不受影响。
- [ ] 新增端点均有动作级 `[OperLog]` 声明；新配置键已登记 `config.manifest.json`。
- [ ] `ArchTests` / `ContractTests` / `Workflow.Tests` / 离线 `IntegrationTests` 全绿；前端 `lint` + `typecheck` + `test:unit` 通过。
- [ ] 工作台「常用流程」卡片可直达；无数据时整块隐藏。
- [ ] APP 端可见列表；内置表单流程提示"请在电脑端发起"，不出现空白页。
