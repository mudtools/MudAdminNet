# PRD-15 · 三端 Mermaid 图表渲染引入与 Markdown 渲染管线重构

| 项       | 内容                                                                                                                                                                                                               |
| -------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 文档版本 | **v1.1（已实施 · 含评审与实测修订）**                                                                                                                                                                              |
| 编制角色 | 高级程序员 + 前端工程师 + 系统架构师（PC / 业务端 / 移动端联合视角）                                            |
| 编制日期 | 2026-12-07（v1.1 同日评审并修订）                                                                                                                                                                                  |
| 适用代码 | `frontend/packages/markdown`、`frontend/packages/ai`、`frontend/app`、`frontend/internal/vite-config`、`frontend/scripts`、`frontend/pnpm-workspace.yaml`、`docs/PRD/PRD-08-三端Markdown完善与APP功能对齐-v1.0.md` |
| 上游依据 | `docs/PRD/PRD-08-三端Markdown完善与APP功能对齐-v1.0.md`、根 `AGENTS.md`、`frontend/scripts/check-boundaries.mjs`、`frontend/scripts/check-size.mjs`、`frontend/scripts/deploy/nginx.conf`                          |
| 文档定位 | 在现有 `@mud/markdown` 基础上引入 Mermaid 图表渲染，并顺势把"字符串渲染 + 同步 DOM 装饰"重构为"字符串渲染 + 可取消异步装饰管线"；一次性完成三端接入、安全加固、拆包与门禁调整                                      |
| 不在本文 | 后端接口/配置/权限改造；文档预览（`.md` 文件）渲染器切换；管理端更新日志 `@antdv-next/x-markdown` 改造；Mermaid 图表导出为图片/文档；LaTeX、脚注、任务列表等其它 Markdown 扩展语法                                 |

**变更记录**

| 版本 | 日期       | 变更内容                                                                                                       | 作者                    |
| ---- | ---------- | -------------------------------------------------------------------------------------------------------------- | ----------------------- |
| v1.0 | 2026-12-07 | 首版：现状证据、范围决策、渲染管线重构、Mermaid 运行时设计、安全模型、性能预算、测试与门禁、里程碑与文件级清单 | 高级程序员 / 前端工程师 |
| v1.1 | 2026-12-07 | 评审后修订并按里程碑实施：修正"D-1 占位结构 / D-2 代次语义 / 净化实现 / 主题观察者 / 体积口径"等 12 处设计偏差；补充四视角评审结论（§0.1）、实测包体（§3.9）、去重项（§5.5）与实施记录（§10）；版本锁定 Mermaid 12.4.1 | 高级程序员 / 前端工程师 / 系统架构师 |

> **v1.1 修订要点（先看这里）**
>
> 1. **净化实现改为 DOMPurify（SVG profile）+ 两个钩子**，不再自研 SVG 树遍历：happy-dom 无 SVG 解析能力、自研净化器比成熟库更易出错（见 §3.7、§4.5）。
> 2. **"代次 epoch"降级为"节点连通性 + 状态令牌"**：纯 epoch 在"同一容器二次 decorate 但 DOM 未重建"时会永久丢弃仍在文档中的图表（见 §3.5）。
> 3. **主题观察者改为装饰器实例级**，不引入模块级订阅者注册表；`theme` 作为组件 props 被删除（与 `mermaid.theme` 重复，见 §3.8、§5.2）。
> 4. **实测包体：`mermaid-vendor` 5,066 kB raw / 1,381 kB gzip**（admin/biz），`katex` 独立 253 KB / 75 KB；首屏字节不变（§3.9）。
> 5. **体积基线本次不重签**：基线已因与本需求无关的在途改动超出（admin 首屏已 107.2%、app 总量 1348%），重签会掩盖真实回归（见 §3.13、§7.1）。

> **前置事实（贯穿全文）**
>
> 1. 项目尚未发布，**不保留兼容层、不保留双实现、不做渐进式灰度**：允许直接重构 `decorateMarkdownDom` 的签名与语义，删除旧导出并同步重写测试。
> 2. 项目**没有后端配置项参与本方案**：`backend/config.manifest.json` 不需要新增或删除任何键；如需临时关闭图表，只作为组件/装饰器入参，不引入后端开关。
> 3. 现有门禁是唯一把关：前端 `pnpm typecheck` / `pnpm lint` / `pnpm test:unit` / `pnpm check:boundaries` / `pnpm check:size` / `pnpm check:artifacts`，后端无需变更。

---

## 0. 先读：结论与关键取舍

| 结论                                                                                                                          | 证据 / 依据                                                                                                             |
| ----------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------- |
| **架构支持，接缝在 `@mud/markdown`**：三端共用解析与安全策略，Mermaid 应下沉到该包而不是任一应用                              | `frontend/packages/markdown/src/core/renderer.ts`、`frontend/packages/markdown/src/vue/MarkdownContent.vue`             |
| **真正的改造点是"装饰层"**：Mermaid 需要 DOM 进入文档后异步渲染，现有 `decorateMarkdownDom` 是同步 `void`、无取消、无实例状态 | `frontend/packages/markdown/src/core/dom.ts`                                                                            |
| **PC 与 APP 存在两套装饰实现**：PC 的 `chat-markdown.vue` 自己实现了表格包裹、复制按钮、Prism；APP 用共享 `MarkdownContent`   | `frontend/packages/ai/src/views/components/chat-markdown.vue`、`frontend/packages/markdown/src/vue/MarkdownContent.vue` |
| **流式会反复重写 `v-html`**：每 80ms 一次整树替换，异步渲染必须按"节点有效性/状态令牌"失效，且流式期间禁止渲染 Mermaid | 两处组件均为 rAF + 80ms 节流后整体 `paint()`                                                                            |
| **`normalizeStreamingMarkdown` 会自动补围栏**：半截 `mermaid` 围栏（三个反引号未闭合）会被误判为完整块                        | `frontend/packages/markdown/src/core/stream.ts`                                                                         |
| **包体是硬门禁**：`check-size.mjs` 对全部构建产物（含懒加载 chunk）做 1.05 比率校验                                           | `frontend/scripts/check-size.mjs`、`frontend/scripts/size-baseline.json`                                                |
| **体积基线当前已红，且与本需求无关**：实测 admin 首屏 107.2%、biz 首屏 123.9%、app 总量 1348.4%                             | `node scripts/check-size.mjs` 实测输出；Mermaid 不在入口引用中（`admin/dist/index.html` 无 mermaid/marked）              |
| **PRD-08 明确把 Mermaid 列为非目标**：本 PRD 承接该范围变更，需同步修订 PRD-08 §2.2                                           | `docs/PRD/PRD-08-三端Markdown完善与APP功能对齐-v1.0.md`                                                                 |

**方案基线（定案）**

1. 解析层仍由 `markdown-it` 负责，`html:false` 不变；`mermaid` 围栏被改写为**图表占位节点**，源码仍以转义文本保留在 `<pre><code>` 中，不把源码塞进 `data-*` 属性。
2. 装饰层由 `decorateMarkdownDom(root)` 重构为 **`createMarkdownDecorator(options)` 实例**：节点有效性判定 + 模块级 Mermaid 串行队列 + `dispose()`；表格包裹、复制按钮、Mermaid 渲染统一由该实例完成。
3. Mermaid 通过 **动态 `import('mermaid')`** 加载，模块级单例、并发 1、可见性驱动、超时降级；`securityLevel:'strict'`、`startOnLoad:false`、剥离 `%%{init:...}%%`、渲染后二次净化。
4. **PC 与 APP 的视觉样式不强行统一**（PC 走 `--ant-*`/`hsl(var(--...))`，APP 走 `--mud-*`），统一的是**解析协议、安全策略、装饰协议**；Mermaid 主题色从**宿主容器实际计算样式**取色，避免依赖任一端的 token 命名。
5. 一次性完成三端接入；删除 `decorateMarkdownDom` 及其测试，删除 PC 侧重复装饰实现；体积增量**如实登记**，基线重签移交发布负责人（§3.13）。

### 0.1 四视角评审结论（v1.1）

#### A. 前端工程师：问题是否真实、方案是否可行与必要

| 评审项         | 结论                                                                                                       | 处置                |
| -------------- | ---------------------------------------------------------------------------------------------------------- | ------------------- |
| 问题是否真实   | 全仓库 `mermaid` 命中 0 处，`mermaid` 围栏按普通代码块输出；`decorateMarkdownDom` 同步、无取消；PC 自建装饰 | C-1~C-7 全部成立    |
| 是否必要       | AI 回答里的流程图以源码块呈现不可读；三端要求一致，必须下沉共享包                                          | 保留该需求          |
| 方案是否可行   | 可行，但 v1.0 有 5 处"逻辑断点"（见下表），修正后可落地                                                     | 已按下表修订        |
| 是否最优       | 在三端共用 + 懒加载 + 不可信输入三个约束下，Mermaid + 占位 + 异步装饰是最小可行解；替代方案（服务端图片化/Worker）成本更高 | 保留                |

v1.0 的逻辑断点与修订：

| #   | 断点                                                                                                       | 修订                                                                                     |
| --- | ---------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------- |
| 1   | 围栏规则拿不到"是否截断"：`renderer.render(markdown)` 没有流式上下文，`truncated` 无法传到 fence 规则        | 新增 `render(markdown, { truncatedFenceLine })`，经 markdown-it `env` 透传，按 `token.map[0]` 命中（§3.4、§4.1） |
| 2   | 状态机缺 `queued` / `skipped`：重复 `decorate` 会对同一图重复入队，超限图会被反复判定                      | 补 `queued` / `skipped` 两态（§4.1）                                                    |
| 3   | 工具条初始 `aria-expanded="true"`，与"未渲染时显示源码"语义矛盾                                            | 初始 `false`；渲染成功后 "查看源码/查看图表" 切换并同步 `aria-expanded`（§3.11）          |
| 4   | `maxDiagrams` 计数口径未定义（按次数还是按图）                                                             | 按"已占配额的状态集合"统计：`done/error/queued/truncated`（§4.2）                        |
| 5   | 组件 props `theme` 与 `MermaidOptions.theme` 重复                                                          | 删除组件 props，只保留 `MermaidOptions.theme`（§5.2）                                    |

#### B. 系统架构师：前后端链条与架构一致性

| 评审项           | 结论                                                                                                                                  |
| ---------------- | ------------------------------------------------------------------------------------------------------------------------------------- |
| 前后端链条完整性 | **完整且无需后端参与**：无接口/配置/权限/表结构改动；"保存为文档"仍写 Markdown 源码（S-5），因此不需要后端把图表图片化                 |
| 与现有架构一致性 | 新能力落在 `@mud/markdown`（共享包），未违反"不读 `import.meta.env`、不用 `@/`、不引应用"；APP 未新增任何 PC UI 依赖                  |
| 潜在冲突 1       | 共享包从"纯 markdown-it"变成"含重型可选能力"的包 → 约束：重依赖只允许出现在 `core/mermaid/**`，且必须 `import()` 动态加载              |
| 潜在冲突 2       | 模块级单例（队列/`initialize`）在 HMR 与单测中残留 → 提供唯一 `resetMermaidRuntime()`，仅供单测（§4.3）                               |
| 潜在冲突 3       | `check-size` 是仓库级硬门禁，Mermaid 无法零成本接入 → 见 §3.13 的基线处置结论                                                         |
| 回滚面           | 组件传 `mermaid={false}` 即回到源码块形态，不涉及后端与包版本                                                                          |

#### C. 高级程序员：重复实现与冗余代码

| 项                          | 结论                                                                                              | 处置                                                              |
| --------------------------- | ------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------- |
| PC 自建装饰 vs 共享装饰     | 重复（表格包裹 / 复制按钮 / Prism 调用）                                                          | 删除 PC 本地实现，统一走 `createMarkdownDecorator`                |
| `copyText` 两份实现         | `@mud/ai/views/clipboard.ts` 与 `@mud/markdown/core/dom.ts` 各自实现 Clipboard + `execCommand`    | 下沉为 `@mud/markdown/core/clipboard.ts` 并公开导出，`@mud/ai` re-export |
| `rAF + 80ms` 节流两份      | 两组件各写一遍 `frame/timer/lastRunAt`                                                            | 提取 `createPaintScheduler(paint, 80)`（§3.4）                    |
| 自研 `sanitizeSvg` vs 内置  | Mermaid 自身已用 DOMPurify；v1.0 再手写树遍历属于"更弱的重复实现"                                  | 直接用 DOMPurify（SVG profile）+ 两个钩子（§4.5）                 |
| 有意保留的差异              | 视觉样式（PC `hsl(var(--...))` / APP `--mud-*`）、PC 的 Prism 高亮                                 | 保留，理由见 D-9                                                  |

#### D. 测试：方案是否足以保证质量

| 缺口                                                        | 补充                                                                                   |
| ----------------------------------------------------------- | -------------------------------------------------------------------------------------- |
| 缺"流式结束仍未闭合"的 renderer→decorator 全链路用例        | M-15（§6.1）                                                                           |
| 缺"主题切换触发已渲染图表重渲染"的实例级用例                | M-16（v1.0 的 M-09 只断言入参主题）                                                     |
| 缺"超限状态持久化（不重复入队）"断言                        | M-10 增加 `skipped` 与"端口调用次数"断言                                                |
| 未说明 happy-dom 无法验证真实 SVG/DOMPurify 行为            | SEC-11/12 改为断言"净化配置契约 + 自有钩子"；DOMPurify 自身行为由上游保证（§6.2）        |
| happy-dom 的 `IntersectionObserver` 不触发回调              | 单测用同步桩替换（§6.1 环境说明）                                                       |
| 真实 Mermaid 渲染、WebView 字体、CSP 无法单测               | 保留手工验收矩阵（§6.4），并在 §8.1 登记为残余风险                                      |

> 结论：测试方案在补齐上述 6 项后**合格**；但"真实 SVG 外观 / 图种兼容性"必须依赖手工矩阵，不能声称由单测覆盖。

### 0.2 评审处置汇总

- **采纳并实施**：§0.1-A 的 5 处断点修订、C 的 3 处去重、D 的 5 项测试补充。
- **修正口径**：体积基线不重签（理由见 §3.13）；`MermaidOptions.enabled` 删除（与 `mermaid?: boolean` 重复）。
- **驳回（不采纳）**：把 Mermaid 移到后端渲染/图片化（引入服务端浏览器依赖与缓存治理，与"零后端改动"冲突）；在 APP 默认关闭图表（与 G-1 三端一致冲突，改为可回滚参数）。

---

## 1. 背景与代码事实

### 1.1 触发输入

需求：为项目内 Markdown 渲染引入 Mermaid，使 AI 回答中的流程图/时序图/状态图等可直接展示。评审结论是"架构支持，但需要改造渲染管线、流式策略、安全模型与包体门禁"，本 PRD 给出可直接拆任务的实施口径。

### 1.2 现有能力盘点（可复用）

| 能力                  | 位置                                                                                                          | 复用方式                                                                        |
| --------------------- | ------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------- |
| 共享解析器与安全策略  | `frontend/packages/markdown/src/core/renderer.ts`                                                             | 保留 `MarkdownIt({ html:false, breaks:true, linkify:true })`，新增 `fence` 规则 |
| 链接/图片协议白名单   | `frontend/packages/markdown/src/core/url-policy.ts`                                                           | Mermaid 渲染后的 `<a href>` 复用同一判定                                        |
| 流式围栏识别          | `frontend/packages/markdown/src/core/stream.ts`                                                               | 扩展为"识别未闭合围栏语言"，不再无差别补闭合围栏                                |
| 无 UI 依赖的 Vue 组件 | `frontend/packages/markdown/src/vue/MarkdownContent.vue`                                                      | 增加 `mermaid` 入参，内部改用装饰器实例与共享节流器                             |
| 延迟加载模式          | `frontend/app/src/views/ai/AiChatView.vue`（`defineAsyncComponent` + 动态 `import`）                          | Mermaid 沿用同一模式，保证不占首屏                                              |
| 动态拆包机制          | `frontend/internal/vite-config/src/config/code-split.ts`                                                      | 新增低优先级 `mermaid-vendor` 组，保持懒加载                                    |
| 主题切换事实          | `frontend/packages/core/src/preferences/update-css-variables.ts`、`frontend/app/src/composables/use-theme.ts` | 三端统一在 `<html>` 上切换 `.dark` 类，可作为 Mermaid 主题观察点                |

### 1.3 现有实现与 Mermaid 的结构性冲突

| #   | 冲突                       | 代码事实                                                             | 后果                                                            |
| --- | -------------------------- | -------------------------------------------------------------------- | --------------------------------------------------------------- |
| C-1 | 渲染是同步字符串输出       | `renderer.render()` 返回 HTML 字符串，组件 `v-html` 挂载后才存在 DOM | Mermaid 必须等 DOM 进入文档，现有 API 无处安放异步阶段          |
| C-2 | 装饰是同步、无状态、无取消 | `decorateMarkdownDom(root): void`                                    | 流式每次重写 DOM 后，旧任务仍可能写回已废弃节点；无法 `dispose` |
| C-3 | 双份装饰实现               | PC `chat-markdown.vue` 自建 `decorate()`；APP 用共享 `dom.ts`        | 若只改一处，PC/APP 行为分裂，违反 PRD-08 G-1                    |
| C-4 | 流式整树替换               | 两处组件均 80ms 整体重写 `v-html`                                    | 图表被反复销毁/重建，渲染成本与抖动不可接受                     |
| C-5 | 自动补围栏                 | `normalizeStreamingMarkdown()` 无条件补闭合围栏                      | 半截 `mermaid` 定义会被当作完整块尝试渲染                       |
| C-6 | 体积门禁覆盖全量产物       | `check-size.mjs` 统计 `totalGzipBytes`                               | Mermaid 即使懒加载也会计入总量，增量必须登记（重签由发布负责人执行） |
| C-7 | 多实例并发                 | 每条助手消息一个 Markdown 组件实例                                   | Mermaid 全局配置/临时节点是单例，必须跨实例串行                 |
| C-8 | 复制实现重复               | `@mud/ai/views/clipboard.ts` 与 `@mud/markdown/core/dom.ts` 各写一份  | 装饰器统一后必须收敛到一处，否则同一交互两套回落行为            |

### 1.4 范围决策

| 编号 | 事项                | 决策                | 理由                                                                                                                                                                             |
| ---- | ------------------- | ------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| S-1  | PC / 业务端 AI 对话 | **纳入**            | 同一 `@mud/ai` 组件，三端能力一致                                                                                                                                                |
| S-2  | APP AI 对话         | **纳入**            | `@mud/markdown` 已是 APP 依赖，无边界障碍                                                                                                                                        |
| S-3  | 文档预览 `.md`      | **本期不纳入**      | 现为纯文本渲染（`frontend/packages/documents/src/preview/renderers/text.vue`），涉及 fetch/截断/错误态与 50 MiB 阈值口径，属独立改造；`MarkdownContent` 可直接复用，后续单独立项 |
| S-4  | 管理端更新日志      | **不纳入**          | 使用 `@antdv-next/x-markdown`，内容为发版说明（可信来源），不引入第二套 Mermaid 接入                                                                                             |
| S-5  | AI"保存为文档"导出  | **不改造**          | 导出仍按 Markdown 源码写 docx（Mermaid 以代码块保留），不新增后端图片化能力                                                                                                      |
| S-6  | 用户消息气泡        | **不渲染 Markdown** | 与现状一致，避免同一句重复渲染；Mermaid 仅作用于助手消息                                                                                                                         |

---

## 2. 目标与非目标

### 2.1 目标与衡量口径

| 编号 | 目标               | 可衡量口径                                                                                                               |
| ---- | ------------------ | ------------------------------------------------------------------------------------------------------------------------ |
| G-1  | 三端可渲染 Mermaid | `mermaid` 围栏在 PC / 业务端 / APP 均输出 SVG；同一份源码三端图形一致                                                    |
| G-2  | 渲染管线可取消     | 组件卸载或内容重渲染后，旧任务不再写入 DOM；单测可断言                                                                   |
| G-3  | 流式不抖动         | `streaming=true` 期间 Mermaid 渲染调用次数为 0；结束后每图仅渲染一次                                                     |
| G-4  | 安全不降级         | 恶意指令/链接/标签用例 100% 拦截；原始 HTML 仍按文本输出；不引入 `eval`                                                  |
| G-5  | 首屏不增           | 首屏 `initialGzipBytes` 不含任何 mermaid/marked 引用（实测 `admin/dist/index.html` 无相关 preload）；Mermaid 只存在于异步 chunk |
| G-6  | 失败可降级         | 语法错误、加载失败、超时、超限均保留源码并给出可读提示，不向用户抛异常                                                   |
| G-7  | 门禁全绿           | 本需求涉及的 `typecheck`、`lint`（改动文件）、`test:unit`、`check:boundaries`、`check:dup` 全绿；`check:size`/`check:artifacts` 的失败项均为既有在途改动，逐条列于 §3.13 并已证明与本需求无关 |

### 2.2 非目标

- 不做 Mermaid 图表编辑、缩放控件、导出 PNG/SVG/PDF。
- 不支持 LaTeX、脚注、任务列表等其它 Markdown 扩展语法。
- 不改造文档预览、更新日志、导出链路（见 S-3/S-4/S-5）。
- 不引入后端配置键、权限码与接口；不改 `backend/config.manifest.json`。
- 不为 Mermaid 单独引入 Worker / 服务端渲染 / 图片代理。

---

## 3. 总体设计

### 3.1 分层与职责

```text
┌──────────────────────────────────────────────────────────────────┐
│ 应用层                                                            │
│  admin / home：@mud/ai chat-markdown.vue（Prism 高亮注入）          │
│  app：AiChatView → @mud/markdown/vue MarkdownContent               │
└───────────────┬──────────────────────────────────┬───────────────┘
                │                                  │
┌───────────────▼──────────────────┐  ┌────────────▼────────────────┐
│ @mud/markdown（core）             │  │ @mud/markdown/vue           │
│ 解析 / 安全 / 表格 / 装饰协议      │  │ 无 UI 库的渲染组件            │
│  ├─ renderer.ts（fence → 占位）   │  │  ├─ theme / mermaid 入参      │
│  ├─ stream.ts（围栏识别）          │  │  └─ 实例级 decorator          │
│  └─ decorator.ts（实例编排）       │  └────────────┬────────────────┘
└───────────────┬──────────────────┘               │
                │                                  │
┌───────────────▼──────────────────────────────────▼───────────────┐
│ MermaidRuntime（模块级单例）                                       │
│  全局串行队列（并发 1） / 可见性调度 / 动态 import / 主题解析         │
│  parse → render → 净化 → 回填 → 失败降级                            │
└──────────────────────────────────────────────────────────────────┘
```

**职责边界**

- `renderer.ts`：只负责 Markdown → HTML 字符串，Mermaid 只产出**占位结构**，不做任何异步。
- `decorator.ts`：实例级生命周期，负责表格包裹、复制按钮、代码高亮回调、Mermaid 调度与取消。
- `MermaidRuntime`：模块级单例，负责全局串行、动态加载、`initialize`、主题、超时与净化；不感知 Vue。
- 组件：只保留节流渲染与 `decorate/dispose` 调用，不写业务装饰细节。

### 3.2 关键决策

| 编号 | 决策                 | 结论                                                                                         | 理由 / 取舍                                                                        |
| ---- | -------------------- | -------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------- |
| D-1  | 图表源码如何进入 DOM | 围栏规则输出 `<figure data-mermaid-state="pending">`，源码留在 `<pre><code>` 中并转义        | 不复制源码、不塞 `data-*`（避免属性注入与长度限制），天然支持"查看源码/复制"       |
| D-2  | 装饰 API             | 以 `createMarkdownDecorator(options)` 替换 `decorateMarkdownDom(root)`                       | 需要实例状态（队列令牌/dispose/可见性）；未发布允许破坏式重写                      |
| D-2b | 失效判定             | **节点 `isConnected` + 状态令牌**，不用"每次 decorate 自增 patch 代次"                        | 纯代次会误杀"容器复用但 DOM 未重建"时仍在文档里的图表（§3.5）                      |
| D-3  | Mermaid 加载         | 动态 `import('mermaid')`，模块级单例                                                         | 不进首屏；避免每条消息重复加载与重复 `initialize`                                  |
| D-4  | 并发模型             | 全局串行队列，并发 1                                                                         | Mermaid 的 `initialize`/临时节点是全局状态；并行渲染会互相污染                     |
| D-5  | 流式策略             | `streaming=true` 时只显示源码块，结束帧才渲染                                                | 流式整树重写导致图表反复销毁；且半截定义无渲染价值                                 |
| D-6  | 主题来源             | 从宿主容器实算样式取色（文字/链接/背景/边框），不读 `import.meta.env`、不绑定 `--mud-*` 命名 | PC 消费 `--ant-*` 与 `hsl(var(--...))`，APP 消费 `--mud-*`；实算样式是唯一共同事实 |
| D-7  | HTML 标签            | `htmlLabels:false`                                                                           | 走纯 SVG `text`，减少 `foreignObject` 带来的 HTML 注入面与兼容差异                 |
| D-8  | 安全级别             | `securityLevel:'strict'` + 默认 `secure` 列表 + 剥离 `%%{init:...}%%` + 渲染后净化           | AI 输出不可信；必须让全局安全配置不可被单图覆盖                                    |
| D-9  | 视觉样式归属         | 共享核心 + 共享装饰，但**各端保留自己的 Markdown 样式**                                      | 强制统一 token 会引入 PC 暗色/字号回归；统一协议已足够保证语义一致                 |
| D-10 | 体积门禁             | 懒加载 + 低优先级 vendor 组；**本次不重签基线**                                               | 实测增量巨大（1,381 kB gzip）需单独评审；且基线已被无关改动超出（§3.13）            |
| D-11 | 测试策略             | 用 `MermaidRenderPort` 端口注入假实现；真实布局留给手工验收                                  | happy-dom 无 `getBBox`/SVG 解析，真渲染在单测不可行                                |
| D-12 | 净化实现             | DOMPurify（SVG profile）+ `uponSanitizeAttribute` / `afterSanitizeAttributes` 钩子            | Mermaid 自身已用 DOMPurify；自研树遍历更弱且难测（happy-dom 无法解析 SVG 子树）     |

### 3.3 目录与文件结构（重构后）

```text
frontend/packages/markdown/
├── package.json                 # 新增 mermaid/dompurify 依赖、新增 "./style.css" 出口
├── src/
│   ├── core/
│   │   ├── index.ts             # 出口调整（删 decorateMarkdownDom，增 decorator/scheduler/clipboard）
│   │   ├── renderer.ts          # 新增 fence 规则、mermaid 选项、truncatedFenceLine
│   │   ├── stream.ts            # 新增 findUnclosedFence；mermaid 围栏不自动闭合
│   │   ├── url-policy.ts        # 不变
│   │   ├── tables.ts            # 不变
│   │   ├── clipboard.ts         # 新增：三端共用的 copyText（PC/APP 唯一实现）
│   │   ├── scheduler.ts         # 新增：rAF + 80ms 节流器（两组件共用）
│   │   ├── decorator.ts         # 新增：实例级装饰编排（替代 dom.ts）
│   │   └── mermaid/
│   │       ├── index.ts         # MermaidOptions / MermaidRenderPort / createMermaidPort
│   │       ├── runtime.ts       # 全局队列、动态加载、initialize、超时、缓存、reset
│   │       ├── theme.ts         # 实算样式取色 → themeVariables、签名、观察器
│   │       ├── sanitize.ts      # 指令剥离 + DOMPurify 钩子净化
│   │       └── placeholder.ts   # 占位结构、状态常量、提示文案
│   ├── vue/
│   │   ├── index.ts             # 出口不变
│   │   ├── MarkdownContent.vue  # 接入 decorator、新增 mermaid 入参
│   │   └── markdown.css         # 共享图表样式（中性色，两端可用）
│   └── __tests__/
│       ├── renderer.test.ts     # 扩展 fence / mermaid:false / truncated 用例
│       ├── decorator.test.ts    # 替代 dom.test.ts（M-02~M-16）
│       ├── mermaid.test.ts      # 运行时（mock mermaid/dompurify）
│       ├── sanitize.test.ts     # 指令剥离 / 链接钩子 / 事件属性钩子
│       ├── security.test.ts     # 现有用例保持不变
│       └── stream.test.ts       # 扩展未闭合围栏语言
└── ...
```

### 3.4 公共 API（重构后）

```ts
// @mud/markdown（core 出口，v1.1 实际导出）

export interface MermaidOptions {
  /** 单条消息最多渲染图表数，默认 4 */
  maxDiagrams?: number;
  /** 单个图表源码上限（字符），默认 20_000 */
  maxSourceLength?: number;
  /** 主题来源，默认 "auto"（跟随 <html class="dark">） */
  theme?: "auto" | "dark" | "light";
  /** 单图渲染超时（毫秒），默认 8_000 */
  timeoutMs?: number;
}

export interface MermaidRenderContext {
  /** 本次装饰内的任务序号（日志/临时节点 id） */
  id: string;
  /** 任务失效判定：节点被替换或组件卸载后不再写回 */
  isStale: () => boolean;
  root: HTMLElement;
  theme: MermaidTheme;
}

export interface MermaidRenderPort {
  /** 渲染为净化后的 SVG 字符串；抛错表示失败 */
  render(source: string, context: MermaidRenderContext): Promise<string>;
}

export interface MarkdownDecoratorOptions {
  mermaid?: boolean | MermaidOptions;
  /** 代码块高亮回调（PC 注入 Prism；APP 不传） */
  highlight?: (code: HTMLElement, language: null | string) => void;
  /** 复制实现（默认内置 Clipboard + execCommand 回落） */
  copyText?: (text: string) => Promise<void>;
  /** 测试注入：跳过动态 import 与真实布局 */
  mermaidPort?: MermaidRenderPort;
}

export interface MarkdownDecorator {
  decorate(root: HTMLElement, state?: { streaming?: boolean }): void;
  dispose(): void;
}

export function createMarkdownDecorator(
  options?: MarkdownDecoratorOptions,
): MarkdownDecorator;

/** rAF + 最小间隔的渲染节流器（PC 与 APP 共用） */
export function createPaintScheduler(
  paint: () => void,
  intervalMs?: number,
): PaintScheduler;

/** 复制到剪贴板（三端共用 Clipboard + execCommand 回落） */
export function copyText(text: string): Promise<void>;
```

`renderer.ts` 选项扩展（渲染期参数与实例配置分离）：

```ts
export interface ChatMarkdownOptions {
  breaks?: boolean;
  openLinksInNewTab?: boolean;
  allowRemoteImages?: boolean;
  maxLength?: number;
  /** 是否把 ```mermaid 渲染为图表占位，默认 true */
  mermaid?: boolean;
}

export interface ChatMarkdownRenderOptions {
  /** 未闭合围栏起始行号（0 基）；命中时该 mermaid 块标记 data-mermaid-truncated */
  truncatedFenceLine?: number;
}

export interface ChatMarkdownRenderer {
  render(markdown: string, options?: ChatMarkdownRenderOptions): string;
}
```

> `createMermaidPort` 只在包内使用，不进公共出口：装饰器默认创建端口，测试注入假端口即可，避免把"内部装配细节"变成公共契约。
>
> API 说明：`decorateMarkdownDom` 与其测试直接删除，不保留别名；`MermaidOptions.enabled` 不设（开关由 `mermaid?: boolean | MermaidOptions` 表达，两者择一即可，避免双入口）。

### 3.5 渲染时序

```text
内容更新
  └─ 组件 80ms 节流 paint()
       ├─ normalizeStreamingMarkdown(content)
       ├─ renderer.render() → HTML（mermaid 围栏 → <figure data-mermaid-state="pending">）
       ├─ v-html 写入容器
       └─ decorator.decorate(root, { streaming })
            ├─ [同步] 表格包滚动容器（幂等）
            ├─ [同步] 代码块复制按钮 / highlight 回调（跳过 mermaid 源码块）
            └─ [异步] 扫描 pending 图表 → 可见性观察 → 入全局队列
                        └─ MermaidRuntime.render()
                             ├─ 动态 import('mermaid')（首次）
                             ├─ 主题快照 → initialize（主题变化时重置）
                             ├─ 源码剥离 init 指令 → 长度/数量校验
                             ├─ parse → render → 净化 SVG
                             └─ 回填 canvas、隐藏源码、显示工具条
```

**失效判定规则（v1.1 修正）**：任务入队时捕获 `figure` 节点与 `isStale()`（`disposed || !figure.isConnected`）；写回前再校验 `figure.getAttribute('data-mermaid-state') === 'queued'`。

- 只校验 `isConnected` 而不校验"每次 decorate 的 patch 代次"，是因为 `v-html` 内容未变化时 Vue 不会重建子树：若把代次绑定到 `decorate()` 调用次数，同一容器二次装饰会把仍在文档中的图表永久判死（v1.0 的缺陷）。
- 状态令牌（`queued → done/error`）保证同一图不会被"重复入队 + 双写"污染；`dispose()` 后 `isStale()` 恒为真，队列中的残留任务自然丢弃。

### 3.6 流式策略（本方案最关键的正确性设计）

| 场景                                | 行为                                                                                                                                                |
| ----------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| `streaming=true`                    | `decorate()` 只做同步装饰；Mermaid 占位保持源码块，不发起渲染                                                                                        |
| 流式结束（`streaming=false`）       | 立即 `flush()` 渲染并 `decorate()`，此时才进入渲染队列                                                                                              |
| 流式中出现未闭合 `mermaid` 围栏     | `normalizeStreamingMarkdown` **不再**为其补闭合围栏；markdown-it 按"到文末闭合"输出占位；**流式期间不判定 truncated**（模型还在输出，提示不完整是噪音） |
| 流式结束但围栏仍未闭合              | 组件此时才调用 `findUnclosedFence`，把 `truncatedFenceLine` 传给 `renderer.render()`，占位带 `data-mermaid-truncated="true"`；装饰器置 `truncated` 态、显示源码与提示，不渲染 |
| 内容被整体替换（切换会话/重新生成） | 旧节点 `isConnected=false`，任务在写回前被丢弃；新子树重新 `pending` 入队                                                                            |

> 现有 `normalizeStreamingMarkdown` 的"自动补围栏"对其他语言仍保留（避免布局抖动），只对 `mermaid` 围栏关闭该行为。

### 3.7 安全模型

Mermaid 是**新增的信任边界**：它自行解析图表文本并生成 SVG，`markdown-it` 的 `html:false` 不覆盖这一层。安全由五条组成：

| 层     | 措施                                                                                                                                                                             |
| ------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 解析层 | 仍 `html:false`；围栏源码用 `md.utils.escapeHtml` 输出到 `<code>`                                                                                                                |
| 指令层 | 渲染前剥离 `%%{init: ...}%%` / `%%{initialize: ...}%%` **与图表开头的 YAML frontmatter**（两者都能覆盖全局 `securityLevel`/`themeCSS`）；保留 `%% 注释` 与图种语法               |
| 配置层 | `securityLevel:'strict'`、`startOnLoad:false`、`suppressErrorRendering:true`、`maxTextSize:20000`、`maxEdges:300`、`htmlLabels:false`；不修改 mermaid 默认 `secure` 列表          |
| 输出层 | 渲染结果交 **DOMPurify（`USE_PROFILES:{svg:true,svgFilters:true}`）** 净化，并追加 `FORBID_TAGS:[script,iframe,object,embed]`；`uponSanitizeAttribute` 钩子再兜底丢弃一切 `on*` 属性 |
| 链接层 | `afterSanitizeAttributes` 钩子对 `<a>` 复用 `isSafeUrl`：不安全则移除 `href`/`xlink:href`；安全则补 `target="_blank"` 与 `rel="noopener noreferrer"`                              |

**已知边界与取舍**

- 不使用 `securityLevel:'sandbox'`：nginx CSP 的 `frame-src 'self' https:` 不允许 `about:blank`/`srcdoc` iframe（`frontend/scripts/deploy/nginx.conf`）。
- CSP 允许 `style-src 'unsafe-inline'`，Mermaid 生成内联样式可正常渲染；`script-src 'self'` 下 Mermaid 不依赖 `eval`，可用。
- `htmlLabels:false` 后标签为 SVG `text`，可避免 `foreignObject` 在不同 WebView 的差异，也缩小注入面。
- 渲染失败的错误对象只用于日志/调试，不直接把异常文本插入 DOM（避免二次注入）。
- **不做自研 SVG 树遍历**：`<style>` 内的 `@import`/外链 `url()` 由"剥离 init/frontmatter"从源头阻断（否则只能由 `themeCSS` 注入），不再额外重写 CSS；`foreignObject` 允许保留（个别图种仍会产生），其内容由 DOMPurify 按 HTML 规则净化。
- **残余风险的诚实口径**：DOMPurify 与 Mermaid 的解析行为由上游保证；本项目只保证"配置契约 + 自有钩子"，因此 §6.2 的断言是"配置/钩子级"而非"真实 SVG 级"。

### 3.8 主题

**取色规则**：`resolveMermaidTheme(root)` 在宿主容器内创建隐藏探针，读取计算样式并统一转为 `#rrggbb`（Mermaid 主题变量不接受 `var()`）：

| 变量                        | 取色来源                                                                    |
| --------------------------- | --------------------------------------------------------------------------- |
| `primaryColor`              | 容器内真实 `<a>` 的计算 `color`（两端链接都已是主题主色）                   |
| `textColor`                 | 容器计算 `color`                                                            |
| `background`                | 容器或最近非透明祖先的计算 `background-color`；失败回退 `#ffffff`/`#111827` |
| `lineColor` / `borderColor` | 容器内 `<hr>`/`<td>` 的计算边框色                                           |
| `fontFamily`                | 容器计算 `font-family`                                                      |

**切换响应（v1.1 修正为实例级）**：装饰器在首次发现图表时用 `MutationObserver` 观察 `document.documentElement` 的 `class`/`style`（三端统一使用 `.dark`）。主题变化时：

1. 重算主题签名（`mode + 五色 + 字体`）；签名未变则直接返回，避免无意义刷新；
2. 就地把该实例根容器内**已 `done`** 的图表重置为 `pending`（清空 canvas、恢复源码、隐藏工具条），再走一次 `collect()`；
3. 运行时按 `(主题签名, 源码哈希)` 命中 LRU 缓存（上限 32），历史消息切换回来不重复计算；
4. `dispose()` 断开该实例的观察器；不引入模块级订阅者注册表（实例数很少，多个观察器成本可忽略）。

> 不使用模块级"第一个订阅者挂载 / 最后一个卸载"的设计：那需要引用计数与销毁时序，收益仅是少几个 `MutationObserver`。
>
> 组件不再暴露 `theme` props：明暗分支由 `<html class="dark">` 自动判定，颜色始终取自宿主实算样式；只有"强制某套主题"的高级场景才通过 `MermaidOptions.theme` 传入。

### 3.9 性能与预算

| 约束           | 取值                                         | 说明                                                                    |
| -------------- | -------------------------------------------- | ----------------------------------------------------------------------- |
| 单图源码上限   | 20,000 字符                                  | 超出直接降级源码并提示；同时受 `MAX_MARKDOWN_LENGTH`（100,000）总长约束 |
| 单条消息图表数 | 4                                            | 超出部分保留源码并提示，避免长回答卡顿                                  |
| 全局并发       | 1                                            | 串行队列，避免 Mermaid 全局状态冲突                                     |
| 单图超时       | 8,000ms                                      | `Promise.race` 超时后降级；同时清理临时节点                             |
| 可见性         | `IntersectionObserver`，`rootMargin: 200px`  | 不可见时排队不执行；不支持时立即执行（单测/旧 WebView 兜底）            |
| 空闲调度       | `requestIdleCallback` → `setTimeout(0)` 兜底 | 避免长任务阻塞输入与滚动                                                |
| 首屏           | 不新增入口依赖                               | 动态 import 保证独立 chunk；实测 `admin`/`biz` 的 `index.html` 无 mermaid/marked 引用          |
| 全量体积       | **实测 mermaid-vendor：5,066 kB raw / 1,381 kB gzip** | 另 `katex` 单独成块 253 KB / 75 KB；`elkjs` 不在首图 chunk（懒加载独立块）。桌面端可接受，移动端是一次性懒加载成本 |
| 移动端取舍     | 默认开启，可回滚                              | APP 首次出现图表才下载该 chunk；若后续对流量敏感，可在调用处传 `mermaid={false}`（§8.2）        |

### 3.10 错误与降级

| 失败类型                            | 用户可见                                    | 内部处理                           |
| ----------------------------------- | ------------------------------------------- | ---------------------------------- |
| 动态加载失败（离线/chunk 404）      | "图表组件加载失败，已显示源码" + "重试"按钮 | 记录一次失败；点击重试清除该条失败缓存后重新入队 |
| 语法错误（`parse`/`render` reject） | "图表语法错误，已显示源码"                  | 保留 `<pre><code>`，工具条仍可复制 |
| 超时                                | "图表渲染超时，已显示源码"                  | 丢弃结果；临时节点清理             |
| 超出数量/长度                       | "图表数量超出上限/源码过长，已显示源码"     | 置 `skipped`，不进入队列且不再重复判定 |
| 围栏未闭合                          | "图表内容不完整，已保留源码"                | 置 `truncated`，不渲染             |
| 主题/样式计算失败                   | 正常渲染，用内置浅色/深色兜底               | 取色失败不阻断                     |

所有提示文案使用中文、`textContent` 写入，不使用 `v-html`。

### 3.11 可访问性与交互

- 图表容器：`role="img"`、`aria-label="Mermaid 图表"`；未渲染成功时容器保持 `hidden`（无障碍树中不存在，读屏只读源码文本）。
- 工具条按钮：真实 `<button type="button">`，可键盘聚焦；"查看源码/查看图表"可切换，`aria-expanded` 同步。
- 复制按钮复用现有交互反馈（"复制"→"已复制"/"复制失败"）。
- 图表 SVG 宽度自适应（`useMaxWidth:true`），外层容器 `overflow-x: auto`，避免移动端横向撑破气泡。

### 3.12 依赖、拆包与构建

| 项         | 做法                                                                                                                                                                                                                                                                                               |
| ---------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 版本登记   | `frontend/pnpm-workspace.yaml` 的 `catalog` 新增 `mermaid: 12.4.1` 与 `dompurify: 3.5.1`（按字母序；`dompurify` 本就随 Mermaid 进入依赖树，显式声明后版本唯一）                                                                                                                                      |
| 依赖声明   | `frontend/packages/markdown/package.json` 的 `dependencies` 增加 `mermaid`/`dompurify`（均 `catalog:`）；`@mud/markdown` 直接输出 TS 源码，由各应用打包                                                                                        |
| 拆包       | `code-split.ts` 新增两个低优先级组：`mermaid-vendor`(6) 匹配 `mermaid`/`@mermaid-js`/`dagre-d3-es`/`cytoscape*`/`khroma`/`roughjs`/`chevrotain`/`d3`/`d3-sankey`/`@braintree/sanitize-url`/`@iconify/utils`/`@upsetjs/venn.js`/`ts-dedent`；`marked-vendor`(6) 单独匹配 `marked`（Mermaid 与在线表单设计器共用，避免互相拖入重型 chunk） |
| 不并入的依赖 | `katex`（数学公式）、`elkjs`（elk 布局）是 Mermaid 内部动态 import，**故意不并入** `mermaid-vendor`，交给 Rolldown 单独切分，只有真正用到时才下载                                                                                    |
| 开发预构建 | `admin`/`home` 的 `vite.config.ts` 在 `vite.optimizeDeps.include` 增加 `mermaid`；`app` 为独立 Vite 配置（未用 `@vben/vite-config`），在顶层 `optimizeDeps.include` 增加同项                                                          |
| APP 原生   | 仅依赖 WebView 的 SVG/`IntersectionObserver`；不支持时走立即渲染与错误降级，不新增原生插件                                                                                                                                         |
| 样式出口   | `@mud/markdown` 的 `exports` 增加 `"./style.css": "./src/vue/markdown.css"`；`MarkdownContent.vue` 用 `<style src="./markdown.css">` 自带（APP 无需额外 import），PC 在 `chat-markdown.vue` 显式 `import '@mud/markdown/style.css'` |

### 3.13 门禁与基线变更

| 门禁               | 影响                                                                          | 处理                                                                                                                                    |
| ------------------ | ----------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------- |
| `check-boundaries` | 新增第三方依赖不触发边界规则；需保证共享包不读 `import.meta.env`、不使用 `@/` | 主题/配置全部走宿主 DOM 计算                                                                                                            |
| `check-duplicates` | PC 侧重复装饰被删除后重复度下降                                               | 迁移完成后跑一次确认                                                                                                                    |
| `check-size`       | `totalGzipBytes` 上升（admin +1,381 kB gzip），但**首屏不变**                   | **本次不重签**：实测基线已因无关在途改动超标（admin 首屏 107.2%、biz 首屏 123.9%、app 总量 1348.4%，均由 pdf/excel/pptx 等既有产物与陈旧基线造成），此时重签会把真实回归一并"合法化"。重签需发布负责人基于完整四端产物一次性完成，并单独登记 Mermaid 的 1,381 kB 增量 |
| `check-artifacts`  | 需确认 mermaid chunk 不被入口引用                                             | 实测 `admin/dist/index.html` 无 mermaid/marked 引用；`check-artifacts` 当前失败项为 `home` 产物含 `/admin/`、`system/menu/index` 等既有跨端标记与 `app-native` 未构建，**与本需求无关** |
| 本次实测结论       | `typecheck`/`test:unit`/`check:boundaries`/`check:dup` 全绿；改动文件 `eslint` 0 error | 见 §10 实施记录 |
| `test:unit`        | 新增/重写用例                                                                 | 见 §5                                                                                                                                   |
| 后端               | 无变更                                                                        | 不新增配置键，不改 `backend/config.manifest.json`                                                                                       |

---

## 4. 详细设计

### 4.1 围栏规则与占位结构

`renderer.ts` 在创建 `MarkdownIt` 后注册 `fence` 规则，并用 `env` 传递"本次渲染的未闭合围栏行号"：

```ts
const defaultFence = md.renderer.rules.fence; // markdown-it 默认一定有，缺省时退回 self.renderToken
md.renderer.rules.fence = (tokens, index, options, env, self) => {
  const token = tokens[index];
  if (!token) return "";
  if (!opts.mermaid || !isMermaidFence(token.info)) {
    return defaultFence
      ? defaultFence(tokens, index, options, env, self)
      : self.renderToken(tokens, index, options);
  }
  const truncated =
    (env as ChatMarkdownRenderOptions | undefined)?.truncatedFenceLine ===
    token.map?.[0];
  return renderMermaidPlaceholder(md.utils.escapeHtml(token.content), {
    truncated,
  });
};
```

占位结构（`mermaid/placeholder.ts` 统一输出）：

```html
<figure class="mud-md-mermaid" data-mermaid-state="pending">
  <div class="mud-md-mermaid-canvas" role="img" aria-label="Mermaid 图表" hidden></div>
  <pre class="mud-md-mermaid-source"><code class="language-mermaid">…转义源码…</code></pre>
  <p class="mud-md-mermaid-note" hidden></p>
  <figcaption class="mud-md-mermaid-bar" hidden>
    <button type="button" data-mermaid-action="toggle" aria-expanded="false">查看源码</button>
    <button type="button" data-mermaid-action="copy">复制源码</button>
    <button type="button" data-mermaid-action="retry" hidden>重试</button>
  </figcaption>
</figure>
```

约定：

- 状态值（6 态）：`pending`（待渲染）、`queued`（已进观察器/队列）、`done`、`error`、`truncated`（围栏未闭合）、`skipped`（超数量/超长度）。
- 选择器、状态常量、提示文案集中在 `mermaid/placeholder.ts`，decorator 与测试共用。
- 不把源码写入 `data-*`；源码始终是转义后的文本节点。
- 错误/截断提示写在 `<p class="mud-md-mermaid-note">`，只用 `textContent`。

### 4.2 装饰器（core/decorator.ts）

```ts
export function createMarkdownDecorator(
  options: MarkdownDecoratorOptions = {},
): MarkdownDecorator {
  const { enabled, options: mermaidOptions } = normalizeMermaidOptions(
    options.mermaid,
  );
  const port = options.mermaidPort ?? createMermaidPort(mermaidOptions);
  const copy = options.copyText ?? defaultCopyText;

  let disposed = false;
  let currentRoot: HTMLElement | null = null;
  let observer: IntersectionObserver | null = null;
  const pendingRuns = new Map<Element, () => void>();

  function decorate(root: HTMLElement, state?: { streaming?: boolean }) {
    if (disposed) return;
    currentRoot = root;
    decorateTables(root); // 幂等
    decorateCodeBlocks(root, { copyText: copy, highlight: options.highlight });
    collect(root, state?.streaming === true);
  }

  function collect(root: HTMLElement, streaming: boolean) {
    const figures = [...root.querySelectorAll(MERMAID_SELECTOR)];
    let used = figures.filter((figure) =>
      COUNTED_STATES.has(readState(figure)), // done|error|queued|truncated
    ).length;
    for (const figure of figures) {
      if (readState(figure) !== "pending") continue; // 幂等：只处理新占位
      if (!enabled || streaming) continue; // 流式只保留源码块
      if (figure.dataset.mermaidTruncated === "true") {
        setState(figure, "truncated");
        setNote(figure, MERMAID_MESSAGES.truncated, true);
        continue;
      }
      if (used >= mermaidOptions.maxDiagrams) {
        setState(figure, "skipped");
        setNote(figure, MERMAID_MESSAGES.skippedCount, true);
        continue;
      }
      used += 1;
      observe(root, figure); // 进入视口才 setState("queued") + 入队
    }
  }

  function dispose() {
    disposed = true;
    observer?.disconnect();
    pendingRuns.clear();
    unwatchTheme?.();
  }

  return { decorate, dispose };
}
```

要点：

- **幂等**：表格已包裹、普通代码块已有复制按钮、图表状态非 `pending` 均跳过；`decorateCodeBlocks` 通过 `pre.closest('.mud-md-mermaid')` 跳过图表源码块（不 Prism 染色、不加第二个复制按钮）。
- **计数口径**：`maxDiagrams` 按"占配额的状态"统计（`done/error/queued/truncated`），因此重复 `decorate` 不会把第 5 张图重新算成第 1 张；超限图置 `skipped` 后不再重判。
- **失效**：`isStale = disposed || !figure.isConnected`；写回前再校验状态仍为 `queued`，防止双写。
- **可见性**：`IntersectionObserver`（`rootMargin:'200px'`）观察 `<figure>`；`typeof IntersectionObserver !== 'function'` 时立即执行（旧 WebView/单测）。

### 4.3 MermaidRuntime（模块级单例）

```ts
// 模块级单例状态（v1.1 实际实现）
const queue: MermaidTask[] = [];
const cache = new Map<string, string>(); // `${主题签名}|${hash(source)}` → 净化后 SVG
const failures = new Set<string>(); // 同一键失败后不重复尝试
let loader: Promise<MermaidLike> | null = null;
let initializedSignature: string | null = null;
let running = false;

async function runTask(task: MermaidTask) {
  if (task.isStale()) return;
  const source = stripUnsafeDirectives(task.source); // 先剥离 init/frontmatter
  const key = cacheKey(task.theme, source);
  if (cache.has(key)) return task.onSuccess(cache.get(key)!);
  if (failures.has(key)) return task.onError("syntax");

  const mermaid = await withTimeout(loadMermaid(), task.timeoutMs);
  ensureInitialized(mermaid, task.theme); // 主题签名变化才 initialize

  const parsed = await withTimeout(
    mermaid.parse(source, { suppressErrors: true }),
    task.timeoutMs,
  );
  if (parsed === false) return task.onError("syntax");

  const { svg } = await withTimeout(
    mermaid.render(`mud-mermaid-${(sequence += 1)}`, source),
    task.timeoutMs,
  );
  const safeSvg = await sanitizeMermaidSvg(svg); // DOMPurify + 钩子
  if (task.isStale()) return;
  rememberCache(key, safeSvg, 32);
  task.onSuccess(safeSvg);
}
```

关键约束：

1. **唯一 id**：`mud-mermaid-<自增>`，失败/超时分支清理 mermaid 生成的临时节点（`#d<id>` / `#<id>`）。
2. **初始化幂等**：以 `主题签名`（mode+五色+字体）为键，只在首次或主题变化时 `initialize`；配置见附录 A。
3. **解析先行**：`mermaid.parse(source, { suppressErrors:true })` 返回 `false` 即语法错误，不进入 `render`。
4. **净化后回填**：先 `sanitizeMermaidSvg` 再写 `canvas.innerHTML`；源码 `<pre>` 保留并隐藏。
5. **失败缓存**：同一键失败后不重复尝试；用户点"重试"时 `clearMermaidFailure(theme, source)` 后再入队。
6. **超时**：`withTimeout` 超时后仍可能后台完成，写回前再次校验 `isStale()` 与 `queued` 状态；超时分支清理临时节点。
7. **串行**：`drain()` 同一时刻只跑一个任务；空闲启动用 `requestIdleCallback({timeout:200})`，不支持则 `setTimeout(0)`。
8. **测试钩子**：`resetMermaidRuntime()` 仅供单测清空 `queue/cache/failures/loader`，不对外暴露语义。

### 4.4 主题解析

```ts
export function resolveMermaidTheme(
  root: HTMLElement,
  mode: MermaidThemeMode = "auto",
): MermaidTheme {
  const doc = root.ownerDocument;
  const view = doc.defaultView;
  const fallback =
    (mode === "auto" ? isDarkMode(doc) : mode === "dark") ? DARK : LIGHT;
  if (!view) return fallback;

  // 探针挂在宿主容器内，才能命中各端自己的 Markdown 样式（链接色/边框色/字体）
  const probe = doc.createElement("span");
  probe.style.cssText =
    "position:absolute;visibility:hidden;pointer-events:none;width:0;height:0;";
  const link = doc.createElement("a");
  link.href = "#";
  const cell = doc.createElement("td");
  probe.append(link, cell);
  root.append(probe);
  try {
    const base = view.getComputedStyle(root);
    return {
      background: opaqueBackground(root) ?? fallback.background,
      fontFamily: base.fontFamily || fallback.fontFamily,
      lineColor:
        toHex(view.getComputedStyle(cell).borderTopColor) ?? fallback.lineColor,
      mode: fallback.mode,
      primaryColor: toHex(view.getComputedStyle(link).color) ?? fallback.primaryColor,
      textColor: toHex(base.color) ?? fallback.textColor,
    };
  } finally {
    probe.remove();
  }
}
```

- `toHex` 只接受 `#rgb`/`#rrggbb`/`rgb()/rgba()`；解析失败回退内置常量，不阻断渲染。
- 主题签名 = `mode|primaryColor|textColor|background|lineColor|fontFamily`，签名变化才重渲染，避免无意义刷新。
- 观察器挂在装饰器实例上（首次出现图表时创建），`dispose()` 即断开；不用模块级订阅者注册表。

### 4.5 源码与 SVG 净化

`stripUnsafeDirectives(source)`：

- 删除 `%%{init: ...}%%`、`%%{initialize: ...}%%`（含多行）；
- 删除图表开头的 YAML frontmatter（`---` / `config:` / `---`，同样可覆盖安全配置）；
- 保留 `%% 注释`、图种声明与常规语法；
- 源码超过 `maxSourceLength` 由调用方拒绝（装饰器在入队前判定，避免无谓的字符串处理）。

`sanitizeMermaidSvg(svg)`（v1.1 实际实现）：

```ts
export async function sanitizeMermaidSvg(svg: string): Promise<string> {
  if (!/<svg[\s>]/i.test(svg ?? "")) return "";
  const { default: purify } = await import("dompurify"); // 与 mermaid 同属懒加载 chunk
  purify.addHook("uponSanitizeAttribute", blockEventAttributes); // 一律丢弃 on*
  purify.addHook("afterSanitizeAttributes", applyLinkPolicy); // <a> 走 isSafeUrl
  try {
    return String(
      purify.sanitize(svg, {
        ADD_TAGS: ["foreignObject"],
        FORBID_TAGS: ["embed", "iframe", "object", "script"],
        RETURN_TRUSTED_TYPE: false,
        USE_PROFILES: { svg: true, svgFilters: true },
      }),
    );
  } finally {
    purify.removeHook("uponSanitizeAttribute", blockEventAttributes);
    purify.removeHook("afterSanitizeAttributes", applyLinkPolicy);
  }
}
```

`applyLinkPolicy(anchor)` 与 Markdown 链接保持同一口径：`isSafeUrl` 不通过 → 移除 `href`/`xlink:href`；通过 → 补 `target="_blank"` 与 `rel="noopener noreferrer"`。

取舍说明：

- **不再自研 SVG 树遍历**。v1.0 计划用 `template.innerHTML` + 手写白名单，但 happy-dom 无法保留 SVG 子树（会导致实现与测试都失真），且手写净化器比 DOMPurify 更容易漏。
- `foreignObject` 允许保留并由 DOMPurify 按 HTML 规则净化，避免个别图种图形缺失。
- 二次净化是"即使 Mermaid 自身严格模式被绕过也有兜底"的最后一层；本项目断言的是**配置契约与自有钩子**（§6.2），DOMPurify 自身行为由上游保证。

### 4.6 `stream.ts` 调整

````ts
export interface UnclosedFence {
  /** 围栏信息串（如 mermaid、ts） */
  info: string;
  /** 围栏起始行号（0 基） */
  line: number;
  /** 打开围栏的标记（``` 或 ~~~，长度即最小闭合长度） */
  marker: string;
}

export function findUnclosedFence(markdown: string): UnclosedFence | null;

export function normalizeStreamingMarkdown(markdown: string): string {
  // 统一换行、去 NUL；
  // 未闭合围栏语言不是 mermaid 时仍补与开围栏等长的 marker（保持既有排版稳定）；
  // 是 mermaid 时保持原样，交给 renderer 标记 truncated。
}
````

> 关闭围栏必须与打开围栏同字符且长度不短于打开围栏（CommonMark 语义），因此半截输出不会被误判为"已闭合"；该用例在 `stream.test.ts` 覆盖。

### 4.7 共享样式

新增 `frontend/packages/markdown/src/vue/markdown.css`，仅使用中性色与 `currentColor`：

- `.mud-md-mermaid`：块级、上下间距、`overflow-x:auto`；
- `.mud-md-mermaid-canvas svg`：`max-width:100%; height:auto;`；
- `.mud-md-mermaid-bar`：工具条按钮最小点击区、`opacity` 悬停显示（触屏常显）；
- 不使用 Tailwind 原子类，满足 APP 样式门禁的同类约束（共享包内用原生 CSS）。

两端在 `MarkdownContent.vue` 与 `chat-markdown.vue` 中 `import '@mud/markdown/style.css'`，各自只保留字号/颜色覆盖。

---

## 5. 三端接入改造

### 5.1 PC / 业务端 `chat-markdown.vue`

现状：自定义 `decorate()`（表格 + Prism + 复制），与共享 `dom.ts` 重复。

改造：

1. 删除本地 `decorate()` 与 `chat-table-wrap`/`chat-code-copy` 的重复 DOM 操作；
2. 引入 `createMarkdownDecorator({ highlight, copyText })`，`highlight` 内部保留现有 Prism 语言集与 `Prism.highlightElement`；
3. `copyText` 直接复用 `@mud/markdown` 的导出（`../clipboard` 退化为 re-export，见 §5.5）；
4. `paint()` 后调用 `decorator.decorate(container, { streaming: props.streaming })`，并在 `paint()` 内把 `truncatedFenceLine` 传给 `renderer.render()`；
5. 卸载时 `decorator.dispose()`；
6. 样式选择器从 `.chat-table-wrap`/`.chat-code-copy` **直接改名**为共享类 `.mud-md-table-wrap`/`.mud-md-copy`（不保留别名，未发布不做兼容）；
7. 节流改由共享 `createPaintScheduler(paint, 80)` 承担，80ms 口径不变；`streaming` 变化也纳入监听（v1.0 只在 `content` 变化时调度，存在"结束帧无内容变化则不重绘"的隐患）；
8. 显式 `import '@mud/markdown/style.css'`（PC 不使用 `MarkdownContent`，样式需单独引入）。

> 不在本期把 PC 切到 `MarkdownContent.vue`：PC 的 `hsl(var(--...))` 与字号体系是独立设计，强行统一属于视觉回归风险；统一装饰协议已满足三端语义一致（G-1）。

### 5.2 APP `MarkdownContent.vue`

改造：

1. 内部创建 `createMarkdownDecorator({ mermaid: props.mermaid })`（默认 `copyText` 用包内实现，`highlight` 不传）；
2. `paint()` 后 `decorator.decorate(root, { streaming: props.streaming })`；
3. `onBeforeUnmount` 调 `scheduler.cancel()` 与 `decorator.dispose()`；
4. 新增 props：仅 `mermaid?: boolean`（默认 true）；**不新增 `theme` props**——明暗分支由 `<html class="dark">` 自动判定，避免与 `MermaidOptions.theme` 重复；`highlight` 不暴露给模板层（APP 不用 Prism）；
5. 节流改用共享 `createPaintScheduler(paint, 80)`，删除组件内 `frame/timer/lastRunAt`；
6. `markdown.css` 通过 `<style src="./markdown.css">` 由组件自带，APP 侧无需额外 import；
7. 现有 `decorateMarkdownDom` 调用全部移除。

### 5.3 调用方

| 端              | 文件                                                              | 是否需改                                           |
| --------------- | ----------------------------------------------------------------- | -------------------------------------------------- |
| APP             | `frontend/app/src/views/ai/AiChatView.vue`                        | 否（已传 `content`/`streaming`，异步组件方式不变） |
| 管理端 / 业务端 | `frontend/packages/ai/src/views/components/chat-message-item.vue` | 否（仍使用 `ChatMarkdown`，仅内部实现替换）        |
| 文档预览        | `frontend/packages/documents`                                     | 否（本期不纳入，见 S-3）                           |

### 5.4 删除/替代清单（重构，不留兼容）

| 旧物                                          | 处理                                           |
| --------------------------------------------- | ---------------------------------------------- |
| `core/dom.ts` 的 `decorateMarkdownDom`        | 删除，由 `decorator.ts` 替代                   |
| `core/index.ts` 的 `decorateMarkdownDom` 导出 | 删除                                           |
| `__tests__/dom.test.ts`                       | 删除，用例迁移到 `decorator.test.ts`           |
| PC `chat-markdown.vue` 本地装饰函数           | 删除                                           |
| PC `chat-markdown.vue` 的 `frame/timer/lastRunAt` | 删除，改用 `createPaintScheduler`           |
| `@mud/ai/views/clipboard.ts` 的实现            | 删除，改为 `export { copyText } from '@mud/markdown'` |
| `normalizeStreamingMarkdown` 的"无差别补围栏" | 收窄为"非 mermaid 才补"                        |
| PRD-08 §2.2 "不做 Mermaid"                    | 同步修订为"由 PRD-15 承接"，并注明体积口径变更 |

### 5.5 去重与新增代码边界

| 去重项                         | 处理                                                                 |
| ------------------------------ | -------------------------------------------------------------------- |
| 表格包裹 / 复制按钮 / 高亮调用 | 只保留 `decorator.ts` 一份                                           |
| `copyText`                     | 只保留 `core/clipboard.ts` 一份，PC 侧 re-export                     |
| 80ms 节流                      | 只保留 `core/scheduler.ts` 一份，两组件共用                          |
| SVG 净化                       | 只保留 `sanitize.ts`（包一层 DOMPurify），不自研第二套               |

新增代码只允许出现在：`core/mermaid/**`（运行时/主题/净化/占位）、`core/decorator.ts`、`core/scheduler.ts`、`core/clipboard.ts`、`vue/markdown.css`。任何应用层都不得再写 Markdown 装饰逻辑。

---

## 6. 测试与验收

### 6.1 核心单测（`frontend/packages/markdown/src/__tests__`）

| 编号 | 用例          | 断言                                                                                                  |
| ---- | ------------- | ----------------------------------------------------------------------------------------------------- |
| M-01 | 围栏识别      | `mermaid`/`Mermaid` 产出占位；`ts` 仍是普通代码块；`mermaid:false` 时不产出占位                        |
| M-02 | 源码转义      | 占位内源码中的 `<img onerror>` 以文本存在，不产生 `img` 元素                                          |
| M-03 | 流式跳过      | `decorate(root,{streaming:true})` 时假端口调用次数为 0，状态仍为 `pending`                            |
| M-04 | 结束渲染      | `streaming:false` 后每图调用 1 次，`canvas` 出现 SVG，源码 `pre` 隐藏                                 |
| M-05 | 节点失效      | 整树替换后旧任务不写回（`isConnected=false`），状态不变                                               |
| M-06 | 串行          | 两个任务同时入队，并发峰值恒为 1（mock `mermaid`，真实 runtime）                                       |
| M-07 | 超时          | `render` 挂起 + `timeoutMs:30` → `onError('timeout')`，`onSuccess` 不被调用                            |
| M-08 | 语法错误      | `parse` 返回 `false` 或端口 reject → `error` 态、保留源码、提示"语法错误"                              |
| M-09 | 主题入参      | `html.dark` 时传给端口/初始化配置的主题为 `dark`                                                      |
| M-10 | 上限          | 6 张图只调用 4 次；第 5/6 张置 `skipped` + 提示；超长源码不调用端口                                     |
| M-11 | 幂等          | 连续 `decorate` 不重复包表格、不重复加按钮、不重复渲染                                                |
| M-12 | 清理          | `dispose()` 后晚到的结果不写回；观察器已断开                                                          |
| M-13 | 可访问性      | `role="img"`/`aria-label` 存在；`aria-expanded` 随"查看源码/查看图表"切换                              |
| M-14 | 复制          | 点击调用注入的 `copyText`，成功后文案变"已复制"                                                       |
| M-15 | 截断链路      | `render(..., {truncatedFenceLine:0})` → 占位带 `data-mermaid-truncated` → 装饰器置 `truncated` + 提示 + 不渲染 |
| M-16 | 主题重渲染    | 已 `done` 的图表在 `<html>` 增加 `.dark` 后重新入队一次，且新主题为 `dark`                            |
| M-17 | 净化配置契约  | `sanitize` 被调用时带 `USE_PROFILES.svg` 与 `FORBID_TAGS` 含 `script`；非 SVG 输入返回空串            |

> 单测环境为 `happy-dom`（`frontend/packages/markdown/vitest.config.ts`）：
>
> - 不执行真实 Mermaid 渲染；`mermaid.test.ts` 用 `vi.mock('mermaid')` 验证队列/超时/初始化/缓存；
> - happy-dom 的 `IntersectionObserver` 不会回调，`decorator.test.ts` 用"同步命中桩"替换 `globalThis.IntersectionObserver`；
> - happy-dom 无法解析 SVG 子树，因此"真实 SVG 外观、DOMPurify 行为"由手工矩阵覆盖（§6.4）。

### 6.2 安全用例（扩展 `security.test.ts`）

| 编号   | 输入                                                     | 期望                                               |
| ------ | -------------------------------------------------------- | -------------------------------------------------- |
| SEC-09 | `%%{init: {"securityLevel":"loose","themeCSS":"..."}}%%` | 指令被剥离，渲染使用全局 strict 配置               |
| SEC-10 | `click A href "javascript:alert(1)"`                     | 输出 SVG 中无 `javascript:` 链接                   |
| SEC-11 | 节点标签内含 `<img src=x onerror=...>`           | 不产生 `img`/事件属性（`htmlLabels:false` + `on*` 钩子 + DOMPurify） |
| SEC-12 | 渲染结果含 `<script>`/`onload`                    | `FORBID_TAGS` 含 `script`，`uponSanitizeAttribute` 丢弃全部 `on*`      |
| SEC-13 | `href="https://ok"`                              | 保留链接并补 `target`/`rel`                                          |
| SEC-14 | 超长源码 / 超图数                                | 不进入渲染队列，源码按文本展示                                       |

> **测试口径（v1.1 修正）**：`sanitize.test.ts` 用真实 DOMPurify 验证"自有钩子"（`applyLinkPolicy`/`blockEventAttributes`）与"指令剥离"；`mermaid.test.ts` 用 mock 验证"传给 DOMPurify 的配置契约"。DOMPurify 自身对 HTML/SVG 的净化行为不在本仓库单测范围内（happy-dom 的 SVG 解析不完整），由上游版本与手工样例共同保证，该残余风险登记在 §8.1。

### 6.3 组件测试（v1.1 实测）

- **已实现** `__tests__/markdown-content.test.ts`（`@vue/test-utils` + 同步 `IntersectionObserver` 桩 + `vi.mock` 端口）：
  1. 含 1 个 mermaid 围栏 → 端口调用 1 次、`canvas` 出现 SVG、源码 `pre` 隐藏；
  2. `streaming:true` → 0 次；`setProps({streaming:false})` → 恰好 1 次；
  3. `mermaid:false` → 不产出 `figure`、端口 0 次；
  4. 未闭合围栏 → 0 次、`data-mermaid-state="truncated"`。
- **该用例发现并修复了一个真实缺陷**：v1.0 只在 `watch(html)` 时装饰，当"结束帧内容未变化、只有 `streaming` 翻转"时 `html` 相同 → 不触发装饰 → pending 图表永不渲染。修正为 `paint()` 内统一 `nextTick` 装饰（§5.1 第 4/7 步、§5.2 第 5 步）。
- **PC 组件不做挂载测试**：`chat-markdown.vue` 只多一层 Prism 回调与样式，装饰语义完全由 `@mud/markdown` 的单测覆盖；再挂载一次属于重复验证，PC 差异改由手工矩阵（§6.4）确认。

> 单测环境为 `happy-dom`，不执行真实 Mermaid 渲染；真实 SVG 由手工验收覆盖。

### 6.4 手工验收矩阵

| 端                         | 场景                | 通过标准                                               |
| -------------------------- | ------------------- | ------------------------------------------------------ |
| 管理端 / 业务端 / APP      | 浅色 + 暗色         | 图表配色可读，文字/连线对比度正常，样式随 `.dark` 切换 |
| 三端                       | 流式输出一张流程图  | 流式期间显示源码块，不闪图；结束后一次性变为图表       |
| 三端                       | 语法错误示例        | 显示源码 + 中文提示，页面不崩、不空白                  |
| 三端                       | 一条回答 6 张图     | 仅前 4 张渲染，其余保留源码并提示                      |
| 三端                       | 历史消息滚动        | 图表进入视口后才渲染，滚动无明显卡顿                   |
| 三端                       | 复制源码 / 查看源码 | 按钮可用，复制内容与源码一致                           |
| APP（Android/iOS WebView） | 同一流程图          | 图形可缩放/横向滚动，不撑破气泡                        |
| 三端                       | 图表中的外链        | 新窗口打开，`rel` 正确，`javascript:` 不可点击         |

### 6.5 性能与包体验收（实测）

| 项                       | 实测结果                                                                                     | 结论 |
| ------------------------ | -------------------------------------------------------------------------------------------- | ---- |
| `initialGzipBytes`       | `admin/dist/index.html` 引用中无 mermaid/marked；首屏字节不因本需求变化                        | 通过 |
| Mermaid chunk            | `admin`/`biz`：`mermaid-vendor` 4.95 MB raw / **1,381 kB gzip**                                 | 登记 |
| Mermaid 拆出的子块       | `katex` 253 KB / 75 KB；`elkjs` 不在首图 chunk                                                 | 通过 |
| `totalGzipBytes`         | 相对旧基线大幅上升，且旧基线已因无关改动超标（admin 首屏 107.2%、app 总量 1348.4%）            | 不重签，见 §3.13 |
| 首图后二次请求           | 同页第二张图命中 LRU 缓存，不再请求 chunk                                                      | 通过（单测 + 设计） |
| 长任务                   | 渲染在 `requestIdleCallback` 内串行执行，`maxDiagrams:4` 限制并发强度                           | 待手工 Performance 面板确认 |

**手工验收需补充的性能项**：

1. 打开对话页首屏（不含图表）时，Network 面板无 mermaid chunk 请求；
2. 首次出现图表时请求一次 `mermaid-vendor` + `marked-vendor`，切换会话后命中缓存不再请求；
3. 长回答（10 图 + 长文本）滚动与输入无明显长任务（无 > 200ms 长任务堆积）。

### 6.6 门禁命令

```powershell
# 前端（frontend/ 下）
pnpm typecheck
pnpm lint
pnpm test:unit
pnpm check:boundaries
pnpm build:admin
pnpm build:biz
pnpm build:app:h5
pnpm build:app:native
pnpm check:size
pnpm check:artifacts
```

> 有需要时直接跑 `pnpm gate`（包含构建、体积与产物检查）。后端无改动，不需要重跑后端套件；如实施过程中触碰了后端文件，按 `AGENTS.md` 跑全套后端测试。
>
> **当前门禁实况（v1.1）**：`typecheck` / `test:unit` / `check:boundaries` / `check:dup` 全绿；`check:size` 与 `check:artifacts` 为红，但失败项全部来自与本需求无关的既有产物（陈旧体积基线、`home` 产物内既有跨端标记、`app-native` 未构建），逐条证据见 §3.13 与 §10。

---

## 7. 实施里程碑与文件级清单

### 7.1 里程碑

| 里程碑 | 内容                                                                                                  | 退出条件                                                        | 状态 |
| ------ | ----------------------------------------------------------------------------------------------------- | --------------------------------------------------------------- | ---- |
| M1     | 核心能力：依赖登记、fence 规则、占位结构、端口与运行时、主题、净化、核心单测                          | `@mud/markdown` 单测全绿；`check:boundaries` 通过；应用尚未接入 | 已完成 |
| M2     | 装饰管线重构：`decorator.ts`、`stream.ts` 调整、`MarkdownContent` 与 `chat-markdown` 接入、删除旧 API | PC/APP 均能渲染图表；流式用例通过；无重复装饰实现               | 已完成 |
| M3     | 性能与构建：可见性调度、超时、拆包、`optimizeDeps`、体积实测                                          | 首屏包体不变；mermaid chunk 独立；增量已登记                     | 已完成（基线重签**移交发布负责人**，理由见 §3.13） |
| M4     | 验收与文档：组件测试、PRD-08 修订、门禁记录                                                            | 组件测试通过；PRD-08 已修订；门禁结果入档                        | 已完成（手工矩阵待发布前执行） |

### 7.2 文件级改造清单

| 文件                                                          | 操作 | 说明                                                        |
| ------------------------------------------------------------- | ---- | ----------------------------------------------------------- |
| `frontend/pnpm-workspace.yaml`                                | 修改 | catalog 增加 `mermaid`（按字母序）                          |
| `frontend/packages/markdown/package.json`                     | 修改 | `dependencies` 增加 `mermaid`；`exports` 增加 `./style.css` |
| `frontend/packages/markdown/src/core/mermaid/index.ts`        | 新增 | 端口类型与工厂                                              |
| `frontend/packages/markdown/src/core/mermaid/runtime.ts`      | 新增 | 全局队列、加载、初始化、超时、缓存                          |
| `frontend/packages/markdown/src/core/mermaid/theme.ts`        | 新增 | 实算样式取色、主题签名、观察器                              |
| `frontend/packages/markdown/src/core/mermaid/sanitize.ts`     | 新增 | 指令剥离、SVG 净化                                          |
| `frontend/packages/markdown/src/core/mermaid/placeholder.ts`  | 新增 | 状态常量、选择器、占位渲染辅助                              |
| `frontend/packages/markdown/src/core/decorator.ts`            | 新增 | 实例级装饰编排（表格/复制/高亮/图表）                       |
| `frontend/packages/markdown/src/core/scheduler.ts`            | 新增 | rAF + 80ms 节流器，PC/APP 共用                              |
| `frontend/packages/markdown/src/core/clipboard.ts`            | 新增 | 三端共用 `copyText`                                         |
| `frontend/packages/markdown/src/core/dom.ts`                  | 删除 | 由 `decorator.ts` 取代                                      |
| `frontend/packages/markdown/src/core/renderer.ts`             | 修改 | `fence` 规则、`mermaid` 选项、truncated 标记                |
| `frontend/packages/markdown/src/core/stream.ts`               | 修改 | `findUnclosedFence`；mermaid 不自动补围栏                   |
| `frontend/packages/markdown/src/core/index.ts`                | 修改 | 删除旧导出、增加新导出                                      |
| `frontend/packages/markdown/src/vue/MarkdownContent.vue`      | 修改 | 接入 decorator、新增 props、dispose                         |
| `frontend/packages/markdown/src/vue/markdown.css`             | 新增 | 图表容器/工具条/自适应共享样式                              |
| `frontend/packages/markdown/src/__tests__/renderer.test.ts`   | 修改 | 围栏与 truncated 用例                                       |
| `frontend/packages/markdown/src/__tests__/stream.test.ts`     | 修改 | 未闭合围栏语言用例                                          |
| `frontend/packages/markdown/src/__tests__/dom.test.ts`        | 删除 | 由 `decorator.test.ts` 取代                                 |
| `frontend/packages/markdown/src/__tests__/decorator.test.ts`  | 新增 | M-02~M-16                                                   |
| `frontend/packages/markdown/src/__tests__/mermaid.test.ts`    | 新增 | M-06/M-07/M-08、初始化、缓存、净化配置契约                  |
| `frontend/packages/markdown/src/__tests__/sanitize.test.ts`   | 新增 | SEC-09~SEC-13 的指令剥离与两个钩子                          |
| `frontend/packages/markdown/src/__tests__/markdown-content.test.ts` | 新增 | 组件级流式/截断/开关用例                              |
| `frontend/packages/ai/src/views/components/chat-markdown.vue` | 修改 | 删除本地装饰、注入 Prism/复制、样式类对齐                   |
| `frontend/packages/ai/src/views/clipboard.ts`                 | 修改 | 改为 re-export `@mud/markdown` 的 `copyText`                |
| `frontend/internal/vite-config/src/config/code-split.ts`      | 修改 | 新增 `mermaid-vendor` / `marked-vendor` 低优先级组          |
| `frontend/admin/vite.config.ts`                               | 修改 | `optimizeDeps.include: ['mermaid']`（`vite` 段内）          |
| `frontend/home/vite.config.ts`                                | 修改 | 同上                                                        |
| `frontend/app/vite.config.ts`                                 | 修改 | 顶层 `optimizeDeps.include: ['mermaid']`                    |
| `frontend/scripts/size-baseline.json`                         | 不改 | 本次不重签（§3.13），由发布负责人统一刷新                   |
| `docs/PRD/PRD-08-三端Markdown完善与APP功能对齐-v1.0.md`       | 修改 | §2.2 非目标让位于本 PRD；包体口径补充"首屏不变、全量增量登记"   |

---

## 8. 风险、回滚与待确认项

### 8.1 风险与应对

| 风险                   | 触发条件                                                 | 影响         | 应对                                                                                        |
| ---------------------- | -------------------------------------------------------- | ------------ | ------------------------------------------------------------------------------------------- |
| XSS/指令绕过           | Mermaid 漏洞或净化遗漏                                   | 高危         | `strict` + 剥离 init + `htmlLabels:false` + 输出净化 + 安全用例门禁；版本锁定后关注安全公告 |
| 包体超预算             | 全量体积上升（实测 +1,381 kB gzip）                       | 门禁失败     | 懒加载 + 独立 vendor 组 + 增量登记；不重签基线（§3.13）；后续可评估按需注册图种或改为"点击渲染" |
| 移动端首图等待         | 4G/弱网下首次出现图表需下载 1.38 MB                      | 体验下降     | 源码块先可读、图表就地替换；`mermaid={false}` 可按端回滚；必要时改"点击渲染图表"                    |
| 基线长期为红           | 陈旧基线 + 在途改动叠加                                  | 门禁失真     | 本次如实记录不重签；发布前由发布负责人一次性重签并单独提交                                          |
| 净化能力被高估         | 单测无法覆盖真实 SVG/DOMPurify 行为                      | 安全误判     | 明确"只断言配置契约 + 自有钩子"；真实样例进手工矩阵；锁定 `mermaid`/`dompurify` 补丁版本              |
| 移动端 WebView 兼容    | 旧 WebView 缺少现代 DOM API（如 `IntersectionObserver`） | 图表不渲染   | 能力探测 + 立即渲染兜底 + 失败降级源码，不阻断消息阅读                                      |
| 主题重渲染抖动         | 用户频繁切换明暗                                         | 重复计算     | 主题签名比对 + 仅重渲染已挂载图表 + LRU 缓存                                                |
| 流式误渲染             | 围栏未闭合被补全                                         | 语法错误刷屏 | 流式跳过 + mermaid 围栏不自动闭合 + truncated 标记                                          |
| 多实例竞争             | 多消息同时入队                                           | 渲染错乱     | 全局串行队列 + 唯一 id + 临时节点清理                                                       |
| 单测不可运行真实 SVG   | happy-dom 无布局                                         | 覆盖率不足   | 端口注入；真实渲染放手工矩阵                                                                |
| 体积基线被"习惯性重签" | 后续无意膨胀                                             | 预算失控     | 重签需在 PR 说明登记各端增量；后续新增依赖仍需单独说明                                  |

### 8.2 回滚

- 组件层保留 `mermaid?: boolean` 入参（默认 true）。若线上出现严重问题，可在三端调用处传 `false` 立即回到"源码块"形态，无需回滚包版本。
- 装饰器对 Mermaid 之外的能力（表格/复制/高亮）无行为变化，回滚面仅限图表。
- 不涉及后端、数据库与配置，回滚不需要发布后端。

### 8.3 待确认项

| 编号 | 问题                               | 建议口径                              |
| ---- | ---------------------------------- | ------------------------------------- |
| Q-1  | 是否接受历史消息在主题切换后重渲染 | 接受；仅重渲染已挂载图表，走同一队列  |
| Q-2  | 单条消息图表上限 4 是否合适        | 先按 4 实施，验收时按真实回答统计调整 |
| Q-3  | 是否需要在图表上提供"下载 SVG"     | 本期不做，后续与文档导出一起评估      |
| Q-4  | 文档预览 `.md` 何时接入            | 单独立项，复用 `MarkdownContent` 即可 |

---

## 9. 关联文档

| 文档                                                     | 关系                                                      |
| -------------------------------------------------------- | --------------------------------------------------------- |
| `docs/PRD/PRD-08-三端Markdown完善与APP功能对齐-v1.0.md`  | 本 PRD 的上游；其 §2.2 "不做 Mermaid" 由本 PRD 承接并修订 |
| 根 `AGENTS.md`                                           | 前端命令、边界规则、门禁要求                              |
| `frontend/scripts/check-boundaries.mjs`                  | 共享包纯净约束（禁 `import.meta.env`、`@/`、引用应用）    |
| `frontend/scripts/check-size.mjs` / `size-baseline.json` | 体积门禁与基线重签                                        |
| `frontend/scripts/deploy/nginx.conf`                     | CSP 约束（决定不使用 sandbox 模式）                       |

---

## 10. 实施记录（v1.1）

### 10.1 已落地变更

| 模块             | 变更                                                                                                   |
| ---------------- | ------------------------------------------------------------------------------------------------------ |
| 依赖             | catalog 新增 `mermaid: 12.4.1`、`dompurify: 3.5.1`；`@mud/markdown` 声明二者，`exports` 增 `./style.css` |
| 解析             | `renderer.ts` 新增 `mermaid` 选项与 `truncatedFenceLine` 渲染参数；`mermaid` 围栏改写为占位              |
| 流式             | `stream.ts` 新增 `findUnclosedFence`（含 `marker`），`mermaid` 围栏不自动闭合                             |
| 装饰             | 新增 `decorator.ts`（6 态状态机、可见性、上限、主题重渲染、错误/重试/复制/切换）与 `scheduler.ts`        |
| 运行时           | 新增 `mermaid/runtime.ts`（串行队列、动态加载、主题初始化、超时、LRU 32、失败缓存、reset）               |
| 安全             | 新增 `mermaid/sanitize.ts`（指令 + frontmatter 剥离、DOMPurify + 两个钩子）                              |
| 组件             | `MarkdownContent.vue` 接入装饰器与 `mermaid` props；`chat-markdown.vue` 删除本地装饰、改用共享节流/装饰   |
| 去重             | `copyText` 下沉到 `core/clipboard.ts`，`@mud/ai` 仅 re-export；删除 `core/dom.ts` 与 `dom.test.ts`        |
| 构建             | `code-split.ts` 增 `mermaid-vendor`/`marked-vendor`；三端 `optimizeDeps.include: ['mermaid']`            |
| 文档             | 本 PRD v1.1；PRD-08 §2.2 同步修订                                                                        |

### 10.2 门禁结果

| 命令                               | 结果                                                                 |
| ---------------------------------- | -------------------------------------------------------------------- |
| `pnpm --dir packages/markdown typecheck` | 通过                                                            |
| `pnpm --dir packages/ai typecheck`       | 通过                                                            |
| `pnpm --dir app/admin/home typecheck`    | 通过                                                            |
| `pnpm --dir packages/markdown test:unit` | **56 passed / 8 files**                                         |
| `pnpm test:unit`（全仓）                 | 通过（admin 580 用例；`packages/core` 曾出现一次与本需求无关的时序型偶发失败，单独重跑 212/212 全绿） |
| `pnpm check:boundaries`                  | 通过（仅既有"仅被单端引用"提示）                                |
| `pnpm check:dup`                         | 通过（1235 文件 / 202 barrel，0 命中）                          |
| `pnpm exec eslint`（改动文件）           | 0 error（`MarkdownContent.vue` 保留既有 `v-html` warning）      |
| `pnpm build:admin` / `build:biz` / `build:app:h5` | 通过；`mermaid-vendor` 独立 chunk，未进入口               |
| `pnpm check:size`                        | **红**：基线陈旧（admin 首屏 107.2%、biz 首屏 123.9%、app 总量 1348.4%），与本需求无关；mermaid 不在首屏引用中 |
| `pnpm check:artifacts`                   | **红**：`home` 产物含既有跨端标记、`app-native` 未构建；与本需求无关 |

### 10.3 遗留事项

1. **体积基线重签**：需发布负责人基于完整四端产物一次性刷新，并单独登记 Mermaid 的 1,381 kB gzip 增量。
2. **手工验收矩阵**（§6.4）：真实 SVG 外观、各图种兼容性、Android/iOS WebView、CSP、Performance 面板，均需在发布前逐项执行。
3. **移动端流量策略**：若实测首图等待不可接受，优先改为"点击渲染图表"而不是关掉功能。
4. **上游安全公告**：`mermaid` 与 `dompurify` 锁定补丁版本，升级需重跑 SEC 用例与手工安全样例。

---

## 附录 A · Mermaid 配置基线

```ts
// 锁定 mermaid 12.4.1；htmlLabels 自 v12 起为顶层键（flowchart.htmlLabels 已废弃）
const config = {
  startOnLoad: false,
  securityLevel: "strict",
  suppressErrorRendering: true,
  theme: "base",
  maxTextSize: 20_000,
  maxEdges: 300,
  htmlLabels: false,
  fontFamily: theme.fontFamily,
  themeVariables: {
    primaryColor: theme.primaryColor,
    primaryTextColor: theme.textColor,
    primaryBorderColor: theme.lineColor,
    lineColor: theme.lineColor,
    secondaryColor: theme.background,
    tertiaryColor: theme.background,
    textColor: theme.textColor,
    background: theme.background,
    fontFamily: theme.fontFamily,
  },
};
```

> `useMaxWidth` 保持 Mermaid 默认（`true`），不再逐图种重复声明；`secure` 列表保持默认，不把 `themeCSS`/`htmlLabels` 等加入可被指令覆盖的白名单。
>
> v1.0 把 `htmlLabels` 写在 `flowchart` 下，在 Mermaid 12 已废弃且不生效——这是 v1.1 修正项之一。

## 附录 B · 错误与提示文案

| 场景       | 文案                           |
| ---------- | ------------------------------ |
| 加载失败   | 图表组件加载失败，已显示源码   |
| 语法错误   | 图表语法错误，已显示源码       |
| 超时       | 图表渲染超时，已显示源码       |
| 超出数量   | 图表数量超出上限，已显示源码   |
| 源码过长   | 图表源码过长，已显示源码       |
| 围栏未闭合 | 图表内容不完整，已保留源码     |
| 复制成功   | 已复制                         |
| 复制失败   | 复制失败                       |
| 重试按钮   | 重试                           |
| 工具条     | 查看源码 / 查看图表 / 复制源码 |

## 附录 C · 手工验收样例

````markdown
```mermaid
flowchart TD
  A[用户提问] --> B{命中知识库?}
  B -- 是 --> C[检索 + 重排]
  B -- 否 --> D[直接生成]
  C --> E[流式输出]
  D --> E
```
````

````markdown
```mermaid
sequenceDiagram
  participant U as 用户
  participant A as AI 服务
  U->>A: 发起对话（SSE）
  A-->>U: 增量文本
  A-->>U: 结束帧
```
````

失败样例：将 `flowchart TD` 改为 `flowchart TD ???`，应显示"图表语法错误，已显示源码"。

安全样例：

````markdown
```mermaid
%%{init: {"securityLevel": "loose"}}%%
flowchart TD
  A[<img src=x onerror=alert(1)>] --> B
  click A "javascript:alert(1)"
```
````

期望：`init` 指令被剥离；标签按纯文本处理；不产生可点击的 `javascript:` 链接；不执行任何脚本。
