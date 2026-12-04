# AI 知识库收口方案

> 状态：已实施（P0/P1/P2 全量落地；关键词全文索引、Rerank 重排与配额已接入，工具数据范围另立需求）
> 范围：`Modules.AiKnowledge`、`Modules.DocumentLibrary`、`framework/MudAdmin.Ai`、admin 知识库/模型/智能体页面与相关文档
> 关联：`resource-permission-unification-plan.md`、`ai-dialog-multiclient-enhancement-plan.md`、`ai-maf-integration.md`

## 1. 结论先行

### 1.1 「知识库公共资产」与「无授权过滤引用」的口径冲突

**结论：知识库不是无权限的公共资产，实时问答必须按知识库可见性过滤检索目标与引用。**

冲突来源是两篇文档的阶段性表述：

- `ai-dialog-multiclient-enhancement-plan.md` 早期把知识库定义为“治理侧公共资产，无 owner/部门列”，据此认为不存在越权检索，检索器丢弃 `UserId` 只是 P2 体验问题。
- `resource-permission-unification-plan.md` 明确要求知识库接入统一资源授权，子资源与引用过滤都走 Query/Read 动作位。

判断依据：

1. **领域模型已经具备权限载体**：知识库实体有 `OwnerId`、`CreateDept`、`Status`；`AiKnowledgeResourceAccess` 定义了 Query=1、Read=2、Edit=4、Manage=8 四个动作位；`sys_resource_grant` 已支持用户/角色/部门三类主体。所谓“没有行级权限模型”与代码事实不符。
2. **菜单权限不等于数据权限**：`ai:knowledge:list` 只决定能否进入页面，不决定能看到哪些知识库。把两者混为一谈，会把“授权给某个部门的知识库”暴露给全部拥有菜单权限的人。
3. **引用会进入生成上下文**：实时检索命中的片段会作为 system 消息进入对话并展示引用。若只过滤历史回放、不过滤实时检索，属于同一数据通过两条路径泄露，安全上不成立。
4. **公共资产应通过“显式授权给全员/角色”表达**，而不是取消过滤。默认私有 + 授权加法，既满足共享诉求，也保留最小权限。

因此：`ai-dialog-multiclient-enhancement-plan.md` 中“知识库无行级权限”的表述作废，已按本方案修正；检索器不再忽略当前用户。

### 1.2 收口后的统一口径

| 入口 | 判定方式 |
| --- | --- |
| 列表 / 详情 / 文档列表 | 动作位可见性（Query/Read）叠加部门数据范围兜底 |
| 更新 / 删除 / 文档删除 / 重处理 | 先 `EnsureAsync` 对应动作位，再由仓储做“任一授权 + 所有者 + 数据范围”兜底 |
| 原文下载 / 历史引用 | ReadBit / 引用访问检查器 |
| 实时问答检索 | ReadBit 过滤知识库 → 只对可见知识库取检索目标 → 上下文与引用同源 |
| 文档中心导入 | 源文档 Edit + 每个目标知识库 Edit |
| 系统任务（索引/向量同步/清理） | 无登录上下文时保持系统级读写，不套用用户过滤 |

### 1.3 授权体系核查结论：完整复用统一资源授权

逐项核对结果：**知识库没有自成体系的授权实现，全部由系统统一资源授权能力承载**，因此本阶段未做授权重构，只保留既有模块壳（与文档库、工作流同构）。

| 统一能力 | 知识库接入方式 | 结论 |
| --- | --- | --- |
| 资源描述符 | `AiKnowledgeResourceAccess.Descriptor`（`ai:knowledge`，Query/Read/Edit/Manage 四个动作位）注册为 Singleton，由 `ResourceAccessCatalog` 收集 | 复用 |
| 描述符校验 | `ResourceAccessValidationHostedService` 启动期校验资源类型/动作位/权限码/允许主体；权限码 `ai:knowledge:permission:set` | 复用 |
| 授权存储 | 共享表 `sys_resource_grant`；无知识库专用授权表 | 复用 |
| 授权服务 | `IResourceGrantService`（`List/Replace/Delete/Copy/Evaluate/GetGrantedResourceIds`）只有 `Persistence.FreeSql` 一份实现；授权弹窗、停用清理、检索过滤都调用它 | 复用 |
| 访问上下文 | `IResourceAccessContextFactory` 按描述符裁剪角色/部门链，`AiKnowledgeAccessGuard` 用它计算主体 | 复用 |
| 模块壳 | `AiKnowledgeAccessGuard`：所有者 ∪ 显式授权 ∪ 数据范围兜底；与 `DocumentAccessChecker` 同一模式（owner 判定属于模块语义，不放进统一服务） | 复用 |
| 前端组件 | 授权弹窗与详情摘要均复用 `ResourceGrantEditor`，无知识库专用授权界面 | 复用 |
| 越权兜底 | 仓储 `ApplyAnyAccessAsync`、检索 `ApplyVisibilityAsync(ReadBit)`、原文/引用 `IAiCitationAccessChecker` 共用同一守卫 | 复用 |

`ResourceAccessDescriptor.OwnerBypass` 与 `ManagePermissionCode` 目前由各模块壳/启动校验消费，不是知识库独有的重复实现；统一服务未内置 owner 判定是有意分层（owner 语义由资源所属模块定义）。

## 2. 问题分级与修复

### P0-1 仓储与 AccessGuard 可见性口径不一致

**现象**

- 命令/查询入口调用 `IAiKnowledgeAccessGuard` 校验动作位；
- 仓储内部却用 `IDataScopeService` + `ai:knowledge:list` 再过滤一次，只认“数据范围”，不认显式资源授权；
- 结果是：仅被授予 `EditBit/ManageBit` 的用户在入口校验通过，却在 `GetAsync/UpdateAsync/DeleteAsync/DeleteDocumentAsync/ReprocessAsync` 的仓储查询里被过滤掉，表现为“有权限但操作不存在”。

**根因**

仓储把“数据范围”误当成唯一可见性来源，与资源授权的加法模型重复且不等价；两套判定没有共享实现。

**修复**

- `AiKnowledgeAccessGuard` 新增 `ApplyAnyAccessAsync(ISelect<AiKnowledgeEntity>)`：使用描述符 `AllActionBits`，条件为“任一动作授权 ∪ 所有者 ∪ 数据范围”。
- 仓储构造函数改为注入 `IAiKnowledgeAccessGuard`，`ApplyPermissionsAsync` 统一调用该方法：
  - `LoginUser is null`（索引 Job、事件消费）→ 不加用户条件，保持系统级读写；
  - 有登录上下文 → 走统一守卫。
- 命令/查询入口仍保留动作位 `EnsureAsync`，仓储只做存在性与越权兜底，避免“入口校验被绕过时直接读写任意行”。

**取舍**

- 没有删除仓储过滤：后端分层规范要求 Update/Delete 必须叠加数据权限，删除会让内部调用失去最后一道防线。
- 没有只用 QueryBit：仅被授予 Edit/Manage 的用户也应能维护资源，`AllActionBits` 才能与“任一授权可见”一致。
- 系统任务靠 `LoginUser is null` 区分，而不是新增“系统身份”枚举，改动面最小；代价是任何伪造登录上下文的内部调用都会按用户过滤，符合预期。

**影响范围**

`AiKnowledgeRepository` 的详情、更新、删除、文档删除、重处理、原文读取路径；所有构造该仓储的测试与 DI 注册。

### P0-2 实时问答未按知识库可见性过滤

**现象**

- `AiKnowledgeRetriever` 接收 `UserId`，但只用它拼请求，不参与知识库筛选；
- 只要有菜单权限并知道知识库 ID，就能检索任意知识库，命中的片段会进入上下文与引用；
- 历史引用回放已有 `IAiCitationAccessChecker`，实时检索没有对应过滤，形成两条不一致的路径。

**根因**

检索器把“智能体配置里列出的知识库 ID”直接当作可信输入，默认这些 ID 已经过授权；实际上 `Ids` 只用于草稿入参，运行时知识引用来自关系表，仍需按当前用户再裁决。

**修复**

- `AiKnowledgeRetriever` 注入 `IAiKnowledgeAccessGuard`；
- 在阈值校验后、查询不可用知识库之前，先执行：
  - `ApplyVisibilityAsync(ReadBit)` 得到当前用户可见集合；
  - 与请求知识库 ID 求交集；
  - 交集为空直接返回空结果；
  - `FindUnavailableAsync`、`ListRetrievalTargetsAsync` 只使用交集 ID。
- 上下文与引用都由同一批检索目标产生，因此过滤一次即可同时约束两者。

**取舍**

- 选择 ReadBit 而不是 QueryBit：片段会进入模型上下文，等价于“读取内容”，用 Read 更严格；只授予“可见”但未授予“读取原文”的用户不参与检索。
- 不复用历史引用的 `IAiCitationAccessChecker`：实时检索需要在查询前裁剪目标集合，事后过滤会浪费向量检索并可能泄露“是否存在命中”的侧信道。
- 空交集直接返回空结果，不抛异常：智能体可能配置了多个知识库，其中部分对当前用户不可见，静默裁剪比整单失败更符合问答体验；审计仍由上层记录。

**影响范围**

`AiKnowledgeRetriever`、实时问答 `/ai/chat` 的知识召回；智能体草稿/发布配置不需要改结构。

### P1-1 文档中心导入未校验目标知识库权限

**现象**

- 文档中心“导入到知识库”只校验源文档的 Edit 权限；
- 目标知识库 ID 由前端传入，后端直接写入领域事件；
- 用户可以把文档导入自己无权维护的知识库，随后由事件消费方建引用。

**根因**

跨模块调用只传了 ID 列表，没有把“目标资源授权”作为前置条件；`DocumentLibrary` 也不应直接依赖 `AiKnowledge` 的 Application 层。

**修复**

- 在 `MudAdmin.Api.Contracts.Documents` 新增端口 `IDocumentKnowledgeImportAuthorizer`；
- `AiKnowledge` 模块实现 `AiKnowledgeDocumentImportAuthorizer`，对去重后的每个知识库执行 `EnsureAsync(EditBit)`；
- `ImportDocumentToKnowledgeCommandHandler` 在源文档校验后调用该端口，失败则不修改聚合、不发布事件；
- 模块注册新增实现。

**取舍**

- 用 Contracts 端口而不是让 DocumentLibrary 引用 AiKnowledge：保持模块依赖方向，避免循环依赖与架构门禁失败。
- 逐库校验而不是“任一通过即可”：一次导入可能写多个知识库，任何一个无权都会造成越权引用。
- 在命令阶段同步校验而不是事件消费阶段：用户能立即得到明确错误，也不会留下半成品事件。

**影响范围**

文档中心导入命令、AiKnowledge 模块 DI、DocumentLibrary 测试。

### P1-2 停用知识库未清理显式授权

**现象**

- 删除知识库会清理 `sys_resource_grant`，但停用不会；
- 停用后重新启用，历史授权自动复活，管理员可能误以为停用已经“收回权限”。

**根因**

停用只改状态，没有把“授权生命周期”与“资源可用生命周期”对齐；删除路径有清理，停用路径遗漏。

**修复**

- `SetAiKnowledgeStatusCommandHandler` 注入 `IResourceGrantService`；
- 停用成功后调用 `DeleteAsync(ResourceType, [id])`，与删除保持同一口径；
- 启用不清理授权。

**取舍**

- 选择“停用即清理”而不是“保留授权但检索忽略”：后者会让授权表与用户认知不一致，重新启用时出现意外放行。
- 清理放在状态更新成功之后：并发失败时不会误删仍生效资源的授权。
- 代价是重新启用需要重新配置授权；这与“停用=收回”的管理语义一致，已在处理器注释中说明。

**影响范围**

知识库状态切换命令、授权表；管理端“授权”弹窗在停用后重新打开会显示空配置。

### P2-1 详情抽屉缺少授权摘要

**现象**

详情抽屉能看到文档与智能体引用，但看不到当前知识库授给了谁；管理员必须再打开“授权”弹窗才能确认。

**修复**

- 详情抽屉在具备 `ai:knowledge:permission:set` 时加载 `GET /ai/knowledge/{id}/grants`；
- 复用 `ResourceGrantEditor` 的 `readonly` 模式展示直接授权与继承授权；
- 无权限用户不请求该接口，避免无谓 403；
- 关闭抽屉时清空配置，防止切换到另一个知识库时闪现旧数据。

**取舍**

- 复用编辑器而不是新写摘要组件：主体名称解析、继承分组、动作标签已有实现，复制会产生漂移。
- 只对有授权管理权限的人展示：授权接口本身要求 `permission:set`，前端不做“先请求再报错”。

### P2-2 上传 `accept` 与后端支持格式不一致

**现象**

前端只允许 `.txt/.md/.markdown/.pdf/.docx`，后端抽取器还支持 `.csv/.json/.log/.xml/.yaml/.yml/.xlsx`；用户无法在文件选择器里选到这些格式。

**修复**

将 `accept` 对齐为：
`.txt,.md,.markdown,.csv,.json,.log,.xml,.yaml,.yml,.pdf,.docx,.xlsx`。

**取舍**

不在前端重复维护“可解析扩展名”白名单逻辑，只对齐选择器提示；真正的格式校验仍由后端抽取器负责，避免双份规则。

### P2-3 Rerank 重排与关键词混合检索（已实现）

**原现象**

- AI 模型页称 Rerank“用于检索结果重排”，但检索链路没有调用 Rerank；
- 文档多处写“混合检索”，实际是“多模型/多存储的向量结果按 RRF 融合”，没有关键词通道。

**实现方式**

1. **Rerank 重排**
   - 新增 Contracts 端口 `IRerankClient`，`MudAdmin.Ai` 实现 `OpenAiRerankClient`：
     调用 `POST {BaseUrl}/rerank`，请求 `{ model, query, documents, top_n }`；
     兼容 Cohere/Jina（`results[].relevance_score`）、TEI（根数组 `[].score`）与 `data[]` 三种响应；
     复用模型资产的端点、密钥与超时（`AiModelConnection`）。
   - 智能体知识配置新增 `RerankModelKey`（只允许模型管理中类型为 `Rerank` 且启用的模型，前端下拉自动过滤）；
   - 检索器在 RRF 融合后、组装上下文前，把候选分段正文送入重排；候选池由 `Ai:Rag:RerankCandidateLimit` 控制，重排后再截断 TopK；
   - 全局开关 `Ai:Rag:RerankEnabled`；模型未配置、已停用、类型不符或调用失败一律降级为融合原顺序，并记录告警日志；
   - 调用前按模型 `daily_quota` 复用 `IAiQuotaReserver` 计入「用户 × 模型 × 日」配额：超限返回空结果让检索降级为融合顺序，调用失败归还预扣，配额统计异常只告警、不阻断重排。
2. **关键词 + 向量混合检索**
   - 新增 `AiKnowledgeKeywordSearch`：中文按完整短语 + 字符二元组、英文/数字按词切分；
   - 仓储新增 `ListKeywordChunksAsync`：只查“可见 + 已发布 + 就绪”的分段；`Ai:Rag:HybridSearchMode` 选择实现（默认 `Auto`）：
     SQLite 用 FTS5 external-content 表 + trigram 分词（触发器增量同步），PostgreSQL 用 `pg_trgm` GIN 索引 + `ILIKE`，其他数据库或索引不可用回退参数化 LIKE；
   - `AiKnowledgeKeywordSearch.FullTextTerms` 为全文索引提取中文三字窗口与英文长度 ≥3 的词；查询短于三字时直接回退 LIKE；
   - 索引由 `IAiKnowledgeSearchIndexInitializer` 在启动期幂等创建（与模块种子补种同时机，安装完成热加载后也会执行），不要求手工建索引；
   - 内存按出现次数打分（完整短语权重最高）并归一化，作为一条独立排名与向量排名一起进入既有 `AiVectorRrf.Fuse`；
   - 全局开关 `Ai:Rag:HybridSearchEnabled`，候选数 `Ai:Rag:HybridSearchCandidateLimit`；关键词通道异常只降级为纯向量或 LIKE，不影响问答。
3. **口径同步**
   - 模型页 Rerank 文案改为“用于知识检索结果重排，需提供兼容 POST /rerank 的端点”；
   - `ai-maf-integration.md`、`ai-menu-permission-restructure-plan.md` 与蓝图 PRD 同步为“双通道召回 + 可选重排”。

**取舍**

- 关键词通道优先使用数据库原生全文能力（SQLite FTS5 external-content、PostgreSQL `pg_trgm`），不引入 Elasticsearch 等新存储：索引随业务表同库、由触发器/既有表维护，`ListKeywordChunksAsync` 与 RRF 接口保持不变；MySQL/SQLServer/Oracle 保留 LIKE 降级。
- 重排失败或配额超限不阻断对话：检索结果已有融合排序，重排是增益项；阻断会把上游抖动放大成用户不可用。失败只记日志，便于观测模型配置错误。
- 重排模型归属智能体而非知识库：同一知识库可被不同智能体以不同成本/质量策略使用；模型资产仍由模型管理统一治理。
- 快照兼容：`RerankModelKey` 为可空字段且空值不序列化，历史发布快照哈希不变。

## 3. 验证方式

### 3.1 自动化测试

| 用例 | 覆盖点 |
| --- | --- |
| `无授权用户不应检索到他人知识库` | 实时检索按 ReadBit 裁剪，上下文与引用同时为空 |
| `资源授权用户应可检索非本人知识库` | 显式 `ReadBit` 授权生效 |
| `仅获授权用户应能读取并修改非本人知识库` | 仓储 `ApplyAnyAccessAsync` 不再只认数据范围 |
| `仅本人数据范围应阻止越权读取和写入` | 原有数据范围兜底未回退 |
| `停用知识库应清理资源授权而启用不清理` | P1-2 行为与调用次数 |
| `目标知识库缺少导入权限时应拒绝且不发布事件` | P1-1 拒绝路径 |
| `导入知识库必须先锁定文档行再发布事件` | 导入前调用授权端口且事件只在成功后产生 |
| `混合检索应召回到向量阈值之外的关键词分段` | 关键词通道生效，且开关关闭时只走向量 |
| `关键词通道强制LIKE时仍应与向量融合` | `HybridSearchMode=Like` 的开关切换与 RRF 结果 |
| `Sqlite全文索引应命中中文短语并排除无关分段` | FTS5 建表、trigram 查询与可见性过滤 |
| `Sqlite全文索引应支持英文与数字查询` | 英文/数字全文词项 |
| `分段内容更新应通过触发器同步全文索引` | FTS5 增量触发器 |
| `关闭全文模式或索引缺失时应回退LIKE`、`短查询应回退LIKE` | 开关切换、索引缺失与短查询降级 |
| `全文词项应保留三字中文窗口与英文单词` | 全文词项提取边界 |
| `配置重排模型应按重排分数排序` | Rerank 候选池、分数与 TopK 截断 |
| `重排调用失败应降级为融合原顺序` | 上游异常不阻断问答 |
| `未配置重排模型或关闭重排开关不应调用重排` | 开关与空配置路径 |
| `Rerank调用应计入用户模型每日配额`、`配额耗尽应降级为空且不调用提供程序`、`调用失败应归还已预扣配额` | Rerank 配额计入、超限降级与失败归还 |
| `中文查询应保留完整短语并按二元组切分` 等 | 分词/打分单测 |

补充门禁：

```powershell
dotnet test backend/tests/MudAdmin.Modules.AiKnowledge.Tests
dotnet test backend/tests/MudAdmin.Modules.DocumentLibrary.Tests
dotnet test backend/tests/MudAdmin.ArchTests
dotnet test backend/tests/MudAdmin.ContractTests
```

前端：

```powershell
pnpm --dir frontend typecheck
pnpm --dir frontend lint
```

不新增路由或权限码；但智能体知识配置新增 `rerankModelKey` 字段，`openapi.baseline.json` 已同步（只加字段，无端点变更）。

### 3.2 手工冒烟

1. 用户 A 创建知识库并上传文档；用户 B（同菜单权限、无授权）登录，智能体配置同一知识库，提问应无引用、无上下文。
2. 管理员给 B 授予 ReadBit，B 重新提问应命中；撤销授权后再次提问应恢复为空。
3. 用户 B 尝试 `PUT /ai/knowledge/{id}`、删除文档、重处理，应返回无权限而非“资源不存在”。
4. 文档中心导入到无 Edit 权限的知识库，应提示无权限且文档不产生引用。
5. 停用知识库后重新打开授权弹窗，直接授权应为空；重新启用不自动恢复。
6. 详情抽屉在有 `permission:set` 时显示授权摘要，无权限时不请求接口。
7. 关键词命中：提问一个只在文档里出现、与向量语义不接近的词，应能返回该分段；关闭 `Ai:Rag:HybridSearchEnabled` 后不再返回。
8. 全文索引：SQLite/PostgreSQL 首次启动日志出现“关键词全文索引已就绪”；把 `Ai:Rag:HybridSearchMode` 改为 `Like` 或删除索引表后，关键词命中结果不变（走 LIKE 降级）。
9. 重排：为智能体选择 Rerank 模型后，候选顺序按重排分数变化；把模型停用或填错端点，问答仍返回融合顺序而不报错；把模型 `daily_quota` 设为 1 并连续提问，第二次检索应降级为融合顺序而不报错。

## 4. 实施顺序

1. **统一守卫**：新增 `ApplyAnyAccessAsync`，改造仓储注入与调用；补仓储授权用例。
2. **实时检索**：检索器注入守卫，先裁剪知识库 ID；补越权/授权用例。
3. **文档导入**：新增 Contracts 端口与模块实现，命令接入；补拒绝用例。
4. **停用清理**：状态命令注入授权服务；补行为用例。
5. **前端 P2**：详情抽屉只读摘要、上传格式对齐、Rerank/混合检索文案与配置项。
6. **检索增强**：Rerank 端口与降级、关键词召回与 RRF 融合、配置开关与归档。
7. **文档同步**：修正冲突口径与未落地能力描述。
8. **门禁**：运行模块测试、架构/契约测试、前端 typecheck/lint。

## 5. 明确不做 / 遗留事项

| 事项 | 原因 | 后续 |
| --- | --- | --- |
| PostgreSQL 全文索引依赖扩展权限 | `CREATE EXTENSION pg_trgm` 需要数据库账号权限；失败时自动回退 `ILIKE` 全表扫描，功能可用但性能下降 | 由 DBA 预装扩展或在部署脚本中授予权限 |
| MySQL/SQLServer/Oracle 全文检索 | 当前生产使用 PostgreSQL/SQLite，其余数据库保留 LIKE 降级 | 视生产库与数据量再补对应全文索引 |
| Rerank 调用审计明细 | 已计入每日配额（`IAiQuotaReserver`），但未单独写 `sys_ai_usage` 行 | 如需按租户/模型出报表，复用用量存储补一类记录 |
| 内置只读工具叠加数据范围 | `AiBusinessToolService` 的部门/用户枚举属于 AI 工具治理，不在知识库模块 | 按 `ai-dialog-multiclient-enhancement-plan.md` D3 继续加固 |
| 知识库批量授权/继承可视化增强 | 现有编辑器已能完成单资源授权与继承只读展示 | 视运营反馈再迭代 |
| 分段预览 / 检索调试 | 本轮未做（属增强而非收口） | **已由 [`ai-knowledge-base-enhancement-plan.md`](./ai-knowledge-base-enhancement-plan.md) 的 F-22 承接并实施**（分段查看端点 + 召回过程 Trace + 前端抽屉/开关） |

## 6. 变更清单

| 层 | 文件 | 要点 |
| --- | --- | --- |
| AiKnowledge | `Application/AiKnowledgeAccessGuard.cs` | 新增 `ApplyAnyAccessAsync`，统一“授权 ∪ 所有者 ∪ 数据范围” |
| AiKnowledge | `Persistence/AiKnowledgeRepository.cs` | 改注入守卫，系统任务跳过、用户请求统一过滤 |
| AiKnowledge | `Application/AiKnowledgeRetriever.cs` | ReadBit 裁剪知识库；关键词召回与 Rerank 重排接入，失败降级 |
| AiKnowledge | `Application/AiKnowledgeKeywordSearch.cs` | 分词与内存打分；新增 `FullTextTerms`（中文三字窗口 + 英文长度 ≥3 词） |
| AiKnowledge | `Persistence/AiKnowledgeRepository.cs` | `ListKeywordChunksAsync` 支持 SQLite FTS5 / PostgreSQL pg_trgm，失败或短查询回退参数化 LIKE |
| AiKnowledge | `Persistence/AiKnowledgeSearchIndexInitializer.cs` | 新增幂等全文索引初始化（FTS5 表/触发器、pg_trgm 扩展/GIN 索引） |
| Infrastructure | `Install/StartupDataSynchronizer.cs` | 启动期调用全文索引初始化（失败只告警，不计入同步失败） |
| AiKnowledge | `Application/AiKnowledgeDocumentImportAuthorizer.cs` | 新增导入授权实现，逐库校验 EditBit |
| AiKnowledge | `Application/AiKnowledgeCommands.cs` | 停用后清理资源授权 |
| AiKnowledge | `AiKnowledgeModule.cs` | 注册导入授权端口实现 |
| Contracts | `Documents/IDocumentKnowledgeImportAuthorizer.cs` | 新增跨模块授权端口 |
| Contracts | `Ai/IRerankClient.cs` | 新增 Rerank 协议端口 |
| Contracts | `Ai/AiAgentContracts.cs`、`Ai/AiAgentConfigSchema.cs` | 知识配置新增 `RerankModelKey` 与 Schema 约束 |
| Ai | `Models/OpenAiRerankClient.cs` | OpenAI 兼容 `/rerank` 适配器；按模型 `daily_quota` 计入配额，超限降级、失败归还 |
| Application | `System/AiAgentConfigCodec.cs` | 归一 `RerankModelKey`（格式校验、空值清理） |
| SharedKernel | `Options/AiOptions.cs`、`appsettings.Shared.json`、`config.manifest.json` | 混合检索/重排开关与候选数；新增 `HybridSearchMode`（Auto/Like/SqliteFts/PostgresTrigram） |
| Infrastructure | `Configuration/ConfigConsistencyValidator.cs` | 校验 `Ai:Rag:HybridSearchMode` 取值 |
| Contracts | `Ai/IAiKnowledgeSearchIndexInitializer.cs` | 新增全文索引初始化端口 |
| DocumentLibrary | `Application/DocumentCommandHandlers.cs` | 导入命令接入目标知识库授权 |
| Admin | `views/system/ai-knowledge/knowledge-detail-drawer.vue` | 只读授权摘要、上传 accept 对齐 |
| Admin | `views/ai/model/ai-model-drawer.vue` | Rerank 文案改为“检索结果重排，需兼容 /rerank 端点” |
| Admin | `views/ai/agent/agent-draft-modal.vue`、`api/ai/agent/model.d.ts` | 新增重排模型选择（仅 Rerank 类型） |
| Tests | `AiKnowledgeRetrievalSqliteTests.cs`、`AiKnowledgeKeywordSearchTests.cs`、`AiKnowledgeKeywordSearchSqliteTests.cs`、`RerankQuotaTests.cs` 等 | 仓储授权、检索越权、全文检索与降级、混合检索融合、重排降级与配额用例 |
| Docs | 本文件及关联文档 | 统一资源授权口径，同步混合检索/Rerank 能力描述 |
