# AI 知识库一级化与运维能力重构方案

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v1.3 |
| 编制日期 | 2026-12-10 |
| 修订日期 | 2026-12-10（四视角评审后就地修订；实施期二次修订 FreeSql 下推写法，见 R8；验收期按落地代码回写 R9–R13） |
| 文档定位 | 基于「AI 知识库管理端信息架构与过程控制」审查结论的落地实施方案（产品经理 + 系统架构师双视角），已经过产品经理 / 系统架构师 / 高级程序员 / 质量保障四视角评审并就地修订 |
| 适用阶段 | 项目未发布；不兼容旧数据、不保留过渡代码与过渡路由，允许一步到位重构 |
| 目标读者 | 产品经理、前端、后端、测试、架构评审 |
| 关联基线 | `AGENTS.md`、`backend/AGENTS.md`、`docs/需求说明-06-AI知识库.md`、`docs/PRD/PRD-20-RAG知识库缺陷修复与能力完善方案-v1.0.md` |

---

## 摘要

- **信息架构（诉求①）**：采纳"知识库升级为一级功能"，但**不采纳"知识库 / 文档管理 / 召回测试三个平级页面各自选库"**的字面切法。菜单层只承载**跨库视角**：知识库（治理）、文档与索引（全站队列）、召回测试（多库调试台）；单库文档工作台保留为隐藏路由（同库复用同一标签页），避免同一库出现两条入口。
- **代码迁移（诉求②）**：全盘采纳。`views/system/ai-knowledge` → `views/ai-knowledge`，i18n 命名空间同步从 `pages.system.aiKnowledge` 迁到 `pages.ai.knowledge`，一次性完成，不留兼容层。
- **过程控制（诉求③）**：采纳"可见 + 可操作 + 可诊断"，**明确拒绝"参数面板"形态**。模块内 15 处 `IOptions<AiRagOptions>` 注入点决定参数是启动期快照，做表单会变成"改完不生效"；本期只做运行期诊断（只读 + 需重启提示），把"控制"落在跨库队列、批量重跑、死信重置、OCR 失败分类与引擎状态上。
- **零新增权限码**：新页面与端点全部复用既有动作码（`ai:knowledge:list` / `ai:knowledge:query` / `ai:knowledge:document:list` / `ai:knowledge:document:reprocess` / `ai:knowledge:document:remove`），只更新 OpenAPI 契约基线，不引入角色配置漂移。
- **顺带修掉 3 个现存缺陷**：回收站"去处理"深链指向不存在的路由；召回测试错误文案复用智能体口径；OCR 失败分类算出来了但不落库、列表回看不可见。

---

## 评审结论（v1.1 · 四视角）

> 评审基线：工作区代码逐条核验（证据行号见 §0.3 与下文）。结论分「采纳」「修正」「补充」三类；本节结论已就地落入对应章节。

### 1. 产品经理视角

- **问题真实性：7 项缺陷全部成立**。其中 BUG-02（归属错位）、BUG-03（跨库对比缺失）是"能力错位"而非线上故障，但都与用户可感知的体验直接相关；BUG-01 深链写死 `/system/ai-knowledge`，实际路由为 `/ai/ai-knowledge`，确为 404（`recycle/index.vue:232`）。
- **方案必要性：一级化必要且切法正确**。知识库已是独立资源与独立授权对象（FR-1 / FR-5.1），埋在「AI 管理」第 6 位与其权重不匹配；否决"三个平级页面各自选库"避免了同一库出现两条入口。
- **业务逻辑完整性补充 3 条**（已落入 §4.3 / §4.4）：
  1. 跨库批量重跑的 `ocrMode` 传空 = **各库取各自库级默认**（与单库命令语义一致），前端必须显式提供"库默认"选项，避免用户以为空值会回落到全局档。
  2. 多库召回结果的"按库分组"视图，组内排序与全局一致（按分数降序），避免同一份结果两种顺序。
  3. 停用库拦截文案统一为"知识库已停用：{名称}"，与 BUG-06 的中性化文案保持同一口径。
- **最优解评估：维持 D1–D8**。把"参数面板"转为"运行期诊断 + 重启提示"是当前 `IOptions` 快照模型下的唯一正确形态；评测平台延后 P2 与 PRD-20 §1.3 非目标一致。

### 2. 系统架构师视角

- **前后端闭环成立**：新端点全部在 `/ai/knowledge/ops/**` 下，复用既有 5 个动作码，不新增权限点；`/ai` 前缀已归入 OpenAPI `resource` 组。
- **修正 4 处**（已落入对应章节）：
  1. **i18n 物理路径写错**：实际为 `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json`，不是 `admin/src/locales/...`（§5.6 / §6.1 已改）。
  2. **OpsController 必须独立新建**，不再向 `AiKnowledgeController`（已 313 行、27 个端点）继续堆叠；两控制器共用同一 `ValidatePreviewRequestAsync` 语义需在 ops 侧重写等价校验（不允许私有方法跨控制器复用）。
  3. **可见性下推必须用子查询**：`ApplyVisibilityAsync` 返回 `ISelect<AiKnowledge>`，跨库文档/死信查询以子查询下推，禁止先物化 ID 集合再 `Contains`（库多时 SQL 参数爆炸）。**实现修正（v1.1）**：FreeSql 3.5.312 的 `ISelect<T>`/`ISelect0` 未提供 `Select` 投影方法（仅 `ISelectGrouping` 有），因此不能写 `.Select(a => a.Id).Contains(...)`。**二次修正（v1.2，实施期实证）**：把外部 `ISelect`/`Expression` 变量嵌入另一个查询的 `Any()`（即 `.Where(doc => visible.Where(a => a.Id == doc.KnowledgeId).Any())`）在该版本会被错误绑定到外层表别名，生成恒假条件并**静默返回空集**（已用 SQLite 区分布数据集复现）。落地改为：守卫新增 `GetVisibilityPredicateAsync(actionBit)` 返回可见性谓词，调用方统一经 `AiKnowledgeVisibilityPushdown.Exists<TChild>(fsql, predicate, child => child.KnowledgeId)` 组装与 C# 内联 lambda 同形的 EXISTS 树（共享行参数 + 参数重绑），既不物化 ID 也不触发该缺陷；计数端点复用同一谓词与同一组装器，保证与列表同口径。
  4. **OCR 失败分类的"清空"要覆盖重跑重置路径**：除 `Complete/PrepareExternal` 写入外，`ResetForReindex`（`AiKnowledgeRepository.cs:663-677`）已清 `OcrApplied/OcrPages/UnreadablePages`，必须同步清 `OcrFailureKind`，否则重跑后旧分类残留。
- **兼容性确认**：`ocr_failure_kind` 与索引由 CodeFirst 自动同步（未发布，无迁移脚本）；`OrderByMapper` 按实体元数据白名单校验，`update_time/id` 无需额外注册即可排序。
- **启动期依赖确认**：`IDocumentOcrEngine`（`PaddleOcrEngine`）由 `AddMudAdminDocuments` 注册为 Singleton，`ops/status` 可直接注入，不会触发"漏配启动即失败"。

### 3. 高级程序员视角（重复与冗余）

- **前端 `check:dup` 是硬门禁**：精确重复阈值 120 字符、近似重复 Jaccard ≥ 0.98。跨库队列页**禁止**复制 `documents-panel.vue`（1282 行）；列定义、状态映射、能力位判断必须复用 `data.tsx` / `helpers.ts`，新页面只写编排与跨库特有逻辑。
- **召回 UI 只允许一份实现**：`verify-panel.vue` 抽成 `components/recall-workbench.vue` 后，`verify-panel.vue` 必须退化为薄封装（标题 + 单库 targets + 结果区），不得保留第二套参数表单或结果渲染。
- **后端落点防膨胀**：新增 `Application/Queries/AiKnowledgeOpsQueries.cs`、`Application/Commands/AiKnowledgeOpsCommands.cs`、`Controllers/AiKnowledgeOpsController.cs`、`ReadModels/AiKnowledgeOpsQueryHandlers.cs` 四个文件；`preview/targets` 复用 `GetAiKnowledgePageQuery` 的装饰结果做投影，不新写一套库列表装饰。
- **i18n 死键清理**：迁移后删除 `pages/system/aiKnowledge.json` 与全部 `pages.system.aiKnowledge.*` 引用，避免新旧两套键并存（`check:i18n-namespaces` 只校验命名空间归属，发现不了"命名空间对、叶子键错"）。

### 4. 质量保障视角（可落地测试方案）

- **后端新增用例（SQLite 离线）**：
  1. `AiKnowledgeOpsSqliteTests`：跨库文档分页/筛选/排序、计数与列表口径一致、可见性收窄（非授权库不可见、非授权行不可操作）、单条与批量部分成功；
  2. 死信列表按库可见性收窄 + 重置后状态回 `Pending`；
  3. `AiKnowledgeIndexerTests` 补 OCR 失败分类落库断言（含成功后清空、重跑重置清空）；
  4. `ops/status` 字段口径断言（`BuiltInMaxChunks` 为单文档分段上限）。
- **契约门禁**：`SeedPermissionCoverageTests` 更新为「AI 知识库目录」theory（3 行）；`openapi.baseline.json` / `permissions.baseline.json` 重生成；`OpenApiGroupContractTests` 自动覆盖新路径。
- **前端用例**：12 个随迁测试文件全绿；`router/access.test.ts` 组件映射断言更新；`recycle/__tests__/index.test.ts` 深链断言更新；新增 `recall-workbench` 多库用例（≥2 库、停用库禁选、多库隐藏元数据过滤）。
- **缺环境用例**一律 `Skip.If(...)` 显式跳过，禁止 `if (!ready) return;` 冒充通过（AGENTS §8）。
- **补充门禁风险**：`check:dup`（近似重复）与 `check:i18n`（中文硬编码）在新增页面时最容易红，已列入 §八 风险表。

### 5. 本次修订清单（v1.0 → v1.1）

| # | 修订 | 位置 |
| --- | --- | --- |
| R1 | 修正 i18n 物理路径 | §5.6 / §6.1 |
| R2 | 明确独立 `AiKnowledgeOpsController` 与可见性下推子查询写法 | §5.1 / §5.2 |
| R3 | OCR 分类清空覆盖重跑重置路径 | §5.4 |
| R4 | 补充跨库批量 OcrMode 语义、多库分组排序、停用文案 | §4.3 / §4.4 |
| R5 | 补充 `check:dup` 硬约束与"禁止复制 documents-panel" | §4.3 / §5.6 / §八 |
| R6 | 新增测试用例清单（后端 4 类 + 契约 + 前端 4 类） | §六·新增 §6.5 |
| R7 | 待确认项全部裁定 | §十 |
| R8 | 修正 FreeSql 3.5.312 下推陷阱：守卫改产谓词 + `AiKnowledgeVisibilityPushdown` 组装 | 评审结论 2.3 / §5.2 |
| R9 | 目录 ID `...000146` 在分支合并后已被「AI 技能」占用，改为把 `AiSkillMenu` 移到 `...000149` | §4.1 |
| R10 | `ops/status` 权限回写为 `ai:knowledge:document:list`（唯一消费方是文档与索引页） | §5.5 |
| R11 | 前端目录树与文件映射按落地结构回写（`workspace/index.vue`、`utils/`、面板拆分） | §5.6 / §6.1 |
| R12 | `AiKnowledgeOpsStatusTests` 未独立成类，诊断断言并入 `AiKnowledgeOpsSqliteTests` | §6.5 / §七 B6 |
| R13 | 「AI 管理」子项数由 7 回写为 8（知识库移出后由「AI 技能」补位） | §1.1 / §6.2 / §6.5 / §九 |

---

## 零、审查结论与范围裁剪

### 0.1 三条诉求的裁决

| 诉求 | 裁决 | 说明 |
| --- | --- | --- |
| ① 提升为一级菜单并扩子菜单 | **采纳，切法修正** | 合理：知识库已是独立资源与独立授权对象（FR-1 / FR-5.1），有独立生命周期与 4 个动作位；埋在「AI 管理」第 6 位（`InstallSeedData.cs:204`）与其权重不匹配，且「AI 管理」已有 8 个 C 型子项（`SeedPermissionCoverageTests.cs:106-114` 断言）。修正：子菜单必须是跨库视角，不放三个各自选库的页面 |
| ② 前端代码迁到 `views/ai-knowledge` | **完全采纳** | 6122 行视图 + 12 个测试文件 + 8 处登记点，纯机械；越晚做越贵（菜单组件路径、i18n key、测试路径要一起动） |
| ③ 向量化 / OCR 过程控制 | **采纳目标，重定义形态** | 采纳：跨库队列、批量重跑、取消、死信、OCR 诊断、引擎状态。拒绝：把 60+ 个 `Ai:Rag:*` 参数做成表单（需 `IOptionsMonitor` + 配置源改造，属独立立项） |

### 0.2 被裁剪的方案（避免重复建设）

| 候选 | 结论 | 理由 |
| --- | --- | --- |
| 三个子菜单都带"选择知识库"下拉 | 删除 | 单库文档已由列表页「文档」按钮 + 隐藏工作台标签页承担（FR-2.11）；再加选库入口会让"同库复用同一 tab"的语义分叉 |
| 独立「知识库授权」菜单 | 删除 | 授权是库级动作位，已有弹窗与工作台 Tab 两个入口，再开菜单会制造权限口径分叉 |
| 新建"知识库索引队列 / 优先级" | 删除 | 单队列 + 租约 + 代数已经够（FR-2.6）；多队列会让"谁先跑"变成不可解释状态 |
| 运行期修改分块/并发/重试参数 | 转独立立项 | 15 处 `IOptions<AiRagOptions>`（`Application/Commands`、`Indexing`、`Retrieval`、`VectorSync`、`Persistence`、`Jobs`）都是启动期快照，且改动会牵动索引 digest 一致性 |
| 语料级评测平台（评测集 CRUD + 命中率报表） | 延后 P2 | 与 PRD-20 §1.3 非目标一致；本期只做"召回测试页"，不做评测集 |

### 0.3 证据基线

本文所有"现状"断言均以工作区代码为准，关键证据：

| 事实 | 证据 |
| --- | --- |
| 知识库菜单挂在「AI 管理」下、组件路径为 `system/ai-knowledge/index` | `backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs:204` |
| 契约测试硬编码该路径与子项数 8 | `backend/tests/MudAdmin.ContractTests/SeedPermissionCoverageTests.cs:56,106-114` |
| 前端组件映射与隐藏路由 | `frontend/admin/src/router/component-views.ts:38-39`、`frontend/admin/src/router/routes/modules/ai-knowledge-documents.ts:10-28` |
| 召回测试后端已支持 1–20 个库、逐库 ReadBit | `backend/modules/MudAdmin.Modules.AiKnowledge/Controllers/AiKnowledgeController.cs:280-308` |
| 召回测试前端只传单库、导出只能单库 | `frontend/admin/src/views/system/ai-knowledge/components/verify-panel.vue:308,345-353`、`AiKnowledgeController.cs:66-79` |
| 可视性唯一实现与批量能力位 | `Application/AccessControl/AiKnowledgeAccessGuard.cs:49-97,117-143` |
| 批量命令复用单条命令、部分成功语义 | `Application/Commands/AiKnowledgeBatchCommands.cs:10-90`、`AiKnowledgeBatchGuards.cs` |
| 内置向量容量护栏是"单文档分段数"口径 | `Application/Indexing/AiKnowledgeIndexer.cs:359-375` |
| OCR 失败分类已定义、已用于硬失败文案，但未落库 | `framework/MudAdmin.Api.Contracts/Documents/IDocumentTextExtractor.cs:114-135`、`AiKnowledgeIndexer.cs:132,532` |
| 文档表无 `update_time` 索引（跨库排序会全表扫） | `Persistence/AiKnowledgeEntityMappings.cs:119-122` |
| 回收站"去处理"深链指向不存在路由 | `frontend/admin/src/views/document/recycle/index.vue:232`、`__tests__/index.test.ts:306` |

---

## 一、目标与非目标

### 1.1 目标

| 目标 | 验收口径 |
| --- | --- |
| 一级化 | 侧栏出现「AI 知识库」一级目录，下挂 3 个可见子页；「AI 管理」不再包含知识库，子项保持 8（知识库移出后由「AI 技能」补位） |
| 归属清晰 | 知识库前端代码全部位于 `frontend/admin/src/views/ai-knowledge/`，i18n 命名空间为 `pages.ai.knowledge`，`views/system` 下不再有知识库相关文件 |
| 跨库可见 | 一张表看到全站（当前用户可见范围内）的文档处理阶段、失败原因、OCR 诊断、死信，并可单条/批量处置 |
| 召回可调试 | 一个页面可选 1–20 个库跑同一 query，查看分段与分数、可选 trace、可导出单库结果 |
| 可解释 | 运行期诊断页给出向量 provider 与健康、OCR 引擎可用性与原因、单文档分段上限、需重启生效的参数清单 |
| 缺陷清零 | 3 个现存缺陷（深链、错误文案、OCR 分类未落库）在本轮修复并有回归用例 |

### 1.2 非目标

- 不做参数在线编辑（导出/并发/重试/预算等）。
- 不做索引队列优先级、按库独立 worker、按库限流。
- 不做运行期热更新配置（`IOptionsMonitor` 改造 + 配置源）。
- 不做跨库授权（授权仍是库级动作位）。
- 不做评测集/命中率报表。
- 不改业务端与 APP 的知识库只读链路（`ai/knowledge/index`、`ai/knowledge/catalog` 保持原样）。

---

## 二、关键产品决策

| 编号 | 决策 | 理由与约束 |
| --- | --- | --- |
| D1 | 一级目录下只放跨库页面 | 单库视角已由列表页 + 隐藏工作台承担；跨库才是新增价值 |
| D2 | 工作台保持隐藏路由（不入菜单） | FR-2.11 规定"同库复用同一标签页、页内状态不进 URL"，做成菜单会破坏该契约 |
| D3 | 召回测试单页支持 1–20 库 | 后端 `preview` 已支持多库且逐库 ReadBit（`AiKnowledgeController.cs:283-306`），前端只传单库是能力浪费 |
| D4 | 元数据过滤只在单库模式出现 | 元数据 schema 是库级的；跨库合并键集会退化为"某些库缺键 → 静默 0 命中"。多库模式隐藏该区块并说明原因 |
| D5 | 不新增权限码 | 复用既有动作码可避免角色配置漂移与基线扩表；菜单 C 型 perms 仍等于该页主列表端点实际使用的码 |
| D6 | 过程控制 = 可见 + 可操作 + 可诊断 | 参数为启动期快照，面板化会产生"改了不生效"的错误预期 |
| D7 | OCR 失败分类落库并前置引擎不可用 | 分类已存在但只出现在一次性错误文案里；落库后列表可筛选、可回看、可区分"引擎没加载"与"这页确实没字" |
| D8 | 停用库在召回测试中前置拦截 | 预览链路对任一不可用库整批抛错（`AiKnowledgeRetriever.cs:141-145`），必须在选库阶段就标注并阻止提交 |

---

## 三、缺陷清单

| 编号 | 级别 | 现象 | 根因 | 修法 |
| --- | --- | --- | --- | --- |
| BUG-01 | P1 | 文档回收站因知识库引用阻断时，点「去知识库处理」落到 404 | 深链写死 `/system/ai-knowledge`，实际路由是 `/ai/ai-knowledge`（`recycle/index.vue:232`） | 改为新路径 `/ai-knowledge/library`，同步 `recycle/__tests__/index.test.ts:306` |
| BUG-02 | P1 | 知识库页面归属错位：UI 在 `views/system`、菜单在「AI 管理」、i18n 在 `pages.system` | 历史从系统管理迁到 AI 管理时只改了菜单，没改物理目录与文案命名空间 | 本方案 A 批次一次性迁移（见 §六） |
| BUG-03 | P1 | 召回测试无法跨库对比 | 后端支持多库，前端只传 `[knowledgeId]` | 抽 `recall-workbench` 组件支持多库；单库工作台继续复用同一组件 |
| BUG-04 | P1 | 全站失败/处理中/死信不可见，只能逐库翻 | 无跨库读模型 | 新增 `ops/summary` + `ops/documents`（见 §4.3） |
| BUG-05 | P1 | OCR 失败原因回看时丢失 | `DocumentOcrFailureKind` 只在失败当次拼进错误文案（`AiKnowledgeIndexer.cs:132`），未落库 | 文档新增 `ocr_failure_kind` 列并透出（见 §5.4） |
| BUG-06 | P1 | 预览选中停用库时整批失败，文案为"智能体绑定的知识库不可用" | 共享检索管线沿用智能体口径（`AiKnowledgeRetriever.cs:141-145`） | 文案中性化为"知识库不可用：{名称}"；召回测试页选库即标注停用并阻止提交 |
| BUG-07 | P2 | 死信只能进单库工作台处理，无全站视图 | 现有端点按库（`{id}/vector-deletes/{deleteId}/reset`） | 新增 `ops/vector-deletes` 列表 + 复用既有 reset 端点 |

> 说明：契约测试硬编码组件路径与子项数属"门禁同步"而非缺陷，列入 §6.2。

---

## 四、信息架构与页面设计

### 4.1 菜单与路由

一级目录 `AI 知识库`（`M`），与「AI 管理」「AI 对话」平级。根菜单排序取 7（现状根排序为 1/3/4/5/6）。

| 层级 | ID | 名称 | 类型 | path | component | perms | sort | icon | i18n |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 目录 | 1761400000000000146 | AI 知识库 | M | `ai-knowledge` | — | — | 7 | `lucide:book-open-text` | `menu.aiKnowledge.root` |
| 子页 | 1761400000000000142（沿用） | 知识库 | C | `library` | `ai-knowledge/library/index` | `ai:knowledge:list` | 1 | `lucide:library` | `menu.aiKnowledge.library` |
| 子页 | 1761400000000000147 | 文档与索引 | C | `documents` | `ai-knowledge/documents/index` | `ai:knowledge:document:list` | 2 | `lucide:files` | `menu.aiKnowledge.documents` |
| 子页 | 1761400000000000148 | 召回测试 | C | `retrieval` | `ai-knowledge/retrieval/index` | `ai:knowledge:query` | 3 | `lucide:scan-search` | `menu.aiKnowledge.retrieval` |
| 隐藏路由 | 前端声明 | 文档工作台 | C | `workspace` | `ai-knowledge/workspace` | `ai:knowledge:document:list` | — | — | `pages.ai.knowledge.workspaceTitle` |

要点：

- `AiKnowledgeMenu`（0142）**ID 不变、只换父级**，因此既有角色对该菜单的授权自动随行；其 13 个按钮种子的 `ParentId` 引用同名常量（`InstallSeedData.cs:369-381`），随菜单迁移自动保持挂载，无需改动。两个新子菜单需管理员补勾（项目未发布，重装或手工勾选均可）。
- ID/排序可占位性已核验：admin 域根菜单现有 sort = 1/3/4/5/6，新目录取 7 无冲突（biz 域根菜单同表但按 clientid/domain 过滤，不参与 admin 侧栏排序竞争）。**实施期修订（R9）**：目录 ID `...000146` 在分支合并后已被「AI 技能」菜单（`AiSkillMenu`）占用，两者同值会让 `InstallSeedValidator` 启动即失败；因 146 是本文与 `需求说明-06` FR-14.1 共同声明的知识库目录 ID，故改「AI 技能」为 `...000149`（该 ID 在 `backend/` 与 `docs/` 中均无引用）。
- 隐藏路由 meta：`hideInMenu: true`、`keepAlive: false`、`activePath: '/ai-knowledge/library'`（高亮"知识库"）。
- 路径 `/ai-knowledge/workspace?knowledgeId=xx`：tab key 仍取 `fullPath`，不同库 = 不同标签页。
- 业务端一级菜单 `AI 知识库`（biz 域，`ai/knowledge/index`）不动，与治理端分属不同 domain，`getRouters` 按 clientid 过滤，不冲突。

### 4.2 知识库页（`views/ai-knowledge/library/index.vue`）

行为与现状一致，只换归属：

- 卡片/表格双视图、关键词与状态筛选、启停、引用阻断提示、文档/授权/编辑/删除动作位。
- 「文档」按钮跳 `/ai-knowledge/workspace?knowledgeId=xx`。
- `defineOptions({ name: 'AiKnowledgeLibrary' })`，表格 id `ai-knowledge-library-index`。
- 新增一个只读信息条（可选，P2）：当 `ops/status` 显示向量 provider 不健康时，页头给出告警条，避免"库正常但召回全空"的误判。

### 4.3 文档与索引页（`views/ai-knowledge/documents/index.vue`）

**定位**：全站索引运维台，不是"选库看文档"。两个 Tab。

#### Tab 1 · 文档队列

| 区域 | 内容 |
| --- | --- |
| 顶部计数 | 待处理 / 处理中 / 就绪 / 失败 / 已取消 / 向量待同步 / 向量同步失败 / 死信（`ops/summary`，只统计当前用户可见库） |
| 筛选 | 关键词（文件名或编码，≤64 字符复用 `AiKnowledgeQueryGuards`）、库（单选，来自 `preview/targets` 复用同一接口）、解析状态、向量同步状态、OCR 档位、仅看失败、仅看有不可读页 |
| 列表列 | 库名 / 文件名（副行编码）/ 处理阶段（复用 FR-2.5 派生优先级）/ 进度条（处理中或就绪+同步中）/ OCR（档位 + 不可读页数 + 失败原因短标）/ 失败原因（`lastError` 或 `vectorSyncError`，溢出 tooltip）/ 更新时间 / 操作 |
| 行操作 | 重跑（可指定 Basic/Enhanced/Vision 或"库默认"）、取消、删除、打开工作台 |
| 批量 | 重跑（同档位）/ 删除；单次 ≤100，逐条结果弹窗（部分成功语义，与 FR-2.18 一致） |
| 能力位 | 每行 `canReprocess`/`canRemove` 由 `EditBit` 批量求值；无权限的按钮置灰并给 tooltip |
| 空态 | 无可见库 → "暂无可管理的知识库" + 跳知识库页；有库无数据 → "没有匹配的文档" |
| 排序 | `update_time desc, id desc`；分页默认 20、上限 200 |

#### Tab 2 · 向量删除死信

列：库名 / 文档名 / provider / 连续失败次数 / 最后错误 / 进入死信时间 / 操作（重置）。重置复用 `POST {knowledgeId}/vector-deletes/{deleteId}/reset`，权限 `ai:knowledge:document:reprocess`，逐行 `EditBit`。

#### 交互约束

- 单条操作用现有端点（`{id}/documents/{documentId}/reprocess|cancel`、`DELETE {id}/documents/{documentId}`），不新增写入路径。
- 批量重跑走新端点，但服务端**按库分组**后调用既有 `BatchReprocessAiKnowledgeDocumentsCommand`（详见 §5.3）。
- 页面 5s 轮询只在"存在处理中或同步中"时启动，页面隐藏暂停（复用工作台规则）。
- **跨库批量 `ocrMode` 语义**：入参 `ocrMode` 为空 = 各库取各自库级默认档位（与单条命令留空的行为一致，命令内部不再回落全局档）；前端筛选/行操作必须显式提供"库默认"选项。指定档位时对全部选中行生效（含与库默认不同的库），并在二次确认文案中提示。
- **排序实现**：固定 `update_time desc, id desc`，经 `OrderByMapper.Map<AiKnowledgeDocument>`（实体元数据白名单，无需注册新列）；前端不得传任意列名。
- **筛选值域**：解析状态取 `Pending/Processing/Ready/Failed/Cancelled`；向量同步状态取 `Pending/Syncing/Synced/Failed`；OCR 档位取 `Basic/Enhanced/Vision`；"仅看失败"覆盖解析失败或向量失败；"仅看有不可读页"= `unreadable_pages IS NOT NULL`。关键词上限 64 字符（复用 `AiKnowledgeQueryGuards` 的长度口径，跨库版另行声明）。
- **重复代码硬约束**：本页禁止复制 `views/system/ai-knowledge/components/documents-panel.vue`（1282 行）的列与操作实现——`check:dup` 近似阈值 0.98、精确阈值 120 字符；列定义/状态映射/能力位判断一律复用 `data.tsx` / `helpers.ts`，跨库页只写编排。

### 4.4 召回测试页（`views/ai-knowledge/retrieval/index.vue`）

**布局**：左栏库选择（可搜、可多选 1–20，展示就绪数/停用标/Embedding 模型停用标）；右栏参数与结果。

| 项 | 规则 |
| --- | --- |
| 入参 | `query`（≤2000 字）、`topK`（1–50）、`threshold`（0–1）、`rerankModelKey`（可选）、`includeTrace` |
| 多库 | 结果按分数排序；每行显示库名（`AiKnowledgePreviewItem.knowledgeName` 已返回）；可切换"按库分组"查看 |
| 单库专属 | 元数据过滤构造器（schema 来源 `metadataSchemaJson`）；重排模型默认值取库级 `rerankModelKey` |
| 多库限制 | 隐藏元数据过滤（D4）；重排模型默认取全局不取库级 |
| 停用库 | 选库列表中禁选并标注"知识库已停用：{名称}"；若通过其他途径带入，提交前本地拦截（D8） |
| 看出处 | 复用 `knowledge-chunks-drawer`，需该库 `ReadBit`；否则按钮隐藏 |
| 导出 | P0：单库导出（现有 `{id}/preview/export`）；C2 本期做多库导出端点（见 §十 裁定） |

**排序与分组**：默认结果按分数降序；"按库分组"视图下组间按组内最高分降序、组内仍按分数降序——同一份结果不允许出现两种顺序口径。
| 空态 | 无 ReadBit 库 → 提示"暂无可测试的知识库"；0 命中 → 显示"未命中，可尝试降低阈值或关闭重排" |

**组件复用（硬约束）**：把 `verify-panel.vue` 的"召回测试"半边抽成 `components/recall-workbench.vue`，props：

```ts
interface RecallTarget {
  id: string; name: string; readyCount: number;
  rerankModelKey?: null | string; metadataSchemaJson?: null | string;
}
// props: targets: RecallTarget[]、canRead(按库回传的函数或位图)、showExport
```

`workspace` 的「召回与自验」Tab 传单元素 `targets`，召回测试页传多元素；**禁止**复制第二套召回 UI（对应 FR-3.11「共享管线」在展示层的延伸）。

### 4.5 运行期诊断（`ops/status`，展示在文档与索引页头或抽屉）

| 分组 | 字段 | 口径说明（必须原样展示） |
| --- | --- | --- |
| 向量存储 | `provider`、`healthy`、`collectionPrefix`、`builtInMaxChunks`、`builtInRiskLevel` | `Ai:VectorStore:BuiltInMaxChunks` 是**单文档产出分段数**上限（`AiKnowledgeIndexer.cs:359-375`），不是库总量；风险水位 = 当前库内单文档最大分段数 / 上限 |
| OCR | `engineAvailable`、`engineUnavailableReason`、`visionEnabled`、`pdfOcrMaxPages`、`pdfOcrBudgetSeconds`、`visionMaxPages`、`visionBudgetSeconds` | 引擎不可用时应置顶橙色告警："扫描件将无法识别，请检查模型资产" |
| 解析与索引 | `maxDocumentBytes`、`maxDocumentChars`、`chunkingStrategy`、`chunkTargetChars` 或 `chunkTargetTokens`、`enhanceConcurrency`、`vectorSyncMaxRetries`、`retrievalTimeoutSeconds` | 每个字段标注"启动期生效"角标；页脚一句"修改需改配置并重启服务" |
| 生效说明 | `restartRequired: true` | 明确告知不存在在线修改入口 |

---

## 五、架构落点

### 5.1 分层与归属

| 变更 | 落点 | 约束 |
| --- | --- | --- |
| 跨库读模型 | `Application/Queries/AiKnowledgeOpsQueries.cs`（record）+ `ReadModels/AiKnowledgeOpsQueryHandlers.cs`（实现） | **Query 实现只能放 `*ReadModels`**（ArchTests） |
| 跨库批量重跑 | `Application/Commands/AiKnowledgeOpsCommands.cs` | 不实现 `ITransactionalCommand`；按库分组调用既有批量命令 |
| 端点 | **独立新建** `Controllers/AiKnowledgeOpsController.cs`（`[Route("ai/knowledge/ops")]`），禁止并入 `AiKnowledgeController`（已 313 行 / 27 端点） | 必须落 OpenAPI `resource` 分组（`/ai` 前缀已覆盖，`OpenApiGroupExtensions.cs:23-24`），无需改分组 |
| OCR 分类 | 领域字段 + 索引器写入 | 复用 `DocumentTextResult.OcrFailureKind`，不新建枚举 |

### 5.2 可见性与能力位（不可协商）

1. 列表必须以 `ApplyVisibilityAsync(ReadBit 或 QueryBit)` 收窄，**下推为 SQL 条件**，禁止"先取全站再内存过滤"。
2. 每页用 `GetCapabilitiesAsync(ids)` 批量求 `Query/Read/Edit/Manage`（单页固定 ≤4 次查询，方法已存在），前端按钮 = 功能码 ∧ 能力位。
3. 计数端点同样先收窄可见库，再 `GROUP BY status, vector_sync_status`，不允许返回全站数字。
4. 跨库批量重跑：先按 `knowledgeId` 分组，逐组调用 `BatchReprocessAiKnowledgeDocumentsCommand`（其内部已有 `EditBit` 快速失败）；单条命令内部仍会再次 `EnsureAsync`，纵深防御不拆。
5. 死信列表按库可见性收窄，重置沿用既有端点与 `EditBit`。
  6. **可见性下推写法**：跨库文档/死信查询不得先物化可见库 ID 集合再 `Contains`（库多时 SQL 参数爆炸）；统一用等价 EXISTS 子查询下推。FreeSql 3.5.312 的 `ISelect<T>` 无 `Select` 投影方法，且**无法正确翻译「外部 `ISelect` / `Expression` 变量嵌入另一个查询的 `Any()`」**——内部 Where 条件会被绑定到外层表别名，生成恒假 SQL 并静默返回空集。落地约定：守卫经 `GetVisibilityPredicateAsync(actionBit)` 产出谓词，调用方一律交给 `AiKnowledgeVisibilityPushdown.Exists<TChild>(fsql, visibility, child => child.KnowledgeId)` 组装内联形态的 EXISTS；**禁止**把 `ApplyVisibilityAsync` 得到的 `ISelect`（或守卫谓词）先存进变量再嵌入另一查询。计数端点复用同一谓词与同一组装器，保证与列表同口径。
7. **计数一致性**：`ops/summary` 与 `ops/documents` 共用同一组筛选定义（建议抽 `AiKnowledgeOpsFilter` 静态谓词构建器），避免两个端点口径漂移。

### 5.3 为什么批量必须复用命令而不是直写

`BatchReprocessAiKnowledgeDocumentsCommand` 刻意不实现 `ITransactionalCommand`（`AiKnowledgeBatchCommands.cs:10-15`）：每条 `Send` 各自 Begin/Commit，第 N 条失败不会回滚前 N-1 条，这是 FR-2.18「部分成功 + 逐条明细」的实现基础。跨库版若自己开事务或直接改状态，会同时破坏"部分成功语义"与"取消/租约 CAS"两个既有不变量。

### 5.4 数据模型变更（CodeFirst 自动同步，无 DDL 脚本）

| 表 | 变更 | 说明 |
| --- | --- | --- |
| `ai_knowledge_document` | 新增 `ocr_failure_kind`（string(32), nullable） | 值域取 `DocumentOcrFailureKind` 名称（`EngineUnavailable/BudgetExhausted/NoTextFound/Unsupported/Corrupted`）；仅在解析结束时写入，成功清空 |
| `ai_knowledge_document` | 新增索引 `idx_ai_knowledge_document_updated`（`update_time`） | 跨库默认按更新时间倒序分页；现有索引只有 `(status,lease_until)` 与 `knowledge_id`，不覆盖该排序 |
| `AiKnowledgeDocumentVo` | 新增 `OcrFailureKind` | 单库工作台与跨库队列共用 |
| `AiKnowledgeExtractionDiagnostics` | 新增 `OcrFailureKind`（默认 `None`） | `[NonPersistentDomainType]`，不进 OpenAPI 基线；`FromPages` / `FromDocument` 同步扩展 |
| `ResetForReindex`（`AiKnowledgeRepository.cs:663-677`） | 重置集追加 `OcrFailureKind = null` | 与既有 `OcrApplied/OcrPages/UnreadablePages` 同处清空，防旧分类残留 |

写入点：诊断已有一条唯一通道 `AiKnowledgeExtractionDiagnostics`（`Domain/AiKnowledgeDocument.cs:463-477`，现有 `OcrApplied/OcrPages/UnreadablePages` 三字段，并提供 `FromPages` / `FromDocument` 两个构造入口）。扩这个 record 加 `OcrFailureKind`，由索引器在解析结束处一并传入，`FromDocument` 保证复用/重跑路径不丢；`EnhanceNote` 保持自由文本语义（不可读页、截断、增强失败），新列只放枚举名，避免把结构化原因埋在长文本里。

**落库链路（需同步修改 4 处，缺一即静默丢失）**：
1. `AiKnowledgeIndexer`：解析失败时捕获 `extracted.OcrFailureKind`，失败收口命令（`Fail...`）与成功收口命令（`Complete/PrepareExternal`）都要能拿到该值——建议由索引器在失败时把分类随错误信息写入文档行（失败没有 diagnostics 通道），成功时经 `AiKnowledgeExtractionDiagnostics` 写入；
2. `AiKnowledgeDocument.ApplyDiagnostics`：新增 `OcrFailureKind` 赋值（`None` → `null`）；
3. `ReplaceChunksAsync` / `PrepareExternalAsync` 的 `Set(a => new AiKnowledgeDocument{...})`：补 `OcrFailureKind = document.OcrFailureKind`；
4. `ResetForReindex`：清空。
> 失败路径无 diagnostics 入参，需另走一条写库路径（可在失败收口命令中直接 `Set` 该列），不得为此把诊断 record 改成可空事务入口。

### 5.5 契约与安全边界

| 方法 | 路由 | 权限 | 说明 | 批次 |
| --- | --- | --- | --- | --- |
| GET | `ai/knowledge/ops/summary` | `ai:knowledge:document:list` | 可见库范围的分组计数（含死信数） | A（随队列页头落地） |
| GET | `ai/knowledge/ops/documents` | `ai:knowledge:document:list` | 跨库文档分页 + 能力位 | A |
| POST | `ai/knowledge/ops/documents/batch-reprocess` | `ai:knowledge:document:reprocess` | 按库分组复用批量命令 | B |
| POST | `ai/knowledge/ops/documents/batch-remove` | `ai:knowledge:document:remove` | 按库分组复用批量命令 | C |
| GET | `ai/knowledge/ops/vector-deletes` | `ai:knowledge:document:reprocess` | 死信分页 | B |
| GET | `ai/knowledge/ops/status` | `ai:knowledge:document:list` | 运行期诊断（只读）；唯一消费方是文档与索引页，故与该页菜单码一致（R10） | B |
| GET | `ai/knowledge/preview/targets` | `ai:knowledge:query` | 召回测试库选择器（ReadBit 可见 + 健康 + schema） | A |
| POST | `ai/knowledge/preview/export` | `ai:knowledge:query` | 多库导出（xlsx，复用 `AiKnowledgePreviewExporter`） | C |

安全约束：

- 所有新端点都在 `/ai/knowledge/**` 下，**不得**加入 `InstallSeedData.AiKnowledgeAccessPath`（`InstallSeedData.cs:564-565`）；biz/app 的 access_path 白名单不覆盖该前缀，治理端点天然对业务端与 APP 关闭。
- 每个端点补 `[OperLog]`（业务 GET 也要，AGENTS §4）；控制器显式返回 `R<T>`；不新增权限码。
- 导出与批量端点加 `RepeatSubmit` 防重（沿用现有批量/导出的做法）。
- 大整数（`documentId`/`knowledgeId`）对外保持字符串（前端 `ID` 类型已按此约定）。

### 5.6 前端落点

```
frontend/admin/src/views/ai-knowledge/
├─ library/                     # 知识库（原 index.vue 拆为目录）
│   ├─ index.vue  knowledge-card.vue  knowledge-search.vue
│   ├─ knowledge-form-modal.vue  data.tsx
├─ documents/index.vue          # 跨库文档与索引（新）
├─ retrieval/index.vue          # 召回测试（新）
├─ workspace/                   # 文档工作台（原 documents.vue）
│   ├─ index.vue  documents-panel.vue  documents-search.vue
│   ├─ grants-panel.vue  references-panel.vue  verify-panel.vue
│   ├─ document-picker-modal.vue  use-document-upload.ts
├─ components/                  # knowledge-chunks-drawer / knowledge-grants-modal /
│                               # source-viewer-modal / pdf-page-viewer /
│                               # recall-workbench（新，从 verify-panel 抽出）
├─ utils/                       # helpers.ts  metadata-filter.ts  source-view.ts
└─ {library,documents,retrieval,workspace,components,utils}/__tests__/
```

| 事项 | 规则 |
| --- | --- |
| i18n | 在 `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai/` 新建 `knowledge.json`，键前缀 `pages.ai.knowledge.*`；同时**删除** `langs/{zh-CN,en-US}/pages/system/aiKnowledge.json`；`namespaces.json` 无需改（`pages/ai` 已在 admin 组） |
| 菜单文案 | `langs/{zh-CN,en-US}/menu.json` 新增 `aiKnowledge.{root,library,documents,retrieval}` 四个顶层键；保留 `ai.knowledge` 叶子键给业务端（治理端子菜单改用 `aiKnowledge.*` 后不得反向修改业务端文案） |
| 组件映射 | `router/component-views.ts` 用新 key `ai-knowledge/library/index.vue` 等 3 条，删除 `system/ai-knowledge/index.vue` |
| 隐藏路由 | `router/routes/modules/ai-knowledge-documents.ts` → 重命名为 `ai-knowledge-workspace.ts`，path/component/activePath 同步 |
| 请求层 | 继续只用 `@mud/core` 的 `runtime.http`；接口加到 `src/api/ai/knowledge/`（不新建 axios 实例） |
| 权限指令 | `v-access:code="[...]"`，与能力位组合判断 |

---

## 六、迁移与连带修订

### 6.1 文件映射

| 原 | 新 |
| --- | --- |
| `views/system/ai-knowledge/index.vue` | `views/ai-knowledge/library/index.vue` |
| `views/system/ai-knowledge/documents.vue` | `views/ai-knowledge/workspace/index.vue` |
| `views/system/ai-knowledge/components/*` | `views/ai-knowledge/components/*`（面板类拆到 `workspace/`，工具类拆到 `utils/`） |
| `views/system/ai-knowledge/__tests__/*` | `views/ai-knowledge/{library,workspace,components,utils}/__tests__/*` |
| `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json` | `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai/knowledge.json` |

顺序（保证中间态不出现"类型红"堆积）：① 迁 i18n 键并全量替换引用 → ② 迁文件与相对导入 → ③ 改组件映射与隐藏路由 → ④ 改菜单种子与契约测试。

### 6.2 门禁同步清单

| 位置 | 必改内容 |
| --- | --- |
| `InstallSeedData.cs` | 新增目录与 2 个子菜单；知识库菜单改 `ParentId`/`Component`/`Sort` |
| `SeedPermissionCoverageTests.cs:48-59` | `AiDirMenus` 删除知识库行；新增「AI 知识库目录」theory（3 行：perms/name/component） |
| `SeedPermissionCoverageTests.cs:106-114` | 子项数断言保持 8（知识库移出后由「AI 技能」补位，R13） |
| `router/access.test.ts:82,87` | 组件映射断言改为新 key，并补齐 `documents` / `retrieval` 与 `ai/skill-package`（漏注册会让菜单渲染成 404） |
| `views/document/recycle/index.vue:232` + 测试 | 深链改 `/ai-knowledge/library` |
| `backend/README.md:309` | "管理端页面在 `system/ai-knowledge`" → `views/ai-knowledge` |
| `docs/需求说明-06-AI知识库.md` | 见 §6.3 |
| 契约基线 | 新增端点后重生成 `openapi.baseline.json` 与 `permissions.baseline.json` |
| 前端命名空间登记 | 无需改 `namespaces.json`（`pages/ai` 已在 admin 组）；但旧文件 `langs/*/pages/system/aiKnowledge.json` 必须删除，否则 `check:i18n-namespaces` 仍会通过而留下双套键 |
| 前端门禁脚本 | 交付前跑 `pnpm check:dup`（防跨库页复制 documents-panel）、`pnpm check:i18n`、`pnpm check:i18n-namespaces`；新页面不得引入中文硬编码 |

### 6.3 需求基线同步（`docs/需求说明-06-AI知识库.md`）

| 条目 | 动作 |
| --- | --- |
| 头部"适用代码" | 前端路径改为 `frontend/admin/src/views/ai-knowledge` |
| FR-2.11 | 修订：工作台路径改为 `/ai-knowledge/workspace`；补充"菜单归属 AI 知识库一级目录" |
| FR-2.12 | 补充跨库队列口径（与单库列表同筛选语义，增加"仅看有不可读页"） |
| FR-3.8 / FR-3.9 | 补充"管理端支持 1–20 库同查，元数据过滤仅单库模式" |
| FR-8.1 / FR-8.2 | 从"数据可得"提升为"管理端可见"：新增诊断端点与跨库队列 |
| 新增 FR-2.24 | 跨库文档与死信运维（可见性收窄、能力位、批量部分成功、单次 ≤100） |
| 新增 FR-8.7 | 运行期诊断（provider 健康、OCR 引擎可用性、参数快照与"重启生效"标记） |
| 新增 FR-14 | 管理端信息架构（一级目录与 3 个子页、工作台隐藏路由、页面职责边界） |

### 6.4 命令清单

```powershell
# 后端：改种子/新增端点后重生成契约基线，再跑交付门禁
$env:MUDADMIN_CONTRACT_UPDATE=1; dotnet test tests/MudAdmin.ContractTests
./tools/gate.ps1

# 后端：只跑知识库模块测试
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests

# 前端：交付门禁
pnpm lint; pnpm typecheck; pnpm test:unit
```

### 6.5 测试用例清单（可落地）

> 全部为离线用例（SQLite / Vitest），不依赖 MySQL/Redis/Qdrant；确需外部环境的用例必须 `Skip.If(...)` 显式跳过。

| 层 | 用例 | 断言要点 |
| --- | --- | --- |
| 后端·跨库查询 | `AiKnowledgeOpsSqliteTests`（新增） | ① 可见性下推：非授权库文档/死信不可见；② 分页只取当前页（返回行数 ≤ pageSize 且 total 正确）；③ 计数与列表同口径；④ 排序 `update_time desc, id desc` 生效；⑤ 无权限行的能力位为 false |
| 后端·批量 | 同上或独立类 | 跨库批量重跑：第 1 条失败时第 2 条仍执行（部分成功不回滚）；单次 >100 抛业务异常；按库分组复用既有命令（可用 spy/计数断言未自开事务） |
| 后端·死信 | 同上 | 死信列表仅含可见库；重置后 `Status=Pending`、`FailureCount=0`、`DeadLetteredAt=null` |
| 后端·OCR | `AiKnowledgeIndexerTests` 扩充 | 解析失败时 `ocr_failure_kind` 落库；成功后清空；重跑重置时清空；`EnhanceNote` 仍保留自由文本 |
| 后端·诊断 | `AiKnowledgeOpsSqliteTests`（合并，R12） | `builtInMaxChunks` 为单文档分段上限口径；引擎不可用时 `engineUnavailableReason` 非空；字段清单与 §4.5 一致 |
| 契约 | `SeedPermissionCoverageTests` | 「AI 知识库目录」theory 3 行（perms/name/component）+ 子项可见；「AI 管理」子项数 = 8 |
| 契约 | 基线重生成 | `MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests` 后 `git diff` 检查仅新增 ops 路径与新 Vo 字段 |
| 前端·随迁 | 12 个 `__tests__` 文件 | 路径引用更新后全绿；`vue-tsc` 0 错 |
| 前端·导航 | `router/access.test.ts`、`recycle/__tests__/index.test.ts` | 组件映射新 key；深链指向 `/ai-knowledge/library` |
| 前端·召回 | `recall-workbench.test.ts`（新增） | ≥2 库结果合并、停用库禁选、多库隐藏元数据过滤、分组视图顺序稳定 |

---

## 七、任务拆解与里程碑

### 迭代 A · 一级化与迁移（可独立验收）

| # | 任务 | 主要文件 | 验收 |
| --- | --- | --- | --- |
| A1 | i18n 命名空间迁移 | `pages/ai/knowledge.json`（zh/en）、约 10 个视图引用、`menu.json` | `check:i18n` 通过；无 `pages.system.aiKnowledge` 残留 |
| A2 | 视图目录迁移 + 命名调整 | `views/ai-knowledge/**`、各 `defineOptions`、表格 id | `vue-tsc` 0 错；12 个测试文件全绿 |
| A3 | 组件映射与隐藏路由 | `component-views.ts`、`ai-knowledge-workspace.ts` | 侧栏高亮正确；同库复用同一 tab |
| A4 | 菜单种子与契约测试 | `InstallSeedData.cs`、`SeedPermissionCoverageTests.cs` | `./tools/gate.ps1` 全绿；`getRouters` 返回新树 |
| A5 | 深链与文案修复 | `recycle/index.vue` + 测试；`AiKnowledgeRetriever.cs:141-145` | 引用阻断弹窗能正确跳转；预览错误文案为"知识库不可用：…" |
| A6 | 召回测试页（含 targets 端点） | `retrieval/index.vue`、`components/recall-workbench.vue`、`GetAiKnowledgePreviewTargetsQuery` | 1/多库均能出结果；停用库禁选；单库元数据过滤可用 |
| A7 | 跨库文档列表（只读 + 单条操作） | `AiKnowledgeOpsQueries`、`ReadModels/AiKnowledgeOpsQueryHandlers`、`documents/index.vue` | 跨库分页/筛选正确；能力位与按钮一致；无权限行不可见 |
| A8 | 迁移回归用例更新 | `access.test.ts`、`recycle/__tests__/index.test.ts`、12 个随迁测试 | 全部用例全绿；`pnpm check:dup / check:i18n / check:i18n-namespaces` 通过 |

### 迭代 B · 运维控制与诊断

| # | 任务 | 验收 |
| --- | --- | --- |
| B1 | `ops/summary` + 队列页头计数 | 计数与列表口径一致；只统计可见库 |
| B2 | 跨库批量重跑（按库分组复用命令） | 部分成功返回逐条明细；第 N 条失败不回滚前 N-1 条 |
| B3 | 死信 Tab + 重置 | 重置后状态回 `Pending`，下一轮扫描可重试 |
| B4 | `ops/status` 诊断 | 字段口径正确（尤其 BuiltInMaxChunks 是单文档口径）；引擎不可用有置顶告警 |
| B5 | OCR 失败分类落库 | 列表可筛"OCR 引擎不可用"；成功后该列清空 |
| B6 | 运维类后端用例 | `AiKnowledgeOpsSqliteTests`、`AiKnowledgeIndexerTests` 扩充（诊断断言并入前者，R12） | 覆盖 §6.5 后端 5 类断言 |

### 迭代 C · 收口

| # | 任务 | 验收 |
| --- | --- | --- |
| C1 | 跨库批量删除 | 与重跑同语义；删除后计数即时刷新 |
| C2 | 多库召回测试导出 | xlsx 含库名列；与单库导出口径一致 |
| C3 | 需求说明 06 全量同步 + README | 文档与代码无矛盾 |
| C4 | 前端新页面用例与门禁 | `recall-workbench.test.ts`、检索页用例、全量 `pnpm gate` 前置三项 | `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿 |

---

## 八、风险与对策

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| 跨库列表被写成"先全量取可见库再内存过滤" | 库多时 OOM/慢查询 | 可见性必须下推 SQL；加单测断言 SQL 只取当前页（SQLite 用例断言返回行数与 total） |
| 跨库批量自己开事务 | 部分成功语义被破坏、取消/租约 CAS 失效 | 只允许按库分组调用既有批量命令；代码评审卡点 + 单测断言"第 1 条失败时第 2 条仍执行" |
| 页面复用导致召回 UI 两套 | 参数口径分叉 | 抽 `recall-workbench` 单实现；工作台与测试页都只能用它 |
| 元数据过滤在多库下"看起来生效其实不生效" | 用户误判召回质量 | 多库模式直接隐藏并给出原因说明（D4） |
| 参数诊断被误解为可在线修改 | 支持成本 | 每个字段带"启动期生效"角标 + 页脚重启提示 |
| 旧角色看不到新菜单 | 上线后"功能消失"体感 | 项目未发布，重装种子即可；README/发布说明写清"管理员需补勾两个新菜单" |
| 迁移期间两条路径并存 | 反复改漏 | 一次性提交完成 A1–A4，不留别名路由、不留旧目录 |
| 跨库页复制单库列表实现 | `check:dup` 近似重复红（阈值 0.98）；两套口径漂移 | 列定义/状态映射/能力位判断一律复用 `data.tsx` / `helpers.ts`；新页面只写编排；交付前必跑 `pnpm check:dup` |
| 新页面引入中文硬编码 | `check:i18n` 红 | 文案一律入 `langs/*/pages/ai/knowledge.json`；仅后端错误串判断等场景允许 `i18n-ignore` 标注 |
| i18n 旧命名空间残留 | 运行时键缺失但门禁不报（命名空间检查只看归属） | 迁移后全局检索 `pages.system.aiKnowledge` = 0；删除旧 json 文件 |
| OCR 分类只在成功路径落库 | 失败回看仍无结构化原因（BUG-05 未真正修复） | 按 §5.4 落库链路四步同步修改；单测覆盖成功/失败/重跑重置三条路径 |

---

## 九、验收总览

| 维度 | 验收项 |
| --- | --- |
| 导航 | 「AI 知识库」一级目录可见；3 个子页可达；「AI 管理」不再含知识库（子项保持 8）；业务端知识库入口不受影响 |
| 单库工作台 | 从列表「文档」进入，同库复用同一 tab；页内 Tab/筛选不进 URL |
| 跨库队列 | 分页/筛选/排序正确；失败原因与 OCR 诊断可见；单条重跑/取消/删除生效；能力位与后端一致 |
| 批量 | ≤100、逐条明细、部分成功；超限与空选有中文提示 |
| 召回测试 | 1 库与多库结果、耗时、trace、看出处、单库导出；停用库禁选 |
| 诊断 | provider 健康、OCR 引擎可用性与原因、参数快照与"重启生效"标记 |
| 缺陷 | 深链不再 404；预览错误文案中性；OCR 失败分类落库且可筛 |
| 门禁 | 后端 `./tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；`pnpm check:dup / check:i18n / check:i18n-namespaces` 无新增告警 |
| 文档 | 需求说明 06 与 README 已同步；无过时路径引用 |
| 无残留 | 全仓 `system/ai-knowledge`、`pages.system.aiKnowledge`、`/ai/ai-knowledge`、`/ai/knowledge-documents` 引用为 0 |

---

## 十、待确认项（已裁定）

| # | 事项 | 裁定 | 理由 |
| --- | --- | --- | --- |
| 1 | 多库召回测试导出（C2） | **本期做**（任务 C2 保留） | 与单库导出同语义，复用 `AiKnowledgePreviewExporter`（结果行已带 `knowledgeName`）；不做的价值高于成本的说法不成立——多库调试是本期核心场景，不能导出等于调试结果无法留档 |
| 2 | `ops/status` 是否展示 collectionPrefix / collection 名 | **展示** | 内网管理端，排障价值高于命名泄露风险；展示位置在「向量存储」分组，标注为内部命名 |
| 3 | 诊断页落点 | **「文档与索引」页头抽屉**（不做第 4 个子菜单） | 只读信息不值得多开一级子项；后续做检索指标看板时再升级 |

> 上述裁定已落入 §4.5 / §5.5 / §七（C2）。
