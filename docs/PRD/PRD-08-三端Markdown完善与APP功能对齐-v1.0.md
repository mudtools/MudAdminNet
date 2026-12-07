# PRD-08 · 前端三端 Markdown 完善、APP 功能对齐与视觉打磨方案

| 项 | 内容 |
|---|---|
| 文档版本 | v1.2（M0–M4 已实施） |
| 编制角色 | 高级程序员 + 前端工程师（PC / 业务端 / 移动端三端联合视角） |
| 编制日期 | 2026-12-06 |
| 适用代码 | `frontend/packages/{core,ai,contracts,styles}`、`frontend/packages/markdown`（新建）、`frontend/admin/src/views/ai`、`frontend/home/src/views/ai`、`frontend/app/src/views/ai`、`frontend/scripts/check-boundaries.mjs`、`frontend/pnpm-workspace.yaml` |
| 上游依据 | 《需求说明 05 · AI》v1.0、《需求说明 06 · AI 知识库》v1.0、`docs/PRD/PRD-07-知识库缺陷修复与库内问答-v1.0.md`、`docs/PRD/AI能力完善方案.md`、上一轮 AI 对话三端产品评审结论 |
| 文档定位 | 承接上一轮评审中"未纳入本轮"的三类事项：三端 Markdown 能力完善、APP 功能对齐、视觉打磨；给出可直接拆任务的前端架构与实施口径 |
| 不在本文 | 后端检索/模型/配额/会话存储改造；知识库治理（上传、索引、授权）重构；国际化词条全量梳理；PC 端信息架构级改版 |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-06 | 首版：Markdown 统一渲染包设计、APP 10 项能力对齐、三端视觉打磨、测试与门禁、分阶段实施与文件级改造清单 | 高级程序员 / 前端工程师 |
| v1.1 | 2026-12-06 | 补充 M0–M3 实施记录、偏差登记与门禁结果 | 前端工程师 |
| v1.2 | 2026-12-06 | 补齐 M4（PC 头部信息分层、`lg` 断点 Drawer、消息区状态条、业务端 `Modal.confirm`、PC 渲染器迁移）；修正 APP 上下文用量口径；回填 M4 单测、门禁与偏差 | 高级程序员 / 前端工程师 |
| v1.3 | 2026-12-06 | OA-09 按轻量入口落地（知识库「就本库提问」→ AI 页带库作用域）；同步 PRD-07 §3.2 移动端口径；补 APP 两条用例 | 产品经理 / 前端工程师 |

> **结论先行**
> 1. APP 不能复用 `@mud/ai` 的 Markdown 实现：`@antdv-next/x-markdown` 与 `antdv-next` 都在 `check-boundaries.mjs` 的 `pcPackages` 禁止清单内。
> 2. 推荐新建无 UI 依赖的 `@mud/markdown` 包（`markdown-it` + 自定义安全策略），APP 先接入，PC/业务端在能力对齐后迁移，最终收敛为一套渲染语义。
> 3. APP 的 10 项功能缺口全部可复用现有 `@mud/core/ai` 状态机与现网接口，**本期不需要后端改动、不新增配置键、不新增权限码**。
> 4. APP 知识库内问答原与 PRD-07 §3.2"APP 保持只读浏览"的结论冲突；**v1.3 已用「跳转 AI 对话 + 库作用域」的轻量入口落地 OA-09**，只读浏览的结论同步收窄为"不做治理与页内嵌会话"。
> 5. v1.2 已按 Q-4 的推荐口径完成 M4：PC/业务端 `chat-markdown` 切换到 `@mud/markdown`，`@mud/ai` 不再依赖 `@antdv-next/x-markdown`（admin 更新日志页仍在用，catalog 条目保留）。

---

## 1. 背景与现状

### 1.1 触发输入

上一轮三端 AI 对话评审已完成 P0/P1 修复与 P2 收敛，仍有三类事项未实施：

| 类别 | 未实施内容 | 原因 |
|---|---|---|
| Markdown | APP 纯文本渲染；PC/业务端与 APP 渲染语义分裂 | APP 引入渲染器涉及包体与边界决策 |
| APP 功能 | 附件回显、文档提案、保存文档、思考过程、模型切换、降级提示、上下文用量、引用回跳、知识库内提问 | 属于功能补齐，不是缺陷修复 |
| 视觉打磨 | PC 头部信息密度、中等屏侧栏断层、业务端原生确认框、APP 排版细节 | 涉及设计决策与回归面 |

### 1.2 代码事实盘点

| 能力 | 管理端 / 业务端 | APP | 证据 |
|---|---|---|---|
| Markdown 渲染 | `@antdv-next/x-markdown` 异步加载 + Prism 高亮 + 代码块复制 | 纯文本 `white-space: pre-wrap` | `packages/ai/src/views/components/chat-markdown.vue`、`app/src/views/ai/AiChatView.vue` |
| 代码块复制 | hover / focus 显示复制按钮，80ms 节流装饰 | 无 | 同上 |
| 表格 | x-markdown 渲染；`extractMarkdownTables` 支持保存为 xlsx | 纯文本，无法阅读 | `packages/ai/src/views/markdown-tables.ts` |
| 附件回显 | 图片缩略图（本轮已加发送后 URL 缓存）+ 文件标签 | 仅输入区可见，发送后气泡不展示 | `packages/ai/src/views/ai-dialog.vue`、`app/src/views/ai/AiChatView.vue` |
| 文档提案（pendingAction） | 确认 / 取消卡片 | 无入口，模型提案后用户无操作路径 | `packages/core/src/ai/chat.ts`、`packages/ai/src/views/ai-dialog.vue` |
| 保存为文档 | 标题 + 格式（docx/xlsx） | 无 | `packages/ai/src/views/components/document-save-dialog.vue` |
| 模型切换 | 头部下拉 + 二次确认 + 偏好记忆 | 无入口，仅跟随配置默认 | `packages/ai/src/views/components/chat-header.vue` |
| 降级提示 | 使用 `degradedFrom` 展示"已降级" | 无 | 同上 |
| 上下文用量 | 输入区上方用量条 + 压缩标记 | 无 | `packages/ai/src/views/ai-dialog.vue` |
| 思考过程 | 气泡内折叠展示 `reasoning` | 不渲染（core 已产出） | `packages/ai/src/views/components/chat-message-item.vue` |
| 引用 | 弹窗、复制片段、跳知识库、按权限下载 | 底部弹层，仅复制片段 | `packages/ai/src/views/components/chat-citation-modal.vue`、`app/src/views/ai/AiChatView.vue` |
| 知识库作用域问答 | 管理端详情抽屉、业务端库内面板 | 无内嵌会话；v1.3 起库详情有「就本库提问」跳 AI 页并带库作用域 | `packages/ai/src/views/ai-knowledge-browser.vue`、`app/src/views/ai/KnowledgeView.vue` |

### 1.3 已完成基线（不在本文重复实施）

- `useAiChat` 已具备 `newSession / clear / switchModel / switchAgent / switchScope / regenerate / editResend / pendingAction / contextUsage / recommendations / degradedFrom / reasoning` 全量状态能力。
- 本轮已修复：新会话不再删除历史、清空需二次确认、PC 错误横幅、仅最后一条回答可重新生成、图片缩略图缓存、切换模型保留历史。
- 本轮已处理 P2：会话列表错误态与重试、历史打开竞态、编辑回车输入法保护、流式点击反馈、零产出停止保留可重试占位、侧栏删除键盘可见、APP 高度与安全区、`aria-live` 流式静默、工具标签仅管理员可见。

### 1.4 架构约束（决定方案形态）

以下约束来自 `frontend/scripts/check-boundaries.mjs` 与 `AGENTS.md`，是方案必须满足的硬条件：

| 约束 | 内容 | 对本方案的影响 |
|---|---|---|
| PC 包隔离 | APP 禁止 import `@mud/ai`、`@mud/ui`、`antdv-next`、`@antdv-next/x-markdown`、`@mud/shell`、`@mud/workflow/views` | Markdown 渲染器必须独立成包，不能从 `@mud/ai` 导出 |
| 共享包纯净化 | 共享包禁止读 `import.meta.env`、禁止 `@/` 别名、禁止引用应用 | 新包只做解析/渲染，不读环境 |
| APP 样式门禁 | `app/src/**/*.vue` 禁止 Tailwind 原子类，必须语义类 + `--mud-*` token | APP 侧新增 UI 一律语义类；共享包内用原生 CSS |
| 依赖显式声明 | 引用共享包必须在 `package.json` 声明，且出口必须存在于 `exports` | 新包需被 APP 与 `@mud/ai` 分别声明 |
| 包自动发现 | `packages/*/package.json` 自动进入边界图 | 不需要改 `check-boundaries.mjs` 白名单 |
| 单测门禁 | 根 `pnpm typecheck / lint / test:unit` 递归执行 | 新包必须自带 `typecheck`、`test:unit` 脚本 |

---

## 2. 目标与非目标

### 2.1 目标与衡量口径

| 编号 | 目标 | 可衡量口径 |
|---|---|---|
| G-1 | 三端 Markdown 语义一致 | 同一份 Markdown 在三端渲染出的块级结构（标题/列表/表格/代码/链接）一致；安全用例 100% 通过 |
| G-2 | APP 会话内能力对齐 PC | OA-01~OA-08 全部有入口、有空态、有失败提示，并通过对应用例 |
| G-3 | 零后端改动 | 不新增接口、配置键、权限码；仅复用现网端点 |
| G-4 | 包体可控 | APP 首屏 JS 增量 ≤ 30KB gzip；Markdown 渲染器延迟加载，不阻塞首屏 |
| G-5 | 视觉一致可验收 | PC 头部信息分层、中屏不再出现 160px 横条侧栏；APP 无空白区、无溢出、暗色可读 |
| G-6 | 门禁全绿 | `pnpm typecheck`、`pnpm lint`、`pnpm test:unit`、`pnpm check:boundaries` 通过；新增安全用例纳入 `test:unit` |

### 2.2 非目标

- 不在 APP 引入 `antdv-next`/`x-markdown`（破坏边界，且包体不可接受）。
- 不做 LaTeX、脚注、任务列表等扩展语法；本期只承诺 CommonMark + 表格 + 围栏代码 + 自动链接。
  **Mermaid 图表已由 [PRD-15](PRD-15-三端Mermaid图表渲染引入与Markdown渲染管线重构-v1.0.md) 承接并实施**（2026-12-07）：`@mud/markdown` 新增 `mermaid` 围栏占位 + 实例级装饰器 + 运行时懒加载，PC/APP 自动获得图表能力（占位与降级文案沿用 PRD-15）。
  > 体积口径变更：PRD-08 G-4 只约束"首屏增量 ≤ 30KB gzip"，Mermaid 位于异步 chunk（实测 `mermaid-vendor` 1,381 kB gzip），不进入首屏；全量体积增量按 PRD-15 §3.9 登记，`check-size` 基线不随本次重签。
- 不做 Markdown 编辑/富文本排版，只做只读渲染。
- 不做 APP 知识库治理（上传、索引、授权），仅复用只读浏览与问答。
- 不做三端 i18n 全量迁移；新增文案先随各端现有中文习惯落地。
- 不修改 `MafAiChatClient`、检索链路、会话存储与配额策略。

---

## 3. 总体方案

### 3.1 能力分层

```text
┌──────────────────────────────────────────────────────────────┐
│ 应用层                                                        │
│  admin / home ──► @mud/ai/views（antdv 组件）                  │
│  app ──────────► app/src/views/ai（Vant + 语义类）             │
└───────────────┬──────────────────────────────┬───────────────┘
                │                              │
┌───────────────▼──────────────┐  ┌────────────▼───────────────┐
│ @mud/ai（PC 视图层）          │  │ @mud/markdown/vue          │
│ 对话壳、头部、侧栏、气泡      │  │ 无 UI 库的 MarkdownContent │
└───────────────┬──────────────┘  └────────────┬───────────────┘
                │                              │
                └──────────────┬───────────────┘
                               ▼
                  ┌────────────────────────────┐
                  │ @mud/markdown（纯 TS 核心） │
                  │ 解析、安全策略、表格抽取、  │
                  │ 代码块装饰、标题推导        │
                  └────────────────────────────┘
                               ▲
                  ┌────────────┴────────────┐
                  │ @mud/core/ai（状态机）   │
                  │ 会话、附件、提案、引用   │
                  └─────────────────────────┘
```

### 3.2 关键决策

| 编号 | 决策 | 结论 | 理由 |
|---|---|---|---|
| D-1 | Markdown 渲染器选型 | 新建 `@mud/markdown`，基于 `markdown-it` | 满足边界；解析与 UI 解耦；三端可共享安全策略与测试 |
| D-2 | 是否保留 x-markdown | PC 先保留，M4 已迁移并从 `@mud/ai` 删除 | 降低 PC 回归面；先让 APP 获得能力，再统一（v1.2 已完成） |
| D-3 | HTML 策略 | `html: false`，禁用原始 HTML，不做 DOMPurify 运行时依赖 | AI 输出不应注入 HTML；禁用后无需额外净化器，减少包体与攻击面 |
| D-4 | 图片策略 | 默认不加载远程图片，降级为链接 + alt 文本 | 防止 AI 输出通过图片 URL 泄露上下文/追踪；PC 迁移时统一 |
| D-5 | 外链打开 | `target="_blank" rel="noopener noreferrer"`；原生端先 `window.open`，是否引入 `@capacitor/browser` 由产品评审 | 现有 Capacitor 依赖中无 browser 插件，避免未经评审新增原生依赖 |
| D-6 | 知识库内问答 | 不做页内嵌会话，改为跳转 AI 页并带库作用域（v1.3 已实施） | 页内会话会引入第二套作用域面板与历史侧栏，与只读浏览冲突；跳转复用现网链路，零后端改造 |

### 3.3 实施里程碑

| 里程碑 | 内容 | 退出条件 |
|---|---|---|
| M0 | 新包骨架、依赖登记、安全规则与用例 | 新包单测通过；`check:boundaries` 通过；APP 可 import 但不接入 UI |
| M1 | APP Markdown 渲染（OA-01） | APP 对话可渲染表格/代码/链接；安全用例全绿；首屏包体达标 |
| M2 | APP 会话内能力（OA-02~OA-07、OA-10） | 附件、提案、保存、思考、模型、降级、用量、历史过滤全部可用 |
| M3 | APP 知识域与视觉打磨（OA-08、OA-09、§6.4） | 引用可回跳；库详情「就本库提问」跳 AI 页（v1.3）；视觉验收矩阵通过 |
| M4 | PC/业务端视觉与渲染器统一（§6.1~§6.3、MD-06） | 头部/断点/确认框改造完成；x-markdown 迁移验收通过后删除依赖（v1.2 已完成） |

---

## 4. Markdown 完善方案

### 4.1 选型对比

| 方案 | 可行性 | 结论 |
|---|---|---|
| A. APP 直接依赖 `@antdv-next/x-markdown` | 被边界门禁禁止（`pcPackages`），且会把 antdv 生态带入移动端 | 否决 |
| B. 新建 `@mud/markdown`（`markdown-it` 核心 + 可选 Vue 组件） | 共享包纯净化、APP 可用、PC 可迁移 | **采用** |
| C. 放进 `@mud/foundation` | 技术上可行，但解析器与文档/加密等基础能力混装，且 `exports` 与 tree-shaking 边界不清晰 | 否决 |

### 4.2 `@mud/markdown` 包设计

```text
frontend/packages/markdown/
├── package.json          # exports: "." 与 "./vue"
├── tsconfig.json         # extends ../../internal/tsconfig/library.json
├── vitest.config.ts      # happy-dom
└── src/
    ├── core/
    │   ├── index.ts          # 公共出口
    │   ├── renderer.ts       # markdown-it 实例与 render()
    │   ├── url-policy.ts     # 链接/图片协议白名单
    │   ├── tables.ts         # extractMarkdownTables（自 @mud/ai 迁移）
    │   ├── dom.ts            # 代码块复制按钮装饰、表格滚动容器包装
    │   └── stream.ts         # 流式文本归一化（未闭合围栏、尾随表格）
    ├── vue/
    │   ├── index.ts             # 组件出口
    │   └── MarkdownContent.vue  # 无 UI 库，语义类 + scoped CSS
    └── __tests__/
        ├── renderer.test.ts
        ├── security.test.ts
        ├── tables.test.ts
        └── title.test.ts
```

`package.json` 关键字段：

```json
{
  "name": "@mud/markdown",
  "exports": {
    ".": { "types": "./src/core/index.ts", "default": "./src/core/index.ts" },
    "./vue": { "types": "./src/vue/index.ts", "default": "./src/vue/index.ts" }
  },
  "dependencies": {
    "markdown-it": "catalog:",
    "vue": "catalog:"
  },
  "devDependencies": {
    "@types/markdown-it": "catalog:",
    "@vitejs/plugin-vue": "catalog:",
    "@vue/test-utils": "catalog:",
    "happy-dom": "catalog:",
    "typescript": "catalog:",
    "vite": "catalog:",
    "vitest": "catalog:",
    "vue-tsc": "catalog:"
  }
}
```

核心 API：

```ts
// @mud/markdown
export interface ChatMarkdownOptions {
  /** 是否把单个换行渲染为 <br>（对话场景默认 true） */
  breaks?: boolean;
  /** 外链是否新窗口打开，默认 true */
  openLinksInNewTab?: boolean;
  /** 是否允许远程图片，默认 false */
  allowRemoteImages?: boolean;
}

export function createChatMarkdown(options?: ChatMarkdownOptions): {
  render(markdown: string): string;
};

export function renderChatMarkdown(markdown: string): string;

export interface MarkdownTable {
  /** 与后端 DocumentGenerateSheetBo 同名同形 */
  sheetName: string;
  headers: string[];
  rows: string[][];
}

export function extractMarkdownTables(markdown: string): MarkdownTable[];

/** 给已渲染容器补代码块复制按钮、表格横向滚动容器；幂等 */
export function decorateMarkdownDom(root: HTMLElement): void;
```

`@mud/markdown/vue` 导出 `<MarkdownContent :content :streaming>`，内部：

- 用 `v-html` 承载受控渲染结果（HTML 已在解析层禁用）；
- `watch(content)` 合并到 `requestAnimationFrame` + 80ms 节流，流式结束立即补一次；
- 挂载/更新后调用 `decorateMarkdownDom`；
- 样式全部使用 `--mud-*` token，不依赖 Tailwind。

### 4.3 渲染协议

| 规则 | 取值 | 说明 |
|---|---|---|
| 解析器 | `markdown-it`，`html: false` | 原始 HTML 一律转义为文本 |
| 换行 | `breaks: true` | 对话文本更符合用户预期；PC 迁移时统一 |
| 链接 | `linkify: true` | 自动识别 URL |
| 表格 | 默认开启 | 与 `extractMarkdownTables` 口径一致 |
| 代码围栏 | 默认开启 | 语言 class 保留为 `language-xxx` |
| 标题 | 保留 `#`~`######` | 气泡内降级为紧凑字号，不抢正文层级 |
| 图片 | 默认禁用远程加载 | 输出 `alt` 文本 + 可点击链接（D-4） |
| 链接协议 | 仅 `http:`、`https:`、`mailto:` | `javascript:`、`data:`、`vbscript:`、`file:` 一律丢弃 href |
| 外链属性 | `target="_blank"` + `rel="noopener noreferrer"` | 防钓鱼与 `window.opener` 利用 |
| 内联样式/脚本 | 禁止 | 不渲染 `style`、`script`、`iframe`、`object` |

### 4.4 安全模型

安全由三层构成，缺一不可：

1. **解析层**：`html: false`，任何 `<script>`、`<img onerror>` 作为文本输出。
2. **协议层**：`validateLink` 白名单（仅 http/https/mailto），覆盖 Markdown 链接与自动链接。
3. **渲染层**：图片默认不加载；外链统一加 `rel`；不使用 `v-html` 渲染未经本包处理的内容。

安全用例（必须全部纳入 `@mud/markdown` 单测）：

| 用例 | 输入 | 期望 |
|---|---|---|
| SEC-01 | `<script>alert(1)</script>` | 输出转义文本，不含 `<script>` |
| SEC-02 | `![x](javascript:alert(1))` | 不生成可点击 `javascript:` href，降级为 alt |
| SEC-03 | `[x](javascript:alert(1))` | href 被丢弃，渲染为纯文本 |
| SEC-04 | `[x](https://a.com)` | `target="_blank"` 且 `rel="noopener noreferrer"` |
| SEC-05 | `<img src=x onerror=alert(1)>` | 作为文本输出，不产生 img 元素 |
| SEC-06 | `[x](data:text/html;base64,...)` | href 被丢弃 |
| SEC-07 | 远程图片 `![x](https://a.com/x.png)` | 默认不生成 `<img>`，输出 alt + 链接 |
| SEC-08 | 未闭合代码围栏（流式） | 不抛错，按普通代码块渲染 |

### 4.5 流式与性能

| 关注点 | 方案 |
|---|---|
| 逐 token 重渲染 | `MarkdownContent` 内 rAF + 80ms 节流；结束帧同步补渲染 |
| 长文本 | 单条内容超过 100,000 字符时截断预览并提示"内容过长，已截断显示"，避免主线程长时间解析 |
| 首屏包体 | 渲染器通过动态 `import()` 加载；对话页首屏不加载 Markdown 代码 |
| 代码高亮 | APP 首期不做 Prism 语法着色，仅保留等宽字体与语言标签；PC 保留 Prism。后续如需要，按语言动态加载 |
| 表格 | 外层容器 `overflow-x: auto`，表头 `position: sticky`，窄屏可横向滚动 |
| 复制 | 优先 `navigator.clipboard`，失败回退 `textarea + execCommand`（复用现有剪贴板工具） |

### 4.6 三端落地

**APP（M1）**

- `AiChatView` 助手气泡改用 `<MarkdownContent>`；用户气泡保持纯文本。
- 错误提示、停止态、思考过程仍使用原有语义类，不与 Markdown 样式混用。
- 移除气泡 `white-space: pre-wrap` 的正文规则，改为组件根节点控制。

**PC / 业务端（M4，已实施）**

- 阶段一：`extractMarkdownTables`、`deriveDocumentTitle`、代码复制装饰已迁到共享包，双份实现消除。
- 阶段二：`chat-markdown.vue` 已切换到 `@mud/markdown`（组件内复用同一 `createChatMarkdown` 实例 + `normalizeStreamingMarkdown`），保留 Prism 高亮、代码复制与表格横向滚动；解析按 80ms 节流，流式结束后补一次。
- 阶段三：`@mud/ai` 已删除 `@antdv-next/x-markdown` 依赖与三段主题 CSS 引入；`pnpm-workspace.yaml` 的 catalog 条目**保留**——`admin/src/views/_core/changelog/index.vue` 仍在消费，未到"确认无其他消费方"的删除条件。
- 主题适配：不再依赖 x-markdown 的 light/dark 主题类，改为读取设计 token（`--foreground` / `--border` / `--accent` / `--primary`），浅色/深色自动跟随；`AiDialogPlatform.isDark` 随之删除。

一致性清单（迁移验收）：

| 项 | 验收标准 |
|---|---|
| 代码高亮 | 支持 bash/csharp/java/json/python/sql/typescript/yaml，token 配色与现状一致 |
| 复制按钮 | hover/focus 可见；触屏设备常驻；文案"复制/已复制/复制失败" |
| 表格 | 与现有 `extractMarkdownTables` 逐行一致；保存 xlsx 结果不变 |
| 引用/推荐 | 引用弹窗、推荐问题、保存文档不受影响 |
| 流式性能 | 相同 5,000 字回答下，滚动与输入不卡顿；CPU 占用不高于现状 |
| 安全 | SEC-01~SEC-08 全绿；PC 与 APP 使用同一套用例 |

### 4.7 工具函数迁移

| 现有位置 | 目标位置 | 说明 |
|---|---|---|
| `packages/ai/src/views/markdown-tables.ts` | `@mud/markdown` `extractMarkdownTables` | 测试用例随迁；`@mud/ai` 改为直接引用 |
| `packages/ai/src/views/markdown-tables.test.ts` | `packages/markdown/src/__tests__/tables.test.ts` | 保持用例等价 |
| `ai-dialog.vue` 内 `deriveDocumentTitle` | `@mud/core/ai` `document-title.ts` | PC/APP 保存文档共用 |
| `ai-dialog.vue` 内 `uploadedUrls` + `attachmentUrl` | `@mud/core/ai` `useSentAttachmentUrls` | PC/APP 附件回显共用 |
| `ai-dialog.vue` 内 `visibleSessions` 过滤 | `@mud/core/ai` `selectVisibleSessions` | PC/APP 历史作用域过滤共用 |

### 4.8 验收口径

- `@mud/markdown` 单测覆盖：SEC-01~08、表格抽取、标题推导、流式归一化、链接属性。
- APP 视图用例：渲染表格/代码块/链接、复制按钮点击、超长文本截断提示。
- 包体：`pnpm build:app:h5` 后对比首屏 chunk，增量 ≤ 30KB gzip；Markdown 渲染器在独立 chunk 中。
- PC 迁移：截图对比 + 上表一致性清单逐项签字。

---

## 5. APP 功能对齐

### 5.0 复用边界与"零后端改动"

所有能力均复用现网接口与 `@mud/core/ai` 状态机：

| 能力 | 复用接口 | 复用状态 |
|---|---|---|
| 配置/模型 | `GET /ai/chat/config` | `config.models` |
| 流式对话 | `POST /ai/chat/stream` | `useAiChat.send / stop / regenerate` |
| 会话/轮次 | 会话 CRUD、`GET .../turns`、`GET .../context-usage` | `useAiSessions`、`contextUsage` |
| 文档提案 | 工具动作确认/取消 | `pendingAction`、`confirmPendingAction`、`cancelPendingAction` |
| 保存文档 | 文档生成接口 | `generateDocument`（`createAiApi` 已封装） |
| 引用 | 会话轮次中的 citations | `messages[].citations` |
| 附件 | 上传、同意撤销 | `useAiAttachments`、`consent` |
| 知识库 | 目录/文档/详情 | `@mud/documents` 或知识库 API（APP 已依赖） |

**无需** backend / `config.manifest.json` / 种子数据 / 权限码变更。

### 5.1 OA-01 Markdown 渲染

- 现状：APP 纯文本。
- 方案：`<MarkdownContent>` + 代码块复制 + 表格横向滚动 + 外链新窗口 + 长文截断。
- 触点：`app/src/views/ai/AiChatView.vue`、`packages/markdown/**`、`packages/styles/src/mobile.css`。
- 验收：表格、代码块、列表、链接、粗体在 375px 宽度下不溢出；暗色可读；复制成功有反馈。

### 5.2 OA-02 附件气泡回显

- 现状：附件只在输入区展示，发送后气泡无附件信息。
- 方案：
  - `@mud/core/ai` 新增 `useSentAttachmentUrls`：`remember(items)`、`urlOf(ossId)`、`clear()`。
  - 发送成功后先缓存 URL，再清空输入区；气泡渲染图片缩略图（可点开预览）/ 文件卡片（名称、大小）。
  - 历史会话无本地 URL 时降级为文件卡片，不显示破图。
- 触点：`app/src/views/ai/AiChatView.vue`、`packages/core/src/ai/sent-attachments.ts`、`packages/ai/src/views/ai-dialog.vue`（改为共用）。
- 验收：发送图片后回答结束缩略图仍在；重开历史会话不出现空图；点击图片打开预览。

### 5.3 OA-03 文档提案确认

- 现状：APP 不渲染 `pendingAction`，模型提案后无操作入口。
- 方案：
  - 输入区上方常驻提案卡：标题、格式（Word/Excel）、摘要、`确认生成` / `取消`。
  - 确认调用 `confirmPendingAction()`，成功后 Toast + "查看文档"动作；失败按错误码提示（无权限/已失效/网络）。
  - 请求中禁用双按钮，防重复提交。
- 触点：`app/src/views/ai/AiChatView.vue`。
- 验收：提案可确认/取消；成功后跳转文档详情；失败不丢失对话；双端行为与 PC 一致。

### 5.4 OA-04 保存为文档

- 现状：APP 无入口。
- 方案：
  - 助手气泡操作区新增"存为文档"（仅 `document:document:upload` 权限可见）。
  - 打开底部 Sheet：标题（`deriveDocumentTitle` 预填）、格式（docx / xlsx；无表格时 xlsx 禁用并提示）、提交。
  - 成功后 Toast + "查看文档"；失败保留 Sheet 并提示。
- 触点：`app/src/views/ai/AiChatView.vue`、`packages/core/src/ai/document-title.ts`、`packages/markdown`（表格抽取）。
- 验收：docx/xlsx 均可生成；无权限不显示入口；无表格时 xlsx 明确禁用原因。

### 5.5 OA-05 思考过程

- 现状：`reasoning` 未渲染。
- 方案：气泡内"思考过程"折叠区；流式中自动展开，结束默认收起；用户手动展开后本轮不再自动收起；无 `reasoning` 不渲染。
- 触点：`app/src/views/ai/AiChatView.vue`。
- 验收：推理模型显示、普通模型不显示；长思考可滚动；不参与复制正文。

### 5.6 OA-06 模型切换与降级提示

- 现状：无模型入口、无降级提示。
- 方案：
  - 顶部工具栏增加模型入口（`config.models.length > 1` 时显示），ActionSheet 列出模型并标注"视觉"。
  - 切换前确认："切换模型将开始新会话，历史会话仍会保留"；确认后 `switchModel` + 刷新会话列表。
  - `degradedFrom` 非空时显示"模型调用失败，已降级到 X"提示条。
- 触点：`app/src/views/ai/AiChatView.vue`。
- 验收：切换后新会话生效、旧历史可回看；降级提示可关闭且不重复弹出。

### 5.7 OA-07 上下文用量

- 现状：无展示。
- 方案：工具栏胶囊展示百分比；点击弹出已用/上限/剩余；≥80% 警示色，≥95% 提示"建议开启新会话"；接口失败时隐藏而非报错。
- 触点：`app/src/views/ai/AiChatView.vue`。
- 验收：数值与服务端一致；无会话时不展示；阈值颜色生效。

### 5.8 OA-08 引用回跳知识库

- 现状：引用弹层仅复制片段。
- 方案：
  - 引用项增加"查看原文"（有 `ai:knowledge:read` 权限且文档 `canRead !== false`）。
  - 跳转 `/knowledge?knowledgeId=&documentId=`；`KnowledgeView` 读取 query，自动加载库、定位文档并高亮。
  - 无权限时隐藏入口，服务端兜底。
- 触点：`app/src/views/ai/AiChatView.vue`、`app/src/views/ai/KnowledgeView.vue`。
- 验收：从引用可直达文档；无权限不显示；定位失败有提示且不白屏。

### 5.9 OA-09 知识库内提问（已实施轻量入口）

- 结论：不做库内嵌会话，改为**跳转 AI 对话页并带库作用域**；APP 的只读浏览结论不变（PRD-07 §3.2 已同步修订）。
- 实施（v1.3）：
  - `KnowledgeView` 库详情新增「就本库提问」，`ai:chat:use` 权限才渲染；点击 `router.push({ name:'ai', query:{ knowledgeId, knowledgeName } })`。
  - `AiChatView` 挂载时读取 query → `useAiChat.switchScope(knowledgeId)`；已有对话内容时先二次确认（只丢本地上下文，历史仍可回看）。
  - 库作用域下：工具栏显示「知识库 · 名称」、隐藏智能体切换（两个作用域互斥）、欢迎语提示"回答会优先引用本库内容"、历史列表按库过滤。
- 不新增接口、不新增权限码、不改契约。
- 验收：引用 100% 来自当前库；离开页面不残留作用域；无 `ai:chat:use` 时入口隐藏。

### 5.10 OA-10 历史会话作用域过滤

- 方案：将 PC 的 `visibleSessions` 规则抽为 `selectVisibleSessions(sessions, scope)`，PC/APP 共用；APP 历史 Sheet 显示作用域标签（智能体/知识库）。
- 验收：普通对话、智能体对话、知识库对话互不串台；空态文案区分"无历史"与"当前作用域无历史"。

### 5.11 权限矩阵

| 能力 | 权限码 | 无权限表现 |
|---|---|---|
| AI 对话 | 登录 + 客户端校验 | 平台错误处理（现有） |
| 保存为文档 | `document:document:upload` | 隐藏入口 |
| 引用回跳 | `ai:knowledge:read` + 文档 `canRead !== false` | 隐藏"查看原文" |
| 知识库内提问 | `ai:knowledge:read`（复议后） | 隐藏入口 |
| 模型切换 | 无额外权限（配置驱动） | 模型列表为空时隐藏 |

### 5.12 APP 对齐验收

- 上述 OA-01~OA-10 均有视图单测或状态机单测覆盖；
- 弱网/离线、401、403、接口 5xx 四种失败路径均有提示且可恢复；
- 与 PC 同一能力的行为差异需在 PRD 附录登记，不允许静默缺失。

---

## 6. 视觉与交互打磨

### 6.1 PC 头部信息分层

现状问题：`chat-header` 同时承载 4 个标签、`上下文最多 N 条`、`活跃窗口 N 分钟`、撤回同意、清空、智能体下拉、模型下拉，认知负担高。

方案：

| 层级 | 内容 | 交互 |
|---|---|---|
| 主行 | 作用域图标 + 标题（智能体/知识库名） + 状态标签（仅检索本库/已降级） | 固定 |
| 操作行 | 智能体选择、模型选择、历史（<lg 时） | 固定 |
| 次级 | 技术参数（最大消息数、活跃窗口、工具数）、上下文用量 | 收进"详情"Popover；工具数仅 `ai:model:list` 可见 |
| 危险操作 | 清空对话 | 收进"更多"菜单，保留二次确认 |

验收：1440px 下头部高度 ≤ 96px；1024px 下不换行溢出；技术参数默认不可见。

已实施（v1.2）：`chat-header.vue` 重写为主行（作用域图标 + 标题 + 「仅检索本库」/「已降级」标签 + 详情/更多）+ 操作行（智能体、模型、「不调用工具」提示）；「详情」Popover 收起上下文条数、活跃窗口、模型能力、撤回附件同意，工具数仅 `canManageModels` 时渲染；「更多」菜单只放清空对话，流式或空会话禁用。

### 6.2 断点与侧栏

- `≥ lg(1024px)`：历史侧栏常驻，宽度 240px。
- `< lg`：侧栏改为 Drawer，头部出现"历史"按钮；删除当前 `md` 下"全宽 + 160px 限高"的横向条。
- 聊天列 `min-width: 0`，消息区 `min-height: 0`，保证长内容不撑破布局。

已实施（v1.2）：`session-sidebar.vue` 去掉 `md:w-[240px]` 与 `max-h-[160px]`，根节点改为撑满父容器；`ai-dialog.vue` 用 `hidden lg:flex lg:w-[240px]` 承载常驻列，<lg 使用左侧 Drawer（打开时刷新列表，选中/新建会话后自动关闭）；聊天列补 `min-w-0`。

### 6.3 消息区层级

- 将 `notice`、`error`、阶段时间线合并为一条可折叠状态条，默认只显示最高优先级一条。
- 上下文用量移入输入区底栏或"详情"Popover，不再占据消息与输入框之间的独立行。
- 文档提案卡吸附在输入框上方，滚动时不遮挡最后一条消息。
- 空态：欢迎语 + 推荐问题；工具标签仅管理员可见（已实现）。

已实施（v1.2）：新增 `components/chat-status.ts`（错误 > 提示 > 阶段，按文案去重）与 `components/chat-status-bar.vue`（默认一条、可展开全部、错误/提示可关闭、阶段帧不可关闭），替换原 `Alert` + `tool-status-timeline`；用量条移入 `chat-composer` 的 `usage` 插槽。

### 6.4 确认弹窗一致性

- 业务端 `platform.confirm` 从 `globalThis.confirm` 改为 `antdv-next` 的 `Modal.confirm`（home 已依赖），支持 `danger`、自定义按钮文案与标题。
- 三端统一文案结构：标题（动作）+ 影响说明 + 不可恢复提示（如适用）+ 危险色确认按钮。
- 验收：删除会话/清空对话/切换模型/切换智能体四类确认在三端文案与按钮顺序一致。

已实施（v1.2）：home `platform.confirm` 改为 `Modal.confirm`（`centered`、`danger → okButtonProps.danger`、缺省按钮文案 取消/确定），与 admin `window.modal.confirm` 行为对齐。

### 6.5 APP 视觉规范

- 全部使用语义类 + `--mud-*` token，禁止 Tailwind 原子类（门禁强制）。
- 气泡：助手最大宽度 85%，Markdown 容器 `overflow-wrap: anywhere`；代码块横向滚动；表格容器可横向滑动。
- 附件：图片 96px 方形缩略图，文件卡显示图标 + 名称 + 大小。
- 文档提案卡 / 保存 Sheet：统一圆角、间距、危险色；主按钮高度 ≥ 44px。
- 历史 Sheet：加载骨架屏、错误态（已实现）、作用域标签、空态文案。
- 深色模式：代码块背景、表格边框、引用卡片使用 token，禁止写死颜色。

### 6.6 可访问性与动效

- 所有 hover 才出现的操作必须同时支持 `focus-visible`（侧栏已补）。
- 模型/智能体选择器补 `aria-label`；图片预览补替代文本。
- 流式期间关闭 `aria-live`（已实现），结束后播报完整段落。
- 动效遵循 `prefers-reduced-motion`；流式光标不闪烁过快。

### 6.7 视觉验收矩阵

| 维度 | 覆盖 |
|---|---|
| 宽度 | 375 / 768 / 1024 / 1440 |
| 主题 | 浅色 / 深色 |
| 平台 | iOS WebView（安全区）、Android WebView、Chrome/Edge |
| 状态 | 空态 / 加载 / 错误 / 流式 / 停止 / 超长内容 |
| 内容 | 表格、代码块、长链接、图片附件、引用、提案卡 |
| 操作 | 键盘 Tab、触屏点击、200% 缩放 |

---

## 7. 测试与门禁

### 7.1 新增单测

| 包 | 用例 |
|---|---|
| `@mud/markdown` | SEC-01~08；表格抽取与现有用例等价；标题推导；流式未闭合围栏；外链 `rel`/`target`；远程图片降级 |
| `@mud/core/ai` | `useSentAttachmentUrls` 生命周期；`selectVisibleSessions` 过滤；`deriveDocumentTitle` 边界 |
| `@mud/ai` | 迁移后 `markdown-tables` 引用不回归；头部信息分层（技术参数默认收起、工具数权限、历史按钮、清空菜单）8 条；状态条优先级/展开/关闭 7 条 |
| `@mud/mobile-app` | OA-02 附件回显、OA-03 提案确认/取消、OA-04 保存、OA-05 思考折叠、OA-06 切换模型、OA-07 用量、OA-08 引用回跳、OA-10 历史过滤、Markdown 渲染 |

### 7.2 门禁命令

```powershell
pnpm --dir frontend typecheck
pnpm --dir frontend lint
pnpm --dir frontend test:unit
pnpm --dir frontend check:boundaries
pnpm --dir frontend build:app:h5
```

补充：

- 新包必须自带 `typecheck`、`test:unit` 脚本，否则递归门禁会跳过。
- 边界门禁自动发现 `packages/markdown`，无需改脚本；APP 与 `@mud/ai` 必须显式声明依赖。
- 包体检查：记录 `build:app:h5` 前后首屏 chunk 体积，Markdown 必须落在异步 chunk。

### 7.3 手工回归

- 三端同一段包含标题、列表、表格、代码、链接、图片的 Markdown 渲染结果对比。
- 三端文档提案、保存文档、模型切换、清空/新会话的文案与结果对比。
- 弱网（3G）、断网、401、403、5xx 的提示与恢复路径。
- iOS 刘海屏、Android 全面屏、横屏、200% 字体缩放。

---

## 8. 风险、取舍与回滚

| 风险 | 影响 | 缓解 |
|---|---|---|
| 双渲染器语义漂移 | 同一回答在 PC/APP 排版不同 | 以 `@mud/markdown` 的安全与表格用例为单一事实；M4 设定迁移验收清单 |
| 包体增长 | APP 首屏变慢 | 动态 import；首屏增量预算 30KB gzip；超预算回退为纯文本 + 表格降级 |
| XSS / 外链钓鱼 | 安全事件 | `html:false` + 协议白名单 + `rel=noopener` + SEC 用例 |
| 远程图片追踪 | 隐私泄露 | 默认禁用远程图片，仅输出链接 |
| 原生端外链/复制差异 | 点击无反应 | 复制走 clipboard 回退；外链先验证 `window.open`，必要时再评审 `@capacitor/browser` |
| 提案过期/重复提交 | 生成失败或重复文档 | 按钮禁用 + 错误码提示 + 重新生成引导 |
| 权限差异 | 入口可见但请求 403 | 入口按权限隐藏，服务端兜底；错误统一提示 |
| PC 迁移回归 | 现有对话排版异常 | M4 独立评审，采用截图对比 + 一致性清单；回滚只需恢复 x-markdown 引用 |

回滚策略：

- APP Markdown：组件级开关，异常时回退为纯文本渲染，不影响会话状态。
- PC 迁移：保留旧 `chat-markdown.vue` 一个版本周期，出问题时切回。
- APP 功能入口：按权限/配置隐藏，不需要回滚后端。

---

## 9. 验收清单

**Markdown**

- [x] `@mud/markdown` 建包完成，`exports` 为 `.` 与 `./vue`，门禁自动识别。
- [x] APP 助手气泡支持表格、代码块、链接、列表、粗体，375px 不溢出。
- [x] 代码块复制在 HTTPS 与内网 HTTP 下均可用（含回退）。
- [x] SEC-01~08 全绿。
- [x] 首屏 JS 增量 ≤ 30KB gzip。
- [x] PC 阶段一工具函数迁移完成，行为不变。
- [x] PC 阶段二迁移后一致性清单逐项通过，随后删除 x-markdown 依赖（catalog 条目因 admin 更新日志页仍在用而保留）。

**APP 功能**

- [x] OA-01~OA-08、OA-10 全部可用且有失败提示。
- [x] OA-09 有明确产品结论（实施或明确关闭）——v1.3 采用轻量入口（跳转 AI 页 + 库作用域）实施。
- [x] 三端同一能力行为一致，差异有登记（见 10.2）。
- [x] 无权限入口隐藏，服务端 403 有兜底提示。

**视觉**

- [x] PC 头部高度与信息分层达标，技术参数默认收起。
- [x] `md` 下不再出现 160px 横条侧栏，改为 Drawer。
- [x] 业务端确认框统一为 `Modal.confirm`，危险操作有危险色。
- [x] APP 无空白区、无横向溢出，安全区正确（语义类 + `min-height: 0` / `overflow-wrap` 结构校验）。
- [ ] 深色模式与 200% 缩放通过验收矩阵——需真机/浏览器人工回归（6.7），代码侧不再写死颜色。

**门禁**

- [x] `typecheck` / `lint` / `test:unit` / `check:boundaries` / `build:app:h5` 全绿。
- [x] 新增用例纳入根 `test:unit`。

---

## 10. 实施记录（M0–M4）

### 10.1 里程碑状态

| 里程碑 | 状态 | 落地内容 |
|---|---|---|
| M0 | 已完成 | 新建 `@mud/markdown`（`exports: .` / `./vue`）、catalog 新增 `markdown-it` 14.1.0 与 `@types/markdown-it`；解析（`html:false`、`breaks`、`linkify`）、协议白名单、表格抽取、DOM 装饰、流式归一化；SEC-01~08 等 22 条用例 |
| M1 | 已完成 | APP 助手气泡接入 `MarkdownContent`（异步 chunk），用户气泡保持纯文本；代码块复制含 clipboard 回退，表格/代码块可横向滚动 |
| M2 | 已完成 | `@mud/core/ai` 新增 `useSentAttachmentUrls` / `deriveDocumentTitle` / `selectVisibleSessions`（PC `ai-dialog` 改为共用）；APP 补齐附件回显、提案确认/取消、保存文档（docx/xlsx）、思考过程折叠、模型切换与降级提示、上下文用量 |
| M3 | 已完成 | 引用回跳知识库（query 定位 + 文档高亮 + 失败提示）；v1.3 补 OA-09 轻量入口（库详情「就本库提问」→ AI 页 `switchScope`，隐藏智能体切换、按库过滤历史） |
| M4 | 已完成（v1.2） | PC/业务端视觉与渲染器统一：`chat-header` 信息分层、`lg` 断点 Drawer、消息区状态条合并、home `Modal.confirm`、`chat-markdown` 迁移到 `@mud/markdown` 并删除 `@mud/ai` 的 x-markdown 依赖；新增头部/状态条 15 条组件用例 |

### 10.2 与方案的实施偏差（已登记）

| 项 | 方案 | 实际 | 原因 |
|---|---|---|---|
| APP 新增样式位置 | `packages/styles/src/mobile.css` 语义类 | 集中于 `@mud/markdown` 组件的 scoped 样式与 `AiChatView` scoped 样式 | 避免同一套 Markdown/气泡样式在共享包与全局样式中双写；语义类 + `--mud-*` token、禁用 Tailwind 原子类的约束不变 |
| `@mud/ai/src/views/markdown-tables.ts` | M4 改为引用 `@mud/markdown` | M0 即改为再导出 | `check:dup` 会拦下两份等价实现，提前收敛才不会留重复 |
| 保存文档的表格抽取 | 同步调用 `extractMarkdownTables` | 打开保存弹层时动态 `import('@mud/markdown')` | 静态引用会把 markdown-it 打进对话页 chunk；改造后 `AiChatView` chunk 39.24KB（gzip 14.59KB），渲染器落在异步 chunk（101.4KB / gzip ≈36KB） |
| 用量与降级入口 | 头部工具栏胶囊 | APP：工具栏下方独立状态行（用量胶囊 + 可关闭降级提示）；PC：按 §6.3 移入输入区底栏 | 375px 下把模型入口与用量同时塞进工具栏会挤压标题；PC 端状态条合并后用量不再单占一行 |
| OA-09 知识库内提问 | 复议后实施 | v1.3 已实施轻量入口：不做页内嵌会话，改为跳转 AI 页并带库作用域 | 页内会话引入第二套面板与侧栏且与只读浏览冲突；跳转复用现网链路，零后端改造 |
| OA-07 用量口径 | 展示「已用 / 上限 / 剩余 token」 | 「已用约 N tokens（估算）」+「预算占用 X%，剩余 Y%」+「预算上限 N 字符」 | 后端 `percent` 与预算按字符口径计算，`budgetTokens` 实际承载字符预算；`budgetTokens - usedTokens` 是跨单位相减，已删除该口径（v1.2 修正） |
| OA-08 引用回跳前置条件 | `ai:knowledge:read` 权限且文档 `canRead !== false` | 仅按权限展示入口，落地页用 `detail.canRead` 做只读兜底 | `AiChatCitation` 契约无 `canRead` 字段，补字段属后端改动，违反 G-3 |
| OA-02 附件文件卡 | 图标 + 名称 + 大小 | 图标 + 名称 | `AiChatAttachment` 契约无文件大小字段 |
| PC 渲染器迁移 | M4 阶段二/三 | 已按阶段二/三完成，但 `pnpm-workspace.yaml` 的 `@antdv-next/x-markdown` catalog 条目保留 | `admin/src/views/_core/changelog/index.vue` 仍在使用，未满足「确认无其他消费方」的删除条件 |
| PC Markdown 主题 | 复用 x-markdown light/dark 主题 | 读取设计 token（`--foreground` / `--border` / `--accent` / `--primary`）并删除 `AiDialogPlatform.isDark` | 去掉 x-markdown 后主题类不再存在，token 天然跟随浅色/深色，无需平台再注入 |

### 10.3 门禁结果

- `pnpm typecheck`：通过（含新包）。
- `pnpm test:unit`：通过（`check` 全项 + 全部包单测；markdown 22 条、core 8 条、`@mud/ai` 22 条（含 M4 头部 8 条 / 状态条 7 条）、APP AI/知识库 33 条（v1.3 补「就本库提问」入口跳转、权限/可读门禁、query 库作用域 3 条））。
- `pnpm check:boundaries`：通过（新包自动识别，APP 未命中 `pcPackages`）。
- `pnpm build:app:h5`：通过，Markdown 在异步 chunk。
- `pnpm build:home` / `pnpm build:admin`：通过，`@mud/ai` 不再引入 x-markdown 主题 CSS。
- `pnpm lint`：0 error（此前 `admin/src/views/document/report/index.vue` 与同目录 `__tests__/index.test.ts` 的既有 prettier 违规已顺手格式化，2 文件共 2 行改动，使门禁全绿）。

### 10.4 M4 实施内容与可验证口径

| 变更 | 文件 | 验证 |
|---|---|---|
| 头部信息分层 | `packages/ai/src/views/components/chat-header.vue` | `chat-header.test.ts`：默认不渲染技术参数、工具数仅 `canManageModels`、作用域标签隐藏智能体下拉、降级文案、历史按钮 `lg:hidden`、清空在更多菜单且流式/空会话禁用 |
| 消息区状态条 | `packages/ai/src/views/components/chat-status.ts`、`chat-status-bar.vue`（替换并删除 `tool-status-timeline.vue`） | `chat-status-bar.test.ts`：优先级排序去重、默认一条、展开全部、关闭事件分流、阶段帧不可关闭 |
| 断点与侧栏 | `session-sidebar.vue`、`ai-dialog.vue` | 根节点去 `md` 限宽与 160px 限高；`ai-dialog` 增加 `lg` 常驻列与左侧 Drawer，打开刷新、选中/新建后关闭 |
| 渲染器迁移 | `chat-markdown.vue`、`packages/ai/package.json` | 复用 `createChatMarkdown` + `normalizeStreamingMarkdown`，Prism 支持 bash/csharp/java/json/python/sql/typescript/yaml，复制含 `execCommand` 回退，触屏常驻按钮 |
| 业务端确认框 | `home/src/views/ai/platform.ts` | `Modal.confirm` + `danger` + 自定义文案 |
| 平台契约收敛 | `packages/ai/src/views/{types,provider}.ts`、`admin/.../platform.ts` | 删除无人消费的 `isDark`，避免继续保留 x-markdown 时代的主题注入 |
| OA-09 轻量入口（v1.3） | `app/src/views/ai/KnowledgeView.vue`、`AiChatView.vue` | `knowledge-view.test.ts`：`ai:chat:use` 才渲染入口、库不可读不渲染、点击带 `knowledgeId/knowledgeName` 跳 `ai`；`ai-chat-view.test.ts`：带 query 挂载后 `switchScope('k1')`、标题为「知识库 · 名称」、隐藏智能体切换、欢迎语提示本库 |
| 无效原子类修正 | `ai-dialog.vue`、`chat-message-item.vue`、`chat-status-bar.vue` | `bg-fill` / `bg-danger` 在设计 token 里没有对应定义（实际不生效），改为 `bg-muted` / `bg-destructive`；状态条错误态用 `text-destructive` |

---

## 附录 A · 文件级改造清单

| 路径 | 变更 | 里程碑 |
|---|---|---|
| `frontend/pnpm-workspace.yaml` | catalog 新增 `markdown-it`、`@types/markdown-it` | M0 |
| `frontend/packages/markdown/package.json` | 新建，`exports` 声明 `.` 与 `./vue` | M0 |
| `frontend/packages/markdown/tsconfig.json` | 继承 `internal/tsconfig/library.json` | M0 |
| `frontend/packages/markdown/vitest.config.ts` | happy-dom 环境 | M0 |
| `frontend/packages/markdown/src/core/{index,renderer,url-policy,tables,dom,stream}.ts` | 解析、安全、表格、DOM 装饰、流式归一化 | M0/M1 |
| `frontend/packages/markdown/src/vue/MarkdownContent.vue` | 无 UI 库渲染组件 | M1 |
| `frontend/packages/markdown/src/__tests__/**` | 安全/表格/标题/流式用例 | M0/M1 |
| `frontend/app/package.json` | 增加 `@mud/markdown` 依赖 | M1 |
| `frontend/app/src/views/ai/AiChatView.vue` | Markdown、附件、提案、保存、思考、模型、降级、用量、引用、作用域、历史过滤、query 库作用域（v1.3） | M1–M3 |
| `frontend/app/src/views/ai/KnowledgeView.vue` | query 定位、「就本库提问」入口（v1.3，`ai:chat:use` 才渲染） | M3 |
| `frontend/packages/styles/src/mobile.css` | Markdown、附件、提案卡、用量胶囊语义类 | M1–M3 |
| `frontend/packages/core/src/ai/sent-attachments.ts` | 发送附件 URL 缓存 composable | M2 |
| `frontend/packages/core/src/ai/document-title.ts` | 文档标题推导（自 ai-dialog 迁出） | M2 |
| `frontend/packages/core/src/ai/session-selectors.ts` | 可见会话过滤（自 ai-dialog 迁出） | M2 |
| `frontend/packages/core/src/ai/index.ts` | 导出新增能力 | M2 |
| `frontend/packages/ai/package.json` | 增加 `@mud/markdown` 依赖 | M4 |
| `frontend/packages/ai/src/views/components/chat-markdown.vue` | M4 切换渲染器，保留 Prism 装饰 | M4 |
| `frontend/packages/ai/src/views/markdown-tables.ts` | 改为引用 `@mud/markdown`，避免双份实现 | M4 |
| `frontend/packages/ai/src/views/ai-dialog.vue` | 使用共享标题/附件/会话过滤；接入头部与 Drawer | M2/M4 |
| `frontend/packages/ai/src/views/components/chat-header.vue` | 信息分层、更多菜单、历史按钮 | M4 |
| `frontend/packages/ai/src/views/components/chat-status.ts`、`chat-status-bar.vue` | 消息区状态条装配与渲染（替换 `tool-status-timeline.vue`） | M4 |
| `frontend/packages/ai/src/views/components/chat-composer.vue` | 新增 `usage` 插槽，承接上下文用量 | M4 |
| `frontend/packages/ai/src/views/components/session-sidebar.vue` | `lg` 断点、Drawer 形态适配 | M4 |
| `frontend/packages/ai/src/views/components/chat-markdown.vue` | 切换到 `@mud/markdown`，保留 Prism 与复制装饰 | M4 |
| `frontend/packages/ai/src/views/components/chat-message-item.vue` | 修正失效的 `bg-fill` 原子类，渲染由 `chat-markdown.vue` 承载 | M4 |
| `frontend/packages/ai/src/views/{types,provider}.ts` | 删除 `isDark` 平台能力 | M4 |
| `frontend/packages/ai/src/views/components/document-save-dialog.vue` | 复用共享标题与表格抽取（M2 已共用，无需再改） | M2 |
| `frontend/home/src/views/ai/platform.ts` | `globalThis.confirm` 改 `Modal.confirm` | M4 |
| `frontend/admin/src/views/ai/assistant/platform.ts` | 删除 `isDark` 透传，其余无变化 | M4 |

## 附录 B · 新包与依赖注册步骤

1. 在 `frontend/pnpm-workspace.yaml` 的 catalog 增加 `markdown-it`（14 系列稳定版，安装后写死具体版本）、`@types/markdown-it`。
2. 新建 `frontend/packages/markdown`，按 §4.2 声明 `exports`、`dependencies`、`scripts`。
3. 在 `frontend/app/package.json` 与 `frontend/packages/ai/package.json` 增加 `"@mud/markdown": "workspace:*"`。
4. 执行 `pnpm install`，确认 workspace 链接生成。
5. 运行 `pnpm check:boundaries`，确认：
   - 新包被自动识别；
   - APP 未命中 `pcPackages`；
   - 共享包出口存在、依赖已声明。
6. 运行 `pnpm typecheck`、`pnpm test:unit`，确认新包脚本被执行。
7. 本期不需要修改 `backend/config.manifest.json`、种子数据或权限常量。

## 附录 C · 需要产品确认的决策点

| 编号 | 决策点 | 默认建议 | 影响 |
|---|---|---|---|
| Q-1 | APP 是否开放知识库内问答（OA-09） | 建议开放，复用现网作用域问答接口 | v1.3 已按轻量入口实施，PRD-07 §3.2 同步修订 |
| Q-2 | APP 是否允许远程图片渲染 | 默认禁止，仅展示链接 | 影响 Markdown 观感与隐私策略 |
| Q-3 | APP 外链是否引入 `@capacitor/browser` | 暂不引入，先验证 `window.open` | 涉及新增原生依赖与商店审核 |
| Q-4 | PC 是否在 M4 统一渲染器 | 建议统一，减少双份维护 | 有回归成本，需独立评审排期 |

> Q-4 已于 v1.2 按推荐口径执行：PC/业务端已统一到 `@mud/markdown`，x-markdown 仅剩 admin 更新日志页使用。
