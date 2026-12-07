# PRD-11 · 知识库文档来源接入与导入闭环

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.2（四维评审后修订，可直接实施）** |
| 编制角色 | 产品经理 + 系统架构师（联合评审），v1.2 追加架构师/高级程序员/QA 复核 |
| 编制日期 | 2026-12-07 |
| 适用代码 | `frontend/admin/src/views/system/ai-knowledge/**`、`frontend/admin/src/api/{ai/knowledge,document}/*`、`frontend/packages/{contracts,core,documents,ai,foundation}/src/**`、`frontend/home/src/views/ai/knowledge/**`、`frontend/app/src/views/ai/**`、`backend/modules/MudAdmin.Modules.DocumentLibrary/**`、`backend/modules/MudAdmin.Modules.AiKnowledge/**`、`backend/framework/MudAdmin.Api.Contracts/{Documents,Ai}/**` |
| 上游依据 | 《需求说明 04 · 文档管理》§FR-8、《需求说明 06 · AI 知识库》§FR-2/§FR-5、PRD-07 v2.0、PRD-10 v2.0（文档工作台页重构） |
| 文档定位 | 补齐「知识库 → 文档中心」的反向入口（复用既有导入管线）；把导入链路 6 个既有缺陷一次修完；**原文下载叠加源文档 ACL**，消除"导入即绕过文档权限"（Q-2 裁决） |
| 不在本文 | 知识库治理本体（CRUD/索引算法/分块策略/向量同步/授权内核）；文档中心页面重构与文档版本能力；**知识库检索与分段阅读的权限叠加**（仅原文下载叠加源文档 ACL）；自动订阅式导入 |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：确认"入口可双向、管线唯一"；新增文档模块批量导入端点；修复停用库导入静默/索引饥饿/上传不校验状态三个缺陷；补来源字段与来源列；给出选择器交互规格、权限矩阵、测试与验收口径 | 产品/架构 |
| v1.1 | 2026-12-07 | **Q-1/Q-2 裁决落地**：① Q-1 同意修订需求基线（入口双向，§5.7）；② **Q-2 否决"原文下载不受源文档 ACL 约束"** → 新增 B-6（原文下载叠加源文档 `Download` 权限）与 D-11/D-12，方案从"5 个缺陷"扩为"6 个缺陷"，新增合同端口 `IDocumentDownloadAccessReader`、两处 VO 行级能力位 `canDownloadOriginal`、三端按钮显隐；③ 工时 2.2 → 2.6 人日；④ R-2 由"已知边界"关闭为"必须修" | 产品/架构 |
| **v1.2** | 2026-12-07 | **四维评审修订**（§0.3）：① **B-6 修正为"功能权限码 + 资源位"双门**——端口实现必须与 `DocumentController.Download` 同权（`document:document:download` 功能码 + `DocumentActions.Download` ACL），v1.1 只做 ACL 会漏掉功能码，构成新的越权面；② **端口只保留批量方法**，删除冗余的 `CanDownloadAsync`；③ **B-1 的 join 追加 `del_flag='0'`**（软删知识库不得占用索引批次）；④ **删掉单篇导入端点**（`POST /document/{id}/knowledge-import`）与其 Command/Validator/前端方法，导入写入路径收敛为唯一批量端点——项目未发布，不留过渡实现（D-13）；⑤ 文档中心导入弹窗改为**一次批量请求**，B-4 的"准确口径"从"只在新入口生效"扩展为"两个入口同等准确"；⑥ 判重语义收敛为**按（文档, 知识库）对**计算，明确"部分已有"的返回口径（D-14）；⑦ 修正 v1.1 中"2 个新端点"等表述与 §6/§7/§8/§9 口径；⑧ 新增 F-2 的 `document:list` 门（打开选择器必须能调文档列表） | 架构/程序/QA 复核 |

> **行号说明**：文中 `file:line` 为编制时的源码快照，实施以**符号**（类名/方法名/常量名）为准。
> **前置约束**：导入链路的存储语义**已经是引用式**（不复制字节），本方案不改变该语义，也不引入第二套导入实现。

---

## 0. 决策记录

### 0.1 已定（v1.0 起，v1.1 追加 D-11/D-12）

| 编号 | 决策 | 结论与理由 |
|---|---|---|
| **D-1** | 入口形态 | **入口可双向，管线唯一**：在知识库文档页新增「从文档中心添加」，与文档中心既有「导入知识库」共用同一个聚合行为、同一个集成事件、同一个幂等消费者。**不新增导入服务、不复制字节、不新增知识库表**。 |
| **D-2** | 批量端点归属 | 放在**文档模块**（`DocumentLibrary`），不放 `AiKnowledge`。文档聚合、行锁（`IDocumentRepository.GetForUpdateAsync`）、`DocumentActions.Edit` 裁决、`RequestKnowledgeImport` 都在文档模块；放 AI 模块只能靠事件往返，权限失败会退化成**异步静默失败**（与 B-2 同类问题）。 |
| **D-3** | 权限码 | **不新增权限码**，复用 `document:document:edit`（端点）+ `ai:knowledge:document:upload`（按钮归属）与资源位。理由：新增码要同步 `InstallSeedData`、`permissions.baseline.json`、菜单按钮种子与存量角色授权，收益低于成本；且「源文档编辑 + 目标库编辑文档」是 `需求说明 04` §FR-8.3 与 `需求说明 06` §FR-5.6 的既有规则。 |
| **D-4** | 事务语义 | 批量导入 **all-or-nothing**（全成功或整单失败），对齐既有 `MoveDocumentsCommand`。不做逐条部分成功。理由：单事务内 N 个文档行锁 + 事件入发件箱；部分成功会让"哪几篇成功"取决于异步消费结果，前端无法立即呈现。**"已在库"不计作失败**，它在提交前被剔除（见 D-5/D-14），不参与 all-or-nothing 判定。 |
| **D-5** | 判重数据来源 | 复用**既有只读端口** `IDocumentKnowledgeImportReader.GetByDocumentIdsAsync`（`backend/framework/MudAdmin.Api.Contracts/Documents/IDocumentKnowledgeImportReader.cs`），由批量命令同步算出"已在目标库"的文档并跳过；前端置灰复用 `DocumentItem.knowledgeImports`。**不新增"已导入 id 列表"端点**。 |
| **D-6** | 停用知识库 | 停用库**一律拒绝**新增内容（导入 + 上传），并修复因此产生的**索引饥饿**。停用库不可被检索、不可被智能体绑定，继续吸收内容只会堆积 `Pending` 行。 |
| **D-7** | 来源回跳 | 本期**不做**深链跳转：文档列表页不支持按 id 定位（`frontend/admin/src/views/document/list/index.vue` 无 `useRoute`），来源列只展示标签 + 编号提示，跳转进二期。 |
| **D-8** | 草稿/归档 | **不硬禁**（既有文档中心入口允许），但选择器默认只列 `Published`，切换到全部状态并选中未发布文档时提交前**二次确认**，文案说明"导入后知识库读者可按本库授权查看"。硬禁会改变既有行为且缺少产品依据。 |
| **D-9** | 契约基线 | `openapi.baseline.json` **必须**重生成并逐项审查（**1 个新端点、1 个删除端点** + 管理端 VO 2 个字段 + 目录 VO 1 个字段 + 2 个新 DTO）；`permissions.baseline.json` 有 **1 增 1 删**（`DocumentController.BatchImportKnowledge` 增、`DocumentController.ImportKnowledge` 删），逐项确认无新增权限码常量。 |
| **D-10** | 既有入口 | 文档中心「导入知识库」**交互不变**（仍可多选文档 + 多选目标库、相同弹窗），但**请求与返回口径改变**：由 N 次单篇请求改为 1 次批量请求，提示从"成功 N 篇"改为"已提交 N 篇 / M 篇已在所选知识库"。这是行为修正（B-4），不是交互重设计。 |
| **D-11** | 原文下载鉴权（Q-2） | **叠加源文档 `Download` 权限**：`SourceDocumentId != null` 的知识文档，原文下载在"知识库 `ReadBit` + 已发布库 + 库启用 + 文档 `Ready`"之外，还要求当前用户**同时具备**文档功能码 `document:document:download` 与源文档 `DocumentActions.Download`（与 `DocumentController.Download` 完全同权）。实现走**新增合同端口**（`Api.Contracts/Documents`），`DocumentLibrary` 用既有 `IDocumentAccessChecker.ApplyVisibilityAsync(user, Download)` + `PermissionChecker` 实现；`AiKnowledge` 只调端口，**禁止**引用文档模块或直查 `document` 表。直传文档（`SourceDocumentId == null`）行为不变。 |
| **D-12** | 行级能力位 | 管理端 `AiKnowledgeDocumentVo` 与业务端 `AiKnowledgeCatalogDocumentVo` 均新增 `CanDownloadOriginal`，由列表处理器用同一端口**按页批量**求值一次；前端按该位显隐下载按钮，避免"点了才 403"（`需求说明 06` §3.1 可交互原则）。能力位**只用于显隐**，服务端仍独立复核（H-8）。 |
| **D-13** | 写路径唯一 | **删除单篇导入端点**（`POST /document/{id}/knowledge-import`）及其 Command/Handler/Validator/前端 API 方法，只保留 `POST /document/batch/knowledge-import`。理由：批量端点是单篇的超集（单文档 = N=1），两套写路径会让权限/启停/判重校验出现两个维护点；项目未发布，无外部消费方，不存在兼容负担。 |
| **D-14** | 判重语义 | **按（文档, 知识库）对**计算：对每篇文档求"目标库中缺哪些"，缺集为空 → 计入 `duplicatedDocumentIds`（整篇跳过）；缺集非空 → 只对缺的库发事件，计入 `submittedDocumentIds`。单库场景即"已在该库则跳过"；多库场景不把"部分已有"报成成功也不报成失败。 |
| **D-15** | 容量上限 | 单次 **≤100 篇文档**（与选择器上限一致）、**≤50 个目标库**（沿用既有校验上限）。上限收在 `ImportDocumentsToKnowledgeCommandValidator`（FluentValidation 自动注册），处理器用同一常量做防御，不写两处魔法数。 |

### 0.2 原待定项（已由产品负责人裁决）

| 编号 | 事项 | 裁决 | 落地 |
|---|---|---|---|
| **Q-1** | 是否修订 `docs/需求说明-06-AI知识库.md:61`「不做：文档中心导入入口的重复建设」与 `docs/需求说明-04-文档管理.md:219` §FR-8.1（单向入口） | **同意修订**（2026-12-07） | 按 D-1 改写为"入口可双向，管线与权限判定唯一"，具体条目见 §5.7 |
| **Q-2** | 是否接受"导入后知识库读者可下载原文、且不再受源文档 ACL 约束" | **不接受**（2026-12-07） | 转为 **B-6 + D-11 + D-12**：原文下载叠加源文档 `Download`；检索与分段阅读仍按知识库授权（边界见 §6 R-2） |

### 0.3 四维评审结论（v1.2，逐视角）

> 结论先行：**方案成立，入口补齐与 6 个缺陷都真实存在**；但 v1.1 有 4 处必须修的偏差（1 处安全面、1 处冗余实现、1 处索引口径、1 处范围声明），已在 v1.2 内联修订。

#### 0.3.1 产品经理视角

| 检查项 | 结论 |
|---|---|
| 问题真实性 | 成立。E3（知识库页只有上传）、E5（停用库导入零行仍返回成功）、E6（停用库 `Pending` 占满批次）、E8（重复导入静默成功）均经源码复核。E5+E6 是**同一根因的两个出口**（停用库既能吸内容又永不消费），必须同批修。 |
| 方案必要性 | 成立且必要。现状不是"缺入口"，而是**导入链路不具备被第二个入口复用的安全性**——直接加按钮会把 E5/E8/E9 的可见性放大 10 倍。 |
| 业务逻辑完整性 | 补 3 条口径（v1.2 D-13/D-14 与 F-2）：① 用户点"确定"后必须**立刻看到结果口径**（提交 N / 跳过 M），不能只有 `R.Ok`；② **"部分目标库已有"**（文档中心可多选库）必须有确定语义，否则提示词无法写；③ 选择器打开的前提是能读文档列表，按钮显隐不能漏 `document:list`。 |
| 是否当前能力下的最优解 | 是。**不新增表、不复制字节、不新增权限码、不新增导入服务**是正确取舍；v1.1 唯一的产品级浪费是保留"单篇端点 + 批量端点"两条写路径，让"准确口径"只在新入口生效。项目未发布，v1.2 直接收敛为一条（D-13），文档中心弹窗顺带获得准确口径。 |
| 交互取舍 | 保留 D-8（默认只看 `Published`、选未发布要二次确认）与 D-7（来源列不做深链）。理由充分：硬禁未发布会改变既有文档中心行为，深链要动文档列表的路由契约。 |

#### 0.3.2 系统架构师视角

| 检查项 | 结论 |
|---|---|
| 前后端闭环 | 闭环成立：选择器（`documentList` 读）→ 批量端点（`ITransactionalCommand`）→ 领域事件 → 发件箱 → AiKnowledge 幂等消费 → `Pending` → 索引 Job → `Ready`；列表读回 `sourceDocumentId` / `canDownloadOriginal`。 |
| 模块边界 | 端口方向正确（`Api.Contracts` 放契约、各自模块放实现），不构成程序集环；`DependencyTests.模块不得依赖…其他模块` 仍成立。 |
| **B-6 的鉴权口径（必须修）** | `DocumentController.Download` 是 `[RequirePermission("document:document:download")]` + `DocumentActions.Download` ACL **双门**；v1.1 的端口实现只调 `ApplyVisibilityAsync(Download)`，**漏掉功能权限码**。后果：只有知识库 `ReadBit`、没有文档下载功能码的用户（或角色被收窄后）可直接下载原文，与文档中心不同权。更危险的是文档 ACL 的部门范围兜底建立在"有参与角色"的前提上，缺功能码时数据范围才不受限（`DocumentAiReader.RequireUser` 已就此写过注释）。**v1.2 强制端口内先判功能码再判 ACL。** |
| **端口形状（必须简化）** | `CanDownloadAsync(id)` 只是 `GetDownloadableIdsAsync([id]).Count>0` 的语法糖，单条调用方只有 1 处；保留两个方法会让"能力位按页批量"与"单篇判定"出现两套入口。v1.2 只留批量方法。 |
| **B-1 的扫描口径（必须补）** | 只 join `status = Enabled` 不够：`ai_knowledge` 有软删（`del_flag`），被删库残留的知识文档（历史数据或删除流程中断）同样不会被消费。v1.2 的 join 同时限定 `del_flag = '0'`。 |
| 事务与事件 | 批量 all-or-nothing 正确：行锁 + 事件在提交前入发件箱，异常即整体回滚；`DocumentKnowledgeImportGuard` 与彻底删除共用同一行锁。升序加锁解决与批量删除/移动的死锁窗口。 |
| 幂等 | 三层：命令层判重（按对）、消费层 `exists → continue`、DB 唯一索引 `uk_ai_knowledge_document_source`。 |
| 兼容性 | 删除单篇端点会改 `openapi.baseline.json` 与 `permissions.baseline.json`（删 1 项、增 1 项），项目未发布，无外部消费方；前端唯一调用点是文档中心弹窗，同批改写。 |

#### 0.3.3 高级程序员视角（重复与冗余）

| # | 发现 | 处置 |
|---|---|---|
| 1 | 单篇导入端点 / Command / Validator / 前端 `documentKnowledgeImport` 与批量端点功能完全重叠（批量即 N=1 的超集） | **删除单篇**，前端两处入口共用 `documentBatchKnowledgeImport` |
| 2 | `IDocumentDownloadAccessReader` 的双方法 | 只保留 `GetDownloadableIdsAsync` |
| 3 | v1.1 让文档中心弹窗继续用 `Promise.allSettled` 逐篇提交 | 改为一次批量请求；成功/跳过口径与知识库页完全一致，顺手消掉"部分成功"文案分支 |
| 4 | 判重逻辑若写在处理器内联查询会与 `IDocumentKnowledgeImportReader` 漂移 | 只调只读端口，禁止新增"已导入 id 列表"端点（沿用 D-5） |
| 5 | 来源列容易在列表/详情各写一遍 | 后端 `AiKnowledgeMapping` 单点映射字段；前端 `helpers.ts` 提供 `documentSourceOf(row)` 纯函数，模板只调用 |
| 6 | 选择器"可选/已导入/无编辑权"三分判断若写在模板里无法单测 | 下沉 `pickImportableDocuments(rows, knowledgeId)`（纯函数，返回三类），模板只渲染 |
| 7 | 权限门表达式在工具栏与空态重复 | 提取 `canImportFromDocumentCenter` / `canUpload` 两个 `computed`，模板复用 |

#### 0.3.4 质量保障视角

| 检查项 | 结论与动作 |
|---|---|
| 可测性 | 后端三层（处理器单测、SQLite 仓储、ArchTests/ContractTests 门禁）与前端纯函数/组件测均可落地；**v1.2 补 4 类此前会漏的用例**：功能权限码缺失（下载被拒）、软删知识库不占批次、多库部分已有（duplicated 口径）、选择器缺 `document:list` 时的降级。 |
| 可观测性 | 批量响应即口径（不依赖日志）；`OperLog` 记录动作与目标；停用库拒绝为同步中文错误（不是异步静默）。 |
| 回归面 | 删除单篇端点会动 2 份基线 + 2 个既有后端用例 + 2 个前端用例，已列在 §7/§9，不做"顺带"修改。 |
| 无法自动化的部分 | 三端按钮显隐的视觉走查、契约基线 diff 的人工逐项确认（脚本只保证"与代码一致"）。 |

---

## 1. 背景与问题定位

### 1.1 触发输入

知识库文档页只能上传本地文件；用户治理某个知识库时，若想要"把文档中心里已有的正式文档纳进来"，必须离开当前页 → 去文档中心 → 逐篇（或批量）选中 → 再选目标知识库。**任务动线被切断**，且知识库页看不到"这篇文档是从文档中心来的还是直传的"。

上一轮评审结论：需求合理，缺的是**入口的另一半**，不是能力；同时发现导入链路上若干既有缺陷会被新入口放大。

### 1.2 量化事实（复核后）

| # | 事实 | 证据 | 判定 |
|---|---|---|---|
| E1 | 后端**已有**导入能力，方向为「文档 → 知识库」 | `DocumentLibrary/Controllers/DocumentController.cs:302-306`；`Application/DocumentCommandHandlers.cs:868-887`；前端 `frontend/admin/src/views/document/list/document-knowledge-modal.vue` | 属实 |
| E2 | 存储已是**引用式**：共享 `Document.OssId`，登记 `SourceDocumentId` | `AiKnowledge/Domain/AiKnowledgeDocument.cs:25-27`；`AiKnowledgeRepository.cs:407-445`；唯一索引 `uk_ai_knowledge_document_source`（`AiKnowledgeEntityMappings.cs:62`） | 属实 |
| E3 | 知识库文档页只有上传，无"从文档中心添加" | `frontend/admin/src/views/system/ai-knowledge/components/documents-panel.vue:514`（工具栏）、`:703`（空态） | 属实 |
| E4 | 知识库文档 VO **不返回来源** | `AiKnowledge/Dtos/AiKnowledgeDtos.cs:201-222`；`Dtos/AiKnowledgeMapping.cs:8-28` | 属实 |
| E5 | 停用知识库导入**静默成功**（零行） | `DocumentLibrary` 侧只调 `EnsureCanImportAsync`；`AiKnowledgeDocumentImportAuthorizer` 只校验 `EditBit`，不校验启停；`AiKnowledgeRepository.ImportDocumentAsync` 用 `enabledIds` 过滤停用库后 `imported=0`，端点仍 `R.Ok`（`:417-420`） | 属实 |
| E6 | 停用库的 `Pending` 行会**占满索引批次并饿死启用库** | `AiKnowledgeRepository.GetPendingDocumentIdsAsync`（`:522-529`）不排除停用库，按 `UpdateTime, Id` 取前 N；`AiKnowledgeIndexer.IndexAsync` 对停用库直接 `return false`（`Application/AiKnowledgeIndexer.cs:37-43`，不 Claim、不改状态）；`AiKnowledgeIndexJob` 每轮重取同一批（`Jobs/AiKnowledgeIndexJob.cs:30`） | 属实（P0，此前未登记） |
| E7 | 上传不校验知识库状态 | `UploadAiKnowledgeDocumentCommandHandler`（`Application/AiKnowledgeCommands.cs`，校验大小/扩展名/`EditBit`，无启停判断）；索引器跳过停用库 | 属实 |
| E8 | 重复导入静默成功 | `AiKnowledgeRepository.ImportDocumentAsync` 命中已存在即 `continue`（`:429-431`），返回计数 0，端点仍成功；文档中心弹窗按 HTTP 成功计"成功数" | 属实 |
| E9 | 原文下载**绕过**文档 ACL | `AiKnowledgeContentReader.GetForUserAsync`（`Persistence/AiKnowledgeContentReader.cs:25-45`）：只校验已发布库集合 + `ReadBit` + 库启用 + 文档 `Ready` | 属实（Q-2 否决 → 必须修，见 B-6） |
| E10 | 权限码错配：知识库页直接加按钮会 403 | 端点要求 `document:document:edit` + 源文档 `Edit` ACL；知识库页现有按钮只判 `ai:knowledge:document:upload` + `canEditDocuments`（`documents-panel.vue:77-94`） | 属实 |
| E11 | 判重数据**已就绪**，无需新端点 | `DocumentItem.knowledgeImports: DocumentKnowledgeImport[]`（含 `knowledgeId`/`knowledgeName`/`status`，`frontend/packages/contracts/src/document/model.ts:63-69`）；文档列表逐个回填（`DocumentLibrary/ReadModels/DocumentQueryHandlers.cs` 经 `importReader`） | 属实 |
| E12 | 文档列表页不支持按 id 深链 | `frontend/admin/src/views/document/list/index.vue` 无 `useRoute`/`route.query` 读取 | 属实 |
| E13 | 需求基线与本需求冲突 | `docs/需求说明-06-AI知识库.md:61`（不做重复入口）、`:106`（FR-2.3 只描述导入语义）、`:172`（FR-5.6 双权限）；`docs/需求说明-04-文档管理.md:219`（FR-8.1 单向入口） | 属实（见 Q-1） |
| E14 | 文档下载是**功能码 + ACL 双门**，不是单 ACL | `DocumentController.Download` 标 `[RequirePermission("document:document:download")]`；`DocumentAccessChecker.BuildActions` 只产出资源位；`DocumentAiReader.RequireUser` 的注释明确"功能权限门必须先于 ACL"，否则数据范围兜底会在无参与角色时放大 | 属实（v1.2 据此修订 B-6） |
| E15 | 单篇与批量是同一行为的两个写路径 | 单篇 `POST /document/{id}/knowledge-import` + `ImportDocumentToKnowledgeCommand` + Validator + 前端 `documentKnowledgeImport`；文档中心弹窗用 `Promise.allSettled` 逐篇提交，N 篇 = N 次事务 + N 次事件派发，且只能统计"HTTP 成功" | 属实（v1.2 合并，D-13） |
| E16 | 判重数据按（文档 → 各库）返回，天然支持多库 | `AiKnowledgeDocumentImportReader.GetByDocumentIdsAsync` 返回 `(DocumentId, KnowledgeId, …)` 全量行，`knowledgeImports` 是一对多 | 属实（D-14 依据） |

### 1.3 结论

需求本身是**入口补齐**，不是新能力；真正的工程量在**把导入链路修到"可被第二个入口安全复用"**。E5/E6 是两个必须一起修的产品级缺陷：新入口若把文档导进停用库，用户会看到"操作成功但列表没变化"，同时这批 `Pending` 行会持续挤占索引批次。Q-2 裁决后 E9 从"已知边界"升级为必做项：入口一旦铺开，"导入即绕过文档下载权限"会被直接放大，必须在同批收敛。

v1.2 的额外结论：**E10 与 E14 是同一类错误的两面**——权限判定被拆在两个地方（功能码在控制器特性、资源位在 ACL 服务），任何"旁路复用"都必须把两半都搬过去。因此 B-6 的端口不是"再查一次 ACL"，而是"复刻文档中心下载端点的完整鉴权链"。

---

## 2. 目标与非目标

### 2.1 目标

| 目标 | 可衡量口径 |
|---|---|
| 入口双向 | 知识库文档页可在**不离开页面**的情况下，从文档中心挑 1–100 篇文档导入当前库 |
| 单一管线 | 两个入口走**同一个批量端点** → 同一 `Document.RequestKnowledgeImport` 聚合行为 → 同一 `DocumentImportToKnowledgeRequestedEvent`；代码中不存在第二处"导入实现"，也不存在第二处"判重实现" |
| 判重可见 | 选择器对"已在当前库"的文档置灰并标注；批量提交返回 `submitted` / `duplicated` 两组 id（多库时按对判定） |
| 来源可对账 | 知识库文档列表新增「来源」列：`直传` / `文档中心`（tooltip 显示来源文档编号） |
| 原文下载不越权 | 导入文档的原文下载额外要求文档功能码 `document:document:download` + 源文档 `Download`；无权限的行不出现下载入口，直接调接口返回无权限（不泄露存在性） |
| 停用库拒绝 | 停用库上「上传」「从文档中心添加」均禁用并给出原因；绕过 UI 直接调接口返回明确中文错误 |
| 索引不被饿死 | 停用库的 `Pending` 行不进入索引扫描批次；重新启用后自动恢复索引 |
| 权限不打架 | 按钮可见性 = 权限码 + 源侧权限 + 能力位 + 库启用同时满足，点击不出现"先 403 再解释" |
| 门禁全绿 | ArchTests / ContractTests（基线已审查）/ UnitTests / Modules.DocumentLibrary.Tests / Modules.AiKnowledge.Tests / 前端 `lint`（含 `check:api-drift`、`check:i18n`）+ `typecheck` + `test:unit` |

### 2.2 非目标

- 不做文档内容同步：源文档改名/归档不回写知识库（文档无内容编辑能力，当前不会失真；见 §6）。
- 不做双向实时引用、不做按分类/标签的自动订阅导入（二期）。
- 不新增权限码、不新增菜单、不改种子数据。
- 不改索引/分块/向量/授权内核；`AiKnowledgeContentReader` 只叠加源文档 `Download`（D-11），不改知识库四个动作位。
- **不把源文档 ACL 叠加到检索与分段阅读**：知识库仍是独立检索资产，分段可见性由知识库授权决定（§6 R-2）。
- 不改文档中心导入弹窗的**交互**（仍是"选文档 → 选库 → 确定"），但请求与提示口径同批改为批量端点（D-10/D-13）。
- 不做业务端/移动端**导入**入口（业务端仍不做知识治理，见 `需求说明 06` §3.2）；但其原文下载按钮需按 D-12 显隐。

---

## 3. 总体方案

### 3.1 信息架构前后对比

**现状**

```
文档中心 → 列表 → 行/批量操作「导入知识库」→ 选目标知识库（可多选）→ 提交
AI 知识库 → 文档工作台 → 仅「上传文档」
```

**目标**

```
文档中心 → …「导入知识库」（保留，交互不变）
AI 知识库 → 文档工作台 → 「从文档中心添加」→ 选择器（搜索/分类/状态/多选）
                                    └→ 提交 → 复用同一导入事件 → Pending → 索引
         文档表 → 新增「来源」列（直传 / 文档中心）
任意端下载原文 → 直传：知识库 ReadBit
                → 导入：知识库 ReadBit + 源文档 Download（B-6）
```

### 3.2 端到端时序（提交后发生了什么）

```
前端选择器（或文档中心导入弹窗）
  └─ POST /document/batch/knowledge-import { documentIds[], knowledgeIds[] }   ← 唯一写入口
       └─ ImportDocumentsToKnowledgeCommand (ITransactionalCommand)
            ① RequireUser + 去重 + 上限（≤100 文档 / ≤50 库）
            ② EnsureCanImportAsync(knowledgeIds)         ← 目标库 EditBit + 启停（B-2 修复点）
            ③ GetByDocumentIdsAsync(documentIds)         ← 按（文档, 库）对判重（D-14）
            ④ 逐篇（升序）GetForUpdateAsync              ← 文档行锁，与彻底删除串行
            ⑤ CheckAsync(Edit) + document.RequestKnowledgeImport(缺失库集合)
            ⑥ AggregateEvents.MarkSaved
       └─ 提交：发件箱落 DocumentImportToKnowledgeRequestedEvent → 提交后同步派发
           └─ AiKnowledge 消费者（Inbox 幂等）→ ImportAiKnowledgeDocumentCommand
               └─ ImportDocumentAsync：保底跳过停用库 + 唯一索引兜底
                   └─ 知识文档 Pending → AiKnowledgeIndexJob → 分块/向量 → Ready
```

关键：**接口返回"已提交"，不代表已入库**。事件在提交后立即派发（同请求内尽力完成，超时/失败则留在发件箱由中继重试，见 `DomainEventOutboxDispatcher`），因此列表通常在下一次刷新即可见；UI 文案必须写"已提交导入"，并在提交后回第 1 页（必要时等待轮询收敛）。

**原文下载判定链（B-6 之后）**

```
GET /ai/knowledge/{id}/documents/{documentId}/content
  ├─ ① 库在"已发布知识集合"中            （既有）
  ├─ ② 知识库 ReadBit                      （既有）
  ├─ ③ 库启用 + 文档 Ready                 （既有）
  ├─ ④ 文档 SourceDocumentId == null → 放行（直传）
  │    否则 → IDocumentDownloadAccessReader.GetDownloadableIdsAsync([sourceId])
  │            ├─ 功能码 document:document:download（与文档中心下载端点同权）
  │            └─ DocumentActions.Download 资源位（Published + 部门范围 / 非 Published 只认所有者或显式授权）
  └─ 任一不满足 → null → 控制器抛"无权限"（不区分"不存在"与"无权"）
```

行级能力位：两个文档列表端点（管理端 `{id}/documents`、业务端 `catalog/{id}/documents`）各用同一端口**按页批量**求值一次 `canDownloadOriginal`，前端据此显隐下载按钮。

### 3.3 权限矩阵（改造后）

| 能力 | 按钮可见性（前端） | 功能权限码（端点） | 资源位 / ACL | 变化 |
|---|---|---|---|---|
| 查看文档列表/来源 | `ai:knowledge:document:list` | `ai:knowledge:document:list` | `QueryBit` | 不变（多一列） |
| 上传文档 | `ai:knowledge:document:upload` + `canEditDocuments` + **库启用** | `ai:knowledge:document:upload` | `EditBit` + 库启用（后端新增） | **行为收紧**（B-3） |
| 从文档中心添加 | `ai:knowledge:document:upload` + **`document:list`**（选择器要读列表）+ `document:document:edit` + `canEditDocuments` + **库启用** | `document:document:edit`（批量端点）；`document:list`（选择器列表） | 目标库 `EditBit` + 源文档 `Edit` | **新增入口**（复用码） |
| 批量导入（API） | — | `document:document:edit` | 目标库 `EditBit` + 源文档 `Edit` | **新增端点**（替换原单篇端点） |
| 下载原文（直传文档） | `ai:knowledge:read` + `canRead` + `canDownloadOriginal` | `ai:knowledge:read` | 知识库 `ReadBit` | 不变（能力位对直传恒真） |
| 下载原文（文档中心导入） | 同上 | `ai:knowledge:read` | 知识库 `ReadBit` + **`document:document:download`** + **源文档 `Download`** | **新增双门叠加**（B-6/D-11） |
| 重新索引 / 删除 | 不变 | 不变 | 不变 | 不变 |

> 说明：`ai:knowledge:document:upload` 在本方案中的语义扩大为"往库里加文档"（上传 + 从文档中心添加），因此**不新增权限码**；`document:document:edit` 是源侧写门槛，`document:list` 是选择器的读门槛，二者都必须在按钮上显式判一次（E10），否则用户点了才 403。下载原文的源侧门槛是**功能码 `document:document:download` + 资源位 `Download` 两道**（E14），缺一不可。

### 3.4 硬约束（违反即返工）

> **H-1｜不得新增第二套导入实现。** 批量端点只做"入参整理 + 权限 + 判重 + 逐个调用 `Document.RequestKnowledgeImport`"；知识库侧仍然只消费 `DocumentImportToKnowledgeRequestedEvent`。任何"直接插 `ai_knowledge_document`"的写法都违反模块边界（模块禁止直写他模块表）。
>
> **H-2｜批量命令必须持文档行锁。** 沿用 `GetForUpdateAsync`（与彻底删除共用行锁，`DocumentKnowledgeImportGuard` 的串行化前提），并对 `documentIds` **升序排序后加锁**，避免两个批量请求逆序加锁死锁。
>
> **H-3｜停用库拒绝点必须收敛在一处裁决 + 两处兜底。** 启停校验**裁决点**只有两处：`AiKnowledgeDocumentImportAuthorizer`（导入）与 `UploadAiKnowledgeDocumentCommandHandler`（上传）；仓储 `ImportDocumentAsync` 的 `enabledIds` 过滤**保留但只作并发兜底**（校验后库被停用），控制器与前端**不得**各自再判一次。仓储兜底命中即静默丢弃，不得作为用户可见判定。
>
> **H-4｜新增文案必须走 i18n。** 前端源码禁止中文字面量（`frontend/scripts/check-i18n.mjs` 门禁），中英文语言包必须同时补齐。
>
> **H-5｜不得为"来源列"新增读接口。** 来源字段随 `AiKnowledgeDocumentVo` 返回；判重数据随 `DocumentItem.knowledgeImports` 返回。
>
> **H-6｜不改既有导出与调用点。** 新方法加到 `@mud/documents` 的 `createDocumentApi` 与 `frontend/admin/src/api/document/index.ts` 的解构导出；被删除的单篇方法必须把两处调用点同批改完，不允许留下悬挂导出。
>
> **H-7｜原文下载的源文档判定必须走合同端口，且必须复刻完整鉴权链。** 端口放 `Api.Contracts/Documents`，实现放 `DocumentLibrary`；`AiKnowledge` 只能依赖端口，**禁止**引用 `MudAdmin.Modules.DocumentLibrary` 或直查 `document` 表。端口实现必须依次满足：① 功能权限码 `document:document:download`（超管 `*:*:*` 放行）；② `DocumentActions.Download` 资源位（`Published` + 部门范围、非 `Published` 只认所有者/显式授权、回收站默认排除）。**不得退化为"能看见就能下载"，也不得只做 ACL 而漏功能码。**
>
> **H-8｜能力位只下发、不替代鉴权。** `canDownloadOriginal` 仅用于前端显隐；服务端在 `AiKnowledgeContentReader` 内**必须**重新判定，禁止以列表返回的布尔值绕过。
>
> **H-9｜判重只经只读端口，口径只在一处。** "已在库"必须由 `IDocumentKnowledgeImportReader` 计算；命令内不得直查 `ai_knowledge_document`，也不得为前端另开"已导入 id"查询端点。前端置灰只读 `DocumentItem.knowledgeImports`，不自行推断。

### 3.5 文件与模块清单

**后端**

```
framework/MudAdmin.Api.Contracts/
└── Documents/IDocumentDownloadAccessReader.cs             # 新增：原文下载的源文档授权端口

modules/MudAdmin.Modules.DocumentLibrary/
├── Dtos/DocumentDtos.cs                                  # 加 DocumentBatchKnowledgeImportBo / Vo
├── Application/DocumentCommands.cs                       # 删单篇命令，加 ImportDocumentsToKnowledgeCommand
├── Application/DocumentCommandHandlers.cs                 # 删单篇 Handler，加批量 Handler（判重 + 行锁 + 权限）
├── Application/Validators/DocumentValidators.cs           # 删单篇 Validator，加批量 Validator（上限常量单点）
├── Application/DocumentDownloadAccessReader.cs            # 新增：功能码 + ApplyVisibilityAsync(Download) 实现端口
├── DocumentLibraryModule.cs                              # 注册新端口
└── Controllers/DocumentController.cs                      # 删 POST {id}/knowledge-import，加 POST batch/knowledge-import

modules/MudAdmin.Modules.AiKnowledge/
├── Dtos/AiKnowledgeDtos.cs                               # 工作台 VO 加 SourceDocumentId+CanDownloadOriginal；目录 VO 加 CanDownloadOriginal
├── Dtos/AiKnowledgeMapping.cs                            # 映射来源
├── Application/AiKnowledgeDocumentImportAuthorizer.cs     # 加启停校验（B-2）
├── Application/AiKnowledgeCommands.cs                     # 上传命令加启停校验（B-3）
├── Persistence/AiKnowledgeRepository.cs                   # 待索引扫描排除停用库/软删库（B-1）
├── Persistence/AiKnowledgeContentReader.cs                # 下载叠加源文档 Download（B-6）
└── ReadModels/AiKnowledgeQueryHandlers.cs                 # 两处列表按页填 canDownloadOriginal

tests/MudAdmin.Modules.DocumentLibrary.Tests/              # 批量导入 + 下载授权端口用例（替换原单篇用例）
tests/MudAdmin.Modules.AiKnowledge.Tests/                  # 授权/上传/扫描/映射/原文下载用例
tests/MudAdmin.ContractTests/Baselines/{openapi,permissions}.baseline.json  # 重生成
```

**前端**

```
frontend/packages/contracts/src/document/model.ts          # 批量导入入参/结果类型（删单篇 Payload）
frontend/packages/contracts/src/ai/index.ts                # AiKnowledgeCatalogDocument.canDownloadOriginal
frontend/packages/documents/src/api/index.ts               # documentBatchKnowledgeImport（删 documentKnowledgeImport）
frontend/packages/ai/src/views/ai-knowledge-browser.vue    # 业务端下载按钮按行能力位显隐
frontend/admin/src/api/document/index.ts                   # 解构导出批量方法（删单篇）
frontend/admin/src/api/ai/knowledge/model.d.ts             # sourceDocumentId / canDownloadOriginal
frontend/admin/src/views/document/list/
├── document-knowledge-modal.vue                            # 改一次批量请求 + 提交/跳过口径
└── __tests__/document-knowledge-modal.test.ts              # 同步断言
frontend/admin/src/views/system/ai-knowledge/
├── components/documents-panel.vue                          # 工具栏/空态入口 + 来源列 + 上传/下载显隐
├── components/document-picker-modal.vue                    # 新增：选择器
├── helpers.ts                                              # 新增 pickImportableDocuments / documentSourceOf 纯函数
└── __tests__/{helpers,document-picker}.test.ts             # 新增/扩展
frontend/app/src/views/ai/KnowledgeView.vue                 # 移动端行级下载按钮显隐

frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json
```

---

## 4. Bug 修复

> 编号即实施顺序。**B-1 / B-2 / B-6 为 P0**（分别影响索引吞吐、导入可用性、越权访问），B-3 / B-4 / B-5 为 P1。

### B-1｜停用知识库的待索引文档会饿死启用库（P0）

**现象**：某知识库被停用后，其库内 `Pending` 文档在停用期间一直停在待处理；如果这类文档攒够一批（默认 `IndexBatchSize`，上限 100），**其他启用库新上传的文档不再被索引**。

**证据**
- `AiKnowledgeRepository.GetPendingDocumentIdsAsync`（`:522-529`）：只筛状态，不 join 知识库状态，按 `UpdateTime, Id` 取前 `batchSize`。
- `AiKnowledgeIndexer.IndexAsync`（`:37-43`）：`knowledge is null || knowledge.Status != Enabled` 时**直接 `return false`**，不 `Claim`、不改状态、不动 `UpdateTime`。
- `AiKnowledgeIndexJob`（`:30`）：每轮都发 `GetPendingAiKnowledgeDocumentIdsQuery(batchSize)`，输入完全相同 → 输出完全相同。

**修法**：让扫描查询只返回**启用且未软删的知识库**的待索引文档（join `ai_knowledge`，限定 `status = Enabled` 且 `del_flag = '0'`）。停用库的行保留 `Pending`，重新启用后自动进入扫描，不需要人工重试。

```csharp
// AiKnowledgeRepository.GetPendingDocumentIdsAsync 目标形态（AiKnowledgeRow 为该文件既有的 ai_knowledge 查询别名）
fsql.Select<AiKnowledgeDocument, AiKnowledgeRow>()
    .InnerJoin((document, knowledge) => document.KnowledgeId == knowledge.Id)
    .Where((document, knowledge) => knowledge.Status == AiKnowledgeStatus.Enabled
        && knowledge.DelFlag == "0"
        && (document.Status == AiKnowledgeDocumentStatus.Pending
            || (document.Status == AiKnowledgeDocumentStatus.Processing && document.LeaseUntil <= nowUtc)))
    .OrderBy((document, knowledge) => document.UpdateTime)
    .OrderBy((document, knowledge) => document.Id)
    .Limit(batchSize)
    .ToListAsync((document, knowledge) => document.Id, ct);
```

> **为什么要 `del_flag`**（v1.2 补）：软删的知识库不参与检索与绑定，但它的知识文档行仍存在（删除库时限流/中断会留下残行）。只判 `status` 会让这些行继续占批次——与停用库是同一个病。

**保留**索引器内的防御性判断（H-3：不在多处扩展判断，但不删除既有防御）。

**验收**
- 停用库 10 篇 `Pending` + 启用库 1 篇 `Pending`，一轮 Job 后启用库那篇变为 `Ready`。
- 重新启用停用库后，其 `Pending` 文档在若干轮内被索引。
- 软删知识库的 `Pending` 行不出现。
- 新增 SQLite 用例（复用 `AiKnowledgeRepositorySqliteTests` 基建）断言扫描结果不含停用库/软删库行；`Processing` 且租约未过期的行也不出现。

---

### B-2｜导入到停用知识库静默成功（P0）

**现象**：文档中心（或新入口）把文档导入一个**停用**的知识库，接口返回成功、提示"已提交"，但知识库文档列表永远不出现该行。

**证据**
- `AiKnowledgeDocumentImportAuthorizer.EnsureCanImportAsync` 只做 `accessGuard.EnsureAsync(EditBit)`，不读库状态。
- `AiKnowledgeRepository.ImportDocumentAsync`：`enabledIds` 只取 `Status == Enabled`（`:417-420`），停用库被静默丢弃，`imported` 返回 0。
- 控制器无论结果如何都 `R.Ok(...)`（v1.1 的单篇端点如此，v1.2 的批量端点同样必须把"被丢弃"变成"被拒绝"）。
- 前端按 HTTP 成功计成功数（`document-knowledge-modal.vue` 的 `Promise.allSettled`），0 行的成功请求被计为"成功"。

**修法**：在授权端口内**先判启停再判权限**，错误文案区分"无权"与"已停用"。

```csharp
public async Task EnsureCanImportAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
{
    foreach (var knowledgeId in knowledgeIds.Distinct())
    {
        // 仓储 GetAsync 已叠加可见性（ApplyAnyAccessAsync）：
        // 无权或不存在一律得到 null，不泄露"该库存在但无权"。
        var knowledge = await repository.GetAsync(knowledgeId, ct)
            ?? throw new ServiceException("知识库不存在或无权访问");
        if (knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            throw new ServiceException($"知识库「{knowledge.Name}」已停用，请先启用后再导入文档");
        }
        await accessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.EditBit, ct);
    }
}
```

> 顺序说明：**"可见但无编辑权"** 会走到 `EnsureAsync(EditBit)` 得到"无权访问该知识库"；**"不可见"** 在 `GetAsync` 就得到"不存在或无权访问"。两者都不泄露库名，只有**可见的停用库**会得到带库名的停用提示——这正是需要的文案粒度。

> 仓储侧的 `enabledIds` 过滤**保留**：它是并发窗口（校验后库被停用）的兜底；但此时事件已入发件箱，属可接受的一次性丢弃，记录在 §6 已知边界（R-4）。

**验收**
- 停用库导入返回明确中文错误，文档中心弹窗不再计为成功。
- 重新启用后可正常导入。
- 用例：`EnsureCanImportAsync` 对停用库抛 `ServiceException`；对有权限的启用库不抛。

---

### B-3｜上传到停用知识库仍被接收（P1）

**现象**：停用库里上传文档，接口成功、列表出现 `Pending`，但永远不索引（叠加 B-1 还会占批次）。

**证据**：`UploadAiKnowledgeDocumentCommandHandler`（`AiKnowledgeCommands.cs`）校验大小/扩展名/`EditBit`，无启停判断。

**修法**：取到知识库后立即判断 `Status == Enabled`，否则抛 `ServiceException("知识库已停用，请先启用后再上传文档")`。**重索引（reprocess）不加此限制**（既有内容的重建，应在启用后自然恢复；留作 §6 已知边界）。

**验收**：停用库上传返回明确错误且不落 OSS、不建行；启用库上传行为不变。

---

### B-4｜重复导入静默成功（P1）

**现象**：同一文档对同一知识库重复导入，接口成功、提示成功，但库里只有一行；用户无法判断"是不是没导进去"。

**证据**：`ImportDocumentAsync` `exists → continue`（`:429-431`）；唯一索引 `uk_ai_knowledge_document_source` 保证不重复建行。

**修法**
1. 批量端点用 `IDocumentKnowledgeImportReader` 在**提交前**算出已在目标库的（文档, 库）对，按 D-14 计算 `submittedDocumentIds` / `duplicatedDocumentIds`（被跳过的对不发事件、不加锁）。
2. 选择器用 `DocumentItem.knowledgeImports` 预置灰已导入行（H-5）。
3. **文档中心弹窗同批改用批量端点**（D-13），其"成功数"口径随之变成 `submitted`，"已存在"变成 `duplicated`；不再存在"HTTP 成功 = 已入库"的错误口径（v1.1 曾把这一条留作二期，v1.2 取消该让步）。

**验收**：单库场景选 5 篇其中 2 篇已在库 → `submitted=3, duplicated=2`，提示"已提交 3 篇；2 篇已在当前知识库，已跳过"。多库场景选 2 篇、目标库 [K1,K2]、文档 A 只在 K1 → A 计入 `submitted`（只向 K2 发事件），文档 B 两库都有 → 计入 `duplicated`。

---

### B-5｜知识库文档不可见来源（P1）

**现象**：知识库文档列表只有文件名/大小/状态，无法区分"直传"与"文档中心导入"，也无法核对导出文档（删除源文档时只能靠文档中心的导入状态）。

**证据**：`AiKnowledgeDocumentVo`（`AiKnowledgeDtos.cs:201-222`）无 `SourceDocumentId`；`AiKnowledgeMapping.ToDocumentVo`（`:8-28`）未映射。

**修法**
1. VO 增加 `public long? SourceDocumentId { get; set; }`，映射 `entity.SourceDocumentId`。
2. 前端 `AiKnowledgeDocument` 增加 `sourceDocumentId?: null | string`。
3. 列表新增「来源」列：`sourceDocumentId ? 文档中心 : 直传`；`Tooltip` 显示"来源文档编号：{id}"。

**验收**：导入行显示「文档中心」、直传行显示「直传」；`SourceDocumentId` 为 `null` 即直传（JSON 忽略 null 字段，前端按缺省处理）。

---

### B-6｜原文下载绕过源文档 ACL（P0，Q-2 裁决）

**现象**：文档 A 被导入知识库 K 后，只要用户对 K 有 `ReadBit`、K 被已发布智能体引用且启用，就能下载 A 的**原始文件**——即使该用户在文档中心**看不到或无权下载 A**。导入把源文件的访问权悄悄扩散给了新的受众。

**证据**
- `AiKnowledgeContentReader.GetForUserAsync`（`Persistence/AiKnowledgeContentReader.cs:25-45`）判定链只有：已发布库集合 → 知识库 `ReadBit` → 库启用 → 文档 `Ready` → 读 `sys_oss`；**不含任何源文档判定**。
- 该端口被三端共用同一端点（`GET /ai/knowledge/{id}/documents/{documentId}/content`，`ClientAccess(admin,biz;pc,app)`）：管理端 `frontend/admin/src/api/ai/knowledge/index.ts:162`、业务端与 APP 共用 `frontend/packages/core/src/ai/knowledge.ts:26` 的路径拼装。
- 文档动作位已具备正确语义：`DocumentAccessChecker.BuildActions` 的 `Download = privileged || hasDownload || (Published && deptScope)`（`Persistence/DocumentAccessChecker.cs:167-189`），与文档中心下载按钮同源。
- **但 ACL 不是全部**（E14）：`DocumentController.Download` 还要求功能码 `document:document:download`；`DocumentAiReader.RequireUser` 的注释说明功能门必须先于 ACL，否则"无参与角色 → 数据范围不受限"会被放大成越权。

**修法（三层，缺一不可）**

1. **合同端口**（`Api.Contracts/Documents/IDocumentDownloadAccessReader.cs`，新增；只留批量方法，D-13 去冗余）

```csharp
public interface IDocumentDownloadAccessReader
{
    /// 当前请求用户可下载原文的文档 id 集合；无登录上下文、缺功能权限、文档不存在/已软删、
    /// 或资源位不含 Download 均不计入。单篇判定由调用方传单元素集合完成。
    Task<IReadOnlySet<long>> GetDownloadableIdsAsync(IReadOnlyCollection<long> documentIds, CancellationToken ct = default);
}
```

2. **文档模块实现**（`DocumentLibrary/Application/DocumentDownloadAccessReader.cs`，新增；`DocumentLibraryModule.cs` 注册）

```csharp
public async Task<IReadOnlySet<long>> GetDownloadableIdsAsync(
    IReadOnlyCollection<long> documentIds, CancellationToken ct = default)
{
    var user = currentUser.LoginUser;
    if (user?.UserId is null || documentIds.Count == 0)
    {
        return new HashSet<long>();
    }
    // ① 功能权限码与文档中心下载端点同权（超管 *:*:* 由 PermissionChecker 放行）；
    //    缺这一道会退化成"知识库授权即可下载他人文档原文"。
    if (!PermissionChecker.HasAnyPermission(user.MenuPermission, [DownloadPermission]))
    {
        return new HashSet<long>();
    }
    // ② 资源位：Published 叠加部门范围；Draft/Archived 只认所有者或显式 Download 授权；
    //    内部已排除 del_flag=1（回收站）。
    var ids = documentIds.Distinct().ToArray();
    var visible = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.Download, ct: ct);
    return (await visible.Where(a => ids.Contains(a.Id)).ToListAsync(a => a.Id, ct)).ToHashSet();
}
```

3. **消费侧**：`AiKnowledgeContentReader` 注入端口，在既有判定之后追加

```csharp
if (document.SourceDocumentId is { } sourceId
    && (await documentDownloadAccess.GetDownloadableIdsAsync([sourceId], ct)).Count == 0)
{
    return null;   // 控制器统一转"无权限"，不区分"不存在/无权"
}
```

`SourceDocumentId == null`（直传）保持原行为：内容本就属于知识库，按知识库授权即可。

> 端口方向与既有 `IDocumentKnowledgeImportReader`（AiKnowledge 实现、DocumentLibrary 消费）**对称**，不构成 DI 环；列表侧按页一次批量求值，不逐行查询（`需求说明 06` §FR-5.4 的批量求值口径）。

**行为后果（必须写进验收与需求文档）**
- 已发布且落在本人部门数据范围内的源文档：读者已有 `Download`，**不受影响**。
- 源文档被**归档**后：普通读者失去下载权（需所有者或显式 `Download` 授权）；**回收站中的源文档**同理。
- 跨部门、未授权、草稿类源文档：拒绝下载，但分段/召回内容仍可用（知识库授权决定，§6 R-2）。
- **角色被收窄到没有 `document:document:download` 功能码**：即便资源位仍命中，也拒绝下载（与文档中心行为一致）。
- 管理端、业务端、APP 的下载按钮统一按行级能力位 `canDownloadOriginal` 显隐，不出现"点了才 403"。

**验收**
- 直传文档：三端下载行为与改造前完全一致。
- 导入文档 + 用户有源文档 `Download` + 功能码：下载成功。
- 导入文档 + 用户无源文档 `Download`（跨部门/草稿/归档/回收站）：接口返回无权限；列表中该行无下载按钮。
- 导入文档 + 有资源位但**缺功能码**：接口返回无权限；能力位为 `false`。
- 超管：下载成功（功能码 `*:*:*` + `IsSuperAdmin` 双旁路）。
- 用例：端口对 5 种身份（所有者 / 显式授权 / 部门范围 / 无关用户 / 缺功能码）分别断言；`AiKnowledgeContentReader` 对导入 + 无权返回 `null`、对直传不调端口（`DidNotReceive`）。

---

## 5. 功能完善

### 5.1 F-1｜批量导入端点（DocumentLibrary，唯一写入口）

**路由**：`POST /document/batch/knowledge-import`（与 `document/batch/move`、`document/batch/download` 同族）
**删除**：`POST /document/{id}/knowledge-import`（单篇）及其 Command/Handler/Validator/前端方法（D-13）

**入参/出参**

```csharp
public sealed class DocumentBatchKnowledgeImportBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
    public IReadOnlyList<long> KnowledgeIds { get; set; } = [];
}

public sealed class DocumentBatchKnowledgeImportVo
{
    public IReadOnlyList<long> SubmittedDocumentIds { get; set; } = [];   // 至少向一个库发起了导入
    public IReadOnlyList<long> DuplicatedDocumentIds { get; set; } = [];  // 目标库全部已有，整篇跳过
}
```

**Controller**

```csharp
[HttpPost("batch/knowledge-import")]
[RequirePermission("document:document:edit")]
[OperLog("批量导入文档到知识库", BusinessType.Import, Action = "导入", Target = "文档")]
public async Task<R<DocumentBatchKnowledgeImportVo>> BatchImportKnowledge(
    [FromBody] DocumentBatchKnowledgeImportBo body, CancellationToken ct)
    => R.Ok(await mediator.Send(new ImportDocumentsToKnowledgeCommand(body), ct));
```

> 写端点必须带动作级 `[OperLog]`（`ArchTests/OperLogDeclarationArchitectureTests`），权限必须显式（`AuthorizationArchitectureTests`）。不挂 `[RepeatSubmit]`：重复提交由判重 + 唯一索引吸收，加锁反而会误伤批量重放。

**Command / Handler**

```csharp
public sealed record ImportDocumentsToKnowledgeCommand(DocumentBatchKnowledgeImportBo Body)
    : ICommand<DocumentBatchKnowledgeImportVo>, ITransactionalCommand;

public sealed class ImportDocumentsToKnowledgeCommandHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeImportAuthorizer knowledgeImportAuthorizer,
    IDocumentKnowledgeImportReader importReader,
    ICurrentUser currentUser) : ICommandHandler<ImportDocumentsToKnowledgeCommand, DocumentBatchKnowledgeImportVo>
{
    // ① RequireUser；documentIds / knowledgeIds 去重后非空（上限由 Validator 单点声明）
    // ② knowledgeImportAuthorizer.EnsureCanImportAsync(knowledgeIds)   ← 目标库权限 + 启停（一次，不随文档数增长）
    // ③ importReader.GetByDocumentIdsAsync(documentIds) → 按 (doc, knowledge) 对求差集（D-14）
    //    差集为空 → duplicated；否则 submitted，并只对差集调用 RequestKnowledgeImport
    // ④ documentIds.OrderBy(a => a) 升序逐个：GetForUpdateAsync（行锁）→ CheckAsync(Edit)
    //    → document.RequestKnowledgeImport(缺失库集合)
    // ⑤ AggregateEvents.MarkSaved(document)
}
```

> 上限常量（100 篇 / 50 库）只在 `ImportDocumentsToKnowledgeCommandValidator` 声明为 `public const`，处理器引用同一常量做防御，不写第二组数字（D-15）。空参/超限在进入处理器前即被 `ValidationBehavior` 拒绝。

**为什么放文档模块**：见 D-2。**为什么升序加锁**：见 H-2。**为什么删单篇**：见 D-13。

### 5.2 F-2｜入口与权限显隐（documents-panel.vue）

```ts
const libraryEnabled = computed(() => props.knowledge.status === '0');
const canUpload = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:upload']) &&
    props.knowledge.canEditDocuments &&
    libraryEnabled.value,
);
const canImportFromDocumentCenter = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:upload']) &&
    hasAccessByCodes(['document:document:edit']) &&
    hasAccessByCodes(['document:list']) &&
    props.knowledge.canEditDocuments &&
    libraryEnabled.value,
);
```

- **工具栏**（`:514` `#toolbar`）：在「上传文档」之后新增按钮「从文档中心添加」（图标 `FolderOpenOutlined`，`type="default"`）；不可用时 `disabled` + `Tooltip` 说明原因（`knowledgeDisabledTip` / `importNoPermission`）。
- **空态**（`:703` `#empty`）：在「上传文档」下方补第二个动作「或从文档中心添加已有文档」。
- **上传按钮**同步收紧：`canUpload` 追加库启用判断（B-3 前端侧），禁用时提示 `knowledgeDisabledTip`。
- 导入成功后：`reload()`（回第 1 页，新行按 `CreateTime DESC` 在首位）+ `emit('changed')`（摘要计数与父页刷新）。

### 5.3 F-3｜文档选择器（document-picker-modal.vue）

沿用本目录弹窗范式：`props.open` + `emit('update:open')` + antdv `Modal`（对齐 `knowledge-form-modal.vue`）；表格用 antdv `Table`（对齐 `knowledge-chunks-drawer.vue`，**不要**为了"和父页一致"再引入 vxe-table —— 弹窗内需要的是轻量 `rowSelection.preserveSelectedRowKeys`，vxe 的代理分页会与跨页选择冲突）。

| 区域 | 规格 |
|---|---|
| 标题/宽度 | 「从文档中心添加」/ 960px；每次打开重新加载列表与已选状态 |
| 搜索 | 关键词输入（前端限制 64 字符；注意 `document/list` **当前没有**后端关键词护栏——`DocumentVisibilityQuery.ApplyAsync` 直接 `Contains`，后端补护栏列入二期 R-9）；分类 `TreeSelect`（`documentCategoryTree`）；状态 `Select`（默认 `Published`，可选 草稿/归档/全部） |
| 列表 | `documentList({ pageNum, pageSize: 20, keyword, categoryId, status })`；列 = 名称（+文档编号）/ 分类 / 状态 / 大小 / 所有者 / 导入状态 |
| 行可选 | `allowedActions` 含 `edit` 且未导入；其他行 `disabled` + `Tooltip`（`documentPickerNoEdit` / `documentPickerAlreadyIn`） |
| 跨页选择 | `rowSelection.preserveSelectedRowKeys = true`；已选计数常显 |
| 上限 | 选择上限 100 篇（与后端 `ImportDocumentsToKnowledgeCommandValidator` 的常量一致）；达到上限后未选项禁用并提示 |
| 底部提示 | 「仅登记原文件引用，不复制存储；内容按本知识库授权可见，**下载原文仍需源文档下载权限**」 |
| 提交前校验 | 选中集合含 `Draft/Archived` → `Modal.confirm` 二次确认（D-8） |
| 提交 | `documentBatchKnowledgeImport({ documentIds, knowledgeIds: [knowledgeId] })` |
| 结果 | `submitted>0` → success「已提交 {n} 篇，稍后在列表查看索引进度」；`duplicated>0` → info「{n} 篇已在当前知识库，已跳过」；两者皆 0 → info「所选文档均已在当前知识库」 |
| 关闭后 | `reload()` + `emit('changed')` |
| 错误 | 服务端中文错误直接透传（`errorMessage`）；加载失败可重试，不白屏 |

**纯函数下沉 `helpers.ts`**（便于单测，避免挂载整表）：

```ts
export function pickImportableDocuments(
  rows: DocumentItem[],
  knowledgeId: string,
): { selectable: DocumentItem[]; imported: DocumentItem[]; noEdit: DocumentItem[] };

/** 来源展示（B-5）：文档中心 / 直传 */
export function documentSourceOf(row: { sourceDocumentId?: null | string }):
  { key: 'sourceDirect' | 'sourceDocumentCenter'; documentId?: string };
```

> 三分类的优先级：`imported` 先于 `noEdit`（已导入的行即使无编辑权也只显示"已在库"，避免两个标签互相矛盾）。

### 5.4 F-4｜来源列

- `columns` 增加一列（宽度 110，`fixed` 不设）：`title: pages.system.aiKnowledge.columnSource`，`field: 'sourceDocumentId'`，`slots.default = 'source'`。
- 展示：`<Tag>直传</Tag>` / `<Tag color="blue">文档中心</Tag>`；文档中心时外包 `Tooltip`：「来源文档编号：{sourceDocumentId}」。
- 不加排序/筛选（来源筛选价值低，且会再增一个后端过滤维度）。

### 5.5 F-5｜i18n 键（中英同步）

`pages.system.aiKnowledge` 下新增：

| key | zh-CN | en-US |
|---|---|---|
| `importFromDocumentCenter` | 从文档中心添加 | Add from document center |
| `importFromDocumentCenterEmpty` | 或从文档中心添加已有文档 | Or add documents from the document center |
| `documentPickerTitle` | 从文档中心添加 | Add from document center |
| `documentPickerKeyword` | 文档名称 | Document name |
| `documentPickerCategory` | 分类 | Category |
| `documentPickerStatus` | 状态 | Status |
| `documentPickerStatusAll` | 全部状态 | All statuses |
| `documentPickerSelected` | 已选 {count} 篇 | {count} selected |
| `documentPickerLimit` | 单次最多 {max} 篇 | Up to {max} per submission |
| `documentPickerAlreadyIn` | 已在库 | Already added |
| `documentPickerNoEdit` | 无编辑权限，不能导入 | No edit permission |
| `documentPickerHint` | 仅登记原文件引用，不复制存储；内容按本知识库授权可见，下载原文仍需源文档下载权限 | Only a reference is registered. Content follows this knowledge base's grants; downloading the original still requires download permission on the source document |
| `documentPickerDraftWarning` | 所选文档含未发布内容，导入后知识库读者可按本库授权查看其内容，是否继续？ | Selected documents include unpublished content; knowledge base readers can view the content according to this knowledge base's grants. Continue? |
| `documentPickerLoadFailed` | 加载文档失败 | Failed to load documents |
| `importSubmitted` | 已提交 {count} 篇，稍后在列表查看索引进度 | {count} submitted; indexing progress appears in the list |
| `importDuplicated` | {count} 篇已在当前知识库，已跳过 | {count} already in this knowledge base and skipped |
| `importNothing` | 所选文档均已在当前知识库 | All selected documents are already in this knowledge base |
| `knowledgeDisabledTip` | 知识库已停用，请先启用后再添加文档 | Knowledge base is disabled; enable it first |
| `importNoPermission` | 缺少文档中心权限，无法从文档中心添加 | Missing document center permission; cannot add from the document center |
| `columnSource` | 来源 | Source |
| `sourceDirect` | 直传 | Uploaded |
| `sourceDocumentCenter` | 文档中心 | Document center |
| `sourceDocumentTip` | 来源文档编号：{id} | Source document ID: {id} |

### 5.6 F-6｜原文下载的行级能力位与三端显隐

**后端（两处 VO + 两处列表）**

| 对象 | 改动 |
|---|---|
| `AiKnowledgeDocumentVo` | 新增 `public bool CanDownloadOriginal { get; set; }`（管理端工作台） |
| `AiKnowledgeCatalogDocumentVo` | 位置记录追加末位 `bool CanDownloadOriginal`（业务端/APP 目录，构造点仅 `GetAiKnowledgeCatalogDocumentsQueryHandler` 一处） |
| `GetAiKnowledgeDocumentsQueryHandler` | 取当前页 `rows` 的 `SourceDocumentId` 非空集合 → 端口一次批量求值 → 投影：直传恒 `true`，导入按集合命中 |
| `GetAiKnowledgeCatalogDocumentsQueryHandler` | 同上（该端点按 `QueryBit` 可见，能力位只影响下载按钮，不影响列目录） |

> 空页/无导入文档时不调端口（避免无意义查询）；端口只在 `SourceDocumentId` 非空时调用，直传文档零额外开销。

**前端（三端显隐）**

| 端 | 改动 |
|---|---|
| 管理端 `documents-panel.vue` | 行「下载」按钮条件追加 `row.canDownloadOriginal`；`DownloadOutlined` 已存在 |
| 业务端共享视图 `packages/ai/src/views/ai-knowledge-browser.vue` | 在既有 `canDownloadRow(document)`（`:529`）内追加 `document.canDownloadOriginal === true`（缺省按**不可下载**处理，fail-closed）；`downloadDocument` 注入逻辑不变 |
| 移动端 `app/src/views/ai/KnowledgeView.vue` | 行内下载按钮条件追加 `document.canDownloadOriginal === true`（当前仅判 `canDownload`） |

不新增 i18n 键：按钮为**隐藏**而非禁用，不做额外解释文案；直接调用接口时使用服务端中文错误。

### 5.7 F-7｜需求文档修订（必须与本方案同批提交）

| 文件 | 位置 | 修订 |
|---|---|---|
| `docs/需求说明-04-文档管理.md` | §FR-8.1（`:219`） | 由"文档中心提供导入入口"改为"文档中心与知识库两侧均可发起导入，共用同一批量端点、同一事件与幂等消费"（Q-1 已批准） |
| `docs/需求说明-04-文档管理.md` | §FR-8 新增 FR-8.1a | "导入写入路径唯一：`POST /document/batch/knowledge-import`，单次 ≤100 篇、≤50 个知识库；按（文档, 库）对判重，已在库的整篇跳过并返回 `duplicated`" |
| `docs/需求说明-04-文档管理.md` | §FR-8 验收 | 补一条"停用知识库不可作为导入目标，错误文案指出库名" |
| `docs/需求说明-04-文档管理.md` | §FR-8 新增 FR-8.6 | "导入后原文下载仍受源文档下载权限约束：知识库读者下载原文需同时具备文档功能码 `document:document:download` 与源文档 `Download`；直传文档不受影响" |
| `docs/需求说明-06-AI知识库.md` | §3.2 不包含（`:61`） | 删除"文档中心导入入口的重复建设"，替换为"重复实现导入管线（入口可双向、写入唯一）" |
| `docs/需求说明-06-AI知识库.md` | §FR-2.3（`:106`） | 补"知识库侧提供从文档中心添加的入口，批量 ≤100，按（文档, 库）对判重" |
| `docs/需求说明-06-AI知识库.md` | §FR-2 新增 FR-2.15 | 停用库拒绝上传/导入；待索引扫描跳过停用库与软删库，重新启用后自动恢复 |
| `docs/需求说明-06-AI知识库.md` | §FR-2 新增 FR-2.16 | 原文下载对导入文档叠加源文档 `Download`（含文档下载功能码）；直传文档仍只按知识库授权 |
| `docs/需求说明-06-AI知识库.md` | §FR-5.6（`:172`） | 补"停用库等同无权导入"与错误文案区分（无权 / 已停用） |
| `docs/需求说明-06-AI知识库.md` | §FR-5 新增 FR-5.10 | "原文下载 = 知识库 `ReadBit` + 文档功能码 `document:document:download` + 源文档 `Download`（仅导入文档）；列表下发 `canDownloadOriginal` 供三端显隐，服务端独立复核" |

---

## 6. 边界、风险与已知限制

| # | 项 | 说明与处置 |
|---|---|---|
| R-1 | **异步语义** | 接口成功 = 事件已入发件箱，不等于已建行。UI 统一用"已提交"，列表靠 5s 摘要轮询收敛（PRD-10 既有机制）。 |
| R-2 | **检索/分段不叠加源 ACL**（设计边界） | 原文下载已按 B-6 收敛；但召回内容与分段阅读仍只按知识库 `ReadBit`，拥有知识库授权的用户可读到源文档的**文本片段**。这是"知识库是独立检索资产"的固有语义（也避免检索被源文档权限打散），本方案不扩大；若合规要求"分段也随源权限"，需在检索与分段查询上叠加，会影响智能体召回，属独立需求。 |
| R-3 | **元数据不回写** | 文档改名/改分类/归档不回流知识库（`FileName` 为导入时快照）。当前文档无内容替换能力，不会出现"检索到旧内容"；若未来引入文档版本，必须同时补"同步更新"。 |
| R-4 | **并发窗口** | 判重读取与事件消费之间可能有并发（两用户同时导入同一篇）→ 唯一索引兜底，第二篇静默跳过；批量响应可能把"实际已存在但尚未建行"的项计入 `submitted`。可接受，不做分布式锁。 |
| R-5 | **索引积压** | 一次导入 100 篇会瞬间产生 100 个 `Pending`，索引吞吐取决于 `AiRagOptions.IndexBatchSize` 与 Job 周期；提交成功文案需带"稍后查看"。 |
| R-6 | **重索引仍可在停用库触发** | 用户对停用库点"重新索引"会把文档打回 `Pending`，等启用后才处理。不改（否则停用期间的运维操作被阻断），仅在文档中登记。 |
| R-7 | **契约基线 churn** | `openapi.baseline.json` 预期 diff：**+1 端点、-1 端点**，工作台 VO **+2 字段**（`sourceDocumentId`/`canDownloadOriginal`），目录 VO **+1 字段**（`canDownloadOriginal`），**+2 DTO**（`DocumentBatchKnowledgeImportBo/Vo`），**-2 DTO**（单篇 `DocumentImportKnowledgeBo` 与旧 VO 若独立定义）。`permissions.baseline.json` 有 **1 增 1 删**，必须逐项确认"没有新增权限码常量"（权限**码**不变，端点映射变）。 |
| R-8 | **行锁顺序** | 批量导入必须按 id 升序加锁，否则与"批量删除/移动"并发时存在死锁可能（H-2）。 |
| R-9 | **文档列表关键词无后端护栏** | `DocumentVisibilityQuery.ApplyAsync`（`DocumentLibrary/ReadModels/DocumentVisibilityQuery.cs`）对关键词只做 `Contains`，无 trim/长度上限，与知识库侧 `AiKnowledgeQueryGuards.NormalizeKeyword`（64 字符）不一致。本方案只在前端限制 64 字符；后端补护栏列为二期，避免扩大既有接口行为。 |
| R-10 | **知识库下载不进文档访问日志** | 原文下载走 `AiKnowledgeContentReader`，不调用 `IAiDocumentReader`，因此不落 `document_access_log` 的 `AiRead`（操作日志有记录，文档中心"下载量/访问日志"看不到该来源）。本方案不扩展（避免下载热路径写审计行），列入二期；若需要，应在 B-6 的端口旁顺带记一条 `AiRead`。 |
| R-11 | **功能码是隐藏的第二道门** | `document:document:download` 与 ACL 分属两套判定（控制器特性 vs 资源授权）。本方案把两者都搬进端口，但**未来任何人给文档下载加新门槛（如水印开关、二次确认）时，端口必须同步**，否则知识库侧会悄悄放宽。已在 H-7 与 §0.3.2 固定该约束，测试用"缺功能码"用例防回归。 |
| R-12 | **删除单篇端点的瞬时不兼容** | 前后端必须同批发布：旧前端调用已删除的路由会 404。项目未发布、无外部消费方，可接受；若存在并行开发分支，需要合并时同时更新 `document-knowledge-modal.vue` 与 API 导出。 |

---

## 7. 测试计划

### 7.1 后端

| 层 | 用例 | 断言要点 |
|---|---|---|
| `Modules.DocumentLibrary.Tests` | 批量导入成功 | N 篇各产生一条 `DocumentImportToKnowledgeRequestedEvent`，`KnowledgeIds` 为全部目标库；返回 `submitted` 全量、`duplicated` 为空 |
| 同上 | **单篇即批量** | `documentIds` 只有 1 篇时行为与旧单篇端点一致（同一事件、同一 `submitted`），证明删除单篇端点无能力损失 |
| 同上 | 判重跳过（单库） | `importReader` 返回 2 篇已在该库 → 这 2 篇不 `RequestKnowledgeImport`、进 `duplicated`、其余照常 |
| 同上 | **判重按对（多库）** | 目标库 [K1,K2]，文档 A 只在 K1 → A 进 `submitted` 且事件 `KnowledgeIds == [K2]`；文档 B 两库都有 → 进 `duplicated` 且不发事件 |
| 同上 | 上限与空参 | 101 篇 / 0 篇 / 空 `knowledgeIds` / 51 个库 均被 Validator 拒绝（`ValidationException`），处理器不被调用 |
| 同上 | 行锁与权限 | `GetForUpdateAsync` 按 **id 升序**逐篇调用（用 `Received.InOrder` 或记录顺序断言）；某篇无 `Edit` 权限 → `NotPermissionException` 且**无任何事件**（all-or-nothing） |
| 同上 | 目标库校验只做一次 | `EnsureCanImportAsync` 被调用 1 次（不随文档数增长） |
| 同上 | 下载授权端口 | 所有者 / 显式 `Download` 授权 / Published 部门范围 / 无关用户 / **有资源位但缺 `document:document:download`** 五种身份分别断言；草稿无授权、归档、回收站源文档不计入；超管全量；未登录返回空集 |
| `Modules.AiKnowledge.Tests` | 停用库拒绝导入 | `AiKnowledgeDocumentImportAuthorizer` 抛 `ServiceException`，文案含库名；不可见库返回"不存在或无权访问"（不泄露库名） |
| 同上 | 停用库拒绝上传 | 上传命令抛错，`fileWriter` 未被调用、无落行；启用库行为不变 |
| 同上 | 扫描排除停用库与软删库 | SQLite 落启用库/停用库/软删库各 N 篇 `Pending` → 扫描只返回启用库的行；重新启用后返回；`Processing` 且租约未过期的行不返回 |
| 同上 | 来源字段映射 | `ToDocumentVo` 输出 `SourceDocumentId`（直传为 `null`）、`CanDownloadOriginal` 默认为 `false` 由处理器填充 |
| 同上 | 原文下载叠加源 ACL | 导入 + 有权 → 返回内容；导入 + 无权/缺功能码 → `null`；直传 → **不调用端口**（`DidNotReceive`）；两处列表的 `canDownloadOriginal` 与来源一致 |
| `MudAdmin.ArchTests` | 门禁 | 新端点 `[OperLog]`/`[RequirePermission]` 齐备；`AiKnowledge` 无对 `DocumentLibrary` 的引用、无 `document` 表直查；模块依赖面无新增引用 |
| `MudAdmin.ContractTests` | 契约 | 重生成基线后零差异；分组覆盖用例通过；`permissions.baseline.json` 无新增权限码常量 |

### 7.2 前端

| 用例 | 断言要点 |
|---|---|
| `helpers.test.ts`（扩展） | `pickImportableDocuments` 三分类正确；已导入优先于无编辑权限（两个标签不重复）；`documentSourceOf` 对 `null`/缺省/有值三种输入分别返回直传/直传/文档中心 |
| `document-picker.test.ts` | 关键词/状态变化回第 1 页并重查；达上限后未选项禁用；跨页选择保留；已导入行不可选且标注原因；提交后按 `submitted`/`duplicated` 分别提示 |
| `documents-page.test.ts`（扩展） | 按钮显隐四条件组合（含缺 `document:list`）；停用库时上传与导入均禁用；来源列文案（`null` 来源显示"直传"）；下载按钮按 `canDownloadOriginal` 显隐 |
| `document-knowledge-modal.test.ts`（改写） | 一次提交调用**一次** `documentBatchKnowledgeImport`（不再是 N 次）；成功/跳过提示按返回口径；失败时错误透传且不关闭弹窗 |
| `app/src/__tests__/knowledge-view.test.ts`（扩展） | 移动端下载按钮按 `canDownloadOriginal` 显隐；字段缺省时不显示 |

### 7.3 门禁命令（交付前必跑）

```powershell
# 后端
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.DocumentLibrary.Tests
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
# 离线集成测试（不连库/Docker）：过滤器清单以仓库 AGENTS.md 的离线用例列表为准
dotnet test tests/MudAdmin.IntegrationTests --filter "<按 AGENTS.md 离线过滤器执行>"

# 契约基线（仅在确认 diff 后执行）
$env:MUDADMIN_CONTRACT_UPDATE=1; dotnet test tests/MudAdmin.ContractTests; Remove-Item Env:MUDADMIN_CONTRACT_UPDATE

# 前端
pnpm --dir frontend lint
pnpm --dir frontend typecheck
pnpm --dir frontend test:unit
```

---

## 8. 验收清单

- [ ] 知识库文档页工具栏与空态均有「从文档中心添加」，不离开页面即可完成导入。
- [ ] 选择器只列出当前用户**可见**的文档；无 `edit` 权限与已在库的行置灰，并给出原因；缺 `document:list` 时按钮直接禁用（不进入选择器才 403）。
- [ ] 单次可选 ≤100，跨页选择不丢失，状态默认 `Published`，未发布文档提交前二次确认。
- [ ] 提交 5 篇（其中 2 篇已在库）→ 提示"已提交 3 篇 / 2 篇已跳过"，列表回第 1 页并出现 3 条 `Pending`。
- [ ] 文档中心「导入知识库」一次提交只发**一个**请求（网络面板可验证），提示按 `submitted`/`duplicated` 给出。
- [ ] 导入行「来源」显示"文档中心"，直传行显示"直传"，tooltip 带来源编号。
- [ ] 停用库上：上传与导入按钮禁用并给出原因；绕过 UI 直接调接口返回中文错误（含库名）。
- [ ] 停用库 10 篇 `Pending` 不阻塞启用库索引；重新启用后自动消化；软删库的 `Pending` 同样不占用批次。
- [ ] 重复导入不产生第二行（唯一索引），批量响应明确区分 `submitted` / `duplicated`；多库部分已有不被计为失败。
- [ ] 导入文档的原文下载：有源文档 `Download` 且有 `document:document:download` 可下载；无权限（跨部门/草稿/归档/回收站/缺功能码）三端均无下载按钮，直接调接口返回无权限。
- [ ] 直传文档的原文下载行为与改造前一致（只按知识库授权）；源文档归档或进回收站后按钮即时消失（刷新后）。
- [ ] 代码中不存在第二处导入实现，也不存在第二套"已导入"判重；`AiKnowledge` 无直写 `document` 表、`DocumentLibrary` 无直读 `ai_knowledge` 表；原文下载的源侧判定只经 `IDocumentDownloadAccessReader`。
- [ ] `POST /document/{id}/knowledge-import` 已删除（路由 404），`documentKnowledgeImport` 无残留引用。
- [ ] `permissions.baseline.json` 仅 1 增 1 删且无新增权限码；`openapi.baseline.json` diff 已逐项审查（含两个 VO 的新字段与 DTO 增删）。
- [ ] 需求说明 04/06 相关条目已按 §5.7 修订并与代码一致（Q-1 已批准）。
- [ ] 全部后端测试套件 + 前端 `lint`/`typecheck`/`test:unit` 全绿。

---

## 9. 实施顺序与工作量

| 阶段 | 内容 | 预估 |
|---|---|---|
| P0-1 | B-1 扫描排除停用/软删库 + B-2 导入拒绝停用库 + B-3 上传拒绝停用库（含用例） | 0.4 人日 |
| P0-2 | F-1 批量导入端点（BO/VO/Command/Handler/Validator/Controller）+ 删除单篇（后端三件套 + 前端 API/调用点）+ 用例 | 0.6 人日 |
| P0-3 | B-6 原文下载端口（功能码 + ACL）+ 实现 + `AiKnowledgeContentReader` + F-6 两处能力位 + 三端显隐（含用例） | 0.4 人日 |
| P0-4 | B-5 来源字段 + F-4 来源列 + 前端类型 | 0.2 人日 |
| P0-5 | F-3 选择器（含 helpers 纯函数）+ F-2 入口与权限 + i18n 双语 | 0.6 人日 |
| P0-6 | F-7 需求文档修订 + 契约基线重生成与审查 | 0.2 人日 |
| P1 | 全量门禁 + 手工走查（导入/判重/停用库/来源/跨页选择/三端原文下载） | 0.3 人日 |

> 合计 ≈ **2.7 人日**（删除单篇端点带来的回归面已计入 P0-2；不含 UI 视觉走查与跨端联调）。

---

## 10. 二期与遗留

| 项 | 说明 | 触发条件 |
|---|---|---|
| 来源深链 | 点击「文档中心」标签跳到该文档（需文档列表支持 `?documentId=` 定位或打开预览） | 客户反馈"对账要来回找" |
| 订阅式导入 | 按分类/标签规则自动收录（含发布态校验、增量同步、撤销规则） | 单库文档规模 > 1000 且人工维护成本高 |
| 文档版本与内容同步 | 文档内容可替换后，知识库需要"同步更新/提示过期" | 文档中心引入版本能力时 |
| 分段/检索叠加源 ACL | 召回片段与分段阅读也随源文档权限收敛（R-2） | 出现"分段亦属原文"的合规诉求 |
| 下载审计联动 | 知识库下载写 `document_access_log` 的 `AiRead`（R-10） | 文档治理需要统计全渠道下载时 |
| 导入审计视图 | 按库统计"从文档中心导入"的文档与索引健康度 | 治理规模扩大后 |
