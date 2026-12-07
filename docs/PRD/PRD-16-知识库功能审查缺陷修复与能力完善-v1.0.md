# PRD-16 · AI 知识库功能审查缺陷修复与能力完善

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.0（待评审）** |
| 编制角色 | 高级程序员 + 系统架构师（联合视角） |
| 编制日期 | 2026-12-07 |
| 上游依据 | 2026-12-07 产品经理《AI 知识库功能审查报告》；《需求说明 06 · AI 知识库》；《需求说明 02 · 组织机构权限架构》；PRD-10/11（知识库文档工作台、检索重排） |
| 适用代码 | 前端 `frontend/admin/src/views/system/ai-knowledge/**`、`frontend/admin/src/api/ai/knowledge/**`；后端 `backend/modules/MudAdmin.Modules.AiKnowledge/**` |
| 文档定位 | 承接审查结论，给出 **1 个 P1 功能缺陷 + 11 项 P2/P3 能力与一致性完善 + 前后端测试补齐** 的细粒度落地方案；结合现有 CQRS / FreeSql / 资源授权 / 契约基线 / vitest+xUnit 架构能力，不做框架级改造 |
| 不在本文 | 检索/重排算法本体（RRF / MMR / Lost-in-the-middle 等，零改动）；分块策略实现；向量后端（BuiltIn/PgVector/Qdrant）协议；业务端（biz/app）目录页 UI；智能体引用算法 |
| 落地约束 | 项目**未发布**（见记忆《项目未发布无需兼容老数据》），DTO / 契约 / 端点可直接改，不写数据迁移脚本；表结构变更经 FreeSql `UseAutoSyncStructure` 自动同步，仍只允许**显式实体映射** |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：基于知识库功能审查结论，结合现有架构能力沉淀 FIX-01~FIX-12（P1×2、P2×6、P3×4），含根因、细粒度落地步骤、涉及文件、测试矩阵与验收清单；确立"治理端下载解耦已发布约束、高级字段前端接线、文档软删除重构"三条主决策 | 架构/前端 |

> **行号说明**：文中 `file:line` 为评审源码快照，实施以**符号（类型 / 方法 / 常量名）**为准。项目未发布，契约与 DTO 无需向后兼容。

---

## 0. 先读：结论、边界与决策记录

### 0.1 一句话结论

知识库模块工程化程度很高（CQRS 纵向切片、双层权限、向量 outbox 最终一致、检索降级链完备、后端测试≈290 用例），**主链路完整、前后端路由 1:1 对齐**。本次不重构主体，只做两类收尾：**①修一个"有权限却下载不了"的 P1 缺陷（治理端原文下载被"已发布智能体"引用约束误伤）；②把后端已具备但前端未暴露的高级治理能力接线，并统一交互一致性、补齐前端测试**。文档删除改为逻辑删除以消除"误删不可恢复"的审计与回收风险。

### 0.2 关键决策记录（后续评审勿重开）

1. **D1 治理端原文下载与"已发布引用"解耦**：`AiKnowledgeContentReader.GetForUserAsync` 现有逻辑对**所有客户端**都要求"知识库被已发布智能体引用"（`ListPublishedKnowledgeIdsAsync`），导致管理端新建库直传文档"显示可下载却 403"；且 `isAdmin` 参数全程未使用（死参数）。**决策**：下载"是否要求已发布引用"由客户端域决定——治理端（`ClientId == InstallSeedData.AdminClientId` 或 `IsAdmin`）**不要求**，仅校验库启用 + 文档 Ready + `ReadBit` + 导入文档的源下载权；业务端（biz/app）保留已发布引用约束。以 `ICurrentUser.ClientId` 判定，常量复用 `InstallSeedData.AdminClientId`（`backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs:520`），不新增魔法字符串。
2. **D2 高级治理字段前端接线，不改后端**：后端 `AiKnowledgeVo/Bo/UpdateBo` 已含 `MetadataSchemaJson/ChunkingPreset/ChunkOverlapPercent/AutoQuestions`，且查询处理器已回填 VO（`ReadModels/AiKnowledgeQueryHandlers.cs:119-124`）；预览入参 `AiKnowledgePreviewBo` 已含 `MetadataFilter/MetadataKeys`（`Dtos/AiKnowledgeDtos.cs:88-92`）。**仅需前端 `model.d.ts` 声明 + 表单/校验/预览面板接线**，后端零改动（如校验缺口则用既有 `AiKnowledgeMetadataSchema.Normalize` / `AiKnowledgeChunkSizing.EnsureValid`）。
3. **D3 授权保存推进资源版本**：`IResourceGrantService.ReplaceAsync` 注释明确"本端口不持有业务版本，调用方负责事务与资源版本校验"（`IResourceGrantService.cs:5-6`）。现 `SaveAiKnowledgeGrantsCommandHandler` 校验 `Body.Version == knowledge.Version` 后**未推进版本**，导致并发静默覆盖。**决策**：新增仓储轻量方法 `TouchVersionAsync`（仅 `Version+1`、`UpdateTime`，CAS），授权保存成功后调用；第二个基于旧版本的保存将 `ConcurrencyConflict`。
4. **D4 上传 OSS 写入失败补偿**：`fileWriter.WriteAsync` 落 OSS 与 `AddDocumentAsync` 事务不等价，DB 失败留孤儿文件。**决策**：`UploadAiKnowledgeDocumentCommandHandler` 注入 `IKnowledgeFileStore`，`AddDocumentAsync` 抛错时 `try { fileStore.DeleteAsync(stored.OssId) } catch { 告警 }` 后 rethrow；复用删除文档路径既有端口（`AiKnowledgeCommands.cs:301-311`）与日志范式。
5. **D5 文档逻辑删除（重构，未发布一步到位）**：`AiKnowledgeDocument` 现为 `AuditableEntity` 无 `del_flag`，删除硬删。**推荐方案 A（本期）**：改继承为 `LogicalDeleteEntity`（含 `DelFlag`），`DeleteDocumentAsync` 改为逻辑删除（软删 chunks 随文档过滤隐藏，定时 Job 清理保留期外的软删文档及其 chunks）；知识库删除时级联软删（保留可追溯）。**可选方案 B（后续，视排期）**：在 A 基础上补"回收站"只读列表 + 恢复端点 + 前端 UI。本期默认落 A，B 不阻塞交付。
6. **D6 交互一致性批量收敛到现有范式**：分页统一到 antdv `Pagination` / VxeGrid `pagerConfig`；加载态单一来源；错误态从"仅 toast"改为"内联占位 + 重试"；上传重复检测改为"跨页服务端关键词查询"；批量重索引补 `Modal.confirm`；删除阻断原因改用 `Tooltip` 常驻（disabled 元素不触发 `Popconfirm`）。不新建表格/抽屉/弹窗框架，全部复用现有共享组件。
7. **D7 召回测试默认参数由后端下发**：`verify-panel.vue` 硬编码 `topK=5/threshold=0.2` 易与后端漂移。**决策**：扩展 `GET /ai/knowledge/limits` 返回 `DefaultTopK/DefaultThreshold`（取自 `AiRagOptions`；若 Options 缺键则新增配置键并同步 `backend/config.manifest.json`），前端从 `limits` 读取。
8. **D8 测试补齐以"审查缺口"为最小集**：前端补 `index.vue` 及 `knowledge-card/knowledge-search/knowledge-grants-modal/documents-search/references-panel/grants-panel`；后端补"下载三态 / 授权并发 / 上传 OSS 补偿 / 软删除可恢复"。不追求全量覆盖，覆盖本次改动面即可。
9. **D9 契约与权限基线随改随更**：DTO/端点变更后统一运行 `contract-gate.ps1 -UpdateBaseline`（或 `MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests`），人工审查 `docs/contracts/**` 与 `Baselines/permissions.baseline.json` diff 后提交；FIX-02/07 新增 i18n 键须中英同步。

### 0.3 明确不做（决策记录）

1. **不动检索/重排/分块算法**：`AiKnowledgeRetriever`、`AiVectorRrf`、`Rerank`、`RedundancyFilter`、`ContextBudget`、`LostInTheMiddle`、`ChunkingStrategy` 一律零改动。
2. **不改向量同步 outbox / 墓碑机制**：`AiKnowledgeVectorSynchronizer`、`AiKnowledgeVectorDelete` 状态机与重试策略不动。
3. **不新增第二套权限框架**：沿用 `AiKnowledgeResourceAccess`（Query/Read/Edit/Manage 位）+ `[RequirePermission]` 功能码 + `ApplyVisibilityAsync` 数据范围。
4. **不做业务端（biz/app）知识库目录页 UI 改造**：本方案仅保证 `AiKnowledgeCatalogController` 契约不受影响。
5. **不做完整回收站 UI**（仅方案 B 可选）：本期以 D5-A 的软删除 + 可恢复能力（端点级）为主。
6. **不重构 `SearchForm` / `VxeGrid` / `useVbenModal` 共享组件**：仅按既有 props 使用。

---

## 1. 背景与复核方法

### 1.1 触发输入

以产品经理视角对 AI 知识库（治理端列表页 + 文档工作台四 Tab）做功能梳理，验证前后端逻辑链条完整性、UI 心智、排版与单测覆盖。本方案承接该结论给出工程落地。

### 1.2 代码事实盘点（复核证据，逐条可复现）

| # | 事实 | 证据（符号 / 行号） |
|---|---|---|
| E1 | 原文下载对**所有客户端**都要求"库在已发布引用集合内"，`isAdmin` 未使用 | `Persistence/AiKnowledgeContentReader.cs:19-30`；`AiAgentKnowledgeStore.ListPublishedKnowledgeIdsAsync:48-54` |
| E2 | 下载端点把 `IsAdmin` 传入却无效，失败抛"无权读取" | `Controllers/AiKnowledgeController.cs:203-221` |
| E3 | 直传文档 `CanDownloadOriginal` 恒 `true`，前端恒显示"下载原文" | `Dtos/AiKnowledgeMapping.cs:19` |
| E4 | 后端 VO/BO 含高级字段，前端 model 缺失 | `Dtos/AiKnowledgeDtos.cs:53-63,212-252`；`frontend/admin/src/api/ai/knowledge/model.d.ts:32-84` |
| E5 | 查询处理器已回填高级字段到 VO（仅前端未接线） | `ReadModels/AiKnowledgeQueryHandlers.cs:119-124` |
| E6 | 上传先落 OSS 再 `AddDocumentAsync`，无失败补偿 | `Application/AiKnowledgeCommands.cs:253-257` |
| E7 | 授权保存校验版本但不推进版本 | `Application/AiKnowledgeCommands.cs:39-48`；`IResourceGrantService.cs:5-6` |
| E8 | 文档无 `del_flag`，删除硬删 chunks+document；知识库删除级联硬删 | `Persistence/AiKnowledgeEntityMappings.cs:44-82`；`AiKnowledgeRepository.cs:105-143,516-543` |
| E9 | 卡片分页 12 / 表格 20 不一致 | `views/system/ai-knowledge/index.vue:74,85` |
| E10 | 列表页双层 Spin + 错误仅 toast 落空态 | `index.vue:261-266,496-498,173-175` |
| E11 | 上传重复检测仅当前页 | `components/documents-panel.vue:319-324` |
| E12 | 批量重索引无二次确认；删除阻断 `Popconfirm` disabled 不弹 | `documents-panel.vue:468-520`；`index.vue:473-493`、`knowledge-card.vue:250-262` |
| E13 | 召回测试默认 `topK=5/threshold=0.2` 前端硬编码 | `components/verify-panel.vue:94-95` |
| E14 | 后端下载用例 mock 已发布集合，绕过了 E1 缺陷；授权并发无测试 | `tests/.../AiKnowledgeRepositorySqliteTests.cs:464` |
| E15 | 前端列表主页 `index.vue` 及多数组件无 `__tests__` | `views/system/ai-knowledge/__tests__` 仅覆盖 documents 相关 |

### 1.3 复核方法

沿"治理页 ↔ 检索/下载引擎"两条链路取证；对每条能力比对"引擎/后端认为可用"与"前端呈现/可操作"是否一致；沿 CRUD 逐跳核对"前端入参 → 契约 → 应用层 → 仓储 → 存储"。分级沿用 PRD-09/10/15：**P1** 明显功能/健壮性缺陷；**P2** 应补齐的能力或口径；**P3** 可观察交互改进。

---

## 2. 问题清单与分级

| 编号 | 等级 | 问题 | 影响（可复现） |
|---|---|---|---|
| **FIX-01** | P1 | 治理端原文下载被"已发布智能体引用"耦合，`isAdmin` 死参数（E1/E2/E3） | 新建库直传文档"显示可下载→点击 403"，核心操作不可用 |
| **FIX-02** | P2 | 高级治理字段（元数据 schema / 分块预设 / 重叠百分比 / 自动问题 / 元数据过滤）后端已就绪但前端未接线（E4/E5） | 能力存在但用户不可见/不可配，宣传≠交付 |
| **FIX-03** | P2 | 上传 OSS 写入失败无补偿（E6） | DB 插入失败留下孤儿文件 |
| **FIX-04** | P2 | 授权保存不推进资源版本（E7） | 两管理员并发保存静默覆盖、丢失更新 |
| **FIX-05** | P2 | 文档硬删除、无软删/回收（E8） | 误删不可恢复、无审计留痕 |
| **FIX-06** | P2 | 分页默认值 12/20 不一致，卡片分页能力弱（E9） | 切视图每页数突变、无页码/条数选择 |
| **FIX-07** | P3 | 列表双层 Spin；错误仅 toast 落空态（E10） | 可能双 spinner；加载失败被误读为"暂无数据" |
| **FIX-08** | P3 | 上传重复检测仅当前页（E11） | 跨页同名同大小重复入队 |
| **FIX-09** | P3 | 批量重索引无确认；"刷新状态"文案歧义；删除阻断解释不可见（E12） | 危险级别与确认不对齐；阻断原因看不到 |
| **FIX-10** | P3 | 召回测试默认参数前端硬编码（E13） | 后端默认变更后前端漂移 |
| **FIX-11** | P1 | 前端列表主页及多数组件零测试（E15） | 缺陷修复无回归保护 |
| **FIX-12** | P2 | 后端下载三态/授权并发/上传补偿/软删除缺测试（E14） | 关键改动无护栏 |

**规模评估**：FIX-01（后端小改 + 测试）、FIX-02（前端表单/预览，中）、FIX-03（后端小改）、FIX-04（后端小改 + 仓储方法）、FIX-05（后端实体+仓储重构，中大）、FIX-06~10（前端一致性，小~中）、FIX-11~12（测试，中）。

---

## 3. 目标与非目标

### 3.1 目标（可衡量）

| 目标 | 可衡量口径 |
|---|---|
| 下载可用 | 治理端任意有 `ReadBit` 的知识库，直传 Ready 文档可下载（未被任何智能体引用时同样成功）；业务端仍受"已发布引用"约束 |
| 能力可见 | 知识库表单可配置元数据 schema / 分块预设 / 重叠百分比 / 自动问题；召回/自验面板可按元数据过滤；后端能力与 UI 一致 |
| 无孤儿 | 上传在 DB 失败时 OSS 不残留（补偿删除或告警留痕） |
| 并发安全 | 基于旧版本的授权保存返回并发冲突，不静默覆盖 |
| 可恢复 | 误删文档/知识库可通过逻辑删除保留，具备恢复能力（方案 A）/回收站（方案 B） |
| 交互一致 | 分页一致、单一加载态、错误可辨、危险操作有确认、阻断原因可读 |
| 测试护栏 | 本次改动的前后端分支均有对应单测；门禁全绿 |

### 3.2 非目标

见 §0.3。

---

## 4. 总体方案

### 4.1 现有架构能力盘点（复用什么）

| 能力 | 位置 | 本次用法 |
|---|---|---|
| CQRS（Command/Query + Handler，`ITransactionalCommand`） | `Application/AiKnowledgeCommands.cs` / `Queries.cs` / `ReadModels` | 新增 `TouchVersionAsync` 调用、上传补偿均在既有 Handler 内 |
| 资源授权位（Query/Read/Edit/Manage） + 数据范围 | `AiKnowledgeAccessGuard`、`AiKnowledgeResourceAccess` | FIX-01 沿用 `CanAccessAsync(ReadBit)` |
| 客户端域常量 | `InstallSeedData.AdminClientId/BizClientId/AppClientId` | FIX-01 用 `ICurrentUser.ClientId` 比对 |
| DTO 派生 + VO 回填 | `Dtos/AiKnowledgeDtos.cs`、`ReadModels/AiKnowledgeQueryHandlers.cs` | FIX-02 后端零改，前端接线 |
| 领域校验 | `AiKnowledgeMetadataSchema.Normalize`、`AiKnowledgeChunkSizing.EnsureValid` | FIX-02 前端复述校验口径 |
| 文件端口 | `IKnowledgeFileWriter`（上传）、`IKnowledgeFileStore`（删除） | FIX-03 补偿删除 |
| 授权端口 | `IResourceGrantService.ReplaceAsync`（不持版本） | FIX-04 模块自管版本 |
| 逻辑删除基类 | `LogicalDeleteEntity`（含 DelFlag） | FIX-05 文档改继承 |
| VxeGrid / Pagination / SearchForm / useVbenModal | `@/components` | FIX-06~09 前端一致性 |
| 契约基线 | `docs/contracts/**`、`Baselines/permissions.baseline.json` | D9 更新 |
| 测试基建 | xUnit（`Modules.AiKnowledge.Tests`）、vitest（`views/.../__tests__`） | FIX-11/12 |

### 4.2 设计原则

1. **最小改动、复用优先**：能改前端接线的不动后端；能复用端口的不新增框架。
2. **单一事实来源**：下载放行依据统一到"客户端域 + 权限位"，不再依赖 `isAdmin` 死参数；默认召回参数统一由后端下发。
3. **fail-closed**：下载/授权失败一律拒绝并给明确文案；补偿删除失败仅告警不阻断（业务已成功或已失败，需人工兜底）。
4. **未发布可一步到位**：DTO、实体、契约直接改，不写迁移脚本；逻辑删除改变查询语义需全量回归（见 §8）。
5. **可观测**：新增补偿/清理/并发冲突走 `[LoggerMessage]` 源生成日志，中文文案。

### 4.3 目标接口与权限矩阵（改造后）

| 能力 | 端点 | 权限码（功能） | 资源位 | 变更点 |
|---|---|---|---|---|
| 下载原文 | `GET /ai/knowledge/{id}/documents/{documentId}/content` | `ai:knowledge:read` | ReadBit | FIX-01：治理端跳过"已发布引用"校验 |
| 知识库增改 | `POST/PUT /ai/knowledge` | `add`/`edit` | ManageBit | FIX-02：BO 承载高级字段（已存在） |
| 授权保存 | `PUT /ai/knowledge/{id}/grants` | `permission:set` | ManageBit | FIX-04：保存后推进版本 |
| 上传文档 | `POST /ai/knowledge/{id}/documents` | `document:upload` | EditBit | FIX-03：补偿删除 |
| 删除文档 | `DELETE /ai/knowledge/{id}/documents/{documentId}` | `document:remove` | EditBit | FIX-05：逻辑删除 |
| 恢复文档（方案B） | `POST /ai/knowledge/{id}/documents/{documentId}/restore` | `document:remove`（新 `document:restore` 可选） | EditBit | FIX-05b |
| 召回默认参数 | `GET /ai/knowledge/limits` | `ai:knowledge:list` | — | FIX-10：增 `defaultTopK/defaultThreshold` |

> 权限码沿用既有种子（`InstallSeedData.cs:369-384`），本方案不新增功能权限码；方案 B 的恢复端点若需独立权限再单列（默认复用 `document:remove`）。

### 4.4 交付里程碑

| 里程碑 | 内容 | 依赖 |
|---|---|---|
| M1 | FIX-01 + FIX-12(下载三态) — P1 先修 | 无 |
| M2 | FIX-02 前端高级字段接线 + 契约更新 | M1 前端基线 |
| M3 | FIX-03 / FIX-04（后端健壮性）+ 对应测试 | 无 |
| M4 | FIX-05 文档逻辑删除重构 + 回归 | M3 |
| M5 | FIX-06~10 交互一致性 | M2 |
| M6 | FIX-11 前端测试补齐 + 全量门禁 | M1~M5 |

---

## 5. 数据与契约变更

### 5.1 后端 DTO（`MudAdmin.Api.Contracts/Ai/AiKnowledgeDtos.cs`，实际位于模块 `Dtos/`）

- **FIX-01**：不改 DTO；仅 `AiKnowledgeContentReader` 方法签名调整（见 §6.1）。
- **FIX-02**：DTO 已含 `MetadataSchemaJson/ChunkingPreset/ChunkOverlapPercent/AutoQuestions`（VO/BO/UpdateBO）与 `AiKnowledgePreviewBo.MetadataFilter/MetadataKeys`，**无需变更**。文档 VO 的 `EnhanceNote/MetaFieldsJson` 已在映射（`AiKnowledgeMapping.cs:30-31`）。
- **FIX-05**：`AiKnowledgeDocument` 实体新增继承 `LogicalDeleteEntity`（`DelFlag` 列），VO 无需暴露 `DelFlag`。
- **FIX-10**：`AiKnowledgeLimitsVo` 增加 `DefaultTopK`（int）、`DefaultThreshold`（double）。

### 5.2 前端契约（`frontend/admin/src/api/ai/knowledge/model.d.ts`）

```ts
// FIX-02：AiKnowledge 与 AiKnowledgePayload 增补（后端 VO/BO 已有）
metadataSchemaJson?: null | string;   // JSON 字段数组串
chunkingPreset?: null | string;        // paper/laws/table/presentation/one
chunkOverlapPercent?: null | number;   // 0-50，留空沿用固定重叠字符数
autoQuestions?: null | boolean;        // 留空沿用全局开关

// FIX-02：AiKnowledgePreviewPayload 增补
metadataFilter?: null | Record<string, unknown>; // 或后端约定的结构
metadataKeys?: null | string[];

// FIX-10：AiKnowledgeLimits 增补
defaultTopK: number;
defaultThreshold: number;
```

> 实施前需以 `AiKnowledgePreviewBo.MetadataFilter/MetadataKeys` 的真实类型为准对齐（评审确认后回填）。若后端为 `string`（JSON）与 `IReadOnlyList<string>`，前端按对应 TS 类型声明。

### 5.3 应用层与端口

- **FIX-01**：`IAiKnowledgeContentReader.GetForUserAsync(long userId, bool requirePublishedReference, long knowledgeId, long documentId, CancellationToken ct)`。实现内：`if (requirePublishedReference && !published.Contains(knowledgeId)) return null;`，其余校验保持。
- **FIX-03**：`UploadAiKnowledgeDocumentCommandHandler` 增注 `IKnowledgeFileStore fileStore` + `ILogger<...>`（partial，`[LoggerMessage]` 补偿失败告警）。
- **FIX-04**：`IAiKnowledgeRepository` 新增 `Task<bool> TouchVersionAsync(long id, int expectedVersion, DateTime nowUtc, CancellationToken ct)`（仅 `SET Version=Version+1, UpdateTime`，`WHERE Id AND Version=expected`）；`SaveAiKnowledgeGrantsCommandHandler` 注入 `TimeProvider`，`ReplaceAsync` 后调用之，`false → ConcurrencyConflictException`。
- **FIX-05**：`IAiKnowledgeRepository.DeleteDocumentAsync` 语义改逻辑删除；新增（方案B）`RestoreDocumentAsync`；查询统一 `del_flag='0'`（`LogicalDeleteEntity` 若配置全局过滤器则自动生效，需在映射/查询处验证）。

### 5.4 种子与权限

- 本方案默认**不新增**权限码与菜单；`InstallSeedData.cs` 权限段不动。
- 若落方案 B 且恢复端点需独立授权：新增 `ai:knowledge:document:restore`（菜单按钮 id 段按 `docs/需求说明-01` §FR-11 规则分配），并更新 `Baselines/permissions.baseline.json`。

### 5.5 契约基线

- 变更端点（`limits` 增字段）与 DTO 后运行：`./tools/contract-gate.ps1 -UpdateBaseline`，人工审查 `docs/contracts/**` 与权限基线 diff 后提交。
- `backend/config.manifest.json`：若 FIX-10 需在 `AiRagOptions` 新增 `DefaultTopK/DefaultThreshold` 键（当既有 Options 无对应键时），必须同步登记 consumer=`MudAdmin.Modules.AiKnowledge`。

---

## 6. 详细修复方案

### 6.1 P1 缺陷

#### FIX-01 治理端原文下载解耦"已发布引用"

**根因**：`GetForUserAsync` 先 `ListPublishedKnowledgeIdsAsync`（= 被已发布智能体版本引用的库集合）过滤，命中不到即 `null`；`isAdmin` 传入却未用。管理端新建库未被引用 → 下载失败；而映射层直传文档 `CanDownloadOriginal=true` → 前端显示可下载。

**方案**：
1. `IAiKnowledgeContentReader` / `AiKnowledgeContentReader`：签名增加 `bool requirePublishedReference`，逻辑改为：
   - `userId>0` 校验（保留）
   - `requirePublishedReference` 为真时：`ListPublishedKnowledgeIdsAsync` 必须包含该库，否则 `null`
   - `accessGuard.CanAccessAsync(ReadBit)`（保留，必须）
   - 库存在且 `Status==Enabled`（保留）
   - 文档存在且 `Status==Ready`（保留）
   - 导入文档（`SourceDocumentId!=null`）源下载权（保留）
2. `AiKnowledgeController.Content`：
   ```csharp
   var requirePublished = !(currentUser.IsAdmin
       || string.Equals(currentUser.ClientId, InstallSeedData.AdminClientId, StringComparison.Ordinal));
   var file = await contentReader.GetForUserAsync(userId, requirePublished, id, documentId, ct);
   ```
   `ICurrentUser.ClientId` 已存在（`ICurrentUser.cs:25`）。
3. 业务端（biz/app）`ClientId != admin`，`requirePublished=true`，保持"只看已发布引用库"的安全语义。

**涉及文件**：`Application/Ports/IAiKnowledgeContentReader.cs`、`Persistence/AiKnowledgeContentReader.cs`、`Controllers/AiKnowledgeController.cs`。

**验收**：见 §7.2 三态用例（治理端未引用成功 / 治理端已引用成功 / 业务端未引用 403 / 业务端已引用成功）。

#### FIX-11 前端列表主页及组件测试补齐（P1，详见 §7.1）

**理由**：`index.vue` 是产品第一入口（双视图切换、搜索、分页、状态开关、删除、授权），当前零测试；FIX-06~09 会改动它，必须先建护栏。

**方案**：新建 `index.test.ts` 覆盖：视图切换保留筛选、卡片分页回退、状态切换成功后刷新、删除二次确认、权限禁用态、空态/错误态；另补 `knowledge-card`、`knowledge-search`、`knowledge-grants-modal`、`documents-search`、`references-panel`、`grants-panel` 的渲染与交互测试。详见 §7.1 矩阵。

### 6.2 P2 能力与健壮性

#### FIX-02 高级治理字段前端接线

**方案（纯前端 + 契约）**：
1. `model.d.ts` 按 §5.2 增补字段。
2. `knowledge-form-modal.vue`：
   - **分块预设** `chunkingPreset`：`Select`（paper/laws/table/presentation/one，allowClear=沿用全局）。
   - **重叠百分比** `chunkOverlapPercent`：`FormInputNumber`（0–50，allowClear），与 `chunkOverlapChars` 互斥提示（二选一：设百分比则忽略固定重叠，文案说明）。
   - **元数据 schema** `metadataSchemaJson`：`TextArea` + 保存前 JSON 校验（须为字段数组或 `{"fields":[...]}`，键名/类型合法；与 `AiKnowledgeMetadataSchema.Normalize` 口径一致）。
   - **自动问题** `autoQuestions`：`Switch`（三态：跟随全局/开/关，用 allowClear 的 Select 或带默认的开关组表达"沿用全局=null"）。
   - 保存时若**预设/重叠/元数据/自动问题变化**，复用既有"修改会重建索引"确认逻辑（`knowledge-form-modal.vue:185-207` 已有分块参数确认，扩展覆盖新字段）。
3. `verify-panel.vue`（召回/自验）：
   - 增"元数据过滤"输入（`metadataFilter` 键值对 + `metadataKeys` 多选），提交进 `aiKnowledgePreview` payload；默认折叠，避免干扰常规使用。
4. i18n：`pages.system.aiKnowledge.*` 新增以上字段标签/提示（中英同步，见附录 A）。
5. 后端零改；如发现 VO 未回填某字段（复核 E5 已回填四字段，但仍需确认 `metadataSchemaJson` 在 list 与 detail 两条查询均回填），按需补 `Decorate/MapToVo`。

**验收**：新建/编辑知识库可配置四项高级参数并正确回显；召回测试可按元数据过滤且结果与不过滤有差异；修改触发重建索引确认。

#### FIX-03 上传 OSS 失败补偿

**方案**：`UploadAiKnowledgeDocumentCommandHandler`：
```csharp
var stored = await fileWriter.WriteAsync(...);
try
{
    var document = AiKnowledgeDocument.Create(...);
    await repository.AddDocumentAsync(document, ct);
    return AiKnowledgeMapping.ToDocumentVo(document);
}
catch (Exception ex) when (ex is not OperationCanceledException)
{
    try { await fileStore.DeleteAsync(stored.OssId, ct); }
    catch (Exception cleanupEx) { Log.LogUploadOssCompensationFailed(logger, cleanupEx, stored.OssId); }
    throw;
}
```
（`IKnowledgeFileStore` 与删除路径同端口，见 `AiKnowledgeCommands.cs:284,301-311`；日志走源生成。）

**验收**：注入"AddDocumentAsync 抛错"的仓储替身，断言 `fileStore.DeleteAsync` 被调用一次且异常重新抛出；补偿失败仅告警不吞原始异常。

#### FIX-04 授权保存推进版本

**方案**：
1. 仓储新增 `TouchVersionAsync(id, expectedVersion, nowUtc, ct)`：
   ```csharp
   var affected = await fsql.Update<AiKnowledgeRow>()
       .Set(a => a.Version, expectedVersion + 1)
       .Set(a => a.UpdateTime, nowUtc)
       .Where(a => a.Id == id && a.Version == expectedVersion && a.DelFlag == "0")
       .ExecuteAffrowsAsync(ct);
   return affected > 0;
   ```
2. `SaveAiKnowledgeGrantsCommandHandler` 注入 `TimeProvider`；`ReplaceAsync` 成功后调用 `TouchVersionAsync(...)`；返回 false → `ConcurrencyConflictException`。
3. 注意顺序：先 `ReplaceAsync` 再推进版本（同事务，任一步失败整体回滚）；保持 `Body.Version` 前置校验。

**验收**：两并发保存（同 expected version）第二次抛并发冲突；授权成功版本 +1；列表/详情 `version` 与授权页一致。

#### FIX-05 文档逻辑删除重构（方案 A 本期 / 方案 B 可选）

**方案 A（本期）**：
1. `Domain/AiKnowledgeDocument` 继承由 `AuditableEntity` 改为 `LogicalDeleteEntity`（获得 `DelFlag`）；`Persistence/AiKnowledgeEntityMappings.cs` 增加 `DelFlag` 列映射（`del_flag`），确认 `UseAutoSyncStructure` 自动同步。
2. `AiKnowledgeRepository.DeleteDocumentAsync`：改为 `UPDATE ... SET DelFlag='1', Version+1 WHERE Id AND KnowledgeId AND Version=expected`；不再硬删 chunks；返回成功由 affected 判定。
3. **查询口径**：所有文档/分段/向量目标读取处加 `del_flag='0'` 过滤。若 FreeSql 全局逻辑删除对 `LogicalDeleteEntity` 自动生效则验证之；否则逐查询补 `.Where(a => a.DelFlag == "0")`（重点：`GetDocuments`、`ListKeywordChunks`、`ListEmbeddingTargets`、索引器读取、catalog 文档查询）。
4. `AiKnowledgeRepository.DeleteAsync`（删知识库）：级联改为**软删子文档**（`SET DelFlag='1'`）而非硬删；chunks 保留，由清理 Job 处理。
5. **清理 Job**（新增 `AiKnowledgeSoftDeletePurgeJob` 或并入现有维护 Job）：按 `AiRagOptions.SoftDeleteRetentionHours`（新增配置键 + manifest 登记）定期硬删"DelFlag=1 且 UpdateTime 早于保留期"的文档及其 chunks，并确保对应向量墓碑已生成。
6. 向量侧：软删文档仍需触发其 chunk 的向量墓碑删除（复用 `CreateDeleteTombstones` 逻辑），保证检索不返回已删文档。

**方案 B（可选，后续）**：新增 `POST .../restore` 端点（`RestoreDocumentAsync`：`DelFlag='0'` + 重新 Pending 触发重建或复用 digest）、`GET .../deleted` 回收站列表、前端"回收站"抽屉（复用 `useVbenDrawer`），并考虑 `ai:knowledge:document:restore` 权限码。

**风险提示**：逻辑删除会改变全部读取语义，属本方案最大面改动，必须全量回归（见 §8）。若排期紧张，可与产品确认**本期仅方案 A 的"软删除留痕 + 不可见"能力，回收站 UI 延后**。

**验收**：删除文档后列表/检索/分段均不可见；DB 中该行 `DelFlag='1'` 且 chunks 保留；恢复（B）后重新可见；清理 Job 过期后硬删；向量检索不再命中已删文档。

#### FIX-12 后端关键改动测试（详见 §7.2）

覆盖：FIX-01 下载三态、FIX-03 OSS 补偿、FIX-04 授权并发、FIX-05 软删除与检索隔离。

### 6.3 P3 交互一致性

#### FIX-06 分页统一
- `index.vue`：卡片 `cardPage.pageSize` 由 12 → 20（与表格一致）；卡片底部分页由"上一页/下一页"改为 antdv `Pagination`（`show-size-changer`、`show-quick-jumper`、`page-size-options=[12,20,50,100]`），与表格 `pagerConfig.pageSize` 对齐。
- 保持"删末页回退"逻辑（`index.vue:168-172`）。

#### FIX-07 加载态与错误态
- 移除 `index.vue` 表格模式外层大 `Spin`（`:261-266`），让 VxeGrid 用自身 `proxyConfig.showLoading:true` + `#loading`；卡片模式保留 `cardLoading` 局部 Spin。避免双 spinner。
- `loadCards` catch：设置 `errorMsg` ref，模板在空数据且 `errorMsg` 时显示"加载失败 + 重试"占位（替代仅 toast）；表格 `#empty` 结合 `filtersActive` 区分"筛选无结果（含清空筛选）/ 暂无知识库 / 加载失败"。

#### FIX-08 上传重复检测跨页
- `use-document-upload.ts` 的 `confirmDuplicate` 改为：入队前调用一次服务端查询（`aiKnowledgeDocuments({ keyword: fileName, pageSize: 200 })`）比对 `fileName + fileSize`，命中则 `Modal.confirm`/`message` 提示"已存在同名同大小文档，是否继续"；保留本地同批去重。
- 或（更省请求）由 `documents-panel` 维护"本次已见文件名集合"并在服务端分页切换时累积；二者择一，推荐前者实现简单。

#### FIX-09 确认与文案
- 批量重索引：`aiKnowledgeBatchReprocess` 前加 `Modal.confirm`（与批量删除一致）。
- `refreshStatus` 文案 i18n 改为"刷新"（"刷新状态"→"刷新"，中英同步）。
- 删除/停用阻断：为 disabled 的 `action-button` 外层包 `Tooltip`，`title` 展示引用智能体名称（`referenceNames`），使"为何不能删/停"常驻可读；`Popconfirm` 不再承担解释职责（disabled 时不弹）。

#### FIX-10 召回默认参数后端下发
- 后端：`AiRagOptions` 增 `DefaultTopK`（默认 5）/`DefaultThreshold`（默认 0.2）（若无则新增键并登记 manifest）；`AiKnowledgeLimitsVo` 增两字段；`GetLimits` 组装时带出。
- 前端：`verify-panel.vue` 用 `limits.defaultTopK/defaultThreshold` 初始化，不再硬编码。

---

## 7. 单元测试方案（矩阵）

### 7.1 前端（vitest，`frontend/admin/src/views/system/ai-knowledge/__tests__`）

| 文件 | 覆盖点 | 关键断言 |
|---|---|---|
| `index.test.ts`（新增） | 视图切换保留筛选；卡片分页回退；状态切换成功刷新；删除确认；权限禁用；空/错误态 | 切换后 `aiKnowledgeList` 入参含当前筛选；删除末页空页回退；`statusSavingId` 流程；无权限按钮 disabled |
| `knowledge-card.test.ts`（新增） | 引用阻断禁用删除/停用；状态标签；操作 emit | blocked 时按钮禁用且 Tooltip 含引用名 |
| `knowledge-search.test.ts`（新增） | 提交/重置 emit 值形态 | keyword/name/status 归一去空 |
| `knowledge-grants-modal.test.ts`（新增） | 保存入参含 version；reload emit | `aiKnowledgeSaveGrants` 被调用且带 version |
| `documents-search.test.ts`（新增） | 阶段映射（all/onlyFailed/status） | `stageParams` 正确 |
| `references-panel.test.ts`（新增） | 分组渲染、空态 | 按状态分组计数 |
| `grants-panel.test.ts`（新增） | 只读摘要 + 打开弹窗 emit | `manage` 事件 |
| `knowledge-form-modal.test.ts`（扩展） | 高级字段提交/回显/校验；重建索引确认 | payload 含 `chunkingPreset/chunkOverlapPercent/metadataSchemaJson/autoQuestions`；非法 JSON 被拦截 |
| `verify-panel.test.ts`（扩展） | 默认 topK/threshold 来自 limits；元数据过滤入参 | preview payload 含 `metadataFilter/metadataKeys` |
| `documents-panel.test.ts`（扩展） | 批量重索引确认；跨页重复检测 | 未确认不调用 batch；重复命中提示 |

### 7.2 后端（xUnit，`backend/tests/MudAdmin.Modules.AiKnowledge.Tests`）

| 文件 | 覆盖点 | 关键断言 |
|---|---|---|
| `AiKnowledgeContentReaderTests`（新增） | 治理端未引用成功 / 治理端已引用成功 / 业务端未引用 403 / 业务端已引用成功 / 文档非 Ready 403 / 导入文档无源下载权 403 | `requirePublishedReference=false` 且未引用 → 返回内容；`true` 且未引用 → null |
| `AiKnowledgeUploadCompensationTests`（新增） | `AddDocumentAsync` 抛错时补偿删除 OSS | `fileStore.DeleteAsync` 调用 1 次、异常重抛；补偿失败仅告警 |
| `AiKnowledgeGrantsConcurrencyTests`（新增） | 同版本并发保存第二个冲突；成功版本 +1 | 第二次 `ConcurrencyConflictException`；`Version` 递增 |
| `AiKnowledgeSoftDeleteTests`（新增/扩展） | 删除后列表/检索/分段不可见；恢复后可见；清理 Job 过期硬删；向量墓碑 | 软删行 `DelFlag='1'`；`ListKeywordChunks` 不含；恢复 `DelFlag='0'` |
| `AiKnowledgeRepositorySqliteTests`（修订） | 修正现有下载用例：**不再**默认 mock 已发布集合，补未引用治理端场景 | 见 FIX-01 三态 |

> 集成类用例按 `Requires=MySQL/Qdrant` 标注，缺环境用 `Skip.If(...)` 显式跳过（AGENTS 硬约束，禁止假绿）。

### 7.3 门禁命令（收尾必跑）

```powershell
# 后端（backend/）
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests

# 变更 DTO/端点后先更新契约与权限基线（人工审查 diff 后提交）：
./tools/contract-gate.ps1 -UpdateBaseline

# 前端（frontend/）
pnpm typecheck
pnpm --dir admin test:unit src/views/system/ai-knowledge/__tests__
pnpm lint
```

---

## 8. 风险与回滚

| 风险 | 影响 | 对策 |
|---|---|---|
| FIX-05 逻辑删除改变读取语义，遗漏某查询过滤 → 已删文档仍出现在检索/列表 | 高 | 全量梳理文档/分段/向量读取点补 `del_flag='0'`；写集成用例断言检索隔离；FreeSql 若启用全局过滤器则验证其覆盖 |
| FIX-05 chunks 保留导致存储膨胀 | 中 | 清理 Job 按保留期硬删；配置 `SoftDeleteRetentionHours` 控制 |
| FIX-01 误放行业务端 | 高 | 仅治理端 `ClientId==AdminClientId || IsAdmin` 放宽；业务端保持已发布约束；三态用例覆盖 |
| FIX-02 元数据 JSON 格式非法致后端拒绝 | 中 | 前端保存前按 `AiKnowledgeMetadataSchema.Normalize` 口径校验；后端已兜底 |
| FIX-04 推进版本与其它写路径冲突 | 低 | 只增 `Version+1`，不改其它字段；CAS 且同事务 |
| 契约基线漂移 | 中 | 统一 `contract-gate.ps1 -UpdateBaseline` + 人工审查 diff |
| 新增配置键未登记 manifest → 启动自检/架构门禁红 | 中 | FIX-05/FIX-10 新增键同步 `config.manifest.json` |

**回滚策略**：FIX-01/03/04/06~10 均为局部改动，可独立回退对应 commit；FIX-05 涉及表结构（新增 `del_flag` 列），因项目未发布可直接反向移除映射列（FreeSql 不删列，需人工或重建测试库），回退时以"恢复硬删语义 + 移除过滤"为一步。

---

## 9. 交付验收清单

- [ ] FIX-01：治理端未引用库的直传 Ready 文档可下载；业务端未引用返回 403；三态单测通过
- [ ] FIX-02：表单可配置/回显四项高级参数；召回面板可按元数据过滤；非法 JSON 被拦截；i18n 中英齐全
- [ ] FIX-03：上传 DB 失败触发 OSS 补偿删除；补偿失败仅告警；单测通过
- [ ] FIX-04：并发授权第二次冲突；版本推进；单测通过
- [ ] FIX-05：软删文档全链路不可见、可恢复（B）、清理 Job 生效、向量墓碑生成；集成用例通过
- [ ] FIX-06：卡片/表格分页一致（20 起，可选条数），卡片有页码与跳转
- [ ] FIX-07：单一加载态；错误内联占位 + 重试；空态区分筛选无结果
- [ ] FIX-08：跨页同名同大小重复检测提示
- [ ] FIX-09：批量重索引二次确认；"刷新"文案；删除阻断 Tooltip 可读
- [ ] FIX-10：召回默认参数来自 `limits`
- [ ] FIX-11：`index.vue` 及新增组件测试通过
- [ ] FIX-12：后端关键改动测试通过
- [ ] 门禁：ArchTests / ContractTests / Modules.AiKnowledge.Tests / 前端 typecheck+lint+test 全绿
- [ ] 契约与权限基线已更新并人工审查 diff

---

## 附录 A · i18n 新增键（`pages.system.aiKnowledge.*`，中英同步）

| 键 | 中文 | 英文（示例） |
|---|---|---|
| `metadataSchema` | 元数据 Schema | Metadata Schema |
| `metadataSchemaTip` | JSON 字段数组，如 `[{"key":"dept","type":"string"}]` | JSON array of fields |
| `chunkingPreset` | 分块预设 | Chunking Preset |
| `chunkingPresetInherit` | 沿用全局 | Inherit global |
| `chunkOverlapPercent` | 重叠百分比 | Overlap Percent |
| `autoQuestions` | 自动生成问题 | Auto-generate Questions |
| `autoQuestionsInherit` | 沿用全局 | Inherit global |
| `metadataFilter` | 元数据过滤 | Metadata Filter |
| `refresh` | 刷新 | Refresh |
| `loadFailedRetry` | 加载失败，请重试 | Load failed, please retry |
| `duplicateUploadWarn` | 已存在同名同大小文档，是否继续上传？ | A file with the same name and size exists. Continue? |
| `batchReprocessConfirm` | 将对所选文档重新索引，确认继续？ | Reindex selected documents? |

## 附录 B · 接口与 DTO 变更一览

| 端点 / DTO | 变更 |
|---|---|
| `GET /ai/knowledge/limits` → `AiKnowledgeLimitsVo` | 增 `DefaultTopK`、`DefaultThreshold` |
| `AiKnowledgeContentReader.GetForUserAsync` | 签名增 `bool requirePublishedReference` |
| `IAiKnowledgeRepository` | 增 `TouchVersionAsync`；（方案B）`RestoreDocumentAsync` |
| `AiKnowledgeDocument` 实体 | 继承 `LogicalDeleteEntity`（`del_flag`） |
| 前端 `model.d.ts` | `AiKnowledge/AiKnowledgePayload/AiKnowledgePreviewPayload/AiKnowledgeLimits` 增字段 |

## 附录 C · 关键文件清单

**后端**：`Application/AiKnowledgeCommands.cs`、`Application/Ports/IAiKnowledgeContentReader.cs`、`Application/Ports/IAiKnowledgeRepository.cs`、`Persistence/AiKnowledgeContentReader.cs`、`Persistence/AiKnowledgeRepository.cs`(+`.VectorSync.cs`)、`Persistence/AiKnowledgeEntityMappings.cs`、`Domain/AiKnowledgeDocument.cs`、`Controllers/AiKnowledgeController.cs`、`Dtos/AiKnowledgeDtos.cs`、`Jobs/*`（清理 Job）、`backend/config.manifest.json`、`backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs`（仅方案B）。

**前端**：`views/system/ai-knowledge/index.vue`、`knowledge-card.vue`、`knowledge-form-modal.vue`、`components/verify-panel.vue`、`components/documents-panel.vue`、`api/ai/knowledge/model.d.ts`、`api/ai/knowledge/index.ts`、i18n `pages/ai/knowledge*.json`、`views/system/ai-knowledge/__tests__/*`。

**契约/测试**：`docs/contracts/**`、`Baselines/permissions.baseline.json`、`tests/MudAdmin.Modules.AiKnowledge.Tests/*`。