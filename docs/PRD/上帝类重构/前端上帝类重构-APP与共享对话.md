# 前端上帝类重构：APP 与共享对话

| 项 | 内容 |
|---|---|
| 文档版本 | v2.0（实施细化，待实施） |
| 状态 | 待实施 |
| 所属总则 | `docs/PRD/前端上帝类重构方案.md` |
| 依据 | 审查结论与 `frontend/app`、`frontend/packages/ai` 源码统计；通用约束见前端总则 |
| 实施方式 | 本切片按模块原子交付：新结构落地、导入与导出切换、旧单文件删除、测试迁移同批完成；不保留兼容包装、双路径或特性开关 |

---

## 1. APP AI 对话（S-F3，`frontend/app/src/views/ai/AiChatView.vue`）

### 1.1 现状基线

- 文件 2491 行（`<script setup>` 约 1012 / 模板 586 / 样式约 890），无 props/emits/expose；路由名 `ai`、`meta.permissions: ['ai:chat:use']`、`hideTabbar`，读取 query `knowledgeId`/`knowledgeName`。
- 已正确复用 `@mud/core/ai` 的 `useAiChat`/`useAiSessions`/`useAiAttachments`（L83/91/92）与 `createAiApi`，以 `API_BASE` 构造 API；Markdown 渲染走 `@mud/markdown/vue` 的异步 `extractMarkdownTables`；UI 使用本地 `MudPage`/`MudSkeleton`/`MudErrorState`/`MudEmptyState`/`MudSheet` 与 Vant 适配 `Dialog`/`Icon`/`showImagePreview`/`showToast`；样式为语义 CSS 变量（**无 Tailwind**），交互控件需保持 44px 触控目标与 `accessibility-styles.test.ts`。
- 当前页面集中以下职责（按现有变量/函数定位）：
  - **运行时与配额**：`config`/`configLoading`/`configError`（L106-108）、`enabled`/`agents`/`currentAgent`/`modelOptions`/`currentModel`/`activeModelLabel`（L131-211）、`quota`/`quotaHint`/`refreshQuota`（L161-197，请求序号 `quotaRequestSeq` 防竞态，`watch([() => chat.modelKey.value, enabled])` 刷新）、`degradedDismissed`/`degradedVisible`/`dismissDegraded`（L212-223、L714）、`usage`/`usagePercent`/`usageRemainPercent`/`usageTone`（L224-241）、`loadConfig`（L342）、`selectAgent`（L403）、`selectModel`（L423）。
  - **会话与知识库范围**：`knowledgeScopeName`/`knowledgeScopeTitle`（L123-129）、`currentScope`/`visibleSessions`/`historyEmptyDescription`（L266-278）、`applyKnowledgeScope`（L378）、`handleNewSession`（L561）、`openHistory`（L573）、`handleSelectSession`（L580，含 `sessionLoadSeq` 防止旧详情覆盖）、`handleRemoveSession`（L617）、`confirmSelectSession`（L641）、`sessionScopeLabel`（L688）。
  - **附件与发送**：`ensureAttachmentConsent`（L450）、`pickFile`（L533）、`handleFileChange`（L540）、`attachmentUrl`/`previewAttachment`（L702-712）、`ensureOnline`（L336，离线提示）、`handleSend`（L482）、`handleQuickSend`（L514）、`handleRegenerate`（L523）、`handleEnter`（L971）、`onBeforeUnmount(chat.stop)`（L990）、`app:resume`/`network:change` 监听。
  - **待办动作**：`pendingActionKind`/`pendingStartRows`/`pendingCompleteRows`/`pendingRows`/`formatPendingValue`/`pendingConfirmLabel`（L767-860）、`askOpenDocument`（L724，跳文档详情）、`handleConfirmPending`（L739）、`handleCancelPending`（L862）。
  - **保存为文档**：`saveOpen`/`saveBusy`/`saveTitle`/`saveFormat`/`saveMarkdown`/`saveTables`（L243-248）、`canSaveDocument`（L249，权限 `document:document:upload`）、`loadTableExtractor`（L260）、`openSaveDocument`（L874）、`submitSaveDocument`（L892，调用 `api.generateDocument`，受 `document:document:upload` 权限控制）。
  - **界面状态**：`draft`/`scrollRef`/`composerRef`（L109-111）、`scrollToBottom`/`isNearBottom`/`resizeComposer`（120px 高度上限）、`copyToClipboard`/`copyText`/`copyCitationSnippet`（L303-334、L943）、引用 `citationOpen`/`activeCitation`/`openCitation`/`openCitationSource`（L933-970）、`historyOpen`/`modelOpen`/`usageOpen`（L113、L935-936）、消息推理展开 `isReasoningOpen`/`toggleReasoning`（L672-686）、消息渲染（Markdown 表格、图片、推理块）。
  - **生命周期**：`onMounted`（L977：`loadConfig` → `applyKnowledgeScope` → `sessions.refresh` → 滚动到底部）、`onBeforeUnmount`（L990、L1008 清理监听/停止）、`watch(draft)` 调整输入框高度、`watch(chat.messages)` 仅在接近底部或强制时自动滚动。
- 现有测试：`frontend/app/src/__tests__/ai-chat-view.test.ts`（951 行，使用 `createApp` 真实 DOM 挂载而非 Vue Test Utils，mock `@mud/core/ai`、移动 UI、runtime/session/network、router），22 个用例覆盖：配置加载/未启用/错误、发送失败保留草稿、配额提示/刷新、流式停止、智能体确认、知识库范围、历史会话与范围标签、附件授权、工作流/文档待办确认与取消、保存文档、引用跳转、消息 Markdown 表格/图片/推理、模型切换确认、上下文用量、降级提示。

### 1.2 目标结构

```text
frontend/app/src/views/ai/
├── AiChatView.vue                       # 页面壳：生命周期/路由与全局组件装配/布局；总 ≤350 行（脚本 ≤250）
├── composables/
│   ├── use-ai-runtime.ts                # 运行时配置、智能体/模型、配额刷新、降级提示
│   ├── use-ai-session-navigation.ts     # 知识库范围、会话列表/选择/删除/新建、历史空态与范围标签
│   ├── use-ai-attachments.ts            # 附件读取/授权弹窗/发送前确认/上传/预览/已发送 URL
│   ├── use-ai-pending-actions.ts        # 工作流发起/完成、打开文档等待办确认/取消、行格式化与标签
│   ├── use-ai-document-save.ts          # 保存文档弹窗状态、Markdown/表格提取、提交与权限
│   └── use-ai-chat-ui.ts                # 草稿、发送/重试/停止包装、滚动策略、输入框高度、各 Sheet 与引用/复制/推理展开
└── components/
    ├── AiChatHeader.vue                 # 顶部返回/会话/智能体/模型/历史入口
    ├── AiChatMessageArea.vue            # 消息列表、Markdown/图片/推理/引用、重试/复制/保存入口
    ├── AiChatPendingActionCard.vue      # 待办确认/取消卡片与字段行展示（供消息区/待办条复用）
    ├── AiChatComposer.vue               # 输入框、附件条、快捷问题、发送/停止、离线提示、附件授权入口
    ├── AiChatHistorySheet.vue
    ├── AiChatModelSheet.vue
    ├── AiChatUsageSheet.vue
    ├── AiChatCitationSheet.vue
    └── AiChatSaveDocumentSheet.vue
```

| 单元 | 职责与接口约束 |
|---|---|
| `AiChatView.vue` | 仍作为 `useAiChat`/`useAiSessions`/`useAiAttachments` 的唯一创建处（不重复初始化、不复制流式逻辑）；调用 `createAiApi` 并注入六个组合式函数；执行 `onMounted` 原顺序加载与卸载清理；绑定 `app:resume`/`network:change` 监听并清理；装配子组件与 Sheet；总 ≤350 行、脚本 ≤250 行，不直接堆叠业务步骤/API 调用 |
| `use-ai-runtime.ts` | 输入 `chat`、router/runtime 能力；持有 `config/configLoading/configError`、`enabled/agents/currentAgent/modelOptions/currentModel/activeModelLabel`、`quota/quotaHint`、`degradedDismissed/degradedVisible`、`usage/usagePercent/usageRemainPercent/usageTone`；提供 `loadConfig()`、`selectAgent(agentId)`、`selectModel(modelKey)`、`refreshQuota()`、`dismissDegraded()`；保留配额请求序号、模型切换/启用 watch 触发条件与防重复请求、配置失败错误态、模型/智能体切换确认流程（`chat` 内确认能力不重写）；不读本地存储约定之外的键，不改 `@mud/core/ai` 协议 |
| `use-ai-session-navigation.ts` | 输入 `sessions`、`chat`、route/router；持有 `knowledgeScopeName/knowledgeScopeTitle/currentScope/visibleSessions/historyEmptyDescription`；`applyKnowledgeScope()` 按 query `knowledgeId/knowledgeName` 与 `selectVisibleSessions` 绑定范围；`newSession()`/`selectSession(session)`/`removeSession(session)`/`confirmSelectSession(session)` 保留删除确认、加载序号丢弃旧结果、路由 query 同步、范围标签；历史抽屉开关可放于 UI composable 或本 composable（只保留一处状态） |
| `use-ai-attachments.ts` | 输入 `attachments`（`useAiAttachments` 实例）；持有授权弹窗状态 `consentOpen/consentSaving`、pending 发送目标、`attachmentItems/attachmentUrl/previewAttachment`；保留 `ACCEPT_TYPES`、文件选择事件、附件大小/数量限制、已发送 URL (`useSentAttachmentUrls`)、授权管理/撤销、`ensureAttachmentConsent()` 与发送前二次确认；`pickFile`/`handleFileChange` 不吞上传错误，空/失败保留草稿与 toast 文案 |
| `use-ai-pending-actions.ts` | 输入 `chat`、router；从 `chat.pendingAction` 读取当前待办（仅聊天状态，不引入独立全局 store）；提供 `pendingActionKind`、`pendingStartRows/pendingCompleteRows/pendingRows/formatPendingValue/pendingConfirmLabel`、`confirmPending()`、`cancelPending()`、`askOpenDocument(id,title)`；保留不同动作类型的中文标签/行字段映射、确认后调用 chat 接口、取消不产生副作用、跳文档路由 query/权限行为 |
| `use-ai-document-save.ts` | 输入 `chat`、`api`（`createAiApi`）、`session` 权限对象与 `askOpenDocument` 回调（或由壳注入）；持有 `canSaveDocument = session.hasPermission('document:document:upload')`（权限常量保持 `SAVE_DOCUMENT_PERMISSION = 'document:document:upload'`）、`saveOpen/saveBusy/saveTitle/saveFormat('docx' \| 'xlsx')/saveMarkdown/saveTables`；`openSaveDocument(bubble)`：内容去空白无内容直接返回、默认值 `saveMarkdown=bubble.content`/`saveTitle=deriveDocumentTitle(bubble.content)`/`saveFormat='docx'`/`saveTables=[]`，动态 `import('@mud/markdown')` 加载 `extractMarkdownTables` 提取失败仅清空表格且仍可保存 docx；`submitSaveDocument()`：标题为空或 `saveBusy` 直接返回、`ensureOnline()` 失败返回、置 busy 调 `api.generateDocument({ categoryId: 0, format, markdown: isExcel ? undefined : saveMarkdown, tables: isExcel ? saveTables : undefined, tagIds: [], title })`，成功后关闭弹窗并 `askOpenDocument(documentId, '已保存为文档')`，失败 `showToast({ message: errorMessage(caught, network.online), type: 'fail' })`，finally 复位 busy |
| `use-ai-chat-ui.ts` | 输入 `chat`、`sessions` 与子 composable；持有 `draft`、`scrollRef/composerRef`、`historyOpen/modelOpen/usageOpen/citationOpen/activeCitation`、`reasoningToggled` 等界面状态；提供 `handleSend`/`handleQuickSend`/`handleRegenerate`/`stop`/`copyText`/`copyCitationSnippet`/`openCitation`/`openCitationSource`/`toggleReasoning`/`isReasoningOpen`/`scrollToBottom(force)`/`isNearBottom`/`resizeComposer`/`handleEnter`；保留发送前 `ensureOnline` 离线提示、`app:resume` 恢复、发送失败保留草稿、流式停止语义与“仅在接近底部（阈值按现实现）或强制时自动滚动”；`session.hasPermission('ai:knowledge:read')` 对应的知识库读取控制（`canReadKnowledge`）随引用/知识入口保留；`onBeforeUnmount` 调 `chat.stop` 与移除监听 |
| 子组件 | 仅接收强类型 props/emits（或 `v-model`），不直接调用 API；`AiChatMessageArea` 负责消息/推理/引用/重试/复制/保存事件，`AiChatComposer` 负责输入/附件/快捷问题/发送停止/离线提示并 `defineModel` 草稿，Sheet 组件使用 `MudSheet` 承载原底部 Sheet 行为并保持手机端滚动/关闭/返回路由；样式沿用现有语义 CSS 变量与触控尺寸，不引入 Tailwind/antdv-next/@mud/ai/@mud/ui/@mud/shell/@mud/workflow/views |

### 1.3 行为矩阵与测试

- 必须保持：运行时配置 loading/error/未启用空态/正常；智能体切换（确认与取消）、模型切换与模型能力（视觉）、配额刷新/提示/失败静默或错误保持现状、用量百分比与降级提示关闭持久（仅按现有语义）；知识库范围 query 过滤、历史会话范围标签、新建/切换/删除确认、旧切换请求不回写；附件授权弹窗、拍照/选文件、上传失败重试、已发送附件管理/撤销、发送前确认、离线拦截；流式发送/停止/重试/重新生成/快捷发送；待办发起/完成确认与取消、打开文档；保存为文档 docx/xlsx、表格提取、权限禁用与失败保留；引用打开/复制/跳转来源；消息 Markdown 表格、图片预览、推理展开、复制、保存；草稿 120px 自动高度、滚动近底部策略、返回路由与 `hideTabbar`。
- 保留现有 `frontend/app/src/__tests__/ai-chat-view.test.ts` 全部 22 个用例与挂载方式/用户可见断言；新增：
  - `frontend/app/src/views/ai/composables/__tests__/use-ai-runtime.test.ts`（配置/配额竞态/模型切换/降级/用量）
  - `use-ai-session-navigation.test.ts`（范围/会话切换 seq/删除确认/路由同步）
  - `use-ai-attachments.test.ts`（同意弹窗/上传/重试/发送门控/预览）
  - `use-ai-pending-actions.test.ts`（各类待办行映射/确认取消/文档跳转）
  - `use-ai-document-save.test.ts`（提取表格/格式/权限/失败回滚弹窗）
  - `use-ai-chat-ui.test.ts`（发送/停止/滚动/输入高度/引用/复制/推理）
  - `components/__tests__/*.test.ts`（Header/MessageArea/PendingActionCard/Composer/各 Sheet props/emits 与可见文案渲染，使用现有测试方式与模拟路由/API）
- 共享边界：仅当纯函数确需 PC 与 APP 共用（如待办行映射、Markdown 表格提取）才迁入 `frontend/packages/core/src/ai/`（纯 TS、无 UI 依赖，经 `@mud/core/ai` 导出）并在同一批更新 PC 调用方；不在 APP 引入 `@mud/ai` 等禁用依赖；不重写 `useAiChat`/`useAiSessions`/`useAiAttachments` 状态机。
- 完成判定：`AiChatView.vue` 总 ≤350 行（脚本 ≤250）；无业务状态重复；既有与新增测试通过；`pnpm --dir app exec vitest run --dom src/__tests__/ai-chat-view.test.ts`、`pnpm --dir app build:native` 或所属 `pnpm gate` 的体积/产物检查通过（需注入完整 HTTPS 的 `VITE_API_BASE_URL`）。

---

## 2. 共享 PC 对话（S-F5，`frontend/packages/ai/src/views/ai-dialog.vue`）

### 2.1 现状基线

- 文件 1347 行（约 39 个函数/多个状态域）；`withDefaults(defineProps<...>(), ...)`（L60 起），**11 个 props**（含必选 `platform: AiDialogPlatform`、`initialAgentId`、`initialPrompt` 等），无 emits、无 expose；`provide<AiViewContext>(AI_VIEW_CONTEXT, { ... })`（L110），提供 `confirm`/`download`/`openCitationSource` 等平台能力；已引用既有 `components/` 下 19 个左右子组件（`chat-header.vue`、`chat-composer.vue`、`chat-message-list.vue`、`chat-message-item.vue`、`chat-status-bar.vue`、`chat-readiness.vue`、`tool-action-card.vue`、`session-sidebar.vue`、`consent-dialog.vue`、`document-save-dialog.vue`、`chat-citation-modal.vue`、`sampling-override-popover.vue` 等）、`agent-picker.vue`、外部 `@mud/core/ai` 的 `useAiChat`/`useAiSessions`/`useAiAttachments`/`useSentAttachmentUrls`、本地 `model-options.ts`/`markdown-tables.ts`/`clipboard.ts`/`provider.ts`/`types.ts`。
- 当前页面内仍集中：
  - **配置与运行时/模型**：`loadConfig`（L493，含 `basicChatFallback` 与 `initialPrompt` watcher L130/`initialPromptApplied`）、`enabled/attachmentEnabled/canManageModels/canManageAgents/canUpload`、`agentOptions/selectedAgent/selectedAgentBasic`、模型选项/锁定/显示名与 `currentModelSupportsVision`、上下文用量/采样覆盖、配额 `quota/quotaHint/refreshQuota`（L443-471，watch `selectedModelKey/enabled`）、配置失败/重试、`goModelConfig/goAgentConfig`（L480-487）。
  - **会话**：本地活动会话读写/清理（`persistActiveSession` L228、`invalidateSessionLoad` L214）、`isScoped`、`visibleSessions`（L270）、`restoreActiveSession`（L570，`RESTORE_RETRY_DELAY_MS=400`、`RESTORE_RETRY_WINDOW_MS=15_000`）、`handleSelectSession`（L641）、`handleRemoveSession`（L678）、`handleNewSession`（L697）、`refreshSessionsIfVisible`（L295）、`openHistoryDrawer`（L302）、`boundModelKeyOf`（L633）。
  - **智能体/模型偏好**：`handleAgentPicked`（L708）、`confirmSwitch`/`confirmOverrideModel`（L721-779）、`handleAgentChange`（L780）、`handleModelChange`（L822）、`handleRestoreModel`（L842）、本地键 `mud:ai:model-override-confirm-skipped`（L729）与按会话/本地存储的覆盖规则、模型锁定/智能体默认回退/配额刷新联动。
  - **附件与同意**：`consentOpen/consentSaving/pendingSend`（L317-324）、`handleRetryAttachment`（L856）、`handleFilesPicked`（L864）、`handleSend`（L907）、`handleQuickSend`（L899）、`deliver`（L882）、`handleConsentConfirm`/`Cancel`/`handleRevokeConsent`（L931-969）、`sentAttachmentUrls`/`attachmentUrl`（L437、L473）。
  - **操作与保存/待办/引用**：`handleClear`（L971）、`handleRegenerate`（L992）、`handleEditResend`（L997）、`canSaveDocument`（L1003）、`handleSaveAsDocument`/`handleConfirmSaveDocument`（L1016-1068）、`handleConfirmPendingAction`/`handleCancelPendingAction`（L1070-1099）、引用 `citationOpen/activeCitation`、`handleOpenCitation`（L488）；生命周期 `onMounted(loadConfig)`（L1100）与 `onBeforeUnmount(stop)`（L1103）。
- 公开导出与消费方：`frontend/packages/ai/src/views/index.ts` 导出 `AiDialog`（default import from `./ai-dialog.vue`）、`AI_VIEW_CONTEXT`、`defaultAiViewContext`、类型 `AiConfirmOptions`/`AiDialogPlatform`、`AiKnowledgeBrowser`、`HighlightedSnippet` 等；实际调用方：`frontend/admin/src/views/ai/assistant/index.vue`（传 `initialPrompt`/`platform`）、`admin/src/views/ai/assistant/platform.ts`、`admin/src/views/ai/agent/agent-preview-dialog.vue`（embedded 预览、传 platform/agent）、`admin/src/views/ai-knowledge/workspace/verify-panel.vue`（测试 mock `@mud/ai/views` 的 AiDialog 并断言 props）、`frontend/packages/ai/src/views/ai-knowledge-browser.vue`，以及业务端 `frontend/home/src/views/ai/dialog/index.vue`（`useBizAiPlatform`，传 `initialAgentId`/`platform`）、`home/src/views/ai/platform.ts`、`home/src/views/ai/knowledge/index.vue`。**biz 端目录是 `frontend/home`，不是 `frontend/biz`**。
- 现有测试：`frontend/packages/ai/src/views/` 下 12 个测试文件（`agent-picker.test.ts`、`markdown-tables.test.ts`、`model-options.test.ts`、`components/chat-header.test.ts`、`chat-message-item.test.ts`、`chat-message-list.test.ts`、`chat-compaction-item.test.ts`、`chat-readiness.test.ts`、`chat-status-bar.test.ts`、`tool-action-card.test.ts`、`highlight-segments.test.ts`、`sampling-override-popover.test.ts`）；**没有 `ai-dialog` 本体测试**，需新增。

### 2.2 目标结构

```text
frontend/packages/ai/src/views/
├── ai-dialog.vue                        # 壳：props/provide/布局/子组件装配/生命周期；总 ≤400 行（脚本 ≤250）
├── ai-dialog/
│   └── composables/
│       ├── use-ai-dialog-runtime.ts     # 配置/agents/models/权限/模型覆盖确认/配额/采样/用量
│       ├── use-ai-dialog-sessions.ts    # 活动会话持久化/恢复重试/范围/可见会话/选择删除新建/历史抽屉
│       ├── use-ai-dialog-attachments.ts # 附件/视觉能力/同意弹窗/重试/发送门控/已发送 URL
│       ├── use-ai-dialog-save.ts        # 保存文档权限/弹窗状态/提交首尾
│       └── use-ai-dialog-actions.ts     # 待办确认取消、清空/重新生成/编辑重发、引用与平台动作转发
└── components/                          # 既有子组件保留并按需补小组件；不新建第二套轻量壳
```

| 单元 | 职责与接口约束 |
|---|---|
| `ai-dialog.vue` | 保持全部原 props（名称/类型/默认值不变，`platform` 必选）、无新增 emits/slots/expose 要求；`provide(AI_VIEW_CONTEXT)` 的 `confirm/download/openCitationSource` 等实现保持（可转调注入的 platform/actions）；仅装配 `useAiChat`/`useAiSessions`/`useAiAttachments` 一次并传给五个 composable（不重复创建）；模板按现有头部/列表/输入区/抽屉/弹窗拼装；保留 `onMounted(loadConfig)`、`onBeforeUnmount(stop)`；总 ≤400 行、脚本 ≤250 行 |
| `use-ai-dialog-runtime.ts` | 输入 `chat`、`props`、平台能力（router/router 跳转与权限查询沿用现有 platform）；持有 `config/configLoading/configError`、`basicChatFallback`、`initialPrompt` 应用 watcher、`enabled/attachmentEnabled/canManageModels/canManageAgents/canUpload`、`agentOptions/selectedAgent/selectedAgentBasic`、模型选项/锁定/显示名/视觉支持/上下文用量/采样覆盖、`quota/quotaHint`、模型选择/智能体选择/覆盖确认/恢复默认、`refreshQuota`、`goModelConfig/goAgentConfig`；保留 `OVERRIDE_CONFIRM_KEY = 'mud:ai:model-override-confirm-skipped'`、按会话/智能体绑定模型/本地覆盖的优先级、确认流程（`confirmSwitch`/`confirmOverrideModel` 调用 platform.confirm 不绕过）、配额 watch 条件、配置失败重试与 `basicChatFallback` 行为；不改 `@mud/core/ai` state machine |
| `use-ai-dialog-sessions.ts` | 输入 `chat`、`sessions`、`props`/scope；持有 `isScoped/visibleSessions`、活动会话本地持久化读写/清理（保留现有存储键名，不自造新键）、`sessionLoadSeq` 类竞态失效（`invalidateSessionLoad`）、`restoreActiveSession`（400ms 间隔、15s 窗口的重试与清理，不产生悬挂定时器）、选择/删除/新建会话、范围变化后刷新会话、历史抽屉打开时刷新；保留“切换/恢复活动会话时的模型绑定回填（`boundModelKeyOf`）与确认”语义；卸载/范围切换取消在途恢复 |
| `use-ai-dialog-attachments.ts` | 输入 `attachments`、`chat`、`props`、runtime（视觉/附件开关）；持有 `consentOpen/consentSaving/pendingSend`、`currentModelSupportsVision` 相关门控、`sentAttachmentUrls`/`attachmentUrl`、`picking`；提供 `retryAttachment(uid)`、`handleFilesPicked(files)`、`handleSend`/`handleQuickSend`/`deliver`、`handleConsentConfirm/Cancel`、`handleRevokeConsent`；保持同意弹窗在发送前出现、拒绝/取消保留草稿、上传失败重试、已发送附件 URL 管理与撤销、视觉模型才允许图片等既有规则；不直接改 `useAiAttachments` 内部状态 |
| `use-ai-dialog-save.ts` | 输入 `props.platform`、`chat`/messages；持有 `canSaveDocument = props.platform.hasPermission('document:document:upload')`；`saveDialogOpen/saveDialogBusy/saveDialogTitle/saveDialogMarkdown`；`handleSaveAsDocument(id)` 从消息取非空内容并 `deriveDocumentTitle` 预填标题/正文打开弹窗；`handleConfirmSaveDocument(payload)`：busy 保护、`props.platform.api.generateDocument({ title, format, markdown: isExcel ? undefined : saveDialogMarkdown, tables: isExcel ? payload.tables : undefined, categoryId: 0, tagIds: [] })`、成功后关闭弹窗并 `message.success`（存在 `platform.openDocumentCenter` 时附带“打开文档中心”链接，点击调用其回调，否则纯文本消息），失败提示与 finally 复位 busy；保留权限门禁与错误提示，不伪造成功事件 |
| `use-ai-dialog-actions.ts` | 输入 `chat`、platform、引用/待办状态；持有 `citationOpen/activeCitation`、`handleOpenCitation` 与来源打开/复制；提供 `handleConfirmPendingAction`/`handleCancelPendingAction`、`handleClear`、`handleRegenerate`、`handleEditResend`；保留待办确认/取消、清空会话确认、重新生成/编辑重发的条件与错误提示；引用 modal 继续由既有 `ChatCitationModal` 渲染 |
| 既有/新增子组件 | 保留现有全部 `components/` 组件的公开 props/emits 与文件名，不在壳内重复已有组件逻辑；如模板拆分需要新增组件，放 `components/` 并保持强类型 props/emits、不调用 API；共享包禁止读 `import.meta.env`、禁止 `@/` 别名、禁止依赖 APP/`app` 包、禁止引入 antdv 之外的应用专用实现（共享包允许 antdv-next，但需保持现有依赖声明不变） |

### 2.3 测试与验收

- 保留 12 个既有测试文件与用户可见断言；新增：
  - `frontend/packages/ai/src/views/ai-dialog/__tests__/use-ai-dialog-runtime.test.ts`：配置加载成功/失败/`basicChatFallback`、初始提示词仅应用一次、模型锁定/智能体默认/本地覆盖优先级、覆盖确认跳过键 `mud:ai:model-override-confirm-skipped`（读写与重置）、配额请求竞态与 watch 条件、权限派生。
  - `use-ai-dialog-sessions.test.ts`：活动会话本地读/写/清、恢复重试（假时钟推进 400ms/15s）、范围切换刷新、选择/删除确认/新建、旧加载结果失效、历史打开刷新、卸载清理。
  - `use-ai-dialog-attachments.test.ts`：同意弹窗触发/确认/取消/撤销、文件选择与视觉能力门控、上传失败重试、发送/快捷发送、已发送 URL 管理。
  - `use-ai-dialog-save.test.ts`：权限禁用、打开弹窗、确认 payload/失败保留/成功关闭。
  - `use-ai-dialog-actions.test.ts`：待办确认/取消、清空确认、重新生成/编辑重发、引用打开/复制/来源平台回调。
  - `ai-dialog.test.ts`：挂载壳组件（mock `@mud/core/ai` 与 platform），断言公开 props/默认值/`AI_VIEW_CONTEXT` 提供值、子组件装配事件与卸载 `stop`；保留 `admin` 侧 `src/views/ai/assistant`、`agent-preview-dialog`、`verify-panel` 与 `home` 侧 `views/ai/dialog`、`ai-knowledge` 回归测试全部通过；`verify-panel.test.ts` 对 AiDialog mock 的 props 断言不缩水。
- 行为矩阵：配置/未启用/错误/基础回退与初始提示词；智能体切换、模型锁定与覆盖确认/跳过键/恢复；配额刷新与提示；会话恢复重试/范围/切换/删除/新建/历史；附件授权/上传/重试/视觉门控/发送；待办确认取消；保存文档权限/弹窗/提交；清空/重新生成/编辑重发；引用打开/复制/来源；embedded 模式；导出与 props/emits/slots 兼容。
- 完成判定：`ai-dialog.vue` 总 ≤400 行、脚本 ≤250；`packages/ai/src/views/index.ts` 导出名与类型不变；`pnpm check:boundaries`、`pnpm typecheck`、`pnpm test:unit`、`pnpm gate`（含 admin/home 引用回归与构建体积/产物检查）通过。

---

## 3. 验证命令（cwd = `frontend`）

```powershell
pnpm lint
pnpm typecheck
pnpm test:unit
pnpm check:boundaries
# 单文件（参数经 exec 传给 vitest，避免 script 透传丢失）：
pnpm --dir app exec vitest run --dom src/__tests__/ai-chat-view.test.ts
pnpm --dir packages/ai exec vitest run --dom src/views/agent-picker.test.ts
pnpm --dir packages/ai exec vitest run --dom src/views/ai-dialog/__tests__/use-ai-dialog-runtime.test.ts
# 影响 APP 构建/共享包/边界时：
pnpm gate
```

`build:app:native` 需先注入完整 HTTPS 的 `VITE_API_BASE_URL`；APP 禁止引入 `@mud/ai`、`@mud/ui`、`@mud/shell`、`@mud/workflow/views`、antdv-next，由 `pnpm check:boundaries` 检查。若仓库尚无 `component-budgets` 检查，按前端总则接入 `pnpm check`/`test:unit`/`gate`，将 `AiChatView.vue` 与 `ai-dialog.vue` 硬上限及新增组件/组合式函数预算纳入并附金丝雀用例。
