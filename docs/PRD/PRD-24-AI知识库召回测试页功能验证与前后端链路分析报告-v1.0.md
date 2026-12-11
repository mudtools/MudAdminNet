# AI 知识库召回测试页功能验证与前后端链路分析报告

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v1.1 |
| 编制日期 | 2026-12-10 |
| 修订记录 | v1.0 初版走查；v1.1 标注 P0/P1 缺陷与改进项修复进展（commit `b7a801b6` 起，见各条目「修复状态」） |
| 文档定位 | 针对管理端「AI 知识库 / 召回测试」页面的功能梳理、逻辑漏洞与前后端链路完整性验证（产品经理 + 前端工程师双视角） |
| 验证对象 | 页面 `frontend/admin/src/views/ai-knowledge/retrieval/index.vue`；共用组件 `frontend/admin/src/views/ai-knowledge/components/recall-workbench.vue`；API 层 `frontend/admin/src/api/ai/knowledge/index.ts`；后端 `backend/modules/MudAdmin.Modules.AiKnowledge`（Controller / Retriever / Queries） |
| 需求基线 | `docs/需求说明-06-AI知识库.md` FR-3.8、FR-3.9、FR-3.10、FR-3.11、FR-3.12、FR-14.1、FR-14.2、FR-14.4、§9 异常与边界 |
| 验证方式 | 代码逐行走查（含依赖组件、API、后端端点与检索管线）+ 前端单测复跑 + i18n 双语键比对；**未执行**真实后端联调、E2E 与无障碍走查（见 §六·遗留风险） |

---

## 摘要

- **主链路完整、可闭环**：选库 → 设参 → 召回 → 结果（平铺/分组）→ 轨迹 → 分段抽屉 → 导出，前后端字段、权限、校验口径逐条对得上；停用库"禁选 + 提交前拦截"双防线生效；元数据过滤本地校验链完整；导出与预览后端共用同一校验与行口径（FR-3.9 落地正确）。
- **发现 4 个缺陷**：P0×1（库列表加载失败被呈现为业务空态，截图即此状态）、P1×3（超 20 库静默截断违背验收条款、Embedding 模型不可用不禁选不拦截、无原文权限点击卡片零反馈）。
- **另有 6 组改进项**：TopK"合并后总条数"语义未说明且影响跨库对比公平性、就绪数为 0 的库可选可查、单→多切换重排被静默重置、导出路径未显式门控单库、`limits` 权限口径导致兜底默认值常态生效、以及一组交互细节。
- **单测与 i18n 现状健康**：召回测试页 4 例 + 工作台 8 例共 12/12 全绿（v1.0 复跑）；修复后扩充至 23/23 全绿（v1.1），中英文语言包键对齐。
- **修复进展（v1.1）**：P0×1、P1×3 及 P2 改进项 IM-05 已全部修复并推送（`b7a801b6`）；IM-01/02、IM-03/04 及 IM-06 交互细节大部分已落地（第二轮）；保留项与产品决策项见各条目「修复状态」。后端交付门禁 `gate.ps1` Fast 档全绿。

---

## 一、页面功能梳理（产品经理视角）

### 1.1 页面定位

依据 FR-14.1 / FR-14.2，召回测试页是「AI 知识库」一级目录下的三个子页之一，定位为 **1–20 库对比调试与导出**（多库调试台），与知识库治理页、跨库文档队列页互不复制实现（FR-14.4，`check:dup` 门禁守护）。菜单权限码 `ai:knowledge:query`（`InstallSeedData.cs:224`），组件路径 `ai-knowledge/retrieval/index`，已在 `router/component-views.ts:44-45` 注册并被 `router/access.test.ts` 断言。

### 1.2 功能清单

| # | 功能 | 实现位置 | 说明 |
| --- | --- | --- | --- |
| F1 | 可测库选择器（搜索、多选 1–20） | `retrieval/index.vue:94-109` | 数据来源 `GET /ai/knowledge/preview/targets`（ReadBit 可见性收窄，后端最多列 200 库） |
| F2 | 上限提示 | `retrieval/index.vue:75-82, 115-121` | 超限 toast 警告 + 达到 20 时常驻 Alert |
| F3 | 库状态标注（就绪数/停用/模型不可用） | `retrieval/index.vue:45-58` | label 拼接 `{name}（{n} 就绪）· 知识库已停用 · 已停用` |
| F4 | 查询参数（问题/TopK/阈值/重排/轨迹开关） | `recall-workbench.vue:439-598` | TopK 1–50、阈值 0–1 step 0.05；默认值来自 `/limits`（后端下发） |
| F5 | 元数据过滤构造器（仅单库） | `recall-workbench.vue:470-554`；纯函数 `utils/metadata-filter.ts` | 字段来自库级 schema，提交前本地结构化校验（6 类错误） |
| F6 | 结果视图（平铺/按库分组） | `recall-workbench.vue:672-763` | 排序口径唯一：先全局按分数降序，分组时组间按组内最高分（`orderedItems`/`groupedItems`） |
| F7 | 召回轨迹（通道命中数 + 阶段候选数） | `recall-workbench.vue:600-633` | 仅 `includeTrace=true` 且后端返回 trace 时出现 |
| F8 | 分段抽屉（引用定位） | `recall-workbench.vue:409-433, 779-785` | 需 `ai:knowledge:read`；点击卡片打开，可定位命中分段 |
| F9 | 导出（单库/多库 xlsx） | `recall-workbench.vue:353-401` | 单库走 `{id}/preview/export`，多库走 `preview/export`，载荷口径与预览一致（`includeTrace:false`） |
| F10 | 耗时与命中计数 | `recall-workbench.vue:588-597, 659-668` | 毫秒整数，结果非空时展示 |

### 1.3 页面状态机（实际行为）

| 状态 | 触发条件 | 界面表现 | 评估 |
| --- | --- | --- | --- |
| 加载中 | onMounted 拉取 targets | Spin | 正常 |
| 真空数据 | targets=[] 且无异常 | 左栏 Empty「暂无可测试的知识库」+ 右栏 Empty「请先选择要测试的知识库」 | 正常 |
| **加载失败** | 接口异常（500/超时/403） | **与"真空数据"完全相同**（另有一闪而过的 toast） | **缺陷 BUG-01** |
| 已选库 | selectedIds 非空 | 右侧渲染工作台 | 正常 |
| 召回中 | 点击「测试召回」 | 按钮 loading | 正常 |
| 召回失败 | 接口异常 | toast 错误，**旧结果与旧耗时保留** | 可接受但不一致（见 IM-06） |
| 无命中 | items=[] | Empty「无命中」 | 正常 |

---

## 二、前后端链路核对（前端工程师视角）

### 2.1 端点与字段映射

| 前端 API（`api/ai/knowledge/index.ts`） | 后端端点（`AiKnowledgeController.cs`） | 权限 | 关键字段口径 |
| --- | --- | --- | --- |
| `aiKnowledgePreviewTargets` (L233) | `GET preview/targets` (L63) | `ai:knowledge:query` | id/name/code/enabled/readyCount/rerankModelKey/metadataSchemaJson/embeddingModelUnavailable；可见性 ReadBit 下推（`AiKnowledgeOpsQueryHandlers.cs:133-161`） |
| `aiKnowledgeLimits` (L338) | `GET limits` (L44) | **`ai:knowledge:list`** | maxDocumentBytes/allowedExtensions/defaultTopK/defaultThreshold（`AiKnowledgePreviewDefaults` 单一来源） |
| `aiKnowledgeRerankModels` (L52) | `GET rerank-models` (L123) | query/list any-of | modelKey/displayName/enabled |
| `aiKnowledgePreview` (L307) | `POST preview` (L52) | `ai:knowledge:query` | payload↔`AiKnowledgePreviewBo`（camelCase↔PascalCase 由 web JSON 策略衔接）；timeout 60s |
| `aiKnowledgePreviewExport` (L316) | `POST {id}/preview/export` (L73) | `ai:knowledge:query` | 后端强制 `KnowledgeIds=[id]`，校验复用 `ValidatePreviewRequestAsync` |
| `aiKnowledgePreviewExportMulti` (L328) | `POST preview/export` (L92) | `ai:knowledge:query` | `[RepeatSubmit]`；多库入参校验与单库一致（FR-3.9） |
| `aiKnowledgeChunks`（抽屉） | `GET {id}/documents/{documentId}/chunks` (L273) | `ai:knowledge:read` | 不含向量本体，关键词过滤 + 排序白名单 |

### 2.2 权限链路

1. **入口**：菜单挂 `ai:knowledge:query`（种子数据），无该权限看不到入口；直接输入 URL 时组件内无二次校验，但所有预览端点均要求 query，后端兜底（纵深防御成立）。
2. **点击分段抽屉**：页面计算 `canRead = hasAccessByCodes(['ai:knowledge:read'])`（`retrieval/index.vue:25`）传入工作台，无 read 权限不打开抽屉——方向正确，但无任何用户提示（缺陷 BUG-04）。
3. **可见性**：targets 与预览检索均按 ReadBit 收窄（`ApplyVisibilityAsync`），跨库同查不会出现"列表不可见但可检索"的越权（符合 FR-3.1/FR-4.2 同源原则）。
4. **权限基线**：`SeedPermissionCoverageTests.cs:219-221` 断言 Preview 端点权限码，契约门禁覆盖。

### 2.3 校验链路（前端本地 vs 后端）

| 校验项 | 前端 | 后端（`ValidatePreviewRequestAsync` L307-335 + 检索器） | 一致性 |
| --- | --- | --- | --- |
| 同查库数 1–20 | `handleChange` 超 20 警告并**截断**（L75-82） | 超出直接抛「请选择 1-20 个知识库」 | **口径不一致（BUG-02）**；且 20 为双端各自硬编码，`/limits` 未下发该上限，存在漂移风险 |
| 问题非空 / ≤2000 字 | TextArea maxlength=2000 + trim 判空 | `IsNullOrWhiteSpace` + `Length>2000` 拒绝 | 一致 |
| TopK 1–50 | InputNumber min=1 max=50 | `<1 or >50` 拒绝（BO 为 int，小数反序列化失败） | 一致 |
| 阈值 0–1 | InputNumber min=0 max=1 step=0.05 | 检索器 `double.IsFinite` 且 `0..1` | 一致 |
| 重排模型标识 | 下拉限定已登记模型 | `MaxModelKeyLength=100` | 一致（前端为强约束） |
| 停用库 | 选项 disabled + 提交前 `assertTargetsEnabled` 拦截 | 检索器对不存在/停用库抛「知识库不可用」 | 双保险，一致 |
| 逐库读权限 | 选择器只列出 ReadBit 可见库 | 每个 id `EnsureAsync(ReadBit)` | 一致 |
| 元数据过滤 | 提交前 6 类结构化校验（纯函数+单测） | `AiMetadataFilterValidator.ValidateOrThrow` 二次校验 | 一致（前后端双检，防绕过） |

### 2.4 数据流与关键时序

- **换库/增删库**：workbench watch `targets` 的 id 序列，清空上一轮结果、筛选草稿与错误（`recall-workbench.vue:257-271`），防止把别的库的结果当本轮命中——正确。
- **导出**：单库/多库分支选取端点，payload 与 `runPreview` 同构；后端两次导出均重新执行检索并以同一 `AiKnowledgePreviewExporter` 出行径——口径一致（FR-3.9 验收通过）。
- **排序**：前端不重新解释后端顺序，只做分数降序重排，平铺与分组共用 `orderedItems`——"同一份结果不允许两种顺序"的约束落地正确。
- **失败残留**：`runPreview` catch 不清空 `previewItems/previewElapsed`（`recall-workbench.vue:341-349`），失败后页面仍展示上一轮成功结果与耗时——与"换库必清空"的防串库原则不对称（IM-06）。

---

## 三、需求符合性核对

| 需求条款 | 结论 | 证据 |
| --- | --- | --- |
| FR-3.8 只读调试端点，不调大模型、不写会话、不产生引用 | ✅ | `PreviewAsync` 纯检索（`AiKnowledgeRetriever.cs:48-80`），无会话/引用写入 |
| FR-3.8 1–20 库同查、按分数降序合并、可切分组、每行显示库名 | ✅ | 平铺卡片多库显示 `knowledgeName`（L719-723）；分组按库名聚合 |
| FR-3.8 元数据过滤仅单库、多库隐藏（D4） | ✅ | `v-if="isSingle"` + 多库 Tooltip 说明原因（L469-562） |
| FR-3.8 导出单库/多库两端口径一致 | ✅ | Controller L73-106 共用校验与 Exporter |
| FR-3.9 调试上限（问题≤2000、TopK 1–50、库 1–20） | ⚠️ 后端全部满足；前端库数上限为"截断"而非"拒绝" | 见 BUG-02 |
| FR-3.10 轨迹可观测（通道/阶段/降级注记） | ✅ | trace 区块 + `RetrievalTraceCollector` 全链路采集 |
| FR-3.11 与对话检索共用管线 | ✅ | 预览直接调用 `RetrieveWithTraceAsync`，无第二套实现 |
| FR-14.2 页面职责边界（不复制列表/操作实现） | ✅ | 复用 `recall-workbench.vue`，`check:dup` 守护 |
| §9「召回测试参数越界 → 明确拒绝，不静默截断」 | ❌ **不满足**（库数维度） | 见 BUG-02 |

---

## 四、缺陷与逻辑断层清单

### BUG-01（P0）库列表加载失败被呈现为业务空态"暂无可测试的知识库"

- **现象**：接口异常（500/超时/403/网络中断）后，左栏显示"暂无可测试的知识库"，与"确实没有可测库"无法区分；用户只能整页刷新，无重试入口。所附截图正是这一状态。
- **证据**：`retrieval/index.vue:60-73` catch 仅弹 toast 且 `targets` 保持 `[]`；模板 `retrieval/index.vue:94-114` 中 `Empty(targetsEmpty)` 只判断 `!loading` 与 `targets.length`，没有错误态分支。
- **影响**：排查方向被误导（以为是未建库/未授权，实际是服务异常）；toast 消失后无任何持久提示。属"错误态吞并"的典型逻辑断层。
- **建议**：引入 `loadError` 状态；失败时左栏改为「加载失败，请重试」+ 重试按钮（复用 `loadTargets`），空态文案仅用于真实空数据。
- **修复状态（v1.1）**：✅ 已修复（`b7a801b6`）——新增 `loadFailed` 错误态（卡片化提示 + 「重新加载」），空态仅用于真实空数据；另在左栏标题旁补充成功态可用的手动刷新入口。

### BUG-02（P1）超过 20 库时被静默截断，违背 §9"明确拒绝，不静默截断"验收条款

- **现象**：选中第 21 个库时，弹出一次 warning 后 `selectedIds` 被自动截为前 20 项（`value.slice(0, MaxTargets)`）。被丢弃的是用户**刚刚选中的那一项**，界面不再指明哪一项未生效；且受控组件存在"先写入 21 项、再回写 20 项"的二次更新。
- **证据**：`retrieval/index.vue:75-82`；对照后端 `AiKnowledgeController.cs:309-313` 对 21 库是**直接拒绝**（抛业务异常），前后端策略相反；前端 `MaxTargets=20`（L23）与后端常量双处硬编码，`/limits` 未下发该上限，漂移后前端提示与后端行为将不一致。
- **影响**：与需求验收条款正面冲突；用户在接近上限时反复"选了又没了"，且不理解原因。
- **建议**：超限时**不修改** `selectedIds`（明确拒绝本次选择），toast 文案给出"请取消部分库后再添加"；同时由 `/limits` 增开 `maxPreviewTargets` 字段统一口径（后端 `AiKnowledgePreviewDefaults` 单一来源）。
- **修复状态（v1.1）**：✅ 已修复（`b7a801b6`）——超限时控件回滚到最近一次合法选择快照（`lastValidIds`）而非截断，toast 提示如何处理；后端新增 `AiKnowledgePreviewDefaults.MaxPreviewTargets` 为唯一来源，`/limits` 下发 `maxPreviewTargets`，校验与前端兜底共用该常量；契约基线与权限基线同步更新并审查 diff。

### BUG-03（P1）Embedding 模型不可用的库不禁选、提交不拦截，且文案与"库停用"混淆

- **现象**：`embeddingModelUnavailable=true` 的库在下拉中只是 label 追加一段文字，选项**仍可选中**；点击「测试召回」时 `assertTargetsEnabled` 只检查 `enabled===false`，放行；直到后端向量化阶段才抛「知识库 Embedding 模型不可用」（`AiKnowledgeRetriever.cs:205-207`），以 500 + toast 形式暴露。更糟的是追加文案复用 `modelDisabled`（"已停用"），与库停用文案「知识库已停用：{名称}」字面雷同，用户无法区分是"库停了"还是"模型挂了"。
- **证据**：`retrieval/index.vue:45-58`（disabled 仅取 `!target.enabled`）；`recall-workbench.vue:296-306`；语言包 `knowledge.json:196`（modelDisabled="已停用"）vs `:344`（previewTargetDisabled）；后端字段 `AiKnowledgePreviewTargetVo.EmbeddingModelUnavailable` 专为该场景下发。
- **影响**：后端已把"不可测原因"传到前端，前端却"知道但不拦"，让用户做一次必然失败的召回；文案歧义进一步放大误解。属前后端信息链路的断层（信息已传递、防线未建立）。
- **建议**：选项置灰禁用（与停用库一致），或在提交前拦截并给出专属文案「向量模型不可用：{名称}」；文案与库停用明确区分。
- **修复状态（v1.1）**：✅ 已修复（`b7a801b6`）——选择器对模型不可用的库禁选并在 label 标注；提交前拦截扩展为停用/模型不可用双检查，文案相互独立。

### BUG-04（P1）无原文查看权限时点击结果卡片完全无反馈

- **现象**：仅有 `ai:knowledge:query`、无 `ai:knowledge:read` 的用户，点击结果卡片后既不打开抽屉也无任何提示，但卡片仍带 `cursor-pointer` 与 hover 高亮，表现为"点了没反应像卡死"。
- **证据**：`recall-workbench.vue:422-433` `handlePick` 在 `!canRead` 时静默 `return`；卡片样式 L684/L713；后端分段端点确需 read 权限（`AiKnowledgeController.cs:273-274`），"不打开"本身是对的，缺的是解释。
- **建议**：点击时 toast「无原文查看权限，仅展示片段」，或在无 read 权限时去掉指针样式并加 Tooltip 说明。
- **修复状态（v1.1）**：✅ 已修复（`b7a801b6`）——点击 toast 明确告知；无 read 权限时卡片去除手型光标与悬停反馈，避免"点了没反应"的误解。

### IM-01（P2）TopK 语义未说明，且"全局截断"与"跨库对比召回质量"存在张力

- **事实**：后端 TopK 是**融合后合并总条数**（`AiKnowledgeRetriever.cs:419-421` `candidates.Take(topK)`），不是每库 K 条；UI 仅标「TopK」，无任何说明（`recall-workbench.vue:446-456`）。
- **影响**：跨库对比场景下用户自然理解为"每库取 K 条来比"；当某库分值整体偏高时，TopK=5 可能被单库占满、其他库 0 展示，与 FR-3.8「按库对比召回质量」的诉求相悖，且用户不会意识到是截断所致。
- **建议**：UI 注明「多库模式下为合并后总条数」；产品侧评估跨库模式支持"每库 K 条"（后端加 `perLibraryTopK`，或分组视图展示各库前 K 并单列全局前 K）。
- **修复状态（v1.1）**：◑ 部分落地——UI 已在多库模式下对「召回条数」加虚线下划线 + Tooltip 说明「融合后的总条数，不是每库分别取 K 条」（单库不显示，避免噪音）；「每库 K 条」属产品决策与检索层改造（`perLibraryTopK`），保留待评估。

### IM-02（P2）就绪数为 0 的启用库可选可查，空结果无法归因

- **事实**：`readyCount` 已下发并展示为「{n} 就绪」（语义为就绪文档数），但 `readyCount=0` 不禁用、不警示；用户召回得到 0 命中时无法区分"库还没索引好"与"确实没有匹配内容"。
- **证据**：`retrieval/index.vue:45-58`；`AiKnowledgeOpsQueryHandlers.cs:153-161`（ReadyDocumentCount）。
- **建议**：选项对 `readyCount=0` 追加「暂无就绪文档」标注；结果空态结合所选库的就绪数给出引导文案。
- **修复状态（v1.1）**：✅ 已修复——选项 label 对就绪数为 0 的库追加「暂无就绪文档」（不禁选、仍可测）；空结果且所选库中存在未就绪库时，空态文案切换为归因引导（建议先完成索引）。

### IM-03（P3）单库 → 多库切换时重排模型选择被静默重置

- **事实**：watch 中 `!rerankTouched` 时多库模式直接把 `previewRerankKey` 置 null（`recall-workbench.vue:265-269`）。用户在单库选好的重排模型，加选第二个库后无声丢失。
- **建议**：首次切入多库时保留原选择，或在 UI 上提示"多库模式不预填重排模型"。
- **修复状态（v1.1）**：✅ 已修复——换库 watch 中单库仍跟随库级配置，多库不再置空：从单库切来时保留已带入的库级默认值（及用户已选值），不再静默丢失。

### IM-04（P3）导出路径未显式门控单库，与预览路径口径不对称

- **事实**：`runPreview` 仅在 `isSingle` 时携带 `metadataFilter`（L324-326），而 `handleExportPreview` 的 payload 无条件携带 `built.filter`（L370-378）；当前依赖"换库 watch 恰好清空草稿"才不出错，属健壮性缺口（未来若放开跨库过滤或调整时序即成为真 bug）。
- **建议**：导出同步加 `isSingle` 门控，保持与预览路径完全同构。
- **修复状态（v1.1）**：✅ 已修复——导出载荷改为与 `runPreview` 相同的三元表达式，元数据过滤仅单库携带。

### IM-05（P2）`limits` 权限口径使"后端下发默认值"对目标角色常态失效

- **事实**：`/limits` 要求 `ai:knowledge:list`（`AiKnowledgeController.cs:44-46`），而召回测试页菜单权限是 `ai:knowledge:query`；只有 query 权限的角色（FR-3.8 的目标用户"智能体配置者"）调用 `/limits` 必然 403，前端静默兜底为硬编码 5 / 0.2（`recall-workbench.vue:196-204`）。于是"默认值后端单一来源、避免前端硬编码漂移"的设计意图对该角色整体落空——后端调整 `DefaultTopK/DefaultThreshold` 后，这批用户看到的默认值无人同步。
- **建议**：`/limits` 权限放宽为 query/list any-of，或为该场景单列公共端点；至少在前端兜底分支加注释警示并纳入文档。
- **修复状态（v1.1）**：✅ 已修复（`b7a801b6`）——`/limits` 权限放宽为 `ai:knowledge:query` / `ai:knowledge:list` any-of；权限契约基线同步更新（仅新增，无回退）。

### IM-06（P3）交互细节集

1. 召回失败后旧结果与旧耗时保留（`recall-workbench.vue:341-349` 不清空），与"换库必清空"的防串库原则不对称；建议失败即清空或对旧结果加"上次结果"标记。
2. 多 tag 溢出：选择器栏宽 `w-72` 且未设 `maxTagCount`，选中多个库时输入框被 tag 撑高（`retrieval/index.vue:90-109`）。
3. 分组视图卡片相比平铺缺少标题/字符位置/页码行（`recall-workbench.vue:672-708` vs `709-763`），跨库定位引用时信息少一层。
4. TopK/阈值被清空时 UI 显示为空，但提交缺省字段会走后端默认值（`AiKnowledgeDtos.cs:117-118` 的 init 默认），显示与提交口径不一致，易产生"我设了默认"的误解。
5. 轨迹开关打开而后端未返回有效通道/阶段时，仍渲染空的轨迹区块（`recall-workbench.vue:600-633` 以 `previewTrace` 是否存在为唯一条件）。
6. 页面无手动刷新库列表入口（`onMounted` 只拉一次）；查询条件离开页面即丢失（无 keep-alive/状态持久化）。
7. 文档瑕疵：`showExport` prop 注释称"未就绪或空结果时隐藏"，实现只按空结果隐藏（`recall-workbench.vue:65-66` 注释 vs `652`），建议对齐注释与实现。

**修复状态（v1.1）**：

1. ✅ 已修复——召回失败即清空上一轮结果/耗时/轨迹，与"换库必清空"对称。
2. ✅ 已修复（`b7a801b6`）——选择器 `max-tag-count="responsive"`，多 tag 自适应折叠。
3. ✅ 已修复（`b7a801b6`）——分组卡片补齐标题/字符位置/页码尾部信息行，与平铺一致。
4. ✅ 已修复——TopK/阈值输入框以后端下发默认值占位，消除"显示为空、提交却按默认执行"的口径差。
5. ✅ 已修复（`b7a801b6`）——轨迹区块仅在确有通道/阶段数据时渲染，不再出现空区块。
6. ◑ 部分落地——左栏新增成功态可用的手动刷新入口；查询条件 keep-alive/状态持久化属功能新增，保留后续评估。
7. ✅ 已修复——prop 注释与实现对齐。

---

## 五、完善优先级建议

| 优先级 | 事项 | 修复成本 | 理由 |
| --- | --- | --- | --- |
| P0 | BUG-01 错误态与空态分离 + 重试 | 低（纯前端状态位） | 直接影响故障排查方向，截图即复现场景 |
| P1 | BUG-02 超限改为"明确拒绝"+ limits 下发上限 | 低～中 | 需求验收条款明文；顺带消除双端硬编码漂移 |
| P1 | BUG-03 模型不可用禁选/拦截 + 文案区分 | 低 | 信息已到手，补防线即可 |
| P1 | BUG-04 无 read 权限点击反馈 | 低 | 消除"静默死路" |
| P2 | IM-01 TopK 语义说明与跨库对比口径 | 中（含产品决策） | 关系跨库调试台的核心价值是否成立 |
| P2 | IM-02 就绪数为 0 的引导 | 低 | 降低空结果误解 |
| P2 | IM-05 limits 权限口径 | 低（改权限属性） | 让"后端单一来源"真正覆盖目标角色 |
| P3 | IM-03 / IM-04 / IM-06 / IM-07 | 低 | 体验与健壮性收尾 |

---

## 六、验证结论与遗留风险

**已执行并通过的验证**（v1.1 修复后复跑）：

1. 前端单测：`retrieval.test.ts` 9 例 + `recall-workbench.test.ts` 14 例，共 **23/23 全绿**。新增用例覆盖：模型不可用禁选标注、超限明确拒绝并回滚、加载失败错误态 + 重新加载、就绪数 0 标注不禁选、成功态刷新入口、召回失败清空旧结果、单→多重排保留、TopK/阈值默认值占位、多库 TopK 语义提示。
2. 前端门禁：`pnpm typecheck` 全工程通过；`eslint admin/src` **0 error**（93 warnings 为既有基线）；`check:i18n-namespaces` 通过；改动文件 prettier 干净。
3. 后端交付门禁：`./tools/gate.ps1` Fast 档全绿——构建 0 warning / 0 error；ArchTests 97、ContractTests 148（OpenAPI 基线审查 diff 仅新增 `maxPreviewTargets`，权限基线仅新增 query）、AiKnowledge 模块 553（3 例缺环境显式跳过）、Demo 27、DocumentLibrary 128、Workflow 989、UnitTests 1815、离线集成 Component 449，全部通过。
4. 需求逐条核对（§三）与前后端字段/权限/校验逐项映射（§二），主链路无缺口。

**遗留风险与未验证项**：

- 未做真实后端联调与 E2E：BUG-02 的 antd 受控回写、BUG-03 的后端异常在真实 HTTP 层的表现已可由离线单测与契约基线佐证，仍建议在发布前以真机回归抽验。
- IM-01 的「每库 K 条」跨库对比口径属产品决策与检索层改造（`perLibraryTopK`），本轮仅完成 UI 语义说明，待评估立项。
- IM-06-6 的查询条件 keep-alive/状态持久化属功能新增，未纳入本轮。
- 未做无障碍（键盘操作、读屏）与多分辨率走查。
- 本报告不涉及后端检索算法本身的正确性（RRF/加权融合/重排降级），该部分由模块测试与 PRD-20/23 覆盖，本页仅消费其结果。

**总结论**：v1.0 发现的 1 个 P0 与 3 个 P1 缺陷已全部修复（`b7a801b6`），IM-01~IM-06 改进项除明确保留的产品决策与功能新增外均已落地；主链路完整、需求覆盖面高，前后端口径已收敛到单一来源，可支撑日常调试与跨库对比。
