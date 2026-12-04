# AI 知识库缺陷修复与功能完善方案

> 状态：已评审（v2，2026-12-04 代码核对后修订）  
> 评审视角：产品经理（问题真实性/必要性/业务闭环）、系统架构师（前后端闭环/分层兼容）、高级程序员（重复与冗余）、质量保障（可测试性）  
> 范围：`backend/modules/MudAdmin.Modules.AiKnowledge`、`backend/framework/MudAdmin.Api.Contracts/Ai`、`backend/framework/MudAdmin.Ai`、`backend/framework/MudAdmin.Application/System`、`backend/framework/MudAdmin.Persistence.FreeSql`、`frontend/admin`、`frontend/home`、`frontend/app`、`frontend/packages/ai`、`frontend/packages/core`、`frontend/packages/contracts`  
> 关联：`ai-knowledge-completion-plan.md`、`ai-dialog-multiclient-enhancement-plan.md`、`ai-menu-permission-restructure-plan.md`、`resource-permission-unification-plan.md`  
> 前提：**项目未发布**。允许破坏性调整，不写迁移脚本，不保留旧字段、旧枚举、旧接口兼容；按全新数据库重建验收。

## 1. 结论与目标

### 1.1 结论

知识库的主链路已经完整：创建、文档、索引、向量同步、资源授权、智能体绑定、发布校验、运行时召回、引用阅读、停用与删除都有实现。当前问题不是「缺功能」，而是：

1. **引用状态没有单一事实源**：列表的「已绑定」与删除/换模型校验用了两套口径；
2. **状态变更没有影响面保护**：停用被已发布智能体引用的知识库，会让对话在运行时直接失败；
3. **权限只做到接口层，没有做到行级交互层**：可见但不可编辑的知识库仍然显示可点击按钮；
4. **知识库与智能体只有数据耦合，没有配置与治理闭环**：没有发布体检、召回测试、健康度、双向跳转；
5. **业务端与移动端只有 AI 对话，没有知识消费能力**：知识库接口默认 admin/pc，引用原文无法在业务端打开。

### 1.2 目标

| 目标 | 说明 |
| --- | --- |
| 正确性 | 引用口径统一；停用/删除/换模型不会造成已发布智能体静默失效 |
| 可治理 | 列表可见失败数与健康度；发布前可体检；召回参数可调试 |
| 可交互 | 行级能力由后端返回，前端不再展示必然 403 的操作 |
| 可消费 | 业务 PC 与移动端可只读浏览授权知识库、查看引用、下载原文 |
| 可复用 | 知识库契约、API、消费逻辑下沉共享包；PC 视图由管理端与业务端共用 |

### 1.3 非目标

- 不做「用户级知识范围覆盖」：本方案不修改 `/ai/chat` 请求契约，不允许终端用户自选知识库子集；知识范围仍由智能体发布快照决定。
- 不做业务端知识治理：不上传、不授权、不配置 Embedding、不重索引（知识贡献作为后续独立需求）。
- 不引入新的向量存储或新的全文检索引擎。
- 不重构统一资源授权体系，只补「行级能力读取」和「引用状态读取」。

### 1.4 评审记录（代码核对后的修订）

对 `backend/modules/MudAdmin.Modules.AiKnowledge`、`MudAdmin.Ai/Chat/MafAiChatClient.cs`、`AiAgentKnowledgeStore.cs`、`AiAgentConfigCodec.cs`、`InstallSeedData.cs` 与前端 `ai-knowledge` / `@mud/ai` 逐段核对后，修订如下：

| 编号 | 评审结论 | 对方案的修订 |
| --- | --- | --- |
| R-1 | P0-1 的现象描述不完整：停用时 `SetAiKnowledgeStatusCommand` 会**清空资源授权**（`grants.DeleteAsync`），普通用户因 `ReadBit` 不可见直接返回空检索，表现为「静默无命中」；只有管理员/所有者才会触发 `知识库不可用` 异常。根因是「停用清授权 + 运行期强校验」叠加。 | ① 停用/删除阻断规则改为唯一事实源（见 4.1.2）；② **停用不再清理授权**，改为保留授权、由状态位阻断运行期使用，重新启用即恢复；③ 运行期不可用改为按无命中策略降级（见 4.3.2），发布体检只是提前提示，不再是唯一防线。 |
| R-2 | 原方案「删除时清理草稿/归档引用」会**破坏不可变版本历史**：归档版本是发布快照，回滚会从归档版本复制知识引用；清理后回滚会静默丢失知识绑定。 | 删除改为：`PublishedCount > 0` 或 `DraftCount > 0` 时阻断；仅 `ArchivedCount > 0` 时允许删除且**不清理归档引用**（历史快照保留原 ID，回滚后发布校验会明确报「知识库不存在」）。草稿引用由用户显式丢弃草稿，不做隐式清理。 |
| R-3 | 原方案发布体检与 `PublishSysAiAgentCommandHandler` 会**重复实现同一套校验**，形成两套事实源。 | 抽取 `AiAgentPublishValidator`（Application 层，依赖 Contracts 端口），发布命令与体检端点共用；体检返回 `Blocking / Warning / Pass`，只有 `Blocking` 阻止发布。 |
| R-4 | 绑定授权只在草稿保存/发布校验不够：`RollbackSysAiAgentCommand` 也会复制知识引用。 | `EnsureCanBindAsync` 同时接入草稿保存、发布、回滚三个入口；知识库不存在与无权访问统一返回「知识库不存在或无权访问」。 |
| R-5 | 原方案把「引用摘要」与现有 `GetAiKnowledgeReferencesQuery` 拆成两套读取，仍会漂移。 | 引用摘要作为唯一读取口径，列表、详情、引用抽屉、删除/停用校验全部复用 `GetReferenceSummariesAsync`；归档引用一并返回。 |
| R-6 | 业务端下载若沿用 `ai:knowledge:read`，角色只授 `ai:knowledge:apply` 时会出现「能进页面但下载按钮消失」。 | 业务域菜单下同时种 `ai:knowledge:apply` 与 `ai:knowledge:read` 两个按钮，明确二者职责：`apply` 管入口与目录，`read` 管原文下载；管理端沿用现有按钮。 |
| R-7 | 原方案未说明 `CanQuery/CanRead` 与「部门数据范围」的组合方式，易被实现成逐行查询。 | 明确批量实现：Query/Read 用一次 `ApplyVisibilityAsync(bit)` 对当前页 ID 求交集；Edit/Manage 用一次 `GetGrantedResourceIdsAsync` + 所有者 + 管理员；单页固定 4 次批量求值，禁止逐行。 |
| R-8 | `isReferenced` 的两个旧方法还被 `AiKnowledgeContentReader`/`Publish` 间接依赖，需区分「活跃引用」与「任意引用」。 | 保留 `ListPublishedKnowledgeIdsAsync`（原文读取需要），删除 `IsReferencedAsync` / `ListActiveKnowledgeIdsAsync` / `ISysAiAgentRepository.IsKnowledgeReferencedAsync`；新增摘要方法。 |
| R-9 | 原 P2「OSS 孤儿」描述不准确：知识库删除/文档删除当前**完全不删 OSS**；文档中心导入的文件由文档中心持有。 | 仅删除 `SourceDocumentId == 0` 的直传文档 OSS，复用 `IDocumentFileStore.DeleteAsync`（幂等），在删除文档/删除知识库前先收集 OSS ID。 |
| R-10 | 「上传无预校验」需要后端提供限制，而不是前端硬编码扩展名。 | 新增 `GET /ai/knowledge/limits`，返回 `AiRagOptions.MaxDocumentBytes` 与允许扩展名（与索引器实际支持集合同源），上传前校验。 |
| R-11 | **P1-6 不成立**：文档中心已有「导入知识库」入口（`document-knowledge-modal.vue` → `POST /document/{id}/import-knowledge`），知识库只登记 OSS 引用、异步索引。 | 删除「知识库详情只能直接上传」问题与 7.4「文档中心导入」任务，不重复建设；仅保留上传预校验（R-10）。 |

## 2. 现状问题映射

| 编号 | 级别 | 问题 | 本方案对应章节 |
| --- | --- | --- | --- |
| P0-1 | 阻断 | 停用被已发布智能体引用的知识库：停用同时清空授权，普通用户检索静默变为无命中，管理员/所有者则抛「知识库不可用」 | 4.1、4.3 |
| P0-2 | 阻断 | `isReferenced` 只统计启用智能体的活跃版本，删除/换模型却统计全部引用，出现「显示未绑定但删不掉」 | 4.1 |
| P1-1 | 高 | 行级授权与按钮权限不一致，可见但不可编辑的行仍展示编辑/授权/上传 | 4.2 |
| P1-2 | 高 | 召回策略 `auto/always` 行为完全相同，仅 `off` 生效 | 4.3 |
| P1-3 | 高 | 知识无命中时直接短路，模型与工具都不会执行 | 4.3 |
| P1-4 | 高 | 智能体绑定知识库时不校验操作者对该知识库的 Read 权限 | 4.4 |
| P1-5 | 高 | 引用下载按钮不判断 `ai:knowledge:read`，业务端/移动端没有下载能力 | 4.5、4.6 |
| P1-6 | 高 | 文档失败/同步失败只能在详情抽屉看到（文档中心导入入口已存在，不重复建设） | 4.6 |
| P2 | 中 | 无重名校验、OSS 孤儿文件、详情抽屉切换不刷新、换模型影响提示不足、上传无预校验、知识库选项固定 200 条 | 4.7 |

## 3. 设计原则

1. **资产分离、使用融合**：知识库继续是独立资产与独立授权对象；智能体只保存引用关系。不合并页面、不把知识库 CRUD 搬进智能体弹窗。
2. **引用状态单一事实源**：以「草稿引用数 / 已发布引用数 / 归档引用数」替代单一布尔 `isReferenced`，所有停用、删除、换模型、列表展示都读同一份摘要。
3. **行级能力后端裁决**：后端在列表/详情返回 `CanQuery / CanRead / CanEditDocuments / CanManage`，前端只负责展示；菜单权限码继续作为粗粒度入口门禁。
4. **召回语义显式化**：删除语义重叠的 `auto/always`，改为「知识检索开启/关闭」+「无命中严格模式」两个独立配置。
5. **治理与消费分面**：管理端治理接口保持 admin/pc；新增业务端只读消费接口，单独 `[ClientAccess]`、单独权限码、单独访问路径。
6. **共享层只共享契约与逻辑**：`@mud/contracts/ai` 放类型，`@mud/core/ai` 放 API 与状态机；PC 视图由管理端与业务端共用，移动端只复用契约与逻辑，不复用 antdv 视图。
7. **按全新库验收**：允许改枚举、删字段、重刷 OpenAPI / permissions 基线；不写数据迁移与兼容分支。

## 4. 详细方案

### 4.1 引用生命周期与状态机（P0）

#### 4.1.1 数据与端口

不新增表。引用关系的唯一存储仍是 `AgentKnowledgeRef`，通过 `SysAiAgentVersion` 与 `SysAiAgent` 计算版本状态和智能体状态。

在 `MudAdmin.Api.Contracts/Ai/AiKnowledgeContracts.cs` 增加：

```csharp
public sealed record AiKnowledgeReferenceSummary(
    long KnowledgeId,
    int DraftCount,
    int PublishedCount,
    int ArchivedCount,
    IReadOnlyList<AiAgentVersionReference> PublishedReferences,
    IReadOnlyList<AiAgentVersionReference> DraftReferences,
    IReadOnlyList<AiAgentVersionReference> ArchivedReferences);
```

扩展 `IAiAgentKnowledgeStore`：

```csharp
Task<IReadOnlyDictionary<long, AiKnowledgeReferenceSummary>> GetReferenceSummariesAsync(
    IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
```

删除 `IsReferencedAsync` 与 `ListActiveKnowledgeIdsAsync`（仅服务于旧 `isReferenced` 语义，项目未发布，不保留）；同步删除 `ISysAiAgentRepository.IsKnowledgeReferencedAsync` 及其实现（当前仅测试引用）。**不提供**「清理归档引用」的方法：版本历史是不可变快照，删除知识库时归档引用原样保留。

实现放在 `Persistence.FreeSql/Persistence/Repositories/AiAgentKnowledgeStore.cs`：

- 一次查询 `AgentKnowledgeRef` + `SysAiAgentVersion` + `SysAiAgent`，按 `KnowledgeId` 分组；
- `DraftCount`：版本状态为 `Draft`；
- `PublishedCount`：版本状态为 `Published`；
- `ArchivedCount`：版本状态为 `Archived`；
- `PublishedReferences / DraftReferences / ArchivedReferences` 最多各返回 10 条，用于错误提示与跳转；
- 智能体已停用（`SysAiAgent.Status != 0`）的版本仍计入对应版本状态计数，避免"停用智能体后知识库被误删、重新启用即坏"。

#### 4.1.2 状态变更规则

| 操作 | 阻断条件 | 处理 |
| --- | --- | --- |
| 停用知识库 | `DraftCount + PublishedCount > 0` | 拒绝，错误信息列出草稿/已发布引用智能体；前端开关置灰并提示 |
| 删除知识库 | `DraftCount + PublishedCount > 0` | 拒绝；仅 `ArchivedCount > 0` 时允许删除，**保留**归档引用 |
| 更换 Embedding 模型 | `PublishedCount > 0` | 拒绝；草稿/归档引用允许，文档全部重置为 Pending 并重建索引 |
| 启用知识库 | 无 | 允许；授权保留，不需要恢复 |

说明：

- 停用采用「草稿 + 已发布都不允许」，避免「草稿发布时才失败」的延迟暴露；错误信息必须列出智能体名称与版本号，支持前端跳转。
- **删除不修改任何智能体版本**：草稿引用需用户显式丢弃草稿；归档引用属于历史快照，删除知识库后归档版本仍保留原 ID，回滚该版本时发布会明确失败（「知识库不存在或已停用」），不会静默丢失绑定。
- **停用不清理授权**：授权是资产配置，停用是运行状态。运行期统一以 `Status == Enabled` 阻断使用；重新启用后原有授权立即恢复，避免"临时停用导致全员授权丢失"。
- 错误文案统一为「知识库仍被 N 个智能体版本引用（草稿 X / 已发布 Y）：A、B；请先发布或丢弃草稿」，不再使用含糊的「解除引用后才能删除」。

#### 4.1.3 列表与详情返回

`AiKnowledgeVo` 删除 `IsReferenced`，增加：

```csharp
public int DraftReferenceCount { get; set; }
public int PublishedReferenceCount { get; set; }
public int ArchivedReferenceCount { get; set; }
public IReadOnlyList<AiAgentVersionReference> PublishedReferences { get; set; } = [];
```

前端「引用」列展示：

- `发布 N / 草稿 M`；
- 仅有归档引用时显示 `历史 N`；
- 无任何引用显示 `未绑定`。

### 4.2 行级能力与权限（P0）

#### 4.2.1 能力位

在 `AiKnowledgeVo` 增加：

```csharp
public bool CanQuery { get; set; }
public bool CanRead { get; set; }
public bool CanEditDocuments { get; set; }
public bool CanManage { get; set; }
```

判定口径：

| 能力 | 判定 |
| --- | --- |
| `CanQuery` | 管理员、所有者、`QueryBit` 显式授权、部门数据范围 |
| `CanRead` | 管理员、所有者、`ReadBit` 显式授权、部门数据范围 |
| `CanEditDocuments` | 管理员、所有者、`EditBit` 显式授权 |
| `CanManage` | 管理员、所有者、`ManageBit` 显式授权 |

说明：

- `CanQuery / CanRead` 的「部门数据范围」指现有 `DataPermissionPredicate` 的 OR 兜底（与 `AiKnowledgeAccessGuard.ApplyVisibilityAsync` 完全同口径），不是新增规则；
- `CanEditDocuments / CanManage` 不叠加部门范围，避免「部门内可见即可改」的越权；
- `CanManage` 是「改知识库本体 + 授权」的统一门禁，等价于命令侧 `EnsureAsync(ManageBit)`；`CanEditDocuments` 等价于 `EnsureAsync(EditBit)`；
- `CanUpload` 直接复用 `CanEditDocuments`，不新增字段。

#### 4.2.2 批量计算

在 `AiKnowledgeAccessGuard` 增加：

```csharp
Task<IReadOnlyDictionary<long, AiKnowledgeCapabilities>> GetCapabilitiesAsync(
    IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
```

实现要求：

- Query / Read 各用一次 `ApplyVisibilityAsync(bit)` 求可见 ID（含所有者、显式授权、`DataPermissionPredicate`）；
- Edit / Manage 各用一次 `ApplyVisibilityAsync(bit)` 求可见 ID（仅所有者 + 显式授权，不叠加部门数据范围）；
- 管理员直接全部为 true，不查授权；未登录全部为 false；
- 禁止逐行查询，单页固定 4 次批量求值。

`GetAiKnowledgePageQueryHandler` 与 `GetAiKnowledgeQueryHandler` 在 `DecorateAsync` 中调用该能力读取器，填充 VO。

#### 4.2.3 前端行为

管理端列表与详情抽屉改为「权限码 + 行级能力」双门禁：

| 操作 | 展示条件 |
| --- | --- |
| 文档 | `hasAccess('ai:knowledge:document:list') && row.canQuery` |
| 上传/删除/重索引 | `hasAccess('ai:knowledge:document:*') && row.canEditDocuments` |
| 编辑/启停/删除 | `hasAccess('ai:knowledge:edit|status|remove') && row.canManage` |
| 授权 | `hasAccess('ai:knowledge:permission:set') && row.canManage` |
| 下载 | `hasAccess('ai:knowledge:read') && row.canRead` |

不可用操作使用 `disabled` + `Tooltip` 说明原因，而不是点击后返回 403。

### 4.3 召回语义与无命中策略（P0/P1）

#### 4.3.1 配置模型

`AiAgentKnowledgeConfig` 调整为：

```csharp
public sealed record AiAgentKnowledgeConfig(
    bool RecallEnabled = true,
    int TopK = 5,
    double Threshold = 0.2,
    string? NoHitReply = null,
    bool StrictNoHit = false,
    IReadOnlyList<long>? Ids = null,
    string? RerankModelKey = null);
```

- 删除 `Recall` 字符串与 `auto/always/off` 枚举；项目未发布，直接改契约。
- `StrictNoHit` 默认 `false`：无命中时允许模型基于通用知识或工具继续回答。
- 只有 `StrictNoHit = true` 时，`NoHitReply` 才生效并短路模型与工具。

同步修改：

- `AiAgentConfigSchema`：删除 `recall` 枚举，增加 `recallEnabled`（boolean）与 `strictNoHit`（boolean）。
- `AiAgentConfigCodec`：归一化两个布尔值，删除 `auto/always/off` 校验。
- `agent-draft-modal.vue`：召回策略改为「知识检索」开关；新增「无命中严格模式」开关；提示「开启后在未命中时直接回复，不调用模型与工具」。
- 发布快照 JSON 字段变化，按全新库验收，不保留旧快照兼容。

#### 4.3.2 运行时行为

`MafAiChatClient.RetrieveKnowledgeAsync` 调整为：

1. `RecallEnabled = false` 或未绑定知识库：不检索，不注入任何提示。
2. 检索有结果：注入知识上下文与引用。
3. 检索无结果（含权限过滤后为空）：
   - `StrictNoHit = true`：返回 `NoHitReply`（为空则用内置默认文案），短路模型与工具。
   - `StrictNoHit = false`：不短路；注入一条系统提示「未在知识库中检索到相关内容，请基于通用知识回答；如可使用工具请继续」，`Citations` 为空，继续调用模型与工具。
4. **运行期知识不可用**（知识库停用/删除、Embedding 模型停用、维度不一致、向量服务不可用）：
   - 记录 Warning（含 `agentId/agentVersionId/knowledgeIds`），按第 3 条「无命中」处理，**不再向用户抛异常**；
   - `StrictNoHit = true` 的知识专用智能体仍会得到明确话术，混合智能体则继续走模型与工具；
   - 发布体检负责在发布前把这类问题提前暴露，运行期只做降级，避免一次配置漂移击穿整条对话链路。

验收重点：同时挂载知识库与工具的智能体，知识未命中或知识库临时不可用时必须能调用工具。

### 4.4 智能体与知识库融合（P1）

#### 4.4.1 绑定阶段授权校验

新增 Contracts 端口：

```csharp
// MudAdmin.Api.Contracts/Ai/IAiKnowledgeBindingAuthorizer.cs
public interface IAiKnowledgeBindingAuthorizer
{
    Task EnsureCanBindAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
}
```

实现放在 `Modules.AiKnowledge/Application/AiKnowledgeBindingAuthorizer.cs`：

- 对去重后的每个知识库执行 `AiKnowledgeAccessGuard.EnsureAsync(id, ReadBit)`；
- 知识库不存在时返回「知识库不存在或无权访问」。

`SysAiAgentDraftCommandHandler` 在保存草稿前调用该端口；`PublishSysAiAgentCommandHandler` 在发布前再次调用，避免草稿保存后权限被撤销。

#### 4.4.2 发布体检

扩展 `IAiKnowledgeCatalog`：

```csharp
public sealed record AiKnowledgeHealth(
    long KnowledgeId,
    string Name,
    bool Exists,
    bool Enabled,
    bool EmbeddingModelEnabled,
    int EmbeddingDimension,
    int DocumentCount,
    int ReadyDocumentCount,
    int FailedDocumentCount,
    int SyncingDocumentCount);

Task<IReadOnlyList<AiKnowledgeHealth>> GetHealthAsync(
    IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
```

`FindUnavailableAsync` 保留给运行时快速判断，内部可复用 `GetHealthAsync`。

新增发布检查端点：

- `GET /ai/agent/{id}/publish-check`
- 权限：`ai:agent:query`（或 `ai:agent:publish`）
- 返回：`Model / Prompt / Knowledge / Mcp` 四组检查项，每项包含 `Blocking / Warning / Pass` 与说明。

知识库检查规则：

| 状态 | 级别 | 说明 |
| --- | --- | --- |
| 不存在 / 已停用 | Blocking | 无法发布 |
| Embedding 模型停用 / 维度缺失 | Blocking | 无法检索 |
| 就绪文档数为 0 | Warning | 允许发布但提示「当前无可召回文档」 |
| 失败或同步中文档数 > 0 | Warning | 提示「部分文档未完成索引」 |

架构要求：

- 抽取 `AiAgentPublishValidator`（Application 层，只依赖 Contracts 端口），`PublishSysAiAgentCommandHandler` 与体检查询共用，禁止复制校验逻辑；
- 体检只返回诊断，不写库、不改状态；`Warning` 允许继续（前端二次确认），`Blocking` 禁止继续。

前端发布按钮改为「发布检查 → 确认发布」两步；存在 `Blocking` 时不允许继续。

#### 4.4.3 召回测试

新增端点：

- `POST /ai/knowledge/preview`（落地命名，原计划 `retrieval-preview`；OpenAPI 基线按 `preview` 刷）
- 权限：`ai:knowledge:read` + ReadBit
- 请求：

```json
{
  "knowledgeIds": [1, 2],
  "query": "试用期规定是什么？",
  "topK": 5,
  "threshold": 0.2,
  "rerankModelKey": null
}
```

- 响应：候选分段列表（`items`）+ 总耗时（`elapsedMilliseconds`），每项包含 `knowledgeId / knowledgeName / documentId / fileName / chunkId / chunkNo / snippet / score`；`score` 为 RRF 融合分（启用 Rerank 时为重排后的分数）。
- 行为：只做向量 + 关键词 + RRF + 可选重排，不调用大模型、不写会话、不产生引用、不写用量。
- 上限：`question` ≤ 2000 字符，`topK` 1–50，候选总数 ≤ 100。

架构要求：

- 从现有 `AiKnowledgeRetriever` 中抽取内部 `AiKnowledgeCandidateRetriever`，负责向量召回、关键词召回、RRF 融合与 Rerank；
- `AiKnowledgeRetriever` 复用它组装对话上下文；
- 新增 `AiKnowledgePreviewer` 复用它返回预览结果，禁止复制一套召回逻辑。

前端入口：

- 智能体编辑「知识召回」Tab：使用当前草稿的知识库、TopK、阈值、重排模型发起预览；
- 知识库详情抽屉：使用该知识库发起预览；
- 结果以表格/抽屉展示，标注「向量 / 关键词 / 重排」来源与是否过阈值。

#### 4.4.4 双向导航与引用视图

- 知识库详情「智能体引用」按「已发布 / 草稿 / 归档」分组，展示智能体名称、版本号、状态；
- 点击引用跳转到智能体页，并携带 `agentId` 与 `versionId` 查询参数；智能体页支持打开对应草稿或版本历史；
- 智能体版本历史展示发布时冻结的知识库快照（名称 + 当时文档数），只读。

#### 4.4.5 明确不合并页面

保留「AI 知识库」与「AI 智能体」两个菜单。知识库是可复用资产，合并会导致：

- 同一知识库被多个智能体重复维护文档；
- 授权与生命周期边界混乱；
- 智能体弹窗承载文档管理、授权、索引运维，复杂度失控。

融合只发生在配置、体检、调试、引用反查四个接触点。

### 4.5 管理端页面改造（P1/P2）

#### 4.5.1 列表

`frontend/admin/src/views/system/ai-knowledge/`

- 「引用」列改为 `发布 N / 草稿 M / 历史 K`；
- 「文档」列改为 `就绪 / 总数 / 失败`，失败数 > 0 时显示红色健康标签；
- 启停开关：`draftReferenceCount + publishedReferenceCount > 0` 时禁用，Tooltip 列出智能体；
- 删除按钮：`publishedReferenceCount > 0` 时禁用，Tooltip 说明；
- 操作列按钮按 `CanQuery / CanEditDocuments / CanManage` 控制；
- 增加「刷新状态」按钮，重新拉取列表与文档统计；
- 增加所有者、部门展示（复用 `ISystemDirectory` 解析名称）。

#### 4.5.2 详情抽屉

`knowledge-detail-drawer.vue`：

- `watch` 从 `open` 改为 `[open, knowledge.id]`，切换知识库时重新加载文档、引用、授权；
- 顶部健康提示：失败文档数、同步失败数、Embedding 模型状态；
- 文档上传前读取 `GET /ai/knowledge/limits`，校验大小与扩展名，展示上传进度；
- 引用区增加分组与跳转；
- 停用仅阻断运行期使用，**不清理授权**；抽屉只展示「已停用，重新启用后授权自动恢复」，不出现「已清理授权」提示。

#### 4.5.3 表单

`knowledge-form-modal.vue`：

- 新增名称唯一性校验，错误提示「知识库名称已存在」；
- 更换 Embedding 模型时弹出二次确认，展示「将重置 N 篇文档并重新索引」；
- 模型下拉展示维度与启用状态，停用模型明确标记。

#### 4.5.4 上传与批量

- 前端按 `maxDocumentBytes` 与允许扩展名做预校验；
- 支持多文件选择与串行上传，逐个展示进度与失败原因；
- 上传失败保留在列表中可重试，不直接丢弃。

### 4.6 业务端与移动端（P1/P2）

#### 4.6.1 定位

- **业务 PC**：知识消费为主，只读浏览 + 对话引用 + 原文下载；不出现 Embedding、授权、召回参数、索引运维。
- **业务移动**：对话为主，引用速读 + 轻量知识库浏览；不做治理。
- **知识贡献（上传）**：本方案不开放，作为后续独立需求；避免业务端绕过治理直接写入知识库。

#### 4.6.2 后端开放

新增 `AiKnowledgeCatalogController`（模块内）：

| 方法 | 路径 | ClientAccess | 权限 | 说明 |
| --- | --- | --- | --- | --- |
| GET | `/ai/knowledge/catalog` | `admin,biz` / `pc,app` | `ai:knowledge:apply` | 当前用户可见知识库（只读投影） |
| GET | `/ai/knowledge/catalog/{id}` | `admin,biz` / `pc,app` | `ai:knowledge:apply` | 知识库详情（不含 OSS/治理字段） |
| GET | `/ai/knowledge/catalog/{id}/documents` | `admin,biz` / `pc,app` | `ai:knowledge:apply` | 知识库文档目录（独立 `AiKnowledgeCatalogDocumentVo`，不返回 OssId/OwnerId/LastError/VectorSyncError/LeaseUntil 等内部字段） |
| GET | `/ai/knowledge/{id}/documents/{documentId}/content` | `admin,biz` / `pc,app` | `ai:knowledge:read` | 原文下载，沿用现有端点并补 ClientAccess |

实现要求：

- 只读查询走 `QueryBit` 可见性；
- 原文下载走 `ReadBit`；
- 目录与文档端点使用独立只读 VO，不返回 `OwnerId / EmbeddingModelKey / 授权 / OssId / LastError / VectorSyncError / LeaseUntil / Attempts / IndexGeneration` 等治理与内部字段；

客户端路径：

- `InstallSeedData` 定义 `AiKnowledgeAccessPath`：
  `/ai/knowledge/catalog,/ai/knowledge/catalog/**,/ai/knowledge/*/documents/*/content`
- 并入 `BizAccessPath` 与 `AppAccessPath`；
- 现有 `AiKnowledgeController` 仍保持 admin/pc 默认，治理接口不向业务端开放。

菜单与权限：

- 新增业务域菜单 `AI 知识库`：`Domain = MenuSeed.BizDomain`、`Mobile = true`、`component = "ai/knowledge/index"`、`perms = "ai:knowledge:apply"`；
- 该菜单下新增两个按钮：`ai:knowledge:apply`（进入/目录）与 `ai:knowledge:read`（原文下载）；业务角色只需按需授予，避免"能进页面但不能下载"；
- 同步 `permissions.baseline.json`、`SeedPermissionCoverageTests`、`InstallSeedValidatorTests`；
- 菜单/按钮 ID 取核心段内未被占用的值（`< 1761400000000020000`，由 `InstallSeedValidator` 校验），落地时以种子校验器为准。

#### 4.6.3 业务 PC 页面

新增 `frontend/home/src/views/ai/knowledge/index.vue`：

- 外层 `Page` 提供业务端页头与说明；
- 主体复用 `@mud/ai/views` 的 `KnowledgeBrowser`；
- 能力：知识库列表、搜索、文档目录、文档预览/下载；
- 不展示 Embedding、授权、索引状态细节（只展示「就绪/索引中/失败」）。

AI 对话页增强：

- 引用卡片沿用共享组件；
- 业务端 `platform.downloadCitation` 接入原文下载，权限不足时隐藏；
- 引用详情展示知识库、文件、片段、相关度。

#### 4.6.4 移动端页面

新增 `frontend/app/src/views/ai/KnowledgeView.vue`：

- 使用 `mobile-ui`（Vant），复用 `@mud/core/ai` 的知识库 API/composable；
- 列表 → 文档目录 → 片段/原文；
- 引用详情用底部弹层，展示片段与来源；
- 原文下载按平台能力实现；若首版无法落地原生下载，至少提供「在线预览/复制片段」，并隐藏下载按钮。

路由与入口：

- 静态路由 `/ai/knowledge`；
- `workspace/entries.ts` 增加 `'ai/knowledge/index'` 映射；
- 菜单 `Mobile = true`，未实现页面时不得提前置 true（现有校验会拦截）。

#### 4.6.5 引用下载修复

`@mud/ai/views/ai-dialog.vue`：

```ts
provide<AiViewContext>(AI_VIEW_CONTEXT, {
  canDownloadCitation: () =>
    Boolean(props.platform.downloadCitation)
    && (props.platform.canDownloadCitation?.()
      ?? props.platform.hasPermission('ai:knowledge:read')),
  ...
});
```

`AiDialogPlatform` 增加：

```ts
canDownloadCitation?(): boolean;
```

- 管理端：`hasAccessByCodes(['ai:knowledge:read'])`；
- 业务端：`hasAccessByCodes(['ai:knowledge:read'])` 并实现 `downloadCitation`；
- 移动端：按自身权限与下载能力实现。

### 4.7 可观测、清理与体验（P2）

#### 4.7.1 文档健康度

`AiKnowledgeVo` 增加：

- `FailedDocumentCount`
- `SyncingDocumentCount`
- `LastFailureAt`（可选）

列表直接展示失败数；详情抽屉展示失败文档与错误摘要。轮询仍只在抽屉内，但列表提供手工刷新。

#### 4.7.2 OSS 清理

- 仅清理「直接上传到知识库」的文件：`SourceDocumentId == 0`；
- 文档中心导入的文件由文档中心持有，知识库删除时不得删除 OSS；
- 通过领域事件或后台清理任务调用 `IDocumentFileStore.DeleteAsync(ossId)`，保证幂等；
- 删除知识库时批量清理其直接上传文档的 OSS。

#### 4.7.3 名称唯一

- `IAiKnowledgeRepository` 增加 `ExistsByNameAsync(name, excludeId, ct)`；
- 新增/修改时校验，冲突返回「知识库名称已存在」；
- 数据库增加名称索引；逻辑删除场景使用 `(Name, DelFlag)` 组合唯一索引或应用层校验，二选一，优先应用层校验 + 普通索引，避免逻辑删除阻塞名称复用。

#### 4.7.4 智能体知识库选择器

- 改为远程搜索 + 分页，取消固定 `pageSize: 200`；
- 选项展示：名称、启用状态、就绪/总数、维度；
- 已绑定但当前不可见的 ID 保留占位「知识库 #id（不可用）」；
- 达到 100 个上限时提示。

#### 4.7.5 详情抽屉刷新

- `watch(() => [props.open, props.knowledge.id])`；
- 切换知识库时清空旧引用、授权、文档，再加载新数据；
- 状态变更后若抽屉打开，重新加载授权摘要。

## 5. API 变更清单

| 方法 | 路径 | 端 | 权限 | 变更 |
| --- | --- | --- | --- | --- |
| GET | `/ai/knowledge/list` | admin | `ai:knowledge:list` | VO 增加引用计数、健康数、能力位；删除 `isReferenced` |
| GET | `/ai/knowledge/{id}` | admin | `ai:knowledge:query` | 同上 |
| PUT | `/ai/knowledge/{id}/status` | admin | `ai:knowledge:status` | 草稿/已发布引用阻断；停用不再清理授权 |
| DELETE | `/ai/knowledge/{id}` | admin | `ai:knowledge:remove` | 草稿/已发布引用阻断；归档引用保留 |
| PUT | `/ai/knowledge` | admin | `ai:knowledge:edit` | 换模型仅已发布引用阻断；名称唯一校验 |
| GET | `/ai/knowledge/limits` | admin | `ai:knowledge:list` | 新增：上传大小与扩展名限制 |
| POST | `/ai/knowledge/preview` | admin | `ai:knowledge:read` | 新增：召回测试 |
| GET | `/ai/knowledge/catalog` | admin/biz/app | `ai:knowledge:apply` | 新增：业务端只读列表 |
| GET | `/ai/knowledge/catalog/{id}` | admin/biz/app | `ai:knowledge:apply` | 新增：业务端知识库详情 |
| GET | `/ai/knowledge/catalog/{id}/documents` | admin/biz/app | `ai:knowledge:apply` | 新增：业务端文档目录 |
| GET | `/ai/knowledge/{id}/documents/{documentId}/content` | admin/biz/app | `ai:knowledge:read` | 补 `[ClientAccess("admin,biz","pc,app")]` |
| GET | `/ai/agent/{id}/publish-check` | admin | `ai:agent:query` | 新增：发布体检 |
| — | `AiAgentKnowledgeConfig` | — | — | 删除 `recall`，增加 `recallEnabled / strictNoHit` |

契约基线：

- 更新 `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json`；
- 更新 `permissions.baseline.json`（新增 `ai:knowledge:apply`）；
- 使用 `MUDADMIN_CONTRACT_UPDATE=1` 重新生成后人工审查差异。

## 6. 文件级影响清单

### 6.1 后端

| 层 | 文件 | 变更 |
| --- | --- | --- |
| Contracts | `Ai/AiKnowledgeContracts.cs` | 引用摘要、健康详情、绑定授权端口；删除旧引用布尔方法 |
| Contracts | `Ai/AiAgentContracts.cs` | `AiAgentKnowledgeConfig` 字段调整 |
| Contracts | `Ai/AiAgentConfigSchema.cs` | `recallEnabled / strictNoHit` Schema |
| Module | `Controllers/AiKnowledgeController.cs` | 引用阻断、能力位、limits 端点、content ClientAccess |
| Module | `Controllers/AiKnowledgeCatalogController.cs` | 新增业务端只读端点（`ai/knowledge/catalog`） |
| Module | `Application/AiKnowledgeCommands.cs` | 停用/删除/换模型规则；名称唯一；OSS 清理 |
| Module | `Application/AiKnowledgeQueries.cs` | 新查询定义（目录/预览） |
| Module | `ReadModels/AiKnowledgeQueryHandlers.cs` | 引用计数、能力位、健康数、consumer 投影 |
| Module | `Application/AiKnowledgeAccessGuard.cs` | 批量能力读取 |
| Module | `Application/IAiKnowledgePreviewer.cs` + `AiKnowledgeRetriever.cs` | 召回测试复用同一检索管线 |
| Module | `Application/AiKnowledgeBindingAuthorizer.cs` | 新增：绑定/发布/回滚 ReadBit 校验 |
| Module | `Persistence/AiKnowledgeCatalog.cs` | `GetHealthAsync` |
| Module | `Persistence/AiKnowledgeRepository.cs` | 名称唯一、OSS 清理所需查询 |
| Module | `Application/AiKnowledgeDocumentImportAuthorizer.cs` | 保持不变，作为新授权端口范式 |
| Persistence | `Persistence/Repositories/AiAgentKnowledgeStore.cs` | 引用摘要（含归档）；删除旧布尔/活跃口径 |
| Application | `System/Ports/ISysAiAgentRepository.cs` | 删除 `IsKnowledgeReferencedAsync` |
| Persistence | `Persistence/Repositories/SysAiAgentRepository.cs` | 删除 `IsKnowledgeReferencedAsync` 转发 |
| Application | `System/SysAiAgentCommands.cs` | 草稿/发布/回滚调用绑定授权；发布改用共享校验器 |
| Application | `System/AiAgentPublishValidator.cs` | 新增：发布与体检共用的唯一校验器 |
| Persistence | `ReadModels/System/AiAssetQueryHandlers.cs` | 发布体检查询处理器 |
| Application | `System/AiAgentConfigCodec.cs` | 新配置归一化 |
| Ai | `Chat/MafAiChatClient.cs` | 无命中严格/宽松分支、运行期降级 |
| Install | `Install/InstallSeedData.cs` | 业务端知识库菜单、`ai:knowledge:apply` / `ai:knowledge:read` |
| Documents | `Extraction/DocumentTextExtractor.cs` + `IDocumentTextExtractor` | 暴露 `SupportedExtensions` 供上传预校验 |
| Tests | `MudAdmin.Modules.AiKnowledge.Tests/*` | 引用生命周期、能力位、召回测试、消费端 API |
| Tests | `MudAdmin.UnitTests/AiAgentVersionTests.cs` 等 | 新配置字段 |
| ContractTests | `Baselines/*` | OpenAPI 与权限基线 |

### 6.2 前端

| 层 | 文件 | 变更 |
| --- | --- | --- |
| contracts | `packages/contracts/src/ai/index.ts` | 新增业务端知识库目录/详情/文档类型 |
| core | `packages/core/src/ai/knowledge.ts` | 新增业务端只读 API client |
| core | `packages/core/src/ai/index.ts` | 导出知识库能力 |
| ai views | `packages/ai/src/views/ai-knowledge-browser.vue` | 新增只读浏览 |
| ai views | `packages/ai/src/views/ai-dialog.vue` + `types.ts` | 修复下载能力判定（`canDownloadCitation`） |
| admin | `api/ai/knowledge/*` | 类型迁移到 contracts；治理 API 保留 |
| admin | `views/system/ai-knowledge/index.vue` | 引用计数、健康度、能力位、刷新 |
| admin | `views/system/ai-knowledge/data.tsx` | 列调整 |
| admin | `views/system/ai-knowledge/knowledge-detail-drawer.vue` | 切换刷新、健康提示、召回测试、上传预校验、引用跳转 |
| admin | `views/system/ai-knowledge/knowledge-form-modal.vue` | 名称唯一（后端）、换模型确认 |
| admin | `views/ai/agent/agent-draft-modal.vue` | 召回开关/严格模式、远程搜索 |
| admin | `views/ai/agent/index.vue` | 发布检查、`agentId` 查询参数 |
| home | `views/ai/knowledge/index.vue` | 新增业务 PC 知识库页 |
| home | `views/ai/dialog/index.vue` | 引用下载能力 |
| app | `views/ai/KnowledgeView.vue` | 新增移动知识库页 |
| app | `router/index.ts`、`workspace/entries.ts` | 路由与入口 |
| platform | `admin/views/ai/assistant/platform.ts`、`home`、`app` | `canDownloadCitation` / `downloadCitation` |

## 7. 实施阶段与门禁

### 7.1 阶段划分

| 阶段 | 内容 | 完成标准 |
| --- | --- | --- |
| M1 正确性 | 引用摘要、停用/删除/换模型规则、能力位、下载权限、召回配置收敛、无命中分支 | P0/P1 用例全绿；管理端不再出现必然 403 的操作 |
| M2 融合 | 绑定授权、发布体检、召回测试、知识面板、引用双向跳转 | 发布前可体检；阈值/TopK 可在管理端调试 |
| M3 消费 | 业务端只读 API、业务 PC 页面、移动页面、引用下载 | 业务端与移动端可浏览授权知识库并打开引用 |
| M4 体验 | 健康度、OSS 清理、名称唯一、远程搜索、上传预校验 | P2 用例通过，无孤儿 OSS |

### 7.1.1 落地状态（2026-12-04）

| 阶段 | 状态 | 说明 |
| --- | --- | --- |
| M1 正确性 | 已完成 | 后端 + 管理端 + 单测；`MudAdmin.Modules.AiKnowledge.Tests` 119 通过，`ArchTests` 88 通过 |
| M2 融合 | 已完成 | 绑定守卫接入草稿/发布/回滚；发布体检端点 + 共享校验器；召回测试复用检索管线；引用跳转 |
| M3 消费 | 已完成 | `ai/knowledge/catalog` 只读 API、业务 PC 页、APP 页、三端引用下载 |
| M4 体验 | 已完成 | 失败/同步计数、名称唯一、OSS 清理、上传限制、远程搜索、抽屉切换刷新 |

落地偏差（2026-12-04 验收修订）：召回测试端点命名 `preview`（非 `retrieval-preview`）、业务端只读列表 `catalog`（非 `available`）、`AiKnowledgeAccessPath` 并入 Biz/App 客户端放行清单、上传链路补扩展名后端校验、发布体检 Embedding 停用/维度缺失升为 Blocking、移动端引用降级为「预览 + 复制片段」。
| 文档中心导入 | 不实施 | 既有「文档中心 → 导入知识库」入口已覆盖，不重复建设 |

### 7.2 门禁命令

```powershell
dotnet test backend/tests/MudAdmin.Modules.AiKnowledge.Tests
dotnet test backend/tests/MudAdmin.UnitTests
dotnet test backend/tests/MudAdmin.ArchTests
dotnet test backend/tests/MudAdmin.ContractTests
dotnet test backend/tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~AiKnowledge|FullyQualifiedName~ClientIdCheck|FullyQualifiedName~PermissionFilter"

pnpm --dir frontend lint
pnpm --dir frontend typecheck
pnpm --dir frontend test:unit
pnpm --dir frontend check:boundaries
```

### 7.3 重点测试用例

| 用例 | 预期 |
| --- | --- |
| 停用被已发布智能体引用的知识库 | 返回明确错误并列出智能体；对话仍可用 |
| 删除仅有草稿引用的知识库 | 拒绝，提示先丢弃草稿 |
| 删除仅有归档引用的知识库 | 删除成功，归档引用保留（版本历史不变） |
| 删除被已发布智能体引用的知识库 | 拒绝并列出智能体 |
| 停用知识库后重新启用 | 授权仍在（不再被清空） |
| 运行期知识库被停用且 `StrictNoHit=false` | 不抛异常，模型/工具继续执行 |
| 非所有者仅数据范围可见 | 行返回 `CanManage=false`，前端不展示编辑/授权 |
| 无 `ai:knowledge:read` 的用户 | 引用弹窗不展示下载按钮 |
| `RecallEnabled=false` | 不检索，不产生引用 |
| `StrictNoHit=false` + 知识未命中 | 模型/工具继续执行，引用为空 |
| `StrictNoHit=true` + 知识未命中 | 返回配置话术，不调用模型 |
| 绑定无权知识库 | 草稿保存/发布拒绝 |
| 召回测试 | 返回命中片段、来源文档、分数与耗时；不写会话 |
| 业务端调用治理接口 | 403 |
| 业务端调用只读接口 | 正常返回，且不含治理字段 |
| 文档中心导入的文档删除 | 不删除文档中心 OSS |
| 直传文档删除 | 清理知识库 OSS |

## 8. 风险与决策

| 风险/决策 | 说明 | 建议 |
| --- | --- | --- |
| `StrictNoHit` 默认值 | 默认 false 会改变当前「未命中直接回复」的行为 | 采用 false，优先保证工具与通用问答可用；纯知识库智能体可显式开启 |
| 删除是否清理草稿/归档引用 | 清理会静默修改智能体配置，归档引用被清理还会破坏回滚 | **不清理**：草稿/已发布引用阻断删除；仅归档引用允许删除且原样保留 |
| 停用是否清理授权 | 清理会让重新启用后授权永久丢失 | **不清理**：状态位阻断运行期使用，授权随启用恢复 |
| 停用是否允许草稿引用 | 允许会让草稿发布时才失败 | 采用「草稿 + 已发布都阻断」，提前暴露问题 |
| 召回测试成本 | 向量检索与 Embedding 调用有成本 | 限流、TopK 上限 50、仅 admin 且要求 `ai:knowledge:read` |
| 业务端只读 API | 新增控制器与权限码会扩大攻击面 | 独立 controller、独立 ClientAccess、独立权限码，不开放治理接口 |
| 引用摘要性能 | 每次列表需 join 版本与智能体 | 只对当前页知识库 ID 查询；`AgentKnowledgeRef.KnowledgeId` 建索引 |
| 破坏性契约变更 | OpenAPI 与前端类型同时变化 | 按全新库验收，一次性重刷基线，不保留兼容分支 |

## 9. 明确不做

- 不做用户级知识范围覆盖（不修改 `/ai/chat` 请求）。
- 不做业务端知识上传、授权、重索引。
- 不做知识库与智能体页面合并。
- 不引入新的向量库、Elasticsearch、独立文档解析服务。
- 不保留 `auto/always` 旧枚举与 `isReferenced` 旧字段的兼容分支。

## 10. 关联文档同步

本方案落地后同步更新：

- `docs/ai-knowledge-completion-plan.md`：引用口径、召回语义、权限能力位；
- `docs/ai-dialog-multiclient-enhancement-plan.md`：业务端知识库消费、引用下载；
- `docs/ai-menu-permission-restructure-plan.md`：业务域知识库菜单与 `ai:knowledge:apply`；
- `docs/ai-maf-integration.md`：无命中严格/宽松模式；
- `docs/blueprint/system-blueprint-prd.html`：知识库能力描述与三端边界。

