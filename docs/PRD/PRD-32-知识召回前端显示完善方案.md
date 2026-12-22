# PRD-32 · 知识召回前端显示完善方案

> 版本：v1.1　状态：评审已并入，进入分阶段实施　日期：2026-12-22
> 角色：产品经理 + 系统架构师（评审：PM / 架构师 / 高级程序员 / QA 四视角）
> 关联需求基线：`docs/需求说明-05-AI.md`（FR-1.2 帧协议、FR-1.7 输出呈现、FR-1.13 Markdown 渲染协议）、`docs/需求说明-06-AI知识库.md`（FR-2.14 引用定位、FR-2.19 分段定位、FR-3.8 召回测试、FR-4 引用、FR-5.9 库内问答作用域、FR-5.10 原文下载）
> 借鉴参考：Ragflow 前端知识召回显示（`markdown-content` 内联角标 + `pdf-drawer` 原文定位、`reference-*` 列表、`document-preview` 多格式预览）
> 落地形态：三端（admin 管理端 / home 业务工作台 / app 移动端）一步到位重构，不兼容历史数据、不留过渡分支、不新增后端能力。

---

## 0. 多维评审结论（已并入本方案）

> 评审方式：对照代码逐条核查（后端 `AiCitationBinder` / `AiTurnSinks` / `AiKnowledgeAugmenter`，前端 `@mud/markdown` / `@mud/core/ai` / `@mud/ai` / admin / home / app）。
> 总结论：问题真实、方案总体成立，可作为当前能力下的最优解；下列 8 项修正已并入正文，实施以修正后口径为准。

| 编号 | 视角 | 结论 | 处理 |
| --- | --- | --- | --- |
| R1 | PM | 「后端完备、前端断在最后一公里」属实：`AiCitationBinder` 已重写 `[k]`，`done` / `citations` 帧携带完整字段；三端正文确实按纯文本渲染 | 保留 |
| R2 | PM | 时序缺口：`answer_final`（正文重写）先于 `citations` 补帧到达，流式期 `citations` 为空；若不定义重渲染契约，终帧后 `[k]` 会短暂停留为纯文本 | 新增 FR-1.7 |
| R3 | PM / 安全 | 模型可能绕过 `[ID:n]` 直接书写 `[k]`；后端只重写 `[ID:n]`，裸 `[k]` 会被前端渲染成指向 `citations[k-1]` 的伪引用。在不改变后端输出协议的前提下无法完全区分 | 修订 FR-9.3 措辞，列入风险与后续项 |
| R4 | PM | 历史轮次（turns 接口）同样返回 `citations`，角标需覆盖历史消息 | 明确列入验收 1 |
| R5 | 架构 | 平台能力是三层链：`AiDialogPlatform`(types.ts) → `createAiViewContext`(view-context.ts) → `AiViewContext`(provider.ts)；只扩展 provider 会断链 | 补全 §7.3 与关键文件清单 |
| R6 | 架构 / 程序员 | `buildHighlightSegments` 已有两个不同语义实现（片段命中区间版 / 全文绝对区间版），同名下沉会冲突；且 admin `source-view.ts` 与 `@mud/ai/highlight-segments.ts` 互为重复 | 拆为 `buildHighlightSegments`（区间数组）与 `buildTextRangeSegments`（绝对区间），admin 复用 core |
| R7 | 架构 | `@mud/documents/preview` 已有 pdf/docx/xlsx/pptx/text 渲染；引用查看器与其域不同（需页码/坐标定位、blob 由平台注入），强行复用会把定位概念泄入文档中心 | 不复用渲染器，但下沉纯函数 + 单一查看器实现，admin 旧查看器降为适配器以消除重复 |
| R8 | QA | 前端门禁不含覆盖率阈值，「覆盖率达标」不可度量；且缺时序、伪造标记、Esc、失败重试等用例 | 改为「关键分支单测 + 三端手测矩阵」，补充附录 A 用例 |

### 0.1 评审后的后端处理边界

仍**不新增接口、不新增字段**。仅新增一条最小口径校验（见 §7.6）：确认历史 turns 的 `citations` 与当轮同构。R3 的裸 `[k]` 问题不在本期改动后端，作为残留风险跟踪（§11）。

---

## 1. 背景与问题

### 1.1 引用数据链路「后端已完备，前端断在最后一公里」

经代码核查，知识召回后的引用信息在后端已全链路打通：

| 环节 | 现状（已实现） | 证据 |
| --- | --- | --- |
| 提示词要求模型标注来源 | 注入片段编号 `[ID:n]`，要求模型用 `[ID:n]` 标注 | `backend/framework/MudAdmin.Ai/Chat/Turns/AiKnowledgeAugmenter.cs:46` |
| 引用绑定与校验 | `AiCitationBinder` 抽取 `[ID:n]` → 回库校验分段/文档/库状态与用户可见性 → 重写为**正式引用标记 `[k]`**（k 为首次出现顺序、1 基），越界/不可见直接删除 | `backend/modules/AIKnowledge/Core/Application/Retrieval/AiCitationBinder.cs:52-75` |
| 终帧重写正文 | `answer_final` 帧下发重写后的完整正文 | `backend/framework/MudAdmin.Ai/Chat/Turns/AiTurnSinks.cs:112` |
| 终帧引用集合 | `done` 帧携带 `citations`（真实被引用、可核查集合，顺序与 `[k]` 一一对应） | `frontend/packages/core/src/ai/chat.ts:253-261`、`:311-320` |
| 引用字段丰富度 | `AiChatCitation` 已含 `documentCode / score / page / top / left / startPosition / endPosition / heading / highlightRanges` | `frontend/packages/contracts/src/ai/index.ts:33-65` |

也就是说：**最终 `assistant.content` 正文里的 `[k]` 是可直接映射到 `citations[k-1]` 的正式引用标记；每个引用的页码、页内坐标、字符区间、命中高亮区间都已随 `done` 帧下发。**

### 1.2 前端「断点」

1. **正文里的 `[k]` 被当纯文本渲染**：`@mud/markdown` 的渲染器（`frontend/packages/markdown/src/core/renderer.ts`）只做 markdown-it 基础渲染与安全策略，**不识别 `[k]` 引用标记**；装饰器（`core/decorator.ts`）只处理表格、代码块、Mermaid。结果：用户在回答正文里看到的是**不可点击的裸 `[1]`、`[2]` 文本**，与来源无关联。
2. **引用只靠底部卡片列表**：`frontend/packages/ai/src/views/components/chat-citations.vue` 在气泡下方列出引用卡片，点击打开 `chat-citation-modal.vue` 弹窗。正文和引用列表是两套孤立展示，缺少「正文角标 → 对应来源」的锚定关系。
3. **原文定位能力被埋在 admin 私有目录**：`admin/src/views/ai-knowledge/components/source-viewer-modal.vue` + `pdf-page-viewer.vue` + `pdf-marker.ts` 已实现「文本区间高亮 / PDF 跳页 + 页内坐标画框」，但仅供 admin「召回工作台」使用，**对话引用详情没有复用它**，只能「跳知识库 / 下载原文」，形不成「答案 → 原文命中页」闭环。
4. **三端体验不一致**：admin 与 home 共用 `@mud/ai`（弹窗详情，含得分/高亮/页码）；app 独立实现（`AiChatCitationSheet.vue`），详情只有纯文本片段与文件名，**无高亮、无相关度、无位置**，且正文 `[k]` 同样不可点击。

### 1.3 产品问题（对用户的影响）

- 用户读到「据[1]所述」时无法确认 `[1]` 指向哪份文件的哪一段，回答的可信度无法自证；
- 想核对原文需先跳到知识库页、再手动找文档、再肉眼翻段，路径长、易放弃；
- 移动端用户几乎无法完成「看引用 → 核对原文」的动作。

---

## 2. 目标与非目标

### 2.1 目标

1. **正文可锚定**：回答正文里的 `[k]` 渲染为可交互引用角标，编号与底部引用列表一致，点击/悬浮直达对应引用。
2. **来源可即时预览**：桌面端悬浮角标即时预览片段与来源（HoverCard），不打断阅读。
3. **原文可定位**：引用详情内可直接打开原文查看器，文本类按字符区间高亮、PDF 跳页并在页内画命中框（复用 admin 已有能力，下沉为跨端共享）。
4. **三端一致**：三端在「角标 → 列表 → 详情 → 原文」的信息模型与交互语义一致，外壳形态按端适配。
5. **口径唯一**：正文 `[k]` 与 `citations[k-1]` 的映射、编号、高亮区间全部沿用后端既有口径，前端不二次编号、不二次分词。

### 2.2 非目标（明确排除，避免范围蔓延）

- 引用图片轮播 / 图内命中图（当前 `AiChatCitation` 无图片字段；列入后续独立 PRD）。
- 多格式预览全覆盖（PPT/HTML/EPUB/音视频/EML）。本期原文查看器先覆盖 `pdf / docx / xlsx / txt / md / csv`，其余走「下载/系统打开」。
- 思维导图、TTS 朗读、引用溯源知识图谱、点赞反馈等 Ragflow 外围能力。
- 后端检索/绑定/重写逻辑改造（已满足，本方案不动后端）。

---

## 3. 名词与术语

| 术语 | 含义 |
| --- | --- |
| 引用标记 `[k]` | 后端 `AiCitationBinder` 重写后写入正文的正式标记，`k` 为 1 基输出编号，按首次出现顺序，越界标记已被删除 |
| 引用实体 `AiChatCitation` | `done` 帧 `citations` 数组元素；`citations[k-1]` 即正文 `[k]` 对应来源 |
| 内联角标 | 正文里将 `[k]` 渲染成的可点击小胶囊 |
| 悬浮卡 | 桌面端鼠标悬浮角标时弹出的片段/来源预览浮层 |
| 引用详情 | 完整的来源信息面板（知识库/文档/片段/相关度/位置/高亮片段/原文入口） |
| 原文定位查看器 | 打开原文并定位到命中位置的查看器（文本区间高亮 / PDF 页内画框） |
| 越界标记 | `k` 不在 `[1, citations.length]` 范围的 `[k]` 文本，需保留原文、不渲染为角标 |

---

## 4. 用户角色与场景

- **业务人员（home / app）**：读回答 → 见 `[2]` 角标 → 悬浮看片段 / 点击看详情 → 打开原文核对 → 完成判断。
- **管理员（admin）**：同一套引用体验；在召回工作台之外，对话里也能直接定位原文佐证回答。
- **移动端用户（app）**：点角标 → 底部抽屉看详情（高亮片段/相关度/位置）→ 有读原文权限时打开原文或跳知识库定位。

---

## 5. 功能需求

> 说明：本节只定义「前端显示与交互」的验收口径；检索、绑定、重写、权限裁决等后端能力以需求说明 06 FR-3/FR-4/FR-5 为准，本方案不重复定义、不改变其口径。

### FR-1 正文内联引用角标

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-1.1 | 系统应在助手回答正文中，将合法的 `[k]`（`1 ≤ k ≤ citations.length`）渲染为可交互引用角标，展示为编号 `k` | 角标与底部列表编号一致；点击/键盘可达 |
| FR-1.2 | 系统应仅在「纯文本内容」中识别 `[k]`；代码块、行内代码、链接文本内的方括号数字不得被识别为引用 | `<code>/<pre>/<a>` 内文本保持原样 |
| FR-1.3 | 系统应对越界标记（`k` 超范围）保留原始文本 `[k]`，不渲染为角标、不吞字 | 越界不吞、不误判 |
| FR-1.4 | 系统应在流式输出期间不渲染未闭合的标记（如 `[2`），在 `answer_final` 终帧整体替换正文后完成最终渲染 | 流式无残影；终帧后角标齐全 |
| FR-1.5 | 系统应在正文中同一引用多次出现时各自渲染角标（编号不变），角标总数不受去重影响 | `[1]…[1]` 两个角标同指 `citations[0]` |
| FR-1.6 | 系统应在无 `citations`（空集或未命中）时，不将任何 `[k]` 渲染为角标，保持纯文本 | 空引用零角标 |
| FR-1.7 | 系统应在 `citations` 到达（含 `citations` 补帧）后重新装饰正文角标：`answer_final` 重写先于 `citations` 到达时允许短暂无角标，最终态必须齐全 | 时序闭环 |

### FR-2 引用悬浮卡（桌面端增强）

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-2.1 | 系统应在桌面端（hover 能力可用）鼠标悬浮/键盘聚焦角标时，弹出悬浮卡展示：命中片段（带高亮）、知识库名、文档编码/文件名、片段号与相关度 | 内容字段与详情一致（可精简布局） |
| FR-2.2 | 系统应在悬浮卡内提供「查看详情」入口；悬浮卡本身不承载下载等重动作 | hover 不误触；点击角标进入详情/原文 |
| FR-2.3 | 系统应在触屏端（无 hover）不弹悬浮卡，点击角标直接进入引用详情 | 移动端无悬停态 |

### FR-3 底部引用列表

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-3.1 | 系统应在助手气泡下方以「引用来源 · N」分区展示引用列表，第 `k` 项对应正文 `[k]` | 编号对齐 |
| FR-3.2 | 系统应展示每项：知识库、文档编码（缺失不占位）、文件名、片段号、原始相关度、命中高亮片段 | 与 FR-4 同源字段 |
| FR-3.3 | 系统应在点击列表项时打开引用详情；角标与列表项进入同一详情视图 | 交互一致 |
| FR-3.4 | 系统应在无引用时不渲染列表分区（不显示空前缀） | 空态隐藏 |

### FR-4 引用详情

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-4.1 | 系统应展示统一信息模型：知识库、文档编码、文件名、片段号、原始相关度、页码（1 基）、字符区间 `[start,end)`、heading 路径、命中高亮片段 | 缺字段只隐藏该项 |
| FR-4.2 | 系统应提供「查看原文」入口：具备原文读取权限且原文可定位时可用 | 无权限时置灰/隐藏并说明 |
| FR-4.3 | 系统应提供「查看知识库」入口（平台具备路由时），跳转到对应知识库/文档 | 无路由能力时隐藏 |
| FR-4.4 | 系统应提供「下载原文」入口（具备权限时） | 复用 FR-5 下载能力 |
| FR-4.5 | 系统应在无原文读取权限时以脱敏片段展示，并提示「仅可查看已脱敏引用片段」 | 不误导为网络错误 |
| FR-4.6 | 系统应保证详情内容在三端一致，外壳按端适配（PC 弹窗 / 移动底部抽屉） | 字段集合一致 |

### FR-5 原文定位查看器

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-5.1 | 系统应在打开原文时按扩展名分流：文本类（txt/md/csv）按 `[startPosition,endPosition)` 区间高亮；PDF 跳到 `page` 页并在页内按 `top/left` 画命中框；docx/xlsx 用 Office 预览；其余提示下载查看 | 分流正确 |
| FR-5.2 | 系统应在缺失定位信息时降级为「只展示原文、不定位」，不报错 | 旧数据/无坐标不崩 |
| FR-5.3 | 系统应在 PDF 页内框坐标缺失或非目标页时不画框 | 只在目标页命中时画框 |
| FR-5.4 | 系统应在移动端对重格式（docx/xlsx）降级为「下载/系统打开」，PDF 支持单页渲染+翻页+画框或跳系统预览 | 移动端可用 |

### FR-6 三端一致性

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-6.1 | 三端应共用同一引用数据契约 `AiChatCitation` 与同一 `[k]↔citations[k-1]` 编号口径 | 契约唯一 |
| FR-6.2 | 三端应共用同一 Markdown 渲染底座 `@mud/markdown` 产出角标占位与点击回调 | 渲染一致 |
| FR-6.3 | 三端应共用同一高亮分段算法与位置格式化实现（纯函数下沉共享） | 高亮一致 |
| FR-6.4 | app 端不得引入 `@mud/ui`、`@mud/shell`、antdv-next 依赖；复用 `@mud/markdown`、`@mud/core/ai` 纯能力 | `pnpm check:boundaries` 绿 |

### FR-7 平台注入与权限

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-7.1 | 共享视图只接收平台能力、不读取端单例：原文读取权限、下载动作、知识库路由由各端 `platform` 注入 | 共享包零隐式依赖 |
| FR-7.2 | 系统应把「下载原文」判定收敛为：功能权限码 + 能力位；服务端仍独立复核 | 前端仅显隐，不越权 |
| FR-7.3 | 系统应按 `ai:knowledge:read` 决定原文查看/下载入口显隐；仅有 `ai:knowledge:apply` 时仅展示脱敏片段 | 与需求 06 FR-4.4/5.10 一致 |

### FR-8 状态与异常

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-8.1 | 系统应在 `retrievalPhase = no_hit`（严格模式）时展示「知识库未命中 · 无召回回答」，不渲染引用区 | 复用现有 `chat-message-item` 口径 |
| FR-8.2 | 系统应在 `retrieval_unavailable` 时展示「知识检索服务暂不可用」，不渲染引用区 | 与 FR-8.1 区分 |
| FR-8.3 | 系统应在原文加载失败时显示可读错误并允许重试，不吞错 | 失败态可见 |
| FR-8.4 | 系统应在引用片段为空/占位块（无正文）时不生成可点击来源（后端已过滤，前端兜底不渲染空来源） | 防止伪装来源 |

### FR-9 可访问性与安全

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-9.1 | 角标应以可聚焦元素（`<button>`）呈现，具备 `aria-label`（含编号与文件名），支持 Tab 聚焦与 Enter 触发 | 键盘可达 |
| FR-9.2 | 悬浮卡与详情对键盘可关闭（Esc），不困住焦点 | 焦点管理 |
| FR-9.3 | 角标渲染只基于受控整数 `k`，不得拼接任意 HTML；渲染管线维持 `html:false` 与协议白名单。模型绕过 `[ID:n]` 直接书写的裸 `[k]` 属已知残留风险（§11），不在本期后端改造范围内 | XSS 安全 |
| FR-9.4 | 原文片段展示沿用后端脱敏结果（无权限时），不得在前端绕过脱敏 | 安全 |

### FR-10 质量与验收埋点

| 编号 | 需求（EARS） | 验收要点 |
| --- | --- | --- |
| FR-10.1 | 系统应对「角标点击 / 悬浮预览 / 原文打开」提供前端可观测事件（或至少单测覆盖），用于评估引用使用率 | 事件可采集或测试覆盖 |
| FR-10.2 | 系统应补充 `@mud/markdown` 角标渲染、`@mud/core/ai` 编号/高亮纯函数、`@mud/ai` 引用组件的单元测试 | 覆盖率达标 |
| FR-10.3 | 系统应在交付前通过 `pnpm lint && pnpm typecheck && pnpm test:unit`、`pnpm check:boundaries`、`pnpm check:dup` | 门禁全绿 |

---

## 6. 系统架构设计

### 6.1 分层职责（关键：解决「app 不能用 @mud/ai」的边界）

```
┌─────────────────────────────────────────────────────────────────────────┐
│ 三端外壳层（各自实现，按端适配）                                          │
│  admin / home：AiDialog(@mud/ai, Vue+antdv-next)                          │
│  app：AiChatView(Vant，独立实现)                                          │
├─────────────────────────────────────────────────────────────────────────┤
│ @mud/markdown（纯渲染，无 UI 框架依赖，三端共用）                         │
│  · renderer.ts：markdown-it 渲染（html:false + 协议白名单，保持不动）     │
│  · decorator.ts：DOM 后处理，新增 decorateCitations（[k] → 角标 button）  │
│  · MarkdownContent.vue：新增 citations / citationClick 透传              │
├─────────────────────────────────────────────────────────────────────────┤
│ @mud/core/ai（纯数据/纯函数，无 UI 框架依赖，三端共用）                    │
│  · citation-index.ts（新）：resolveCitation(citations, k) / isCitationIndex │
│  · highlight-segments.ts（下沉）：buildHighlightSegments（后端区间→分段）  │
│  · citation-location.ts（新）：位置/页码/区间格式化                        │
├─────────────────────────────────────────────────────────────────────────┤
│ @mud/ai（PC 共享，Vue + antdv-next；app 不使用）                          │
│  · chat-markdown.vue / chat-message-item.vue：接入角标点击与悬浮          │
│  · chat-citations.vue（列表）、chat-citation-modal.vue（详情）            │
│  · citation-source-viewer.vue（新，原文定位查看器，含 pdf-page-viewer）    │
│  · provider.ts：AiViewContext 扩展原文查看/下载/路由能力                  │
├─────────────────────────────────────────────────────────────────────────┤
│ 后端（本方案不改动）：[ID:n] 注入 → AiCitationBinder 重写 [k] →           │
│  answer_final 帧正文 + done 帧 citations（含 page/top/left/区间/高亮）    │
└─────────────────────────────────────────────────────────────────────────┘
```

**关键决策**：

1. **角标识别放在 `@mud/markdown` 的 decorator DOM 层，而非 renderer**：
   - 只有 decorator 能天然区分「纯文本 vs `<code>/<pre>/<a>`」（通过遍历 Text 节点并检查祖先），renderer 在 markdown-it token 层做会复杂且易破坏 XSS 策略；
   - 与现有表格包裹、代码复制、Mermaid 调度同属「渲染后 DOM 后处理」，模式一致、可幂等、流式安全；
   - renderer 与 `html:false` 安全模型**完全不动**。
2. **纯函数下沉 `@mud/core/ai`**：`buildHighlightSegments` 与「编号→引用解析」「位置格式化」是纯逻辑，app 必须复用却又不能引 `@mud/ai`；下沉后 app 与 PC 高亮口径天然一致（需求 06 FR-2.14 的 `highlightRanges` 口径唯一）。
3. **原文查看器分端实现**：PC 用 `@mud/ai` 共享查看器（VbenModal + pdfjs-dist + @vue-office）；app 用轻量实现（系统预览 / 下载），因为 app 禁引 `@mud/ui`、且 `@vue-office` 体积/兼容不适合移动端。
4. **平台能力三层同步扩展**：新增原文读取能力必须同时改 `AiDialogPlatform`（types.ts）、`createAiViewContext`（view-context.ts）、`AiViewContext`（provider.ts），否则端侧注入传不到组件。
5. **高亮纯函数一分为二**：`buildHighlightSegments(text, ranges)`（片段命中区间，用于卡片/详情/悬浮）与 `buildTextRangeSegments(text, start, end)`（全文绝对区间，用于原文文本类定位）语义不同，必须两个命名清晰的函数；admin `source-view.ts` 改为复用 `@mud/core/ai`，消除重复实现。
6. **查看器域隔离**：`@mud/documents/preview` 服务文档中心（自带 DocumentApi、分享/回收站语义），引用查看器服务对话引用（平台注入 blob、需要页码/坐标定位）。两者不复用渲染器，但共享纯函数；admin 旧 `source-viewer-modal.vue` 降为薄适配器后删除重复实现，避免 `check:dup` 红。
7. **角标需要可读标签**：decorator 增加 `citationLabel?(k)`，由上层从 `citations[k-1].fileName` 生成 `aria-label`，满足 FR-9.1。

### 6.2 引用数据流

```mermaid
flowchart LR
  A[模型输出 [ID:n]] --> B[AiCitationBinder 校验可见性]
  B --> C[重写为 [k], 删除越界]
  C --> D[answer_final 帧: 完整正文]
  C --> E[done 帧: citations 数组]
  D --> F[core/ai chat.ts: assistant.content 整体替换]
  E --> G[core/ai chat.ts: assistant.citations 去重]
  F --> H[@mud/markdown 渲染正文]
  G --> I[角标点击 k -> resolveCitation citations k-1]
  H --> J[decorator: [k] -> 角标 button data-cite-index=k]
  J --> I
  I --> K[悬浮卡 / 引用详情]
  K --> L[原文定位查看器: 区间高亮 / PDF 页内画框]
```

### 6.3 编号口径（唯一事实源，务必遵守）

- `[k]` 为 1 基；`k=1` 对应 `citations[0]`；`k` 越大编号越大；正文与列表**同一编号**。
- 前端**不得**对 citations 重新排序或重新编号后再映射角标；`assistant.citations` 已是 `kept` 保序集合（`AiCitationBinder.cs:59-74` 保证 `finalIndexByChunkId[chunkId] = index+1`），去重函数 `dedupeAiChatCitations` 只去重不改序（`frontend/packages/core/src/ai/chat-citation.ts`）。
- 若同一 chunkId 在正文多次出现，`[k]` 仍为同一 k（后端按 chunk 首次出现编号）。

---

## 7. 详细技术方案

### 7.1 `@mud/markdown`：角标渲染与点击回调

**7.1.1 decorator 扩展（`core/decorator.ts`）**

新增选项与一个幂等的 DOM 装饰步骤：

```ts
export interface MarkdownDecoratorOptions {
  // ...既有 copyText / highlight / mermaid
  /** 引用角标：最多可用的引用编号（= citations.length）；0/未传表示不渲染角标 */
  citationCount?: number;
  /** 角标被点击（参数为 1 基编号 k） */
  onCitationClick?: (index: number) => void;
  /** 角标可读标签（默认「引用 k」）；用于 aria-label 带出文件名 */
  citationLabel?: (index: number) => string;
}
```

`decorate()` 内在 `decorateTables/decorateCodeBlocks` 之后追加 `decorateCitations(root)`：

- 递归遍历 `root` 下的 Text 节点（`NodeFilter.SHOW_TEXT`）；
- **跳过**祖先命中 `code / pre / a` 的文本节点（保证 FR-1.2）；
- 对每个 Text 节点用 `/(\[\d{1,9}\])/g` 拆分为「文本段 + 标记段」；
- 标记段解析出 `k`：`1 ≤ k ≤ citationCount` 才替换为
  `<button type="button" class="mud-md-cite" data-cite-index="${k}" aria-label="引用 ${k}">${k}</button>`，否则保留原文本（FR-1.3）；
- 幂等：替换后的 button 内文本是 `k`（无方括号），再次 decorate 不会被重复替换；已存在的 `.mud-md-cite` 跳过；
- 点击通过容器事件委托或逐个 `addEventListener` 调用 `onCitationClick(k)`。
- **流式安全**：未闭合 `[2` 不匹配（正则要求 `]`），`answer_final` 终帧整体替换正文后下次 decorate 完成最终替换（FR-1.4）。

> 注意：decorator 是纯 DOM，不持有 citations 数据；它只需 `citationCount` 做越界判断，点击回传给上层。

**7.1.2 `MarkdownContent.vue` 透传**

```ts
props: { content, streaming, mermaid, allowRemoteImages,
         citations?: readonly unknown[],                        // 仅用其 length
         citationLabel?: (index: number) => string }
emits: { 'citationClick': [index: number] }
// createMarkdownDecorator({ ..., citationCount: props.citations?.length ?? 0,
//                           citationLabel: props.citationLabel,
//                           onCitationClick: (k) => emit('citationClick', k) })
// watch 需同时监听 citations.length：answer_final 重写先于 citations 补帧到达，
//  citations 到位后必须再跑一次 decorate，否则终帧角标缺失（FR-1.7）。
```

保持 renderer 不变。`chat-markdown.vue`（PC 封装）同样接入 `citationCount` / `citationLabel` 与点击 emit。

**7.1.3 样式（`vue/markdown.css` / 各封装样式）**

```css
.mud-markdown :deep(.mud-md-cite) {
  display: inline-flex; align-items: center; justify-content: center;
  min-width: 1.25em; margin: 0 2px; padding: 0 4px;
  font-size: .85em; line-height: 1.2; vertical-align: super;
  color: var(--mud-color-primary, #1677ff);
  background: var(--mud-color-primary-weak, #e8f1ff);
  border: none; border-radius: 999px; cursor: pointer;
}
.mud-markdown :deep(.mud-md-cite:hover),
.mud-markdown :deep(.mud-md-cite:focus-visible) { outline: 2px solid var(--mud-color-primary, #1677ff); }
```

### 7.2 `@mud/core/ai`：下沉纯函数

新增/迁移（不得依赖任何 UI 框架与端单例）：

- `citation-index.ts`：
  - `resolveCitation<T extends { chunkId: unknown }>(citations: readonly T[] | null | undefined, k: number): T | null` — `k` 1 基，越界返回 `null`；
  - `isCitationIndex(k: number, count: number): boolean`。
- `highlight-segments.ts`（从 `@mud/ai/components/highlight-segments.ts` 迁入）：
  - `buildHighlightSegments(text, ranges)`（后端命中区间→分段，越界收敛/排序/合并，卡片/详情/悬浮共用）；
  - `buildTextRangeSegments(text, start, end)`（全文绝对区间→分段，原文查看器文本类定位用）；
  - `clampRange(start, end, length)`。
  原 admin `utils/source-view.ts` 的同名区间版实现删除，改为复用本模块，消除重复（评审 R6）。
- `citation-location.ts`：`buildCitationLocationParts(citation)`（页码/区间/heading 拆为可本地化片段，三端共用）+ `formatCitationLocation(citation)`（中文直出，PC 便捷）+ `formatCitationScore(score)`。PC 现有 `chat-citation-modal.vue` 内手写的 `locationText` 收敛到此处。
- `source-view.ts`：`resolvePdfPageNumber(page)`、`isTextLikeFileName(name)`（复用 `@mud/foundation` 的 `TEXT_PREVIEW_EXTENSIONS`，不再各端维护第三份清单）。

### 7.3 `@mud/ai`：共享引用组件改造

- **`chat-message-item.vue`**：`ChatMarkdown` 传入 `:citations="item.citations"`，监听 `@citationClick`；`ChatCitations` 列表项点击与角标点击汇总到同一 `openCitation(citation)`。
- **`chat-citations.vue`**：保留卡片列表；展示字段与详情同源（知识库/编码/文件名/片段号/相关度/高亮片段）。
- **`chat-citation-modal.vue`**：详情面板复用 `HighlightedSnippet`（改用 `@mud/core/ai` 的 `buildHighlightSegments`）；位置信息改用 `formatCitationLocation`；新增「查看原文」按钮 → 打开 `citation-source-viewer.vue`。
- **新增 `citation-hover-card.vue`（悬浮卡，FR-2）**：`chat-markdown.vue` 在容器上做事件委托（`mouseover` / `focusin` / `mouseleave` / `focusout`），命中 `.mud-md-cite` 时按角标位置定位浮层，展示高亮片段、知识库、文件、片段号、相关度与「查看详情」；仅 `@media (hover: hover)` 生效，触屏不弹（FR-2.3）。Esc / 移出关闭（FR-9.2）。
- **新增 `citation-source-viewer.vue`（原文定位查看器）**：由 admin `source-viewer-modal.vue` 泛化而来，去掉对 admin `@/api`、`@/utils` 的耦合，改为 `props: { open, fileName, focus, loadBlob: () => Promise<Blob>, download? }`；内部沿用迁入 `@mud/ai` 的 `pdf-page-viewer.vue` + `pdf-marker.ts`，文本类用 `buildTextRangeSegments` 区间高亮，docx/xlsx 用 `@vue-office`（动态 import）。admin 旧查看器改为薄适配器（只负责取 blob 与下载），删除重复实现。
- **平台能力三层同步扩展**（评审 R5）：
  - `types.ts` `AiDialogPlatform` 新增 `loadCitationBlob?(c): Promise<Blob>`；
  - `view-context.ts` `createAiViewContext` 透传该能力；
  - `provider.ts` `AiViewContext` 新增同签名能力，无权限/不支持时不提供，引用详情据此隐藏原文入口。
  ```ts
  interface AiViewContext {
    canDownloadCitation(): boolean;
    downloadCitation?(c: AiChatCitation): Promise<void>;
    openCitationSource?(c: AiChatCitation): void;
    /** 读取原文二进制供内嵌查看（无权限/不支持时缺省不提供，隐藏原文入口） */
    loadCitationBlob?(c: AiChatCitation): Promise<Blob>;
    confirm(...): Promise<boolean>;
  }
  ```

### 7.4 三端 platform 注入

- **admin `assistant/platform.ts`**：已实现 `downloadCitation`；新增 `loadCitationBlob`（复用 `aiKnowledgeDownload`）。`openCitationSource` 指向知识库工作台定位。
- **home `platform.ts`**：已实现 `downloadCitation`、`openCitationSource`；新增 `loadCitationBlob`（复用 `aiKnowledgeContentPath` + `runtime.http` blob）。无读权限时不注入 `openCitationSource`（保持现状）。
- **app**：不走 `@mud/ai`；`use-ai-chat-ui.ts` 的 `openCitation` / `openCitationSource` / 下载逻辑按 FR-5.4 实现；`AiChatMessageArea.vue` 用 `MarkdownContent` 传 `citations` 并处理 `citationClick`（点击开 `AiChatCitationSheet`）。

### 7.5 app 端对齐

- **`AiChatMessageArea.vue`**：`<MarkdownContent :content :citations :streaming @citationClick="openCitationByIndex" />`；引用列表保留为可点击项（角标主入口）。
- **`AiChatCitationSheet.vue`**：补齐「高亮片段（复用 core 纯函数，`<mark>` 渲染）、片段号、原始相关度、页码/区间/heading」；「查看原文」按权限打开（PDF 单页渲染或系统预览）；「复制片段」保留。
- 复用 `@mud/core/ai` 的 `resolveCitation / buildHighlightSegments / formatCitationLocation`，不引任何 `@mud/ai` / `@mud/ui`。

### 7.6 后端：不改动，仅回归确认

- 本方案**不新增/不修改后端接口与字段**。`answer_final` 帧正文 `[k]` + `done` / `citations` 帧（含 `page/top/left/startPosition/endPosition/heading/highlightRanges/documentCode`）已满足全部显示需求。
- 回归确认三点（契约测试已有覆盖，见 `backend/tests/MudAdmin.Modules.AiKnowledge.Tests/Retrieval/AiCitationBinderTests.cs`）：
  1. `[k]` 编号与 `citations[k-1]` 顺序严格一致（首次出现顺序、去重、越界删除）；
  2. `citations` 是否包含 `highlightRanges`（命中高亮区间）。若某路径未填充，由后端补全（属于既有 `FR-2.14` 承诺）；
  3. 历史 turns 返回的 `citations` 与当轮同构（同样含 `highlightRanges`），保证历史消息角标可用（评审 R4）。
- 已知残留风险：模型绕过 `[ID:n]` 直接书写裸 `[k]` 无法在后端不改变输出协议的前提下区分（评审 R3），列入 §11 跟踪；若后续要根治，需改为结构化标记协议（独立 PRD）。

### 7.7 性能

- 角标装饰在 80ms 节流的 decorate 中执行，遍历 Text 节点为轻量字符串操作；单条消息 >100k 字符已由 renderer 截断（`MAX_MARKDOWN_LENGTH`），角标遍历量级可控。
- 流式期间仅做 DOM 文本替换，不触发额外网络；悬浮卡按需渲染，不做预取。
- 原文查看器 `pdfjs-dist` / `@vue-office` 采用动态 `import`（懒加载），不进入对话首包（沿用 `pdf-page-viewer.vue` 既有动态 import 方式）。

### 7.8 安全

- 角标只接受受控整数编号，不渲染任意 HTML；渲染管线维持 `html:false` + 协议白名单（`renderer.ts`）。
- 越界/无引用不生成角标，避免把内部标记暴露为可点击来源；裸 `[k]` 臆造问题见 §11 残留风险。
- 原文查看与下载以服务端权限裁决为准，前端仅按注入能力显隐入口。

---

## 8. 三端差异与一致性矩阵

| 维度 | 现状 admin | 现状 home | 现状 app | 目标（三端） |
| --- | --- | --- | --- | --- |
| 正文角标 | 无（裸 `[k]`） | 无 | 无 | 有（@mud/markdown 统一） |
| 悬浮卡 | 无 | 无 | 无 | PC 有 / 触屏点击进详情 |
| 底部引用列表 | 卡片（得分+高亮） | 同 admin | 单行文本链接（无高亮/得分） | 统一字段（各端外壳） |
| 引用详情 | 弹窗（含位置） | 同 admin | 抽屉（纯文本） | 统一字段（弹窗/抽屉） |
| 命中高亮 | 有 | 有 | 无 | 三端有（core 纯函数） |
| 相关度/页码/区间 | 有 | 有 | 无 | 三端有 |
| 原文定位查看 | 仅召回工作台（私有） | 无 | 无 | 三端有（PC 共享查看器 / app 轻量） |
| 组件来源 | @mud/ai | @mud/ai | 独立 Vant | 角标+纯函数共用；外壳分端 |

---

## 9. 与 Ragflow 借鉴对照

| Ragflow 能力 | 本项目落点 | 落地方式 |
| --- | --- | --- |
| 正文 `[n]` 内联角标 + HoverCard 预览 | FR-1 + FR-2 | `@mud/markdown` decorator 输出角标 + `@mud/ai` 悬浮卡 |
| 点击角标 → PDF 抽屉跳页高亮（`react-pdf-highlighter`） | FR-5 | 复用后端 `page/top/left` + 既有 `pdf-page-viewer`/`pdf-marker`，下沉 `@mud/ai` 共享 |
| 引用片段命中高亮 | FR-3/FR-4 | 后端 `highlightRanges` + `buildHighlightSegments` |
| 底部参考文档卡片列表 | FR-3 | `chat-citations.vue` 增强 |
| 多格式文档预览 | FR-5（本期 pdf/docx/xlsx/txt/md/csv） | `citation-source-viewer.vue`；其余格式下载 |
| 引用编号/解析分离（`buildCitationDisplayMap`/`resolveCitationChunk`） | 6.3 + `citation-index.ts` | 本方案已由后端输出 `[k]`，前端只做 `k-1` 映射 |
| 引用图片轮播、思维导图、TTS | 非目标 | 后续独立 PRD |

> 本项目相较 Ragflow 的优势（保持不倒退）：`highlightRanges` 由后端统一计算（前端仅渲染，口径唯一）；权限分级（`apply/read`）与脱敏片段；召回工作台的 trace/相似度分解/元数据过滤比 Ragflow 更细。本方案只补「对话侧显示」，不削弱既有召回调试能力。

---

## 10. 实施计划（一步到位，无过渡）

> 因项目未发布，允许破坏性重构：直接替换 `@mud/ai` 引用组件与 `@mud/markdown` 装饰管线，不保留旧 `highlight-segments` 在多处副本、不保留「跳知识库/下载」为唯一原文入口的旧交互。

| 阶段 | 内容 | 交付物 |
| --- | --- | --- |
| P1 渲染底座 | `@mud/markdown` decorator 新增 `decorateCitations`（含 `citationLabel`）+ `MarkdownContent`/`chat-markdown` 透传；单测（越界/代码块跳过/幂等/citations 到位后重装饰） | 角标可渲染、可点击、可读，无副作用 |
| P2 纯函数下沉 | `@mud/core/ai` 新增 `citation-index`/`citation-location`/`source-view`，迁入 `highlight-segments`（拆为区间数组版 + 绝对区间版）；删除 `@mud/ai`、admin 旧实现改为复用 | 三端可复用纯函数，单测；`check:dup` 不红 |
| P3 PC 引用体验 | `@mud/ai`：`chat-markdown` 接角标与悬浮卡、列表/详情接入新纯函数，新增 `citation-source-viewer` 与迁入的 `pdf-page-viewer`/`pdf-marker`；三层平台能力扩展 `loadCitationBlob`；admin/home platform 注入；admin 旧查看器降为薄适配器 | admin/home 角标→悬浮→详情→原文闭环 |
| P4 app 对齐 | app 消息区接角标；`AiChatCitationSheet` 补高亮/得分/位置/原文（系统预览或下载）；core 纯函数复用 | app 体验对齐，无 `@mud/ui`/`@mud/shell`/antdv-next |
| P5 门禁与验收 | `pnpm lint/typecheck/test:unit`、`check:boundaries`、`check:dup`；关键分支单测 + 三端手测矩阵 | 门禁全绿 + 验收通过 |

依赖顺序：P1 → P2 → P3 → P4 → P5（P2 依赖 P1 的角标点击契约；P3/P4 依赖 P2 纯函数）。

---

## 11. 风险与对策

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| `[k]` 误判（正文合法方括号数字被当引用） | 误加角标 | 仅纯文本节点、越界不替换（FR-1.2/1.3）、`1..citations.length` 严格校验；模型绕过 `[ID:n]` 的裸 `[k]` 无法区分，列为残留风险 |
| 流式重渲染抖动 | 角标闪烁/多次替换 | decorate 幂等 + 80ms 节流；`answer_final` 终帧后最终渲染 |
| 时序错位（answer_final 先于 citations） | 终帧短暂无角标 | `MarkdownContent` 监听 citations 长度并重跑 decorate（FR-1.7） |
| app 与 PC 高亮/编号不一致 | 体验割裂 | 纯函数下沉 `@mud/core/ai` 单一实现 |
| `pdfjs-dist`/`@vue-office` 体积 | app/首包膨胀 | 动态 import 懒加载；app 不引 pdfjs，走系统预览/下载 |
| 共享包边界污染（app 引 `@mud/ui`） | `check:boundaries` 红 | app 只用 `@mud/markdown` + `@mud/core/ai`；原文查看器 app 端独立实现 |
| 重复实现（高亮/查看器/原文清单） | `check:dup` 红 | 高亮纯函数与查看器单一实现，admin 降为适配器，复用 foundation 扩展名清单 |
| 原文定位信息缺失（旧/异常数据） | 查看器报错 | 降级为「只展示不定位」（FR-5.2） |
| 无权限误展示原文入口 | 越权观感 | 入口按注入能力显隐（FR-7.3）；服务端独立复核 |

---

## 12. 验收标准

1. **角标**：任意含引用的回答（含历史轮次），正文 `[k]` 均渲染为可点击角标且编号与列表一致；代码块/链接内的 `[数字]` 不受影响；越界标记保持原文；`answer_final` 先于 citations 到达的最终态角标齐全。
2. **悬浮卡**：桌面悬浮/聚焦角标显示片段+来源；触屏点击直接进详情。
3. **详情**：三端详情字段一致（知识库/编码/文件名/片段号/相关度/页码/区间/heading/高亮片段/原文入口），缺字段优雅隐藏。
4. **原文定位**：文本类按区间高亮、PDF 跳页并画框、docx/xlsx 可预览、其他提示下载；无坐标时降级不报错。
5. **权限**：仅 `apply` 时只看到脱敏片段并提示；有 `read` 时可查看原文/下载。
6. **状态**：`no_hit` / `retrieval_unavailable` 正确提示且不渲染引用区；原文加载失败可见且可重试。
7. **一致性**：app 不引 `@mud/ui`/`@mud/shell`/antdv-next，`check:boundaries` 绿；三端高亮与编号口径一致（同一纯函数）。
8. **门禁**：`pnpm lint && pnpm typecheck && pnpm test:unit`、`check:boundaries`、`check:dup` 全绿；新增/迁移单测覆盖角标装饰（越界/代码块/幂等/时序）、编号解析、两种高亮分段、位置格式化、详情与查看器关键分支。前端无覆盖率阈值，「覆盖率达标」以关键分支覆盖 + 三端手测矩阵为准。

---

## 13. 关键文件清单

**改动（前端）**
- `frontend/packages/markdown/src/core/decorator.ts`（新增 `decorateCitations`、`citationCount`/`onCitationClick`/`citationLabel`）
- `frontend/packages/markdown/src/vue/MarkdownContent.vue`（透传 citations / citationLabel / citationClick，监听 citations 长度）
- `frontend/packages/markdown/src/vue/markdown.css`（角标样式）
- `frontend/packages/core/src/ai/`（新增 `citation-index.ts`、`citation-location.ts`、`source-view.ts`；迁入 `highlight-segments.ts`；`index.ts` 导出）
- `frontend/packages/ai/src/views/components/chat-markdown.vue`、`chat-message-item.vue`、`chat-citations.vue`、`chat-citation-modal.vue`、`highlighted-snippet.vue`
- `frontend/packages/ai/src/views/types.ts`、`ai-dialog/view-context.ts`、`provider.ts`（三层同步扩展 `loadCitationBlob`）
- `frontend/packages/ai/src/views/components/citation-source-viewer.vue`、`citation-hover-card.vue`、`pdf-page-viewer.vue`、`pdf-marker.ts`（新建/迁入）
- `frontend/packages/ai/src/views/index.ts`（导出调整）
- `frontend/admin/src/views/ai-knowledge/utils/source-view.ts`（删除重复高亮实现，复用 core）、`components/source-viewer-modal.vue`（降为薄适配器）
- `frontend/admin/src/views/ai/assistant/platform.ts`、`frontend/home/src/views/ai/platform.ts`（注入 `loadCitationBlob`）
- `frontend/app/src/views/ai/components/AiChatMessageArea.vue`、`AiChatCitationSheet.vue`、`composables/use-ai-chat-ui.ts`（app 对齐）

**只读/参考（不改）**
- 后端：`backend/modules/AIKnowledge/Core/Application/Retrieval/AiCitationBinder.cs`、`backend/framework/MudAdmin.Ai/Chat/Turns/AiTurnSinks.cs`、`AiKnowledgeAugmenter.cs`
- 前端：`frontend/packages/core/src/ai/chat.ts`、`frontend/packages/contracts/src/ai/index.ts`

---

## 附录 A　验收用例（节选）

| 用例 | 输入 | 期望 |
| --- | --- | --- |
| 基础角标 | content「据[ID:1]规定」→ 重写「据[1]规定」，citations 3 条 | 正文「据<1>规定」角标可点，指 citations[0] |
| 越界保留 | content 含 `[9]`，citations 2 条 | `[9]` 原样文本，无角标 |
| 代码内不识别 | 代码块含 `[1]` | 保持原文本 |
| 链接内不识别 | `[1](http://x)` | `<a>` 文本保持原样 |
| 多次同引用 | 「[1]…[1]」 | 两个角标同指 citations[0]，编号均 1 |
| 无引用 | citations 空 | 全文无角标、无列表面板 |
| 流式未闭合 | 中途「据[2」 | 暂不渲染，终帧后渲染 `[2]` |
| 时序（终帧先到） | answer_final 已到、citations 未到 → citations 补帧到达 | 短暂无角标，最终态角标齐全 |
| 裸 `[k]` 残留 | 模型直写 `[1]` 且未用 `[ID:n]` | 仍可能命中角标（已知残留风险，见 §11） |
| PDF 定位 | citation page=5,top/left 有值 | 打开跳第 5 页并画框 |
| 无坐标降级 | page 有、top/left 空 | 打开第 5 页不画框、不报错 |
| 无读权限 | 仅 apply | 详情显示脱敏片段提示，无原文/下载入口 |
| Esc 关闭 | 悬浮卡/详情聚焦时按 Esc | 关闭且不困住焦点 |
| 移动端 | 点角标 | 直接开底部抽屉（无 hover） |

## 附录 B　引用标记与编号口径（速查）

- 后端注入：prompt 用 `[ID:n]`（n 为注入片段 1 基序号）。
- 后端重写：合法存活 `[ID:n] → [k]`（k 为输出引用编号，按首次出现顺序 1 基）；越界/不可见**删除**。
- 前端接收：`assistant.content`（`answer_final` 整体替换一次）+ `assistant.citations`（`done` 帧最终集合）。
- 前端映射：`[k] ⇔ citations[k-1]`，**不重排、不重编号**。
- 高亮：`citations[i].highlightRanges`（相对 `snippet` 的 UTF-16 区间，后端算）→ `buildHighlightSegments` 分段渲染。
- 位置：`page`（1 基）、`top/left`（pt，左上原点 y 向下）、`startPosition/endPosition`（绝对字符区间，半开）。