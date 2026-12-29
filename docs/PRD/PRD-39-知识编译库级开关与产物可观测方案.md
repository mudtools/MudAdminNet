# PRD-39 知识编译库级开关与产物可观测方案

本文档对应管理端「AI 知识库 · 工作台 · 编译」页签的两项诉求：编译默认开启造成 Token 浪费、编译结果与进度不可见。方案在既有编译旁路（`IndexCompileStage` → `AiKnowledgeCompileDispatcher` → `AiKnowledgeCompileExecutor`）上做增量，不改召回主链。

## 1. 背景与问题

用户原话要点：编译功能默认开启，建议默认关闭、由用户手动开启；默认开启在「需要二次处理的文档」上尤其浪费；编译结果不知道怎么看，编译进度也看不了。

## 2. 现状与根因

| 现象 | 根因 | 证据 |
| --- | --- | --- |
| 编译无法在页面关闭 | 总开关是系统级配置 `Ai:Rag:Compile:Enabled`，面板只有只读 Tag；可开关的只有库级图谱/本体/断言 | `AiOptions.cs`、`AiKnowledgeCompileContracts.cs` |
| 每次索引/二次处理都烧 Token | 索引完成钩子无条件投编译队列，执行器调用 Wiki 摘要与 Claim 模型；仅 digest 未变才复用 | `IndexCompileStage.cs`、`AiKnowledgeCompileExecutor.cs` |
| 「产物计数」点不进去 | 结构树/页索引/Wiki 只被智能体导航工具消费，管理端无读取端点 | `IAiKnowledgeCompileStore.cs`、`KnowledgeStructureReader.cs` |
| 编译中看不到进度 | `stage` 仅在 `compiling` 期间有值，`MarkReady/MarkFailed` 清空；面板刷新依赖索引态轮询，编译中不轮询 | `AiKnowledgeCompileState.cs`、`workspace/index.vue` |
| 整库重编强制重跑 | `aiKnowledgeRecompile(id, force = true)` 默认忽略 digest 复用 | `admin/src/api/ai/knowledge/index.ts` |

关键前提：编译是**只读旁路**，失败不阻断索引。关闭编译只会退化为纯向量检索，不会让知识库不可用。

## 3. 目标与非目标

**目标**

1. 成本可控：编译默认关闭，按库显式开启；内容未变的二次处理不重复调用模型。
2. 产物可信：编译产物（结构树 / 页索引 / Wiki 词条）可在管理端下钻核验。
3. 过程可观测：编译中可见当前阶段与耗时，无需手动刷新。

**非目标**：按文档粒度的编译开关、产物导出、改动召回/向量主链、调整图谱抽取算法本身。

## 4. 方案总览

开关分三层，逐层收窄，避免「开了总开关就全额烧钱」：

```mermaid
flowchart TD
    G["全局兜底 Ai:Rag:Compile:Enabled（默认 false）"] --> K["库级覆盖 ai_knowledge.compile_enabled（nullable，缺省回落全局）"]
    K --> W["Wiki 摘要 Ai:Rag:Compile:WikiSummaryEnabled"]
    K --> C["Claim 事实断言（库级 claims_enabled ?? 全局）"]
    K --> R["图谱 / 本体（库级 graph_enabled / ontology_enabled ?? 全局）"]
```

三件事对应三个改动面：库级总开关（后端 + 前端设置卡）、产物下钻（新增只读端点 + 抽屉）、编译中自动轮询（前端面板）。

## 5. 详细设计

### 5.1 库级编译总开关

**数据与语义**

- `ai_knowledge` 增 nullable 列 `compile_enabled`（实体 `bool? CompileEnabled`，映射显式声明）。
- 有效值 `effectiveCompileEnabled = kb.CompileEnabled ?? rag.Compile.Enabled`，全链路统一取有效值：
  - `AiKnowledgeCompileSettingsVo` 增 `CompileEnabled`（有效值）与 `CompileOverridden`（是否库级覆盖，供 UI 展示「已覆盖」）；
  - `AiKnowledgeCompileHealthVo.CompileEnabled` 改为有效值；
  - `AiKnowledgeCompiler.RecompileAsync` 的有效值校验；
  - `GetAiKnowledgeGraphSummaryQueryHandler` 摘要口径不变（图谱独立开关）。
- 全局默认由 `true` 改为 `false`：`AiRagCompileOptions.Enabled`、`appsettings.Shared.json` 显式值、`config.manifest.json` 描述三处同步，保证 `ConfigManifestArchitectureTests` 与一致性校验通过。
- **存量策略**：不做回填脚本，升级后既有库（`null`）回落到新全局默认 `false`，需手动开启。理由：编译是成本项而非可用性项，默认收敛到「不花钱」，符合本方案目标；公告与培训材料中明示。若后续需要批量恢复，另出一次性运维工具，不在本期范围。

**命令与并发**

- `UpdateAiKnowledgeCompileSettingsCommand` 增 `bool? CompileEnabled`，写入 `ApplyCompileSettings`；`null` 表示清除覆盖、回落全局。
- 变更判定并入既有重编条件：`compileChanged || graphChanged || ontologyChanged || claimsChanged` 时任一变化即整库 `force` 重编。
- 「关 → 开」强制重编：既有 `Ready` 产物可能早于本次开启，需重建以保证产物存在。
- 「开 → 关」入队后由执行器走既有 `Skip(compile_disabled)` 路径，状态落 `skipped`，不调用模型。

**界面**

- 编译设置卡片顶部新增「文档编译」总开关，位于图谱/本体/断言之上；标题改为「编译设置」。
- 总开关关闭时，下方三个抽取开关禁用并给出提示「先开启文档编译，抽取开关才会生效」。
- 总开关开启时提示成本口径：仍会调用 Wiki 摘要与事实断言模型，可分别关闭以进一步节省。
- 保存成功文案区分两种场景：仅改开关 → 既有文案；本次由关→开 → 「已开启编译并触发整库重新编译」。

### 5.2 产物下钻

**端点**

- 新增 `GET {id}/documents/{documentId}/compile/artifacts`，权限 `ai:knowledge:document:list`（查询面按可见性读），`[OperLog]` 登记。
- 返回 `AiKnowledgeCompileArtifactsVo`：`status`、`counts`、`structureNodes[]`、`pages[]`、`wiki[]`；未编译返回空集合与 `pending/skipped` 状态，不报错。
- 上限护栏：结构树 ≤ 500、页索引 ≤ 200、Wiki ≤ 100，超出截断并在响应带 `truncated` 标记，避免大文档拖垮页面。
- 主键与 `chunkRefs` 统一字符串输出（超过 JS 安全整数），契约层定义为 `string`。

**实现**

- `IAiKnowledgeCompileStore` 增 `LoadWikiAsync(knowledgeId, documentId)`；结构树/页索引复用既有 `LoadTreeAsync`/`LoadPagesAsync`。
- 新增只读 Query + ReadModel Handler，与既有编译健康同目录组织；Controller 动作落入 OpenAPI 既有分组。

**界面**

- 表格行操作列在未编译完成时禁用「查看产物」，编译中/就绪时可打开抽屉。
- 抽屉三个分区：结构树（按 `level`/`path` 树形展示标题、页码、摘要）、页码索引（页码/标题/摘要表格）、Wiki 词条（作用域/标题/摘要/关键词标签）。
- 抽屉内空分区显示「该产物为空，可能是抽取降级或内容不足」，并保留跳转「评测收益」入口，形成「看产物 → 评收益 → 决定是否长期开启」的闭环。

### 5.3 编译中自动轮询与进度

- 面板检测 `details` 中存在 `compiling` 时启动 5s 轮询（`load(true)` 静默刷新），无编译中行时停止；组件卸载与页面隐藏时清理计时器，页面恢复可见时立即拉一次。
- 遵守实时刷新约束：面板头部展示「最后刷新时间 · 编译中每 5s 自动刷新」，并补单测守护启停逻辑。
- 阶段列语义改为「进度」：
  - `compiling`：显示当前阶段文案（`tree` 结构树 / `page_index` 页索引 / `wiki` Wiki 摘要 / `graph` 图谱抽取 / `ontology` 本体抽取 / `claims` 事实断言）+ 加载动效；
  - `ready`：显示「已完成 · 耗时 Ns」（由 `startedAtUtc`/`finishedAtUtc` 计算）；
  - `failed`：显示错误码，Tooltip 展开原因；
  - `skipped`：显示跳过原因 Tooltip。
- 行级「重新编译」在编译中保持禁用（既有 `canRecompileRow` 语义不变）。

## 6. 接口与契约变更清单

| 变更 | 内容 |
| --- | --- |
| 修改 | `PUT {id}/compile/settings` 请求体增 `compileEnabled`，响应 `AiKnowledgeCompileSettingsVo` 增 `compileEnabled`/`compileOverridden` |
| 修改 | `GET {id}/compile/health` 的 `compileEnabled` 改为库级有效值 |
| 新增 | `GET {id}/documents/{documentId}/compile/artifacts` |
| 新增契约 | `AiKnowledgeCompileArtifactsVo` 及子类型（`AiKnowledgeCompileStructureNodeVo`/`PageIndexVo`/`WikiVo`） |
| 配置 | `Ai:Rag:Compile:Enabled` 默认值与显式值改 `false`，`config.manifest.json` 描述同步 |

`openapi.baseline.json` 需随实现重写，`contract-gate.ps1 -UpdateBaseline` 后人工审查 diff。

## 7. 影响文件清单（实施期对齐）

- 后端：`AiKnowledgeBase`、`AiKnowledgeEntityMappings`、`AiKnowledgeDtos`、`AiKnowledgeCompileSettingsCommands`、`AiKnowledgeCompileSettingsQueryHandlers`、`AiKnowledgeCompiler`、`IAiKnowledgeCompileStore`、`AiKnowledgeCompileStore`、`AiKnowledgeController`、新增产物 Query/ReadModel、`AiOptions`、`appsettings.Shared.json`。
- 契约：`frontend/packages/contracts/src/ai/knowledge-compile.ts`。
- 前端：`compile-panel.vue`、`compile-graph-panel.vue`、新增产物抽屉组件、`api/ai/knowledge/index.ts`、`model.d.ts`（经 contracts re-export）、i18n 两份语言包、对应单测。
- 文档：`需求说明-06-AI知识库.md` FR-15.1 等条目、本 PRD。

## 8. 测试与验收

**自动化**

- 后端：编译设置命令测试补「库级总开关三态」「关→开触发整库重编」「开→关入队后置 skipped」「有效值回落全局」；新增产物聚合查询测试（未编译空集、上限截断、不可见库拒绝）。
- 前端：编译面板轮询启停单测、设置卡总开关禁用态单测、产物抽屉渲染单测。
- 门禁：`backend/tools/gate.ps1`、`frontend` `lint && typecheck && test:unit`。

**手动验收（对照截图场景）**

1. 新建库默认「编译已关闭」；上传并索引文档后不产生编译记录、无模型调用。
2. 在工作台开启总开关 → 提示整库重编 → 编译中可见阶段与最后刷新时间，完成后可见耗时。
3. 打开「查看产物」，结构树/页码/词条与文档内容一致。
4. 同一文档二次处理且内容未变：不重复调用模型（digest 命中）；内容变更时才重编。
5. 关闭总开关后再索引新文档：编译状态 `skipped(compile_disabled)`，无模型调用。

## 9. 风险与回滚

- **存量库行为变更**：升级后编译默认停止，可能影响依赖结构导航/图谱的既有智能体。缓解：发版说明 + 一键开启入口；必要时提供回填工具。
- **默认值与显式配置一致性**：三处（Options / appsettings / manifest）必须同步，否则一致性门禁报红。
- **契约基线膨胀**：新增端点会使 OpenAPI diff 变大，须人工审查仅新增、无意外破坏。
- **回滚**：开关与端点均为增量，回滚代码即可恢复旧行为；库级 `compile_enabled=true` 的库不受回滚影响（仍按显式值执行）。

## 10. 实施顺序

1. 后端库级开关（实体/映射/命令/查询/有效值贯通）与全局默认调整。
2. 契约与前端设置卡总开关、禁用态与文案。
3. 产物聚合端点与下钻抽屉。
4. 编译中自动轮询与进度列。
5. 同步需求基线与契约基线，跑双端门禁。
