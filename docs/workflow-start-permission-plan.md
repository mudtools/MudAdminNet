# 工作流发起中心与发起权限方案

- 版本：**v2.0（2026-11-29，最终态）**
- 定位：把「发起流程」从硬编码业务页面改造为统一的「当前用户可发起流程」入口，并提供可审计、可验证的发起范围配置。
- 前置约束：项目尚未发布，不保留旧权限双写、旧路由兼容层、灰度开关或数据迁移；结构由 FreeSql CodeFirst 直接落到最终形态。
- **[2026-12-03] 存储与求值已由统一方案取代**：本文中的 `flow_start_scope` / `flow_start_scope_lock` 表、`FlowStartScope*` 实体/仓储/命令描述已过时。发起范围现统一落在 `sys_resource_grant`（`workflow:definition` / `workflow:category` 资源类型，Start 动作位，限制性授权 + 分类继承解析器），由 `IResourceGrantService.EvaluateAsync` 求值；未配置策略仍由 `WorkflowStartScopeOptions.UnconfiguredPolicy` 兜底，行为语义与本文一致。以 `resource-permission-unification-plan.md` 为准。

---

## 0. 结论摘要

| 决策 | 最终规则 |
|---|---|
| 需求定性 | 真实存在且必须实现：业务端入口被硬编码为请假页，业务表单流程无法进入发起列表，且列表与提交均无发起范围控制 |
| 统一入口 | 管理端与业务端共用 `@mud/workflow/views` 的 `FlowStartCenter`；管理端页面改为薄壳，业务端菜单映射到同一组件 |
| 发起范围 | 新增 `flow_start_scope`，目标支持定义/分类，主体支持全员/角色/部门/用户；直接规则与分类继承规则取并集 |
| 默认策略 | 未配置任何有效规则时按 `Workflow:StartScope:UnconfiguredPolicy` 处理，默认 `AdminOnly`；超管恒可见、恒可发起 |
| 授权闭环 | 列表、在线表单详情、在线表单发起、业务表单发起共用模块端口 `IWorkflowStartAuthorizer`；自动启动不经过人工授权 |
| 业务表单 | `startable` 同时返回在线表单和业务表单；业务表单不反查表单库元数据，直接使用绑定中的 `route` |
| 菜单收敛 | 左侧只保留任务域入口；请假示例不再声明菜单，业务入口由统一发起中心或工作台卡片承载 |
| 权限点 | 发起类端点统一使用 `workflow:task:start`；办理仍使用 `workflow:task:edit`；范围配置使用 `workflow:definition:scope` |
| 客户端访问 | `[ClientAccess]` 与 `sys_client` 路径白名单同时放行管理端、业务端和 APP 的发起接口 |
| 缓存 | 首版不缓存用户可见集；角色、部门、用户启用状态在授权时从目录端口重读，配置保存后立即生效 |

---

## 1. 四维评审结论

### 1.1 产品经理视角

| 评审项 | 结论 | 约束到最终方案 |
|---|---|---|
| 问题真实性 | 成立 | `home/src/router/access.ts` 把「发起流程」映射到 `LeaveStartView`；`startable` 只收在线表单；发起接口没有范围校验 |
| 方案必要性 | 成立 | 仅改前端只能隐藏问题，仍可按 definitionId 越权读取表单或提交；必须增加服务端统一授权 |
| 业务完整性 | 原模型不完整 | 分类级规则必须同时保存目标分类与授权主体；只保存 `scope_type=5/scope_id=categoryId` 无法表达角色、部门或用户授权 |
| 交互一致性 | 需要收敛 | 定义级与分类级使用同一套主体编辑器；定义范围弹窗展示直接规则及继承来源；保存为事务内全量替换 |
| 最优性 | 当前能力下的最小闭环 | 不新增流程门户、审批规则或业务表单内嵌容器；业务表单仍由业务模块维护数据，实例只保存 `businessId` |

最终产品规则：

1. 「发起流程」始终是流程列表，不再直接打开某个业务表单。
2. 在线表单在发起中心原地填写；业务表单跳转到受信业务路由并携带 `definitionId`。
3. 无可见流程时展示空态，不伪装成系统故障；超管可进入范围配置。
4. 不为每个流程新增左侧菜单；高频业务通过工作台卡片或消息深链直达。
5. APP 只展示可发起列表；在线表单提示前往电脑端，业务表单仅在存在移动路由时允许跳转。

### 1.2 系统架构师视角

| 评审项 | 结论 | 约束到最终方案 |
|---|---|---|
| 模块边界 | 成立 | 授权端口与实现均位于工作流模块；Application 只依赖端口，不直接注入 FreeSql |
| 读侧架构 | 需要修正 | `IWorkflowStartAuthorizer` 的实现放 `Persistence` 或 `ReadModels`，可见集计算属于模块读模型 |
| 写侧闭环 | 成立 | 范围保存命令实现 `ITransactionalCommand`，仓储使用当前 Scoped `IFreeSql`，删旧插新在同一事务提交 |
| 权限闭环 | 必须补齐 | 列表过滤不能替代提交鉴权；两类人工发起都在最终 `definitionId` 解析后调用 `EnsureCanStartAsync` |
| 目录依赖 | 需要扩展 | `ISystemDirectory` 增加启用角色/部门批量校验和当前用户角色查询；部门祖先使用已有 `GetDeptChainAsync` |
| 客户端访问 | 必须双管齐下 | MVC 端点显式声明 `[ClientAccess]`，安装种子同步补充路径白名单 |
| 数据生命周期 | 成立 | 定义删除、分类删除同事务物理清理范围；复制定义复制直接范围；导入定义不继承源文件外的授权数据 |

### 1.3 高级程序员视角

| 评审项 | 结论 | 约束到最终方案 |
|---|---|---|
| 功能重复 | 存在 | 管理端已有完整发起中心，迁移而不是复制；业务端只保留路由薄壳 |
| 渲染器重复 | 存在 | `form-render.vue`、`form-runtime.ts`、`rule-schema.ts` 及关联控件统一下沉到 `@mud/workflow` |
| API 重复 | 存在 | 三端通过同一 `WorkflowApiResolver` 注入具体 HTTP 实现；共享组件不认识 Alova 或应用别名 |
| 授权重复 | 不允许 | 可见集与单定义鉴权只实现一次；控制器不再各自查询角色或部门 |
| 安全逻辑重复 | 不允许 | 业务路由规范化与业务域校验复用 `home` 现有深链安全实现，抽取纯函数供发起中心使用 |
| 缓存复杂度 | 首版不需要 | 不引入用户权限结果缓存、版本键和失效任务，避免配置一致性风险 |

### 1.4 质量保障视角

| 评审项 | 结论 | 约束到最终方案 |
|---|---|---|
| 可测试性 | 成立 | 范围匹配、命令校验、查询过滤、提交鉴权、路由安全、客户端白名单均可独立测试 |
| 主要风险 | IDOR 与分类误匹配 | 详情与提交必须做范围校验；分类/部门均按精确 ID 链匹配，禁止字符串 `Contains` 判定 ID |
| 契约风险 | 需要更新基线 | OpenAPI 新增范围端点及发起列表字段；权限基线新增发起权限和范围配置权限 |
| 架构门禁 | 需要覆盖 | 动作级 `[OperLog]`、配置 manifest、权限种子、模块依赖边界全部纳入现有门禁 |
| UI 验收 | 需要渲染级用例 | 共享发起中心、范围弹窗、业务路由分流和 APP 提示均补组件测试，并启动开发服务进行浏览器验收 |

---

## 2. 现状基线与目标

### 2.1 已核实的事实

- 后端已有 `GET /workflow/form/startable`、`GET /workflow/form/startable/{definitionId}`、`POST /workflow/form/start` 和 `POST /workflow/task/startWorkFlow`。
- 管理端已有 `frontend/admin/src/views/workflow/start/index.vue`，但它是业务域源页，不属于管理端动态路由注册页。
- 业务端 `frontend/home/src/router/access.ts` 当前把 `workflow/start/index.vue` 映射到 `LeaveStartView`。
- `GetStartableFormDefinitionsQueryHandler` 只保留在线表单，未按当前用户过滤。
- `GetStartableDefinitionFormQueryHandler` 只检查定义和表单状态，未检查发起范围。
- `WorkflowInstanceStarter.StartCoreAsync` 解析 definitionId/flowCode 后没有范围校验。
- 三个在线发起端点与业务发起端点当前仍要求 `workflow:task:edit`。
- 表单绑定真源为 `form_binding` JSON；业务绑定只有 `route`，没有 `formId`。
- `ISystemDirectory.GetDeptChainAsync` 返回“本人部门 → 根”，可用于部门含子部门匹配；`GetUserIdsByDeptIdsAsync(..., includeChildren)` 方向相反，不能替代。
- `FlowCategory.ParseAncestors` 提供精确 token 解析，分类继承不能使用字符串包含匹配。

### 2.2 目标

1. 统一展示当前用户可发起的在线表单流程与业务表单流程。
2. 按定义或分类配置全员、角色、部门（含子部门）、用户授权。
3. 列表、详情、两类人工提交具有同一授权语义，自动启动不受影响。
4. 管理端与业务端复用同一发起中心和在线表单运行时。
5. 所有新增接口、权限、配置、菜单和客户端路径受现有门禁约束。

### 2.3 非目标

- 不修改审批推进、节点办理人解析、字段权限运行时时序。
- 不实现流程收藏、跨端使用记录同步、流程门户或流程市场。
- 不实现流程排除规则；需要隔离时使用白名单收敛。
- 不在 APP 引入 PC 表单渲染器。

---

## 3. 产品最终形态

### 3.1 菜单与入口

Biz 域「我的任务」保留：

| 菜单 | 行为 |
|---|---|
| 发起流程 | 统一 `FlowStartCenter` |
| 我发起的 | 实例列表 |
| 我的待办 | 待办列表 |
| 我的已办 | 已办列表 |
| 我的抄送 | 抄送列表 |

请假示例不再声明菜单；业务端将 `/workflow/leave/start` 注册为隐藏静态路由，仅由统一发起中心或任务详情跳转进入。接口所需 `workflow:leave:*` 仅以隐藏按钮权限保留并纳入示例角色授权，不生成可视入口。

### 3.2 发起中心

| 区域 | 最终行为 |
|---|---|
| 左侧 | 搜索、常用 Top3、最近 Top3、分类分组；同时展示在线表单/业务表单类型 |
| 右侧未选中 | 流程说明与空态 |
| 右侧在线表单 | 标题、动态表单、附件、校验、本地草稿、发起 |
| 右侧业务表单 | 流程说明与「前往业务页面填写」 |
| 空态 | 暂无可发起的流程，联系管理员配置流程和发起范围 |
| 异常 | 列表打开后流程被下线或权限被收回，详情/提交返回错误并刷新列表 |

本地草稿键使用 `definitionId + formId`；雪花 ID 在 TypeScript、query、props 和请求体中统一按字符串传递。使用记录按应用 namespace 隔离。

### 3.3 两类流程契约

| 类型 | 绑定 | 列表数据 | 详情 | 提交 |
|---|---|---|---|---|
| 在线表单 | `{"kind":"ONLINE","formId":123}` | `formType=0`，返回已发布在线表单元数据 | `startable/{definitionId}` | `/workflow/form/start` |
| 业务表单 | `{"kind":"BUSINESS","route":"/workflow/leave/start"}` | `formType=1`，`formId/formName/formCategoryId/formCategoryName=null`，`formPath=route` | 不调用在线表单详情 | `/workflow/task/startWorkFlow` |

业务页优先使用 `definitionId`，未传时允许页面默认 `flowCode`。提交时服务端以最终解析出的定义为准重新鉴权。

### 3.4 移动端

- APP 使用 `@mud/workflow/core` 的 DTO 与请求类型，通过 `createMobileApi` 增加 `listStartable`。
- 使用 `mobile-ui` 卡片展示列表，不依赖 `@mud/workflow/views` 或 `@form-create/antdv-next`。
- 在线表单显示「请在电脑端发起」；业务表单仅在 `formPath` 命中 APP 路由时跳转，否则显示「请前往电脑端」。

---

## 4. 发起权限模型

### 4.1 数据结构

新增 `flow_start_scope`，物理删除，继承 `AuditableEntity`。

| 列 | 类型 | 说明 |
|---|---|---|
| `id` | bigint | 主键 |
| `target_type` | int | 1=流程定义，5=流程分类 |
| `target_id` | bigint | 定义 ID 或分类 ID |
| `subject_type` | int | 1=全员，2=角色，3=部门，4=用户 |
| `subject_id` | bigint | 主体 ID；全员固定为 0 |
| `create_dept/create_by/create_time/update_by/update_time` | — | 审计字段 |

索引：

- 唯一索引 `uk_flow_start_scope(target_type, target_id, subject_type, subject_id)`。
- 普通索引 `idx_flow_start_scope_subject(subject_type, subject_id)`。

目标与主体必须分开存储。分类级规则的目标是分类，主体仍是全员/角色/部门/用户；禁止用分类 ID 代替授权主体。

### 4.2 生效规则

1. 定义直接规则：`target_type=1, target_id=definitionId`。
2. 分类规则：`target_type=5`，目标分类命中定义所属分类或其祖先分类时生效。
3. 同一定义的直接规则与所有命中分类规则取并集。
4. 主体匹配：
   - 全员：恒命中。
   - 角色：当前用户拥有任一启用角色。
   - 部门：当前用户直属部门或其任一祖先部门命中；等价于授权部门包含当前部门。
   - 用户：当前用户 ID 命中。
5. 当前用户、角色、部门状态从目录端口重读；不使用 token 中可能陈旧的快照做最终判断。
6. 超管 `ICurrentUser.IsAdmin` 恒可见、恒可发起。

### 4.3 未配置策略

`Workflow:StartScope:UnconfiguredPolicy`：

| 值 | 语义 |
|---|---|
| `AdminOnly`（默认） | 既无直接规则也无命中分类规则的定义仅超管可发起 |
| `Everyone` | 未配置任何有效规则的定义对所有已登录且具有 `workflow:task:start` 权限的用户可发起 |

“未配置”按定义判断，不是按分类或全局表判断。分类规则已经命中但用户不在任何主体内时，不属于未配置，不回落 `Everyone`。

### 4.4 授权算法

```text
输入：候选定义 ID、当前用户、目录端口、默认策略
1. IsAdmin → 返回全部候选定义
2. 校验用户存在且启用；组装启用角色集合
3. 查询候选定义的有效范围行（直接 + 命中的分类继承）
4. 若候选定义没有任何有效范围行：
   - AdminOnly → 不可见
   - Everyone → 可见
5. 对存在范围行的定义：
   - 全员行命中 → 可见
   - 用户行命中 → 可见
   - 任一启用角色命中 → 可见
   - 当前部门或其祖先部门命中 → 可见
   - 否则不可见
```

候选集由调用方保证已发布、激活、未删除；授权器只负责范围判断。单定义详情与提交传入最终定义 ID，不能依赖调用方提前过滤。

### 4.5 配置交互

- 定义列表与分类树提供「发起范围」入口，复用同一主体编辑器。
- 定义范围弹窗展示“直接配置”和“分类继承”两部分；只有直接配置可编辑。
- 分类范围弹窗编辑该分类的直接配置；祖先分类对它的继承在定义配置中统一展示。
- 全员与角色/部门/用户互斥；其余主体可多选并取并集。
- 空集合表示删除直接配置，随后按默认策略生效。
- 保存为全量替换，不使用增量 PATCH。

---

## 5. 后端实施契约

### 5.1 组件与文件

| 文件 | 职责 |
|---|---|
| `Domain/FlowStartScope.cs` | 实体、目标/主体常量、形状校验 |
| `Application/Ports/IFlowStartScopeRepository.cs` | 范围读写、有效规则投影、复制与清理 |
| `Application/Ports/IWorkflowStartAuthorizer.cs` | 可见集与单定义发起鉴权 |
| `Application/FlowStartScopeCommands.cs` | 保存命令、范围查询定义、DTO 映射、主体校验 |
| `Application/WorkflowStartScopeOptions.cs` | 默认策略 Options 与启动校验 |
| `Persistence/FlowStartScopeRepository.cs` | 事务内删旧插新、目标互斥锁、分类祖先展开、物理清理 |
| `Persistence/WorkflowStartAuthorizer.cs` | 目录重读、主体匹配、默认策略 |
| `ReadModels/FlowStartScopeQueryHandlers.cs` | 定义/分类范围查询与直接配置、分类继承回显 |
| `ReadModels/WorkflowStartableFormResolver.cs` | 已发布且激活的可发起候选解析，供列表与远程数据源授权复用 |
| `ReadModels/FlowFormQueryHandlers.cs` | 候选流程解析、范围过滤、在线/业务表单分型 |
| `Persistence/WorkflowEntityMappings.StartScope.cs` | 发起范围与互斥行表映射 |
| `framework/.../Install/UniqueIndexInstaller.cs` | 安装复合唯一索引 |

`AutoSyncStructure=true` 时，`StartupDataSynchronizer` 先按 `EntityMappings.ConfiguredTypes` 显式同步表结构，再安装唯一索引；避免 CodeFirst 惰性建表导致新表首次启动时索引安装失败。`AutoSyncStructure=false` 时不执行流程范围表结构与 `uk_flow_start_scope` DDL，由部署预先提供结构；既有业务唯一索引仍按幂等方式安装，AI 资产表仍按既有安装流程显式初始化。

`IWorkflowStartAuthorizer` 固定提供：

```csharp
Task<IReadOnlyList<long>> GetVisibleDefinitionIdsAsync(
    IReadOnlyCollection<long> candidateIds,
    CancellationToken ct = default);

Task EnsureCanStartAsync(long definitionId, CancellationToken ct = default);
```

### 5.2 列表与详情

`GetStartableFormDefinitionsQueryHandler`：

1. 查询已发布、激活、未删除定义。
2. 批量读取节点与跳转，解析申请节点绑定。
3. 在线表单只保留已发布且 `TypeInternal` 的表单。
4. 业务表单只要求 `route` 非空，不查询 `flow_form` 元数据。
5. 调用授权器过滤候选定义。
6. 返回 `formType` 与可空 `formId`；业务项不填表单库名称和分类。

`StartableDefinitionVo` 最终形态：

```csharp
public long DefinitionId { get; set; }
public string? FlowCode { get; set; }
public string? FlowName { get; set; }
public string? Category { get; set; }
public string? Version { get; set; }
public long? FormId { get; set; }
public string? FormName { get; set; }
public long? FormCategoryId { get; set; }
public string? FormCategoryName { get; set; }
public int FormType { get; set; }       // 0=在线，1=业务
public string? FormPath { get; set; }   // 仅业务
public Dictionary<string, string>? FieldPermissions { get; set; }
```

`GetStartableDefinitionFormQueryHandler` 在定义状态校验后、返回 schema 前调用 `EnsureCanStartAsync`；业务绑定仍返回“该流程绑定业务表单”。

### 5.3 人工发起

`WorkflowInstanceStarter.StartCoreAsync` 在 `ResolveDefinitionAsync` 得到最终定义后、创建实例前调用：

```csharp
await startAuthorizer.EnsureCanStartAsync(definition.Id, ct);
```

覆盖：

- `StartAsync`：业务提交。
- `StartPreparedAsync`：在线表单提交。

不覆盖：

- `TryStartFromWaitAsync`
- `StartFromTriggerAsync`
- `StartAutoPassInstanceAsync`

### 5.4 范围命令

| 命令 | 语义 |
|---|---|
| `SaveFlowStartScopeCommand(long DefinitionId, FlowStartScopeBo Body)` | 全量替换定义直接范围 |
| `SaveFlowCategoryStartScopeCommand(long CategoryId, FlowStartScopeBo Body)` | 全量替换分类直接范围 |
| `GetFlowStartScopeQuery(long? DefinitionId, long? CategoryId)` | 返回直接配置与分类继承来源 |

保存校验：

- 目标存在且未删除。
- `AllUsers=true` 时其他主体集合必须为空。
- 角色、部门、用户 ID 必须存在且启用。
- 请求内主体去重；全员实体固定 `subject_id=0`。
- 删除与插入必须处于同一命令事务。

范围写入与目标删除共用 `flow_start_scope_lock` 互斥行，并固定加锁顺序：保存先锁定目标，再校验存在性并替换范围；删除先清理并锁定范围，再删除目标。复制定义在读取源定义前先锁定源，复制完成后按源、目标 ID 升序补齐范围锁，再读取并复制范围，避免与删除交错得到空范围或反向复制死锁。双方均在命令事务内完成，任一步失败整体回滚。

定义删除同事务删除 `target_type=1` 的范围；分类删除同事务删除 `target_type=5` 的范围；复制定义同事务复制直接范围，新定义保持未发布状态。

### 5.5 端点与权限

| 端点 | 权限 | 日志 |
|---|---|---|
| `GET /workflow/form/startable` | `workflow:task:start` | Query |
| `GET /workflow/form/startable/{definitionId}` | `workflow:task:start` | Query |
| `POST /workflow/form/start` | `workflow:task:start` | Insert + RepeatSubmit |
| `POST /workflow/task/startWorkFlow` | `workflow:task:start` | Insert + RepeatSubmit |
| `GET /workflow/definition/{id}/start-scope` | `workflow:definition:scope` | Query |
| `PUT /workflow/definition/{id}/start-scope` | `workflow:definition:scope` | Grant + RepeatSubmit |
| `GET /workflow/category/{categoryId}/start-scope` | `workflow:definition:scope` | Query |
| `PUT /workflow/category/{categoryId}/start-scope` | `workflow:definition:scope` | Grant + RepeatSubmit |

三个在线发起动作显式增加：

```csharp
[ClientAccess("admin,biz", "pc,app")]
```

业务发起控制器已有相同声明，只改权限码。所有范围端点必须具有动作级 `[OperLog]`。

### 5.6 目录端口

`ISystemDirectory` 增加：

```csharp
Task<IReadOnlyList<long>> GetEnabledRoleIdsAsync(
    IReadOnlyCollection<long> ids, CancellationToken ct = default);

Task<IReadOnlyList<long>> GetEnabledDeptIdsAsync(
    IReadOnlyCollection<long> ids, CancellationToken ct = default);

Task<IReadOnlyList<long>> GetUserRoleIdsAsync(
    long userId, CancellationToken ct = default);
```

- 启用角色/部门过滤逻辑删除与停用状态。
- 当前用户角色只返回启用角色，并确保用户本身启用。
- 用户当前部门使用 `GetUserDeptIdAsync`，祖先链使用 `GetDeptChainAsync`。

### 5.7 种子、白名单与配置

- 发起菜单 `1678` 权限改为 `workflow:task:start`。
- 新增范围配置按钮 `workflow:definition:scope`，挂流程定义菜单；不加入自助发起授权范围。
- Demo 定义只在 `SeedDemoAsync` 写入全员范围；运行期自动补种不补演示授权。
- 请假示例不再声明菜单；`/workflow/leave/start` 仅保留业务端隐藏静态路由。
- `WorkflowTaskAccessPath` 增加 `/workflow/form/startable`、`/workflow/form/startable/*`、`/workflow/form/start`。
- `appsettings.Shared.json` 增加：

```json
"StartScope": {
  "UnconfiguredPolicy": "AdminOnly"
}
```

- `config.manifest.json` 登记 `Workflow:StartScope:UnconfiguredPolicy`，consumer 指向 Options 与授权器。
- 非法策略由 Options `.Validate(..., ValidateOnStart=true)` 拒绝启动，不放入跨键组合校验器。

---

## 6. 前端实施契约

### 6.1 共享发起中心

| 源 | 目标 |
|---|---|
| `admin/src/views/workflow/start/index.vue` | `packages/workflow/src/views/start/FlowStartCenter.vue` |
| `admin/src/views/workflow/components/form-render.vue` | `packages/workflow/src/views/start/FormRender.vue` |
| `admin/src/views/workflow/components/form-runtime.ts` | `packages/workflow/src/views/start/form-runtime.ts` |
| `admin/src/views/workflow/form/components/rule-schema.ts` | `packages/workflow/src/views/start/rule-schema.ts` |
| `admin/src/views/workflow/components/form-controls/*` | `packages/workflow/src/views/start/form-controls/*` |

约束：

- 共享组件只通过 `WorkflowProvider` 获取 API、权限与路由能力。
- 禁止 `@/`、`import.meta.env` 和具体 HTTP 客户端。
- `@form-create/antdv-next` 动态加载；依赖写入 workspace catalog。
- 管理端保留薄壳并提供自己的 resolver；业务端复用现有 Provider。

### 6.2 API resolver

`WorkflowApiResolver` 增加 `start` 能力：

```ts
interface WorkflowStartApi {
  list(): Promise<StartableDefinition[]>;
  loadOnlineForm(definitionId: string): Promise<WorkflowExecutionForm>;
  startOnline(data: WorkflowOnlineStartRequest): Promise<unknown>;
}
```

- 管理端、业务端分别适配 `runtime.http`。
- APP 只在 core/mobile API 增加列表能力，不注入 PC resolver。
- `StartWorkFlowReqData.definitionId` 为可选字符串；存在时优先于 `flowCode`。
- 业务提交适配器必须把 `definitionId` 转字符串。

### 6.3 业务端

- `home/src/router/access.ts` 的 `workflow/start/index.vue` 映射改为 `FlowStartCenter`。
- 发起中心读取 `?definitionId=`，列表加载后选中对应流程；不存在时显示明确错误。
- 业务表单跳转复用规范化逻辑：拒绝反斜杠、控制字符、协议相对地址、编码绕过、外部地址、404 和非 Biz 域路由。
- 跳转 query 至少包含字符串 `definitionId`，可带 `flowCode` 与 `from=start-center`。
- `LeaveStartView` 与 `buildLeaveStartRequest` 支持可选 `definitionId`；请假业务页使用独立隐藏发起路由，不在列表页伪造发起入参。

### 6.4 管理端范围配置

- 定义列表与分类树增加「发起范围」操作。
- 范围弹窗支持全员开关、角色、部门、用户和继承来源展示。
- GET 回显直接配置；PUT 全量保存；空配置提示默认策略效果。
- 保存成功后刷新当前配置，不依赖跨页缓存。

### 6.5 工作台

- `home/src/views/dashboard/index.vue` 独立请求 `startable`。
- 有本地使用记录时按记录排序，否则取服务端前 6 条，最多展示 6 条。
- 在线流程进入发起中心并预选；业务流程进入安全业务路由。
- 请求失败时隐藏该卡片，不阻塞工作台其他模块。

---

## 7. 契约与验收数据

### 7.1 发起列表示例

在线表单：

```json
{
  "definitionId": "900001",
  "flowCode": "demo_online",
  "flowName": "在线申请",
  "category": "100",
  "version": "1",
  "formId": "12",
  "formName": "通用申请单",
  "formCategoryId": "3",
  "formCategoryName": "人事类",
  "formType": 0,
  "formPath": null,
  "fieldPermissions": { "amount": "readonly" }
}
```

业务表单：

```json
{
  "definitionId": "900002",
  "flowCode": "demo_leave",
  "flowName": "请假流程",
  "category": "100",
  "version": "1",
  "formId": null,
  "formName": null,
  "formCategoryId": null,
  "formCategoryName": null,
  "formType": 1,
  "formPath": "/workflow/leave/start",
  "fieldPermissions": null
}
```

### 7.2 范围配置响应

返回当前目标类型与 ID、直接配置、默认策略说明，以及定义场景下的分类继承来源。继承项包含来源分类 ID/名称和与直接配置相同的主体集合；前端只编辑直接配置。

---

## 8. 测试矩阵

| 层 | 必测用例 |
|---|---|
| Domain/Unit | 目标与主体形状校验；全员互斥；去重；非法 ID |
| Unit | 角色命中/未命中；用户命中；直属部门命中；祖先部门命中；分类含子分类；直接与分类并集 |
| Unit | 未配置 + AdminOnly；未配置 + Everyone；已配置但不命中不回落；超管恒可见 |
| Unit | 停用用户/角色/部门不命中；目录重读不使用陈旧 token 快照 |
| Modules.Workflow | startable 返回在线与业务两类；未发布、挂起、软删、无绑定、在线表单未发布均不返回 |
| Modules.Workflow | 详情越权被拒绝；业务提交按 definitionId/flowCode 解析后越权被拒绝；自动启动不校验人工范围 |
| Modules.Workflow | 范围全量替换；定义/分类删除清理；定义复制复制直接范围 |
| ArchTests | 新端点动作级 OperLog；权限码种子覆盖；配置 manifest；模块依赖边界；无新增种子 SQL |
| ContractTests | OpenAPI 新增端点与字段；权限基线新增 `workflow:task:start`、`workflow:definition:scope` |
| IntegrationTests | biz/app clientId 可访问三个在线发起端点；其他端不因白名单意外放行 |
| 前端 Unit | 列表分组/搜索；在线与业务分流；definitionId 字符串透传；草稿键；空态；默认策略提示 |
| 前端渲染 | FlowStartCenter 在线/业务两种状态；范围弹窗回显与保存；工作台独立失败；APP 列表提示 |
| 前端安全 | 业务路径反斜杠、控制字符、`//`、编码绕过、外部地址、404、非 Biz 域全部拒绝 |
| 手工冒烟 | 配角色后仅该角色可见可发起；他人按 ID 直接读详情/提交均被拒绝；业务流程跳转后实例定义正确 |

量化验收：

- 同一用户对同一 definitionId，列表可见性、详情可读性、人工提交结果一致。
- 分类 ID `1` 不得误命中分类 `10`、`21` 或其定义。
- 删除定义/分类后无孤儿范围；复制定义直接范围与新定义 ID 一致。
- 所有新权限码在控制器与种子双向存在。
- 所有新配置键在 Shared JSON、manifest、Options 消费方三方一致。

---

## 9. 分阶段实施

| 阶段 | 内容 | 完成判据 |
|---|---|---|
| A. 后端授权闭环 | 实体、映射、唯一索引、仓储、授权器、目录扩展、Options、列表/详情/提交接入 | 后端模块测试覆盖全部匹配与越权场景 |
| B. 管理与契约 | 范围 GET/PUT、权限码、种子、客户端放行、配置 manifest、契约基线 | ArchTests、ContractTests、Workflow.Tests 通过 |
| C. 共享发起中心 | 渲染器迁移、resolver、管理端薄壳、业务端映射、业务分流、范围弹窗 | 前端类型检查与组件测试通过，PC 浏览器验收 |
| D. 入口与全量门禁 | 工作台卡片、APP 列表、菜单收敛、请假 definitionId、全量测试与文档核对 | 后端规定测试套件与前端 lint/typecheck/test:unit 全绿 |

各阶段连续推进；前一阶段的接口契约稳定后进入下一阶段，不增加临时兼容层。

---

## 10. 最终验收清单

- [x] 业务端「发起流程」显示统一列表，不再直接显示请假表单。
- [x] 列表同时包含在线表单与业务表单，业务项不依赖表单库元数据。
- [x] 业务表单跳转携带字符串 `definitionId`，提交后实例定义与选择一致。
- [x] 未配置定义默认仅超管可见；切换 `Everyone` 后具有发起权限的用户可见。
- [x] 全员/角色/部门含子部门/用户/分类含子分类规则正确，直接与分类规则取并集。
- [x] 超管在任何配置下可见并可发起。
- [x] 列表可见的定义可读详情并可人工发起；不可见定义按 ID 读详情或提交均被拒绝。
- [x] 自动启动不依赖人工发起范围。
- [x] 管理端与业务端共用一套发起中心和在线表单运行时。
- [x] 范围配置支持直接配置与分类继承展示、事务内全量替换及并发锁顺序保护。
- [x] 工作台常用流程可直达；失败不阻塞其他模块。
- [x] APP 展示发起列表，在线表单提示电脑端，业务流程按移动路由能力分流。
- [x] 新端点均有动作级 OperLog，新权限码有种子按钮，新配置键已登记。
- [x] 后端 ArchTests、ContractTests、UnitTests、Modules.Demo.Tests、Modules.Workflow.Tests、规定离线 IntegrationTests 全绿。
- [x] 前端 boundaries、typecheck、lint、test:unit 全绿。
- [x] 管理端、业务端、移动 H5 生产构建成功。
- [x] API 启动后映射表先同步、发起范围唯一索引安装成功，健康检查返回 200。
- [x] 三端登录态浏览器验收完成：发起中心、范围配置、共享表单、工作台与 APP 分流均无控制台或网络错误。
