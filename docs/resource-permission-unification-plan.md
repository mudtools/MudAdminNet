# 资源权限统一方案（Resource Permission Unification Plan）

> 状态：已实施（2026-12-03 验收）  
> 范围：`backend/modules/MudAdmin.Modules.DocumentLibrary`、`MudAdmin.Modules.Workflow`、`MudAdmin.Modules.AiKnowledge`，以及管理端前端  
> 前置阅读：`module-refactor-plan.md`、`document-management-refactor-plan.md`、`workflow-start-permission-plan.md`、`config-manifest.md`  
> 说明：项目未发布，本方案**不做老数据兼容、不保留过渡双写**；旧表、旧实体、旧 DTO、旧弹窗在对应模块切换时直接删除。

---

## 0. 多维评审修订记录（2026-12-03）

> 本节记录评审结论与对原方案的修正；实施以本修订后的正文为准。

### 0.0 实施修订（2026-12-03 验收）

- **AI 知识库动作位拆分**：实施时将原定的 3 动作（Query/Read/Manage）细化为 4 动作——`query`(1<<0)/`read`(1<<1)/`edit`(1<<2, 维护知识文档：上传/重解析/删除)/`manage`(1<<3, 管理知识库本体：改名/停用/删除/授权)。文档子资源端点校验 `edit` 位，知识库本体操作校验 `manage` 位，粒度更贴合"协作者上传文档但不能改知识库配置"的场景；本文 §5.2、§7.3、§9.3、附录 B 已同步。
- **描述符下发端点落地**：`GET /system/resource-access/schema/{resourceType}`（`ResourceAccessCatalogController`）+ 前端 `useResourceGrantSchema`（模块级缓存）已实现，`ResourceGrantEditor` 以 `descriptor` prop 渲染，三页面不再硬编码动作表。
- **详情抽屉授权摘要**：AI 知识库详情抽屉增加只读授权摘要区（仅有 `ai:knowledge:permission:set` 权限码时展示）。

### 0.1 产品经理视角

- 问题真实且严重：`DocumentAccessChecker.ApplyVisibilityAsync` 的 AND 组合不仅让跨部门 ACL 失效，还让“全部数据权限 / 无参与角色”的用户也只看得到自己的文档（`ApplyDataPermissionAsync` 返回未过滤查询后，仍被 `Where(OwnerId==me || aclIds)` 收紧）。这是**可见性回归**，不是单纯跨部门问题。修订后统一按加法（OR）求值。
- 方案必要性成立：三套模型无法复用，且 AI 知识库缺少资源级授权是真实能力缺口。
- 业务闭环补充：AI 知识库的**子资源端点**（文档列表/上传/重解析/删除、原文读取）当前只校验“知识库存在 + 已发布”，没有按用户校验可见性，存在越权读取。本次一并纳入 §9.3，避免只改列表而遗漏子资源。
- 结论：方案是当前能力约束下的合理最优解，但需按下文修正契约与范围。

### 0.2 系统架构师视角

- 依赖方向可行，但需明确两点：
  - `ResourceGrant` 共享实体放 `MudAdmin.Infrastructure.Abstractions/Persistence/ResourceAuthorization/`，**不得放 SharedKernel**（SharedKernel 是纯领域原语，禁止承载持久化实体）；核心映射随宿主程序集扫描，落在 `Persistence.FreeSql/Persistence/EntityMappings/`，不新增模块映射贡献者。
  - `IResourceGrantService` 实现在 `Persistence.FreeSql`，通过 `IEnumerable<Lazy<IResourceGrantInheritanceResolver>>`（Contracts 端口）延迟获取模块继承解析器：宿主构建期容器校验不应被迫实例化模块服务或连接数据库；禁止反向引用模块。
- 修正契约缺陷：
  - `GetGrantedResourceIdsAsync` 不能返回 `IReadOnlySet<long>`：该返回值会被模块直接用于 FreeSql 表达式 `grantIds.Contains(a.Id)`，FreeSql 对 `IReadOnlySet` 的翻译不可靠。改为返回 `long[]`（与现有 `aclDocumentIds` 一致）。
  - `ResourceGrantDecision` 的 `HasAnyGrant` 语义含糊，改为 `Configured`（目标集合内是否存在任何授权行），与 `Granted` 一起构成三态判定，流程限制模式靠 `Configured && !Granted → 拒绝`。
  - 授权保存 DTO 必须带 `Version`（文档有版本 CAS），服务本身不持有业务版本；模块校验版本后再全量替换。
- `IResourceAccessCatalog` 实现放组合根；启动校验只做描述符结构校验（重复资源类型/动作位、非法主体），**不在启动期实例化模块服务**（否则未配置数据库的宿主会被迫连库）；继承解析器缺失在首次求值时硬失败（抛异常），避免静默退化。
- 求值上下文：角色/部门来自认证上下文（`LoginUser.Roles` / `LoginUser.DeptId`），部门链按需查 `ISystemDirectory`，不重复查角色表。
- 谓词组合：`DataPermissionExtensions` 内部已有 `ExpressionRebinder`，抽出 `BuildAsync` 返回谓词时复用同一实现，导出 `PredicateCombinator.Or`，避免两套表达式拼接逻辑。
- 兼容性结论：与现有分层、CQRS、事务、映射 SPI、目录读取口径兼容；无需新增适配器或改变宿主接线。

### 0.3 高级程序员视角（重复与冗余）

- 删除：`DocumentPermission`/`DocumentPermissionSubjects`/`document_permission` 映射/`ReplacePermissionsAsync`/`SetDocumentPermissions*`/相关 DTO/Validator/查询；`FlowStartScope*` 全套（实体/锁/仓储/命令/DTO/查询/映射/测试）。
- 合并：主体启用校验原本在 `FlowStartScopeInput.EnsureEnabledAsync` 与文档命令中重复，统一收敛到 `IResourceGrantService.ReplaceAsync`（依描述符校验主体类型 + `ISystemDirectory` 校验启用状态）。
- 保留一个求值入口：`GetGrantedResourceIdsAsync` 内部委托 `EvaluateAsync`，不复制主体匹配逻辑。
- 注意主体常量顺序变化（原 `FlowStartScopeSubject` 为 Everyone/Role/Dept/User，统一为 Everyone/User/Dept/Role）；项目未发布，直接切换，不做映射兼容。

### 0.4 质量保障视角

- 原方案测试项基本可落地，补充三类必须覆盖：
  1. P0-1 回归：跨部门 ACL 可见；`DataScope.All` 用户可见全部文档；无参与角色用户可见全部文档（新增语义）。
  2. AI 子资源越权：未获授权用户读取/上传/删除他人知识库文档必须失败。
  3. 授权保存并发：版本过期返回 409；描述符非法（重复资源类型/动作位）启动失败；声明继承但缺少解析器时首次求值抛 `InvalidOperationException`（不静默退化）。
- 前端组件测试补充：`long` 动作位字符串传输精度、只读态、继承只读区、保存 payload。

---

## 1. 结论摘要

可以实现统一，但**不能做成“一张表 + 一套固定规则”**。三个模块的差异不是实现细节，而是授权语义不同：

- 文档中心是**动作矩阵 + 加法授权**；
- 流程模板是**单一动作 + 目标继承 + 限制性授权**；
- AI 知识库目前只有部门数据范围，没有资源级授权。

推荐方案：

1. **统一 L3 资源授权内核**：一张 `sys_resource_grant` 表、一套 `IResourceGrantService`、一个描述符目录、一个前端 `ResourceGrantEditor`。
2. **模块只提供策略描述符**：声明资源类型、动作位、可选主体、部门匹配方式、加法/限制模式、是否继承、管理权限码。
3. **L1 功能权限、L2 数据范围继续复用现有能力**：`[RequirePermission]` / `MenuPermission` 与 `ApplyDataPermissionAsync` 不重造，只补一个“可参与 OR 组合”的表达式构建入口。
4. **新模块接入不改内核**：注册描述符 + 两个薄端点 + 一个 UI 封装即可。

本方案同时修复一个现有实现缺陷：文档可见性把“部门数据范围”与“所有者/ACL”用 AND 组合，导致跨部门授权实际不生效，详见 §2.2。

---

## 2. 审查结论

### 2.1 三层现状

| 维度 | 文档中心 | 流程模板 | AI 知识库 |
| --- | --- | --- | --- |
| L1 功能权限 | `document:*` + `[RequirePermission]` | `workflow:*` + `[RequirePermission]` | `ai:knowledge:*` + `[RequirePermission]` |
| L2 数据范围 | `ApplyDataPermissionAsync(OwnerDeptId, OwnerId, "document:list")` | 未使用，改用发起范围 | `ApplyDataPermissionAsync(CreateDept, OwnerId, "ai:knowledge:list")` |
| L3 资源授权 | `document_permission`：用户/部门/角色 × 查看/下载/编辑/删除/分享 | `flow_start_scope`：定义/分类 × 全员/角色/部门/用户，仅“可发起” | **无** |
| 兜底 | 所有者/超管全通；查看下载走部门数据范围 | 超管全通；未配置时按 `AdminOnly` / `Everyone` | 超管 + 数据范围 |
| 继承 | 无 | 分类（含祖先分类）→ 定义 | 无 |
| 前端入口 | `views/document/permission/permission-modal.vue` | `views/workflow/components/start-scope-modal.vue` | 无 |

核心实现：

- `backend/modules/MudAdmin.Modules.DocumentLibrary/Persistence/DocumentAccessChecker.cs`
- `backend/modules/MudAdmin.Modules.DocumentLibrary/Domain/DocumentTag.cs`（`DocumentPermission`）
- `backend/modules/MudAdmin.Modules.Workflow/Persistence/WorkflowStartAuthorizer.cs`
- `backend/modules/MudAdmin.Modules.Workflow/Domain/FlowStartScope.cs`
- `backend/modules/MudAdmin.Modules.AiKnowledge/ReadModels/AiKnowledgeQueryHandlers.cs`
- `backend/modules/MudAdmin.Modules.AiKnowledge/Persistence/AiCitationAccessChecker.cs`

### 2.2 发现的问题

| 编号 | 级别 | 问题 | 影响 | 处理 |
| --- | --- | --- | --- | --- |
| P0-1 | 高 | `DocumentAccessChecker.ApplyVisibilityAsync` 先用 `ApplyDataPermissionAsync` 收紧查询，再 `Where(OwnerId == userId \|\| aclIds.Contains(Id))`，两者是 AND 关系 | 部门数据范围受限的用户，即使被显式 ACL 授权也看不到文档，跨部门共享失效 | 统一求值改为加法语义（OR），并新增“数据范围谓词”构建入口 |
| P0-2 | 高 | 三套主体/动作模型：字符串主体 + 5 个布尔列、整型主体 + 单一语义、无模型 | 无法复用查询、校验、UI、测试；新增模块只能继续复制 | 统一为“资源类型 + 主体类型 + 动作位掩码” |
| P1-1 | 中 | AI 知识库没有资源级授权 | 无法表达“某知识库只对某部门/角色/用户可读”；引用过滤只能依赖知识库启用状态 | 复用统一内核补齐 `Query/Read/Manage` 动作 |
| P1-2 | 中 | 前端主体选择、去重校验、权限码判断三处重复 | 交互和错误提示不一致，后续改一处漏两处 | 抽 `ResourceGrantEditor` 统一组件 |
| P1-3 | 中 | 缺少“新模块如何接入权限”的规范 | 新模块容易再起一套表/弹窗 | 本方案 §8 固化接入范式与检查清单 |
| P2 | 低 | 授权变更缺少统一审计口径；无缓存 | 变更可追溯性弱，但当前规模无性能问题 | 统一 `[OperLog]`；v1 不引入缓存 |

---

## 3. 目标与非目标

### 3.1 目标

- **一个数据模型**：所有资源级授权落 `sys_resource_grant`，不再新增模块私有 ACL 表。
- **一套契约**：`IResourceGrantService` + `ResourceAccessDescriptor`，模块只依赖 `MudAdmin.Api.Contracts`。
- **一套 UI**：`ResourceGrantEditor` 按描述符渲染主体行与动作列，替换现有两个弹窗的内部实现。
- **语义可声明**：加法/限制、部门匹配方式、继承、兜底策略由描述符声明，内核不写死模块规则。
- **扩展零内核改动**：新模块接入只做“描述符 + 端点 + UI 封装 + 种子”。
- **可测试**：每个描述符都有单测覆盖，门禁可验证权限码与契约。

### 3.2 非目标

- 不引入 ABAC / 策略表达式 DSL / OPA / Cedar；当前规则是“身份并集 + 动作位”，表达式引擎属于过度设计。
- 不做字段级、行内数据脱敏级权限。
- 不做授权审批流、授权有效期、授权转移工作流。
- 不做跨模块资源搜索目录（资源类型登记表仅用于描述符校验，不建资源索引）。
- 不保留旧表兼容与双写；开发库直接重建。

---

## 4. 总体设计

### 4.1 设计原则

1. **三层职责不混**：L1 决定“能不能调这个接口”，L2 决定“组织数据范围”，L3 决定“这个资源授予了谁、能做什么”。
2. **只存允许，不存拒绝**：没有 deny 规则；未命中按描述符兜底。
3. **主体身份后端计算**：角色、部门链、启用状态来自 `ICurrentUser` + `ISystemDirectory`，前端传入的主体只用于编辑授权，不能参与鉴权。
4. **加法与限制必须显式声明**：文档/AI 是加法授权；流程发起范围是限制性授权，二者不能共用同一套“未命中即兜底”的默认行为。
5. **前端只负责可编辑性**：所有读写路径后端强校验，UI 权限码仅控制按钮可见。

### 4.2 组件关系

```
模块业务代码（Document / Workflow / AiKnowledge）
  ├─ ResourceAccessDescriptor        声明资源类型、动作位、主体、模式、兜底、管理权限码
  ├─ IResourceGrantService          统一授权读写与主体匹配（Contracts）
  │    └─ ResourceGrantRepository    FreeSql 实现（Persistence.FreeSql）
  ├─ IResourceGrantInheritanceResolver  可选：分类/父资源继承（模块实现）
  ├─ DataPermission predicate       复用 L2，返回可 OR 组合的表达式
  └─ 模块 AccessChecker/Authorizer  薄壳：组合超管、所有者、授权、兜底

管理端
  ├─ ResourceGrantEditor            统一授权编辑组件
  └─ useResourceGrantSchema         拉取描述符并缓存
```

### 4.3 代码落位

| 资产 | 位置 | 约束 |
| --- | --- | --- |
| `ResourceGrant` 实体 | `backend/framework/MudAdmin.Infrastructure.Abstractions/Persistence/ResourceAuthorization/` | 共享内核表；模块可引用；继承 `AuditableEntity` |
| `ResourceGrant` 映射 | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/EntityMappings/` | 核心映射，不依赖模块 |
| `IResourceGrantService` / DTO / 描述符 | `backend/framework/MudAdmin.Api.Contracts/Security/ResourceAuthorization/` | 零 ORM；模块与适配器共同引用 |
| 服务实现 | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/ResourceAuthorization/` | 适配器；只依赖 Contracts + 共享实体 |
| 描述符目录 `IResourceAccessCatalog` | 契约在 Contracts；实现放 `backend/framework/MudAdmin.Infrastructure/Permissions/` | 组合根；启动时校验重复资源类型/动作位 |
| 数据权限谓词构建 | `MudAdmin.Infrastructure.Abstractions/Persistence/DataPermission/DataPermissionExtensions.cs` | 新增返回值类型为表达式的入口，保留现有方法 |
| 模块策略 | 各模块 `Application/` 或 `Persistence/` | 只声明描述符与兜底逻辑，不直接拼 SQL |
| 前端组件 | `frontend/admin/src/components/resource-grant/` | 先在管理端落地；业务端/移动端需要时再上移共享包 |

> 依赖说明：模块只能引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions，因此共享实体放 Abstractions、服务实现在 Persistence.FreeSql，模块通过 Contracts 端口使用。读模型允许直接 `fsql.Select<ResourceGrant>()` 做 join 优化，但写路径必须走服务。

---

## 5. 数据模型

### 5.1 表结构

表名：`sys_resource_grant`（共享内核表，`sys_` 前缀表示跨模块）。

| 列 | 类型 | 说明 |
| --- | --- | --- |
| `id` | bigint | 主键，雪花 ID |
| `resource_type` | varchar(64) | 资源类型，如 `document`、`workflow:definition` |
| `resource_id` | bigint | 资源主键 |
| `subject_type` | tinyint | 1=全员，2=用户，3=部门，4=角色 |
| `subject_id` | bigint | 主体 ID；全员固定 0 |
| `actions` | bigint | 动作位掩码 |
| `create_dept` / `create_by` / `create_time` | 审计列 | 复用基类 |
| `update_by` / `update_time` | 审计列 | 复用基类 |

索引：

- 唯一索引 `uk_resource_grant_subject(resource_type, resource_id, subject_type, subject_id)`
- 普通索引 `idx_resource_grant_subject(resource_type, subject_type, subject_id)`，用于“某主体在某类资源上的全部授权”反查

约定：

- **物理删除**，全量替换；不使用 `del_flag`，避免唯一索引与历史行冲突。
- 不存 `version`；并发放弃由资源聚合本身的版本 CAS 或模块行锁保证（文档已有 `Version`，流程定义有版本）。
- 不存“拒绝”行；不存优先级；同一主体同一资源只有一行，动作位取并集。

### 5.2 动作位规范

- 动作位是 `long` 掩码，按资源类型独立定义，**位一旦分配不得复用**。
- 删除动作时只从描述符移除，旧数据由“资源类型下线清理”处理；项目未发布阶段无需兼容。
- 通用动作位定义：

| 资源类型 | 动作位 | 含义 |
| --- | --- | --- |
| `document` | `1 << 0` View | 查看/预览 |
| `document` | `1 << 1` Download | 下载 |
| `document` | `1 << 2` Edit | 编辑；发布/归档复用此位 |
| `document` | `1 << 3` Delete | 删除/移入回收站 |
| `document` | `1 << 4` Share | 创建分享 |
| `workflow:definition` / `workflow:category` | `1 << 0` Start | 发起 |
| `ai:knowledge` | `1 << 0` Query | 检索/问答引用 |
| `ai:knowledge` | `1 << 1` Read | 读取知识文档内容 |
| `ai:knowledge` | `1 << 2` Edit | 维护知识文档（上传/重解析/删除文档） |
| `ai:knowledge` | `1 << 3` Manage | 管理知识库本体（改名/换模型/启停/删除/授权） |

### 5.3 并发与替换语义

- `ReplaceAsync` 在事务内 `DELETE` 后 `INSERT`，由模块命令标 `ITransactionalCommand`。
- 模块在调用前锁住资源行（文档 `GetForUpdateAsync`、流程定义/分类锁），并校验资源版本；服务本身不持有业务版本。
- 同一资源的并发保存由“资源行锁 + 版本 CAS”串行化；服务侧唯一索引兜底重复主体。
- 保存时做主体存在性与启用校验（角色/部门/用户），复用 `ISystemDirectory.GetEnabled*IdsAsync`。

---

## 6. 契约设计

### 6.1 描述符与常量

```csharp
namespace MudAdmin.Api.Contracts.Security;

public static class ResourceGrantSubjects
{
    public const int Everyone = 1;
    public const int User = 2;
    public const int Dept = 3;
    public const int Role = 4;
}

/// <summary>授权模式：Additive=授权是加法；Restrictive=一旦配置就只允许被授权主体。</summary>
public enum ResourceGrantMode
{
    Additive = 0,
    Restrictive = 1
}

/// <summary>部门主体匹配方式。</summary>
public enum ResourceDeptMatch
{
    Exact = 0,
    SelfAndAncestors = 1
}

/// <summary>单个动作未命中授权时的兜底。</summary>
public enum ResourceActionFallback
{
    None = 0,
    DataScope = 1,
    Everyone = 2,
    ModulePolicy = 3
}

public sealed record ResourceActionDescriptor(
    long Bit,
    string Code,
    string Name,
    ResourceActionFallback Fallback);

public sealed record ResourceAccessDescriptor(
    string ResourceType,
    string DisplayName,
    IReadOnlyList<ResourceActionDescriptor> Actions,
    IReadOnlyList<int> AllowedSubjects,
    ResourceGrantMode GrantMode,
    ResourceDeptMatch DeptMatch,
    bool OwnerBypass,
    bool SupportsInheritance,
    string ManagePermissionCode);

public sealed record ResourceGrantItem(int SubjectType, long SubjectId, long Actions);

public sealed record ResourceGrantTarget(string ResourceType, long ResourceId);

public sealed record ResourceAccessContext(
    long? UserId,
    bool IsSuperAdmin,
    IReadOnlyCollection<long> RoleIds,
    long? DeptId,
    IReadOnlyCollection<long> DeptChainIds,
    long? OwnerId);

/// <summary>批量求值结果：Configured=目标集合内存在任何授权行；Granted=命中且动作位包含请求动作。</summary>
public sealed record ResourceGrantDecision(
    bool Configured,
    bool Granted,
    long GrantedActions);
```

说明：

- `GrantMode` 是统一内核的关键：文档/AI 用 `Additive`，流程发起范围用 `Restrictive`。
- `DeptMatch` 默认统一为 `SelfAndAncestors`（授予某部门时包含下级部门用户），文档也采用该语义；如某模块确需“仅本部门”，显式声明 `Exact`。
- `Fallback = ModulePolicy` 表示由模块策略解析（例如流程的 `UnconfiguredPolicy` 配置项）。
- `OwnerBypass` 仅对“有明确所有者”的资源生效；流程定义没有业务所有者，置 `false`。

### 6.2 服务端口

```csharp
public interface IResourceGrantService
{
    /// <summary>读取某资源的直接授权（不含继承），用于编辑回显。</summary>
    Task<IReadOnlyList<ResourceGrantItem>> ListAsync(
        string resourceType, long resourceId, CancellationToken ct = default);

    /// <summary>全量替换某资源的直接授权；调用方负责事务与资源版本校验。</summary>
    Task ReplaceAsync(
        string resourceType, long resourceId,
        IReadOnlyList<ResourceGrantItem> items, CancellationToken ct = default);

    /// <summary>资源删除/彻底删除时清理授权行（批量）。</summary>
    Task DeleteAsync(
        string resourceType, IReadOnlyCollection<long> resourceIds, CancellationToken ct = default);

    /// <summary>资源复制/版本迁移时复制直接授权（不含继承）。</summary>
    Task CopyAsync(
        string resourceType, long sourceResourceId, long targetResourceId,
        CancellationToken ct = default);

    /// <summary>批量求值：返回每个资源在指定动作上的判定（含继承）。</summary>
    Task<IReadOnlyDictionary<long, ResourceGrantDecision>> EvaluateAsync(
        ResourceAccessDescriptor descriptor,
        IReadOnlyCollection<long> resourceIds,
        ResourceAccessContext context,
        long actionBit,
        CancellationToken ct = default);

    /// <summary>
     /// 返回当前主体在指定动作上被显式授权的资源 ID 集合（数组：直接用于 FreeSql IN 表达式）。
     /// 仅用于 SupportsInheritance=false 的资源做列表过滤；有继承时用 EvaluateAsync。
     /// 实现内部委托 EvaluateAsync，不复制主体匹配逻辑。
     /// </summary>
    Task<long[]> GetGrantedResourceIdsAsync(
        ResourceAccessDescriptor descriptor,
        ResourceAccessContext context,
        long actionBit,
        CancellationToken ct = default);
}
```

### 6.3 继承解析

```csharp
public interface IResourceGrantInheritanceResolver
{
    /// <summary>支持的资源类型。</summary>
    string ResourceType { get; }

    /// <summary>
    /// 批量解析资源的继承目标（含自身），可跨资源类型。
    /// 流程定义返回：自身 + 所属分类 + 分类祖先；顺序无关，服务内部去重。
    /// </summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<ResourceGrantTarget>>> ResolveTargetsAsync(
        IReadOnlyCollection<long> resourceIds, CancellationToken ct = default);
}
```

要点：

- 继承只做“向上取并集”，不做覆盖/优先级；与现有流程发起范围一致。
- 解析必须**批量**实现，禁止在循环里逐资源查库；流程模块可复用现有 `GetEffectiveForDefinitionsAsync` 的批量查询逻辑。
- `ResourceType` 与描述符一一对应；一个模块可以注册多个解析器（定义、分类）。

### 6.4 描述符目录与启动校验

```csharp
public interface IResourceAccessCatalog
{
    IReadOnlyDictionary<string, ResourceAccessDescriptor> Descriptors { get; }
    ResourceAccessDescriptor GetDescriptor(string resourceType);
}
```

- 模块在 `AddMudAdminXxxModule` 中 `services.AddSingleton(descriptor)`。
- 组合根注册 `IResourceAccessCatalog` 单例，只负责构建 `ResourceType → Descriptor` 字典；`ResourceAccessValidationHostedService` 仅做描述符**结构校验**，不解析继承解析器（避免未配置数据库的宿主启动即被迫连库）：
  - `ResourceType` 全局唯一；
  - 同一描述符内 `Bit` 唯一且非 0、`Code` 唯一；
  - `AllowedSubjects` 只包含合法主体类型；
  - `ManagePermissionCode` 非空。
- 结构校验失败直接拒绝启动（与 `ConfigConsistencyValidator` 同级口径）。
- `SupportsInheritance=true` 但模块未注册对应解析器：启动不报错，**首次求值硬失败**（`ResourceGrantService.ResolveTargetsAsync` 抛 `InvalidOperationException`），避免静默退化为只匹配自身。

### 6.5 与 L2 的组合助手

在 `DataPermissionExtensions` 新增“返回谓词”的入口（现有 `ApplyDataPermissionAsync` 保留，避免破坏其他调用方）：

```csharp
/// <summary>
/// 构建数据权限谓词；返回 null 表示当前用户不受数据范围限制
/// （超管 / 全部数据权限 / 无参与角色）。
/// 调用方可将其与所有者、授权 ID 集合做 OR 组合，实现加法授权。
/// </summary>
public static class DataPermissionPredicate
{
    public static Task<Expression<Func<T, bool>>?> BuildAsync<T>(
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        Expression<Func<T, long?>> userIdSelector,
        string? permissionKey = null,
        CancellationToken ct = default) where T : class;
}
```

> 实现时把现有 `ApplyCoreAsync` 的条件构建逻辑抽成“返回表达式”的私有核心；`ApplyDataPermissionAsync` 继续复用该核心并 `.Where(predicate)`，保证行为一致。

同时提供轻量表达式合并助手（内部可复用已有 `ExpressionRebinder`）：

```csharp
public static class PredicateCombinator
{
    public static Expression<Func<T, bool>> Or<T>(
        Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right);
}
```

**语义决策**：L2 数据范围与 L3 资源授权是 **OR（加法）**，不是 AND。依据：

- 文档中心设计文档明确“权限为加法模型：超管、所有者全通；显式 ACL 授予动作权限；未命中时按归属部门的数据权限兜底查看/下载”。
- ACL 的存在意义就是跨部门/跨组织授权；AND 会让跨部门共享永远不生效。
- 写动作（编辑/删除/分享）仍不参与数据范围兜底，只允许所有者或显式授权。

> 修复 P0-1 后，文档的可见性条件变为：`(数据范围谓词) OR (OwnerId = userId) OR (授权资源 ID 命中)`（仅查看/下载动作）；编辑/删除/分享为 `OwnerId = userId OR 授权命中`。

---

## 7. 求值语义

### 7.1 决策顺序

对单资源、单动作：

```
1. 超管 → 允许（全部动作）
2. 资源有所有者且 OwnerBypass 且 OwnerId == 当前用户 → 允许（全部动作）
3. 解析目标集合：自身 + 继承目标（若 SupportsInheritance）
4. 查询目标集合内的授权行，按主体匹配：
   - Everyone：命中
   - User：SubjectId == userId
   - Role：RoleIds.Contains(SubjectId)
   - Dept：DeptMatch == Exact ? SubjectId == DeptId : DeptChainIds.Contains(SubjectId)
5. mask = 所有命中行的 actions 按位或
6. 请求动作位命中 mask → 允许
7. 未命中：
   - Restrictive 且目标集合存在任何授权行 → 拒绝
   - Additive 或 Restrictive 无授权行 → 按该动作的 fallback：
       DataScope → 交由模块叠加 L2 谓词判定
       Everyone  → 允许
       ModulePolicy → 模块策略解析（如流程 UnconfiguredPolicy）
       None      → 拒绝
```

### 7.2 加法与限制模式

| 模式 | 语义 | 适用 |
| --- | --- | --- |
| `Additive` | 授权行只“增加”可见性；未命中仍可走数据范围兜底 | 文档中心、AI 知识库 |
| `Restrictive` | 一旦目标集合存在授权行，只有被授权主体可用；无授权行才走兜底 | 流程发起范围 |

流程的关键行为必须保持不变：

- 定义或任一祖先分类存在发起范围行 → 只有命中主体可发起；
- 定义与所有祖先分类都没有行 → 按 `WorkflowStartScopeOptions.UnconfiguredPolicy` 决定 `AdminOnly` 或 `Everyone`；
- 分类继承是并集，不做最近优先覆盖。

### 7.3 兜底矩阵

| 资源类型 | 动作 | 模式 | 未命中兜底 | 所有者放行 |
| --- | --- | --- | --- | --- |
| `document` | View | Additive | DataScope | 是 |
| `document` | Download | Additive | DataScope | 是 |
| `document` | Edit / Delete / Share | Additive | None | 是 |
| `workflow:*` | Start | Restrictive | ModulePolicy（AdminOnly/Everyone） | 否 |
| `ai:knowledge` | Query / Read | Additive | DataScope | 是 |
| `ai:knowledge` | Edit / Manage | Additive | None | 是 |

### 7.4 与 L1/L2 的组合

- **L1**：控制器仍用 `[RequirePermission]`；不把功能权限塞进资源授权表。
- **L2**：列表查询用 `DataPermissionPredicate.BuildAsync` 得到谓词，再与“所有者/授权 ID”做 OR；单资源检查用同一谓词 `AnyAsync`。
- **L3**：`IResourceGrantService` 只负责授权行与主体匹配，不执行数据范围查询。
- 三者组合后的读路径：

```csharp
// 读动作（View/Download）：可见性 = 数据范围 OR 所有者 OR 资源授权
var userId = currentUser.UserId
    ?? throw new NotLoginException();    // 防御：未登录不得走“无限制”分支

var scope = await DataPermissionPredicate.BuildAsync<Document>(
    currentUser, dataScope, a => a.OwnerDeptId, a => a.OwnerId, "document:list", ct);

if (scope is null)                       // 数据范围不受限
{
    return fsql.Select<Document>();
}

var grantIds = await grantService.GetGrantedResourceIdsAsync(
    DocumentAccess.Descriptor, ctx, DocumentAccess.View, ct);

var predicate = PredicateCombinator.Or<Document>(
    a => a.OwnerId == userId || grantIds.Contains(a.Id),
    scope);

return fsql.Select<Document>().Where(predicate);
```

> 写动作（Edit/Delete/Share）不叠加数据范围，条件为 `OwnerId == userId || grantIds.Contains(Id)`；不要复用读路径的 `scope == null` 放行分支。

### 7.5 主体上下文构建

新增 `ResourceAccessContextFactory`（建议放 `MudAdmin.Infrastructure.Abstractions` 或组合根）：

- 输入：`ICurrentUser`、`ISystemDirectory`、描述符。
- 输出：`ResourceAccessContext`。
- 角色/部门/部门链必须实时读取目录（`GetUserRoleIdsAsync`、`GetUserDeptIdAsync`、`GetDeptChainAsync`、`GetEnabledDeptIdsAsync`），不直接信任 `LoginUser.Roles` 的快照。
- 同一请求内按描述符缓存上下文（`Scoped` 实例 + 字段缓存），避免列表求值重复查目录。
- 描述符不允许 `Dept` 主体时，跳过部门链查询；不允许 `Role` 主体时，跳过角色查询。

---

## 8. 新模块接入范式（扩展能力重点）

### 8.1 接入八步

1. **定义资源类型**：`<模块>:<资源>`，小写、冒号分隔、全局唯一，例如 `crm:customer`、`bill:template`。
2. **定义动作位**：为每个动作分配稳定 bit，写中文名与兜底策略；发布后不复用位。
3. **注册描述符**：在模块装配方法中 `services.AddSingleton(descriptor)`。
4. **实现访问壳**：模块内 `XxxAccessChecker` / `XxxAuthorizer`，只做“超管 → 所有者 → 授权 → 兜底”的组合，不直接写授权表。
5. **暴露读写端点**：`GET/PUT .../grants`，挂 `[RequirePermission]` 与 `[OperLog]`；保存命令标 `ITransactionalCommand`。
6. **前端挂载组件**：页面引入 `<ResourceGrantEditor>`，传 `resourceType` / `resourceId` / `load` / `save`。
7. **补种子与目录**：新增按钮权限码写入模块 `IInstallSeedContributor`；更新 `ContractTests` 权限目录基线。
8. **补测试**：描述符校验、主体匹配、兜底、继承、前端组件。

> 不需要改内核、不需要建表、不需要新增映射、不需要改 `IResourceGrantService`。

### 8.2 示例代码

```csharp
// Application/FooResourceAccess.cs
public static class FooResourceAccess
{
    public const string ResourceType = "foo:bar";

    public static readonly ResourceAccessDescriptor Descriptor = new(
        ResourceType: ResourceType,
        DisplayName: "Foo 资源",
        Actions:
        [
            new ResourceActionDescriptor(1 << 0, "view", "查看", ResourceActionFallback.DataScope),
            new ResourceActionDescriptor(1 << 1, "manage", "管理", ResourceActionFallback.None)
        ],
        AllowedSubjects:
        [
            ResourceGrantSubjects.User,
            ResourceGrantSubjects.Dept,
            ResourceGrantSubjects.Role
        ],
        GrantMode: ResourceGrantMode.Additive,
        DeptMatch: ResourceDeptMatch.SelfAndAncestors,
        OwnerBypass: true,
        SupportsInheritance: false,
        ManagePermissionCode: "foo:bar:permission:set");
}

// FooModule.cs
services.AddSingleton(FooResourceAccess.Descriptor);
```

```csharp
// Persistence/FooAccessChecker.cs
public sealed class FooAccessChecker(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IResourceGrantService grants,
    ResourceAccessContextFactory contextFactory)
{
    public async Task<ISelect<Foo>> ApplyVisibilityAsync(LoginUser user, CancellationToken ct)
    {
        if (user.IsSuperAdmin)
        {
            return fsql.Select<Foo>();
        }

        var userId = user.UserId ?? throw new NotLoginException();
        var descriptor = FooResourceAccess.Descriptor;

        var scope = await DataPermissionPredicate.BuildAsync<Foo>(
            currentUser, dataScope, a => a.OwnerDeptId, a => a.OwnerId, "foo:bar:list", ct);
        if (scope is null)
        {
            return fsql.Select<Foo>();
        }

        var context = await contextFactory.CreateAsync(descriptor, ct);
        var grantIds = await grants.GetGrantedResourceIdsAsync(
            descriptor, context, actionBit: 1 << 0, ct);

        var predicate = PredicateCombinator.Or<Foo>(
            a => a.OwnerId == userId || grantIds.Contains(a.Id),
            scope);

        return fsql.Select<Foo>().Where(predicate);
    }
}
```

### 8.3 命名与种子规则

- 资源类型：`<module>:<resource>`；同一模块多资源用不同后缀（`workflow:definition`、`workflow:category`）。
- 动作码：小写英文，模块内唯一；前端仅用于展示与埋点，不参与鉴权。
- 管理权限码：建议 `<module>:<resource>:permission:set`；必须真实存在于菜单/按钮种子与权限目录基线。允许同一模块的多个资源类型复用同一管理权限码（如流程定义/分类共用 `workflow:definition:scope`）。
- 菜单 ID 段：新模块菜单从 `1761400000000020000` 起；字典 `1761602000000000000` 起；参数 `1761700000000000100` 起；演示数据 `1761900000000000000~1761900000000000099`。
- 授权端点统一命名 `.../grants`，避免各模块叫 `permissions` / `start-scope` / `acl`。

### 8.4 接入检查清单

- [ ] `ResourceType` 全局唯一，已加入描述符目录。
- [ ] 动作位、动作码唯一，兜底策略明确。
- [ ] 主体类型与部门匹配方式明确。
- [ ] 加法/限制模式明确，测试覆盖“有授权行但未命中”的分支。
- [ ] 所有者放行与写动作兜底明确。
- [ ] 管理权限码已入种子与契约基线。
- [ ] 读写端点有 `[RequirePermission]` 与 `[OperLog]`。
- [ ] 前端组件具备编辑/只读两种状态。
- [ ] 单测覆盖所有主体类型与继承（如有）。

---

## 9. 三个模块的改造

### 9.1 文档中心

**描述符**

- `ResourceType = "document"`
- 动作：View / Download / Edit / Delete / Share；发布/归档复用 Edit。
- `GrantMode = Additive`，`OwnerBypass = true`，`DeptMatch = SelfAndAncestors`，`SupportsInheritance = false`。
- 兜底：View/Download = DataScope，其余 = None。

**后端改动**

- 删除 `DocumentPermission` 实体、`DocumentPermissionSubjects`、`document_permission` 映射、`ReplacePermissionsAsync`、`SetDocumentPermissionsCommand` 及对应 Validator/DTO。
- 文档彻底删除（Purge）时调用 `IResourceGrantService.DeleteAsync("document", ids)` 清理授权，避免孤儿行。
- `DocumentAccessChecker` 改为组合：超管 → 所有者 → `IResourceGrantService` → 数据范围谓词（OR）。
- 保留 `DocumentActions` 字符串常量到动作位的映射（View/Download/Edit/Delete/Share），调用点无需全部改成 bit；Publish/Archive 继续映射到 Edit 位。
- 列表/详情/预览/下载/回收站/统计统一走同一个可见性条件，避免 IDOR。
- 公开分享走分享码校验，不受资源授权影响；分享创建仍要求 Share 动作。

**前端改动**

- `views/document/permission/permission-modal.vue` 改为 `ResourceGrantEditor` 的薄封装。
- `views/document/permission/index.vue` 保留列表与入口，删除内部主体选择/去重/动作渲染逻辑。
- 权限码继续使用 `document:permission:set`。

### 9.2 流程模板

**描述符**

- `ResourceType = "workflow:definition"` 与 `"workflow:category"`，两个描述符，动作都只有 Start。
- `GrantMode = Restrictive`，`OwnerBypass = false`，`DeptMatch = SelfAndAncestors`，`SupportsInheritance = true`。
- 兜底：`ModulePolicy`，由 `WorkflowStartScopeOptions.UnconfiguredPolicy` 解析为 `AdminOnly`（None）或 `Everyone`。

**后端改动**

- 删除 `FlowStartScope`、`FlowStartScopeLock`、`FlowStartScopeTarget/Subject/Rules`、`flow_start_scope` 映射、仓储与保存命令。
- 生命周期改造：
  - 流程定义删除 → `IResourceGrantService.DeleteAsync("workflow:definition", ids)`；
  - 流程分类删除 → `DeleteAsync("workflow:category", [categoryId])`；
  - 流程定义复制/版本迁移 → `CopyAsync("workflow:definition", sourceId, targetId)`；
  - 演示种子中的 `FlowStartScope` 写入改为通过统一服务写入 `Everyone + Start` 授权。
- 新增 `WorkflowStartScopeInheritanceResolver`：批量返回“定义 + 所属分类 + 分类祖先”（复用现有 `FlowCategory.ParseAncestors` 与批量查询）。
- `WorkflowStartAuthorizer` 保留为策略壳：
  - 超管直接放行；
  - 用 `IResourceGrantService.EvaluateAsync` 批量求值候选定义；
  - 无任何授权行时按 `UnconfiguredPolicy` 兜底；
  - 角色/部门链继续通过 `ISystemDirectory` 实时读取。
- `WorkflowStartScopeOptions` 与配置清单保留；`WorkflowModule` 注册描述符与继承解析器。

**前端改动**

- `start-scope-modal.vue` 改为 `ResourceGrantEditor` 的薄封装；保留“分类继承只读展示”和“未配置策略提示”。
- 管理权限码沿用现有 `workflow:definition:scope`（当前定义与分类发起范围端点共用该码），写入两个描述符的 `ManagePermissionCode`。

### 9.3 AI 知识库

**描述符**

- `ResourceType = "ai:knowledge"`
- 动作：Query / Read / Edit / Manage（Query=检索/问答引用，Read=读取原文，Edit=维护知识文档，Manage=管理知识库本体）。
- `GrantMode = Additive`，`OwnerBypass = true`，`DeptMatch = SelfAndAncestors`，`SupportsInheritance = false`。
- 兜底：Query/Read = DataScope，Edit/Manage = None。

**后端改动**

- 列表/详情：在现有 `ApplyDataPermissionAsync` 基础上 OR 所有者与授权 ID，修复“只能按部门可见”的限制。
- **子资源统一收口（评审补充）**：`GetAiKnowledgeDocumentsQuery` 及上传/重解析/删除等子资源用例，必须先按 `ai:knowledge` 的同一可见性规则校验知识库可见（Query/Read/Edit），再执行；文档上传/重解析/删除校验 `edit` 位，修复当前只校验“知识库存在”的越权读写。
- `AiCitationAccessChecker`：在现有“知识库启用 + 文档就绪 + Agent 版本绑定”条件上，叠加用户对知识库的 `Query/Read` 授权；无授权且不在数据范围内的引用必须过滤掉。
- `AiKnowledgeContentReader`：保留“已发布 + 启用 + 文档就绪”条件，再叠加当前用户对知识库的 `Read` 授权。
- 新增按钮权限码 `ai:knowledge:permission:set`，写入 `AiKnowledge` 安装种子与权限目录基线。
- 知识库删除/停用时，同事务或事件清理 `sys_resource_grant` 中对应行（`DeleteAsync("ai:knowledge", ids)`，避免孤儿授权）。

**前端改动**

- `views/system/ai-knowledge/index.vue` 增加“设置权限”入口，挂 `ResourceGrantEditor`。
- 知识库详情抽屉展示当前授权摘要（只读）。

### 9.4 公共变更

- `DataPermissionExtensions` 新增谓词构建入口；现有 `ApplyDataPermissionAsync` 保留。
- `PredicateCombinator` 放 `MudAdmin.Infrastructure.Abstractions`，供模块 OR 组合。
- 新增 `ResourceAccessContextFactory`，统一实时主体解析与请求内缓存。
- 删除旧 ACL/发起范围实现后，同步清理相关测试、契约基线、前端测试。

---

## 10. 前端统一组件

### 10.1 组件契约

```ts
export interface ResourceGrantItem {
  subjectType: number; // 1 全员 / 2 用户 / 3 部门 / 4 角色
  subjectId: string;
  actions: string; // long 以字符串传输，避免精度丢失
}

export interface ResourceAccessDescriptor {
  resourceType: string;
  displayName: string;
  actions: Array<{
    bit: string;
    code: string;
    name: string;
    fallback: 'None' | 'DataScope' | 'Everyone' | 'ModulePolicy';
  }>;
  allowedSubjects: number[];
  grantMode: 'Additive' | 'Restrictive';
  deptMatch: 'Exact' | 'SelfAndAncestors';
  ownerBypass: boolean;
  supportsInheritance: boolean;
  managePermissionCode: string;
}
```

组件 props：

| prop | 说明 |
| --- | --- |
| `descriptor` | 描述符，由 `useResourceGrantSchema(resourceType)` 获取 |
| `resourceId` | 资源主键 |
| `resourceLabel` | 弹窗标题展示 |
| `load` | `() => Promise<ResourceGrantItem[]>` |
| `save` | `(items: ResourceGrantItem[]) => Promise<void>` |
| `inherited` | 可选，只读继承分组（流程分类） |
| `policyHint` | 可选，兜底策略提示文案 |

行为：

- 主体行：按 `allowedSubjects` 渲染用户/部门/角色/全员；用户与部门复用现有选择器。
- 动作列：按 `descriptor.actions` 动态渲染 Checkbox，支持“全选”。
- 校验：同一 `subjectType + subjectId` 不可重复；未选择主体不可保存。
- 只读：`hasAccessByCodes([descriptor.managePermissionCode])` 为 false 时隐藏保存按钮并禁用编辑。
- 关闭前 diff：复用 `useBeforeCloseDiff`，避免误关丢失编辑。
- 保存成功 `emit('reload')`。

### 10.2 页面接入

```vue
<ResourceGrantEditor
  :descriptor="descriptor"
  :resource-id="row.id"
  :resource-label="row.name"
  :load="() => documentGrants(row.id)"
  :save="(items) => saveDocumentGrants(row.id, items)"
/>
```

### 10.3 交互约束

- 组件不参与鉴权，只做展示与编辑；后端仍逐请求校验。
- 描述符拉取失败时显示错误态，不渲染空白表单。
- `actions` 使用字符串传输，避免 `long` 在前端精度丢失；提交时转回 long。
- 继承区只读，不允许在子资源上覆盖父级授权（与现有流程语义一致）。

---

## 11. API 设计

### 11.1 通用描述符端点

| 方法 | 路径 | 说明 | 权限 |
| --- | --- | --- | --- |
| GET | `/system/resource-access/schema/{resourceType}` | 返回描述符，供前端渲染 | 登录即可 |

- 放宿主的通用控制器（`MudAdmin.Api/Controllers/ResourceAccessCatalogController.cs`），只读、无敏感数据。
- 纳入 OpenAPI `system` 分组，避免 ContractTests 分组覆盖失败。
- 不提供通用写端点；写授权保留在各模块，确保 `[RequirePermission]`、`[OperLog]` 与权限目录可见。

### 11.2 模块写端点

| 模块 | 方法 | 路径 | 权限 |
| --- | --- | --- | --- |
| 文档 | GET/PUT | `/document/{id}/grants` | `document:permission:set` |
| 流程定义 | GET/PUT | `/workflow/definition/{id}/grants` | `workflow:definition:scope` |
| 流程分类 | GET/PUT | `/workflow/category/{id}/grants` | `workflow:definition:scope` |
| AI 知识库 | GET/PUT | `/ai/knowledge/{id}/grants` | `ai:knowledge:permission:set` |

- PUT 请求体：`{ items: ResourceGrantItem[] }`。
- 保存命令：`ITransactionalCommand`；先锁资源行、校验版本与主体启用状态，再 `ReplaceAsync`。
- 只有超管或资源所有者（若 `OwnerBypass`）可管理授权；规则放模块策略壳，不放内核。

### 11.3 DTO

```csharp
public sealed class ResourceGrantItemBo
{
    public int SubjectType { get; set; }
    public long SubjectId { get; set; }
    public long Actions { get; set; }
}

public sealed class SaveResourceGrantsBo
{
    /// <summary>资源版本（有版本 CAS 的模块必填；无版本资源传 0 表示不校验）。</summary>
    public int Version { get; set; }
    public IReadOnlyList<ResourceGrantItemBo> Items { get; set; } = [];
}

public sealed class ResourceGrantItemVo
{
    public int SubjectType { get; set; }
    public long SubjectId { get; set; }
    public long Actions { get; set; }
}

public sealed class ResourceGrantConfigVo
{
    public string ResourceType { get; set; } = "";
    public long ResourceId { get; set; }
    public IReadOnlyList<ResourceGrantItemVo> Items { get; set; } = [];
    public IReadOnlyList<ResourceGrantInheritedGroupVo> Inherited { get; set; } = [];
}
```

### 11.4 错误与审计

- 无管理权：`NotPermissionException` → 403（HTTP 200 + 业务码，沿用现有全局过滤器）。
- 资源不存在/已删除：`DomainException`（601）或 404 口径按模块现状。
- 并发冲突：资源版本 CAS 失败 → `ConcurrencyConflictException`（409）。
- 授权保存必须 `[OperLog]`：`Action = "设置资源权限"`，`Target` 按模块填写，记录主体数量与动作摘要，不记录完整主体列表。

---

## 12. 缓存、审计与可观测

- **v1 不做授权行缓存**：授权表有唯一索引与主体反查索引，规模可控；先保证正确性。
- **请求内缓存**：`ResourceAccessContextFactory` 对角色、部门、部门链做 Scoped 缓存，避免列表求值重复查目录。
- **未来缓存**：如授权行成为热点，按 `rg:{resourceType}` 缓存“某主体的授权 ID 集合”，`ReplaceAsync` 后精确失效；不做全局清除。
- **审计**：授权保存进操作日志；授权结果不落日志（避免敏感主体信息扩散），只记录拒绝原因码。
- **可观测**：授权求值可加 `Activity` 标签（resourceType、action、matched=true/false），默认采样关闭，不加日志噪音。

---

## 13. 测试与门禁

### 13.1 后端单元测试

- 主体匹配：User / Dept（两种 `DeptMatch`）/ Role / Everyone。
- 加法模式：未命中 + DataScope 兜底通过；未命中 + None 拒绝；命中但动作位不包含 → 拒绝。
- 限制模式：存在授权行且未命中 → 拒绝；无授权行 + Everyone → 允许；无授权行 + None → 拒绝。
- 继承：定义自身、直接分类、祖先分类的并集；批量解析无 N+1。
- 超管/所有者：所有动作放行；`OwnerBypass=false` 时不放行。
- 描述符目录：重复资源类型、重复动作位、重复动作码、继承声明缺解析器均启动失败。
- 数据范围组合：`scope == null` 时不被授权条件收紧；有范围时 OR 组合生效（覆盖 P0-1 回归）。

### 13.2 模块测试

- 文档：跨部门用户被 ACL 授权后可查看/下载；无授权且不在范围时不可见；写动作只认所有者/授权；回收站与统计口径一致。
- 流程：定义/分类/祖先分类三种配置下的发起可见集合；未配置 `AdminOnly` / `Everyone` 两种策略；分类继承保存后下一请求生效。
- AI：知识库授权后列表可见、引用可读；无授权时引用被过滤；停用/删除后授权清理。

### 13.3 门禁

```powershell
dotnet test backend/tests/MudAdmin.ArchTests
dotnet test backend/tests/MudAdmin.ContractTests
dotnet test backend/tests/MudAdmin.UnitTests
dotnet test backend/tests/MudAdmin.Modules.Demo.Tests
dotnet test backend/tests/MudAdmin.Modules.Workflow.Tests
# 离线集成子集按 AGENTS.md 的 filter 执行
```

- `ArchTests`：模块不得引用适配器；共享实体位置合法；映射贡献者完整；无本地时钟。
- `ContractTests`：新增 OpenAPI schema/operation 必须纯增量；权限目录基线更新后审查提交（`./tools/contract-gate.ps1 -UpdateBaseline`）。
  - 本轮会把 `/permissions`、`/start-scope` 统一为 `/grants`，并新增 `ai:knowledge:permission:set`；项目未发布，允许一次性调整基线，但必须在基线 diff 中逐条确认，禁止误删其他模块权限码。
- 前端：

```powershell
pnpm lint
pnpm typecheck
pnpm test:unit
```

### 13.4 前端测试

- `ResourceGrantEditor`：动态动作渲染、主体去重、只读态、继承只读区、保存 payload 精度。
- 文档权限页：跨部门授权后列表刷新。
- 流程发起范围页：分类继承展示与策略提示。
- AI 知识库页：权限入口与保存。

---

## 14. 实施步骤

> 项目未发布，以下均为直接替换；每步完成后跑对应门禁，不保留过渡分支。

### 步骤 1：内核落地

- 新增 `ResourceGrant` 实体与映射、Contracts 端口/描述符/DTO、`IResourceAccessCatalog` 与启动校验、`IResourceGrantService` 实现。
- 新增 `DataPermissionPredicate.BuildAsync` 与 `PredicateCombinator`。
- 补单元测试；暂不接模块。

验收：`ResourceGrant` 表由 CodeFirst 创建；描述符重复可直接拒绝启动；单测覆盖主体匹配与两种模式。

### 步骤 2：文档中心切换

- 删除旧 ACL 实体/表/映射/命令/Validator/DTO。
- 改造 `DocumentAccessChecker` 与列表/详情/统计查询。
- 前端接入 `ResourceGrantEditor`，删除旧弹窗内部逻辑。
- 补跨部门授权回归测试。

验收：文档所有读写路径使用同一可见性条件；跨部门 ACL 生效；旧代码无残留。

### 步骤 3：AI 知识库接入

- 注册描述符与权限码，新增 `/ai/knowledge/{id}/grants`。
- 列表/详情 OR 组合数据范围、所有者、授权。
- `AiCitationAccessChecker` 叠加 `Query/Read` 授权。
- 前端增加设置权限入口。

验收：知识库可按用户/部门/角色共享；引用过滤与授权一致。

### 步骤 4：流程模板切换

- 删除 `FlowStartScope` 相关实体/表/仓储/命令/DTO。
- 新增继承解析器与描述符；改造 `WorkflowStartAuthorizer`。
- 前端 `start-scope-modal` 改为统一组件。
- 补发起范围与继承测试。

验收：定义/分类/祖先分类三种配置行为与现有一致；未配置策略仍生效。

### 步骤 5：清理与收口

- 删除旧表（开发库直接重建；FreeSql AutoSync 不会自动删表，需手工 drop 或重建库）。
- 更新权限目录基线、OpenAPI 基线、前端测试快照。
- 跑全部后端门禁与前端 `lint` / `typecheck` / `test:unit`。
- 更新 `docs/document-management-refactor-plan.md` 与 `docs/workflow-start-permission-plan.md` 中已过时的 ACL/发起范围实现描述，指向本方案。

---

## 15. 风险与应对

| 风险 | 影响 | 应对 |
| --- | --- | --- |
| 加法/限制模式配置错误 | 流程可能对所有人开放，或文档共享失效 | 描述符单测 + 启动校验 + 模块集成测试；`GrantMode` 必须显式声明 |
| 部门匹配语义变化（改为包含下级） | 文档可见范围扩大 | 作为明确决策写入文档；集成测试覆盖直接部门与子部门 |
| 批量求值退化为 N+1 | 列表变慢 | 继承解析强制批量接口；服务按目标集合一次查询；CI 加查询次数断言（可选） |
| 前端 `long` 精度丢失 | 动作位/ID 错误 | 传输层用字符串，提交前转换；组件测试覆盖大整数 |
| 旧表残留 | 开发库出现孤儿表 | 实施步骤明确重建库/手工 drop；不依赖 AutoSync 删表 |
| 权限码目录漂移 | 前端按钮与后端不一致 | `ContractTests` 基线 + `SeedPermissionCoverageTests`；新增码必须入种子 |
| 通用端点绕过模块权限 | 越权管理授权 | 只提供通用只读 schema；写授权保留模块端点 |

---

## 16. 验收标准

- [ ] `sys_resource_grant` 为唯一资源授权表；`document_permission`、`flow_start_scope` 已删除。
- [ ] 三个模块的列表、详情、内容读取、引用过滤都使用统一求值结果。
- [ ] 文档跨部门 ACL 授权可正常访问（P0-1 回归通过）。
- [ ] 流程发起范围在“定义/分类/祖先分类”与“未配置策略”下行为正确。
- [ ] AI 知识库支持按用户/部门/角色共享，引用过滤与授权一致。
- [ ] 新模块接入只需描述符 + 端点 + UI 封装 + 种子，无需改内核（以一个最小示例验证）。
- [ ] 所有写授权端点有 `[RequirePermission]` 与 `[OperLog]`。
- [ ] `ArchTests` / `ContractTests` / `UnitTests` / `Modules.Demo.Tests` / `Modules.Workflow.Tests` / 离线 `IntegrationTests` 全绿。
- [ ] 前端 `pnpm lint`、`pnpm typecheck`、`pnpm test:unit` 全绿。
- [ ] 旧实现相关测试、DTO、弹窗逻辑无残留。

---

## 附录 A：决策记录

| 编号 | 决策 | 理由 |
| --- | --- | --- |
| ADR-01 | 统一表而非每模块一张 ACL 表 | 一套查询、一套 UI、一套测试；孤儿授权易清理 |
| ADR-02 | 描述符声明 `Additive` / `Restrictive` | 文档“加法共享”与流程“限制性发起范围”语义不同，不能拍平 |
| ADR-03 | 部门主体默认 `SelfAndAncestors` | 与流程现有语义一致；授予部门包含下级更符合直觉 |
| ADR-04 | 资源授权与数据范围为 OR | 修复跨部门共享失效；符合“权限加法模型”设计 |
| ADR-05 | 写授权走模块端点，仅 schema 走通用端点 | 保留静态权限码、操作日志与契约可见性 |
| ADR-06 | v1 不缓存授权行 | 当前规模无性能压力，先保证正确性与失效简单 |
| ADR-07 | 共享实体放 Abstractions、映射放 Persistence.FreeSql | 满足模块可引用面；避免模块引用适配器 |
| ADR-08 | 不做老数据迁移 | 项目未发布；开发库重建，减少一次性迁移代码 |

## 附录 B：资源类型与权限码清单

| resourceType | 模块 | 动作 | 模式 | 部门匹配 | 继承 | 管理权限码 |
| --- | --- | --- | --- | --- | --- | --- |
| `document` | DocumentLibrary | view / download / edit / delete / share | Additive | SelfAndAncestors | 否 | `document:permission:set` |
| `workflow:definition` | Workflow | start | Restrictive | SelfAndAncestors | 是 | `workflow:definition:scope` |
| `workflow:category` | Workflow | start | Restrictive | SelfAndAncestors | 是 | `workflow:definition:scope` |
| `ai:knowledge` | AiKnowledge | query / read / edit / manage | Additive | SelfAndAncestors | 否 | `ai:knowledge:permission:set` |

> 若现有流程权限码命名不同，以实际种子为准，但必须保持“一个资源类型一个管理权限码”，并写入描述符。
