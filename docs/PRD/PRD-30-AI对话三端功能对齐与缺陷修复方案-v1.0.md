# PRD-30 AI 对话三端功能对齐与缺陷修复方案 · v1.1

| 项 | 内容 |
| --- | --- |
| 文档编号 | PRD-30 |
| 版本 | v1.1（v1.0 评审修订版） |
| 角色 | 产品经理 / 系统架构师 / 高级程序员 联合评审 |
| 关联需求 | `docs/需求说明-05-AI.md`（AI 能力）、`docs/需求说明-06-AI知识库.md`（知识库问答） |
| 问题来源 | AI 对话三端（admin / home / app）功能评审结论 |
| 影响范围 | 前端 `frontend/packages/core`、`frontend/packages/ai`、`frontend/app`（后端无改动） |
| 项目状态前提 | 项目未发布，**允许无兼容重构**，可一步到位收敛到统一口径，无需保留旧行为/旧路径 |

> v1.1 修订摘要：原 v1.0 的问题清单与总体方向经代码核验**成立**；但存在 6 处会导致返工或新缺陷的缺口（A1 漏作用域条件、B4 判等链未下沉、C1 引用管理端专有符号不可行、`findAgentBoundModelKey` 与 `AiModelChoice` 重复定义、D6 测试路径与现状不符、B5 缺评估结论）。本版已逐条修正，并补充 C 组测试项与验收边界。

---

## 0. 评审核验结论（v1.1 新增）

### 0.1 问题存在性核验（对照代码）

| 结论 | 证据（file:line） |
| --- | --- |
| APP 未做模型治理锁定 | `app/src/views/ai/composables/use-ai-runtime.ts:99-100` 直取 `config.models`，全文件无 `allowModelOverride` |
| APP 删除当前会话未拦截流式 | `use-ai-session-navigation.ts:160-185` 仅 `ensureOnline` + 确认 + `sessions.remove`，不校验 `chat.streaming` |
| APP 模型列表无工具护栏 | `use-ai-runtime.ts:99`、`components/AiChatModelSheet.vue:26-38` 未判 `supportsTools` |
| APP 缺编辑重发 / 清空对话 | `use-ai-chat-ui.ts` 无 `editResend`/`clear` 入口；core 已暴露（`chat.ts:456`、`chat.ts:515`） |
| APP 缺覆盖确认 / 恢复默认 / 来源标注 | `use-ai-runtime.ts:191-208` 只有通用切换确认；`AiChatHeader.vue` 无「已切换模型/恢复默认」 |
| PC 已具备上述治理能力 | `packages/ai/src/views/ai-dialog/composables/use-ai-dialog-runtime.ts:109-153`、`model-switch.ts:75-110`、`use-ai-dialog-sessions.ts:271-274` |
| 契约字段已就绪，零后端改动成立 | `packages/contracts/src/ai/index.ts:107`（`allowModelOverride`）、`:417`（`supportsTools`）、`:433`（`tools`）、`:430`（`userDefaultModelKey`） |
| APP 遵守边界、无法引用 `@mud/ai` | `app/package.json` 的 `@mud/*` 无 `@mud/ai`；`scripts/check-boundaries.mjs:11-20` 黑名单含 `@mud/ai`/`antdv-next` |

### 0.2 对原方案的修正（必须按本版执行）

| 编号 | 原方案 | 修正 | 理由 |
| --- | --- | --- | --- |
| R1 | 在 core 新增 `buildModelChoices` + `findAgentBoundModelKey` | **同时下沉「生效模型解析」**：新增 `resolveEffectiveModelKey()`；并**删除** PC 本地 `agent-model.ts` 的重复实现，PC 改为引用 core | `findAgentBoundModelKey` 已存在于 `packages/ai/src/views/ai-dialog/agent-model.ts:4`，再建一份即冗余；生效模型链（PC `use-ai-dialog-runtime.ts:146-153`）是锁定/覆盖/来源标注的共同基准，不共享必漂移 |
| R2 | core 新接口命名 `AiModelChoice` | 改名 **`AiModelChoiceItem`**（core），PC 保留自身视图类型 `AiModelChoice`（label/value/disabled） | 同名不同义会在迁移时引发误用与隐式耦合 |
| R3 | A1：`modelLocked = agent.allowModelOverride === false` | **必须叠加非知识库作用域**：`modelLocked = !inKnowledgeScope && agent?.allowModelOverride === false` | PC 口径为 `!isScoped.value && ...`（`use-ai-dialog-runtime.ts:114-116`）；库内问答作用域不做智能体锁定 |
| R4 | B4：APP 自行实现判等基准 | 判等基准改用 core 下沉的 `resolveEffectiveModelKey()`，与 PC 完全同口径 | 否则 APP 复制第二条解析链，仍属能力漂移 |
| R5 | C1：APP 沿用 `findProviderMeta` | **不可行**。`findProviderMeta` 是 admin 管理端专有（`admin/src/views/ai/model/provider-presets.ts`），APP 边界禁止跨端引用；改为 `agent.icon ?? 'lucide:bot'` 兜底 | APP 无模型供应商预设概念，跨端引用会破坏边界并触发 `check:boundaries` 失败 |
| R6 | B5：调度类提案"评估后决定" | **本期结论：不做**。`@mud/core/ai/pending-actions` 仅有 workflow 发起/办理与 document 三类行，移动端不暴露调度工具入口；保持现状并在验收中标注"端专属差异" | 避免开放项导致验收歧义；如后续产品要求暴露，再单独立项扩展 pending 行类型 |
| R7 | D6：新增 `use-knowledge-view.test.ts` 与组件测试 | **修正**：`app/src/__tests__/knowledge-view.test.ts` 已存在（组件级 16 例）；D6 只补 `composables/__tests__/use-knowledge-view.test.ts` | 与现状不符，避免重复造测试 |
| R8 | C 组无测试项 | 补充 C1/C3/C4 的组件测试与 C2/C5/C8 的 composable/文案断言（见 §4 D 组） | 交互一致性若无断言，回归无门禁 |

### 0.3 结论

- **可行性**：整体可行。共享逻辑下沉到 `@mud/core/ai`（纯逻辑、无 antdv）不触碰 APP 边界；契约字段齐备，后端零改动成立。
- **必要性**：问题真实且属系统性漂移，项目未发布，收敛成本低，必要。
- **最优性**：方向正确；按 R1/R4 扩大下沉范围后，可消除"第三份分支"，是当前架构下的最优解。P3 中 C2/C5/C6/C7/C8/E1 建议全部采纳（低成本、无兼容包袱）。

---

## 1. 背景与问题定性

评审已确认三端 AI 对话的整体架构与主链路闭环质量较高，但存在两类系统性问题：

1. **三端能力漂移**：PC（admin / home）共用 `@mud/ai` 的 `AiDialog`，APP 另起一套 Vant 实现，导致 APP 相对 PC 丢失了「模型治理锁定、模型覆盖确认/恢复默认、模型来源标注、工具能力护栏、编辑重发、清空对话」等能力。
2. **健壮性与治理缺口**：APP 删除当前会话未拦截流式生成；APP 未遵守智能体「禁止覆盖模型（`allowModelOverride`）」治理；APP 模型列表未做工具能力护栏。

此外存在若干交互一致性/信息心智问题与测试缺口（知识库浏览相关）。

> 本方案目标：**在不引入后端改动的前提下，通过「共享逻辑下沉 + APP 补齐治理/能力 + 交互一致性收敛 + 测试补齐」四步，把三端 AI 对话收敛到同一行为契约。**

---

## 2. 现状架构分析（方案的事实基础）

### 2.1 分层现状

```
@mud/contracts/ai        —— 三端唯一类型来源（AiRuntimeInfo / AiAgentOption / AiModelOption / AiChatRequest ...）
@mud/core/ai             —— 三端共享的纯逻辑状态机（useAiChat / useAiSessions / useAiAttachments / pending-actions ...），零 UI、零单例
@mud/ai/views            —— PC 端共享对话视图（允许依赖 antdv-next）：AiDialog + 组件 + composables + model-options
frontend/admin|home      —— 薄外壳 + useAdmin/BizAiPlatform 平台能力适配
frontend/app             —— 独立 Vant 实现，复用 @mud/core/ai，组件/composable 化
```

### 2.2 关键契约能力已就绪（无需后端改动）

| 字段 | 位置 | 说明 |
| --- | --- | --- |
| `AiAgentOption.allowModelOverride?: boolean` | `packages/contracts/src/ai/index.ts:107` | 发布快照治理开关，缺失视为允许；PC 用 `modelLocked`，APP 未使用 |
| `AiModelOption.supportsTools: boolean` | 契约 `:417` | PC `buildModelOptions` 据此做护栏，APP 未使用 |
| `AiRuntimeInfo.tools: string[]` | 契约 `:433` | 部署是否有可用工具；PC 用 `toolRequired`，APP 未使用 |
| `AiRuntimeInfo.userDefaultModelKey / defaultModelKey / defaultAgentId / agents / models` | 契约 `:428-438` | 三端均可用 |

### 2.3 `useAiChat` 已暴露但 APP 未接入的能力

`packages/core/src/ai/chat.ts` 已实现并返回：`editResend(messageId, content)`（仅最后一条 user，`:456`）、`clear()`（删除服务端会话，`:515`）、`newSession()`（`:510`）、`switchModel(key)`（含偏好落库，`:652`）、`switchAgent`（`:623`）、`setModel`（`:572`）、`setAgent`（`:577`）、`loadContextUsage()`（`:396`）。APP 当前仅接入了其中一部分。

### 2.4 架构约束（方案必须遵守的硬门禁）

- **APP 边界**：`app` 禁止依赖 `antdv-next`、`@mud/shell`、`@mud/ui`、`@mud/workflow/views`、`@mud/ai`（AGENTS.md §5、`check-boundaries.mjs:11-20`）。因此 **APP 不能引用 `@mud/ai/views`**，只能在 `@mud/core/ai`（纯逻辑）之上自建视图。
- **共享包边界**：共享包禁止读 `import.meta.env`、禁止应用别名 `@/`；改边界须跑 `pnpm check:boundaries`。
- **状态机单点**：对话行为应尽量下沉 `@mud/core/ai`，做到「修一处三端生效」。
- **测试门禁**：前端交付 `pnpm lint && pnpm typecheck && pnpm test:unit`；改边界追加 `pnpm check:boundaries`。
- **不新增抽象/程序集**：优先复用既有 `@mud/core/ai` 与既有组件范式，不为本次改动新增程序集。

---

## 3. 总体设计决策

### D1 · 共享模型逻辑下沉到 `@mud/core/ai`（核心架构决策，v1.1 扩展）

**问题**：当前 `buildModelOptions`（来源标注 + 工具护栏 + 绑定置顶）在 `packages/ai/src/views/model-options.ts`（UI 包），APP 无法复用，只能重写 → 天然漂移；`findAgentBoundModelKey` 与「生效模型解析链」同样各存一份。

**方案**：在 `@mud/core/ai` 新增纯函数模块 `model-choices.ts`，一次性收敛三件事：

```ts
// packages/core/src/ai/model-choices.ts（新增）
export interface AiModelChoiceItem {
  modelKey: string;
  displayName: string;
  /** 来源：智能体绑定 / 用户偏好 / 系统默认 / 无 */
  source: 'agent' | 'system' | 'user' | null;
  supportsVision: boolean;
  supportsTools: boolean;
  /** 因部署需要工具而模型不支持工具时禁用 */
  disabled: boolean;
  blockedReason: 'no-tools' | null;
}
export interface BuildModelChoicesInput {
  models: AiModelOption[];
  agentBoundModelKey?: null | string;
  userDefaultModelKey?: null | string;
  toolRequired: boolean;
}
export function buildModelChoices(input: BuildModelChoicesInput): AiModelChoiceItem[];
/** 智能体绑定模型；无智能体作用域时返回 undefined */
export function findAgentBoundModelKey(
  agents: AiAgentOption[],
  id: AiChatId | null,
): string | undefined;
/**
 * 生效模型解析链（覆盖确认 / 锁定判定 / 来源标注的共同基准）：
 * chat.modelKey || 智能体绑定 || 用户偏好 || 系统默认 || 首个模型
 */
export function resolveEffectiveModelKey(input: {
  chatModelKey?: null | string;
  agentBoundModelKey?: null | string;
  userDefaultModelKey?: null | string;
  defaultModelKey?: null | string;
  models: AiModelOption[];
}): string | undefined;
```

- **core 内部规则**（与 PC 现状语义等价，不得改变）：来源判定优先级为 `agent > user > system`，且**仅在无智能体作用域时**才标 `system`；绑定模型置顶，其余保持服务端顺序。
- **PC**：`packages/ai/src/views/model-options.ts` 改为薄包装——基于 `buildModelChoices()` 组装现有 `AiModelChoice`（`displayName（来源）· 视觉` / 禁用后缀 ` · 不支持工具`，label 文案与顺序保持不变）；`use-ai-dialog-runtime.ts` 改用 `findAgentBoundModelKey` / `resolveEffectiveModelKey`，**删除** `ai-dialog/agent-model.ts`；`views/model-options.test.ts` 的 4 例语义迁移到 core 测试（PC 仅保留 label 组装的薄断言，避免重复测试）。
- **APP**：`use-ai-runtime.ts` 改用 `buildModelChoices()` + `resolveEffectiveModelKey()`，在 `AiChatModelSheet` 中按 `source`/`supportsVision`/`disabled` 渲染来源标签与禁用态。

> 为什么不直接「APP 自写一份」：会形成第三份分支，违背「修一处三端生效」，且工具护栏/来源标注口径极易再次漂移。下沉纯函数是根治路径。

### D2 · 契约复用，零后端改动

治理锁定、工具护栏、来源标注所需字段（`allowModelOverride` / `supportsTools` / `tools` / `userDefaultModelKey`）均已存在于 `@mud/contracts/ai`。**本方案不涉及任何后端/数据库/契约破坏性变更。**

### D3 · APP 治理能力对齐（不绕过状态机）

APP 的锁定/覆盖/工具护栏全部建立在 `useAiChat` + `buildModelChoices()` 之上，不另造状态。锁定判定：`modelLocked = !inKnowledgeScope && currentAgent?.allowModelOverride === false`（R3）。

### D4 · 交互一致性收敛

智能体选择统一为「下拉/选择器 + 图标 + 选中态」（图标取 `agent.icon ?? 'lucide:bot'`，R5）；上下文用量位置统一；模型来源标注统一口径；消息角色标识可辨识。

### D5 · 测试随改动同步

每个缺陷修复/能力补齐项必须带单测；下沉逻辑的测试迁移到 `@mud/core/ai/__tests__`，PC 侧只保留薄包装断言。

---

## 4. 缺陷与功能项清单

> 路径相对 `frontend/`。P1=治理/健壮性（必须），P2=能力补齐（应做），P3=体验优化（建议，本版全部采纳）。

### A 组：治理与健壮性（P1）

| 编号 | 端 | 问题 | 根因 | 方案 | 涉及文件 | 验收/测试 |
| --- | --- | --- | --- | --- | --- | --- |
| A1 | APP | 未遵守智能体「禁止覆盖模型」 | `modelOptions` 直接取 `config.models`；`selectModel` 无 `allowModelOverride` 判定 | 计算 `modelLocked = !inKnowledgeScope && currentAgent?.allowModelOverride === false`（R3）；锁定时 `canSwitchModel=false`、模型按钮禁用并提示；`selectModel` 入口短路 | `use-ai-runtime.ts`、`AiChatHeader.vue`、`AiChatModelSheet.vue` | 单测：锁定智能体下 `selectModel` 不触发 `switchModel`、`canSwitchModel=false`；**库内作用域不锁定**用例 |
| A2 | APP | 删除当前会话未拦截流式生成 | `removeSession` 仅校验在线，未校验 `chat.streaming` | 与 PC 对齐：`chat.streaming && 目标是当前会话` 时提示「生成中，请先停止」并 return；**非当前会话在流式中仍可删除**（与 PC `use-ai-dialog-sessions.ts:271-274` 一致） | `use-ai-session-navigation.ts` | 单测：流式删除当前会话被拦截、流式删非当前会话放行 |
| A3 | APP | 模型列表缺工具护栏 | 直接用 `config.models`，未判 `supportsTools` | 用 `buildModelChoices({ toolRequired: config.tools.length>0 })`，`disabled` 项不可选并显示「不支持工具」 | `use-ai-runtime.ts`、`AiChatModelSheet.vue` | 单测：`toolRequired` 时 `supportsTools=false` 的模型 `disabled=true` |

### B 组：能力补齐（P2）

| 编号 | 端 | 问题 | 方案 | 涉及文件 | 验收/测试 |
| --- | --- | --- | --- | --- | --- |
| B1 | APP | 缺「编辑重发」 | 消息区最后一条 user 增「编辑」→ 内联 textarea + 保存并重发；调用 `chat.editResend` | `AiChatMessageArea.vue`、`use-ai-chat-ui.ts` | 单测：编辑最后一条 user 触发 `editResend`；非最后一条不出现入口 |
| B2 | APP | 缺「清空对话」 | header 增加「更多/清空」入口；`Dialog.confirm`（文案区分「新会话 vs 清空会删除历史且不可恢复」）→ `chat.clear()` → 刷新会话 | `AiChatView.vue`、`AiChatHeader.vue`、`use-ai-chat-ui.ts` | 单测：确认后调用 `chat.clear` 并刷新；取消不调用 |
| B3 | APP | 缺模型覆盖确认 / 恢复默认 / 来源标注 | ① `confirmOverrideModel`：选中 ≠ 生效基准中的智能体绑定模型时二次确认（复用 `Dialog.confirm`）；② header 覆盖态显示「已切换模型」+「恢复默认」（绑定模型为空时隐藏）；③ model sheet 用 `buildModelChoices.source` 标注「智能体默认/我的默认/系统默认」 | `use-ai-runtime.ts`、`AiChatHeader.vue`、`AiChatModelSheet.vue` | 单测：覆盖确认/取消、恢复默认调用 `switchModel(bound)`、source 标注正确 |
| B4 | APP | `selectModel` 同模型判定边界 | 判等基准改用 core `resolveEffectiveModelKey()`（`chat.modelKey \|\| agentBound \|\| userDefault \|\| default \|\| models[0]`），避免未初始化时对当前模型误触发新会话确认 | `use-ai-runtime.ts` | 单测：`chat.modelKey` 空但生效为默认模型时，选该模型不弹确认、不重置 |
| B5 | APP | AI 提案卡不支持调度类 | **本期不做**（R6）。移动端不暴露调度工具，pending 行维持 workflow 发起/办理 + document；验收矩阵标注为端专属差异 | — | 不新增测试；文档记录结论 |

### C 组：交互一致性（P2/P3，本版全部采纳）

| 编号 | 端 | 问题 | 方案 | 涉及文件 |
| --- | --- | --- | --- | --- |
| C1 | APP | 智能体用横排 chip、无图标、无「更多」提示 | 改为**下拉/选择器**（顶部按钮打开 `MudSheet` 列表：图标+名称+「内置」标注+选中态），图标取 `agent.icon ?? 'lucide:bot'`（R5，不用 `findProviderMeta`） | `AiChatHeader.vue`、新增 `AiChatAgentSheet.vue`、`ai-chat.css` |
| C2 | 三端 | 上下文用量位置不一致（PC 输入区底栏 / APP header） | 统一到**输入区底栏**（PC 现状），APP 将用量入口移到 composer 上方；三端口径一致 | `app` 相关组件、`packages/ai`（PC 不变） |
| C3 | APP | 消息区无角色标识 | 助手/用户气泡补头像或角色名（复用移动端 `Icon` 与既有气泡样式，不引入 antdv） | `AiChatMessageArea.vue`、`ai-chat.css` |
| C4 | APP | 消息操作按钮常显噪音 | 弱化为图标化或合并「更多」，或仅最后一条常显 | `AiChatMessageArea.vue`、`ai-chat.css` |
| C5 | APP | 附件按钮「照片」图标语义窄 | 改「回形针/上传」类图标，并在 aria/提示中说明支持类型 | `AiChatComposer.vue`、locales |
| C6 | PC | 额度「有上限即橙色告警」语义偏重 | 仅在「接近上限/剩余不足」时橙色（按剩余比例阈值判定），否则中性；不限（双 0）保持中性常驻 | `packages/ai/src/views/ai-dialog.vue`（`quotaLimited` 判定） |
| C7 | PC | header 单行元素过多，窄屏易拥挤 | 「详情/额度」进一步收进 Popover 或做宽度自适应/换行优化 | `packages/ai/src/views/components/chat-header.vue` |
| C8 | APP | 回车即发送、移动键盘无 Shift 缺换行路径 | 明确发送仅走按钮或提供换行手势/提示；更新占位文案 | `AiChatComposer.vue`、locales |

### D 组：测试补齐

| 编号 | 内容 | 位置 |
| --- | --- | --- |
| D1 | `buildModelChoices`（来源/置顶/工具护栏）+ `findAgentBoundModelKey` + `resolveEffectiveModelKey` 单测 | `packages/core/src/ai/__tests__/model-choices.test.ts`（迁移自 `views/model-options.test.ts` 语义 + 新增解析链用例） |
| D2 | APP runtime 治理单测（锁定/工具护栏/覆盖确认/恢复默认/来源/判等边界/库内不锁定） | `app/src/views/ai/composables/__tests__/use-ai-runtime.test.ts`（扩充） |
| D3 | APP 删除会话流式拦截单测（当前会话拦截 / 非当前会话放行） | `app/src/views/ai/composables/__tests__/use-ai-session-navigation.test.ts`（扩充） |
| D4 | APP 编辑重发 / 清空对话单测 | `app/src/views/ai/composables/__tests__/use-ai-chat-ui.test.ts`（扩充） |
| D5 | 知识库浏览+内嵌问答（`AiKnowledgeBrowser`）单测 | `packages/ai/src/views/__tests__/ai-knowledge-browser.test.ts`（新增） |
| D6 | APP 知识库浏览 composable 单测（组件测试已存在，不重复） | `app/src/views/ai/composables/__tests__/use-knowledge-view.test.ts`（新增）；`app/src/__tests__/knowledge-view.test.ts` 保持 |
| D7 | C 组交互一致性断言（智能体选择器、角色标识、操作弱化、用量位置、文案） | 对应组件 `__tests__/*.test.ts` 扩充（`AiChatHeader`/`AiChatMessageArea`/`AiChatComposer` 已有测试目录） |

### E 组：性能（P3，采纳）

| 编号 | 内容 | 方案 |
| --- | --- | --- |
| E1 | PC 保存文档表格抽取为同步 import，增大首包 | `packages/ai/src/views/components/document-save-dialog.vue:8` 的静态 `import { extractMarkdownTables } from '../markdown-tables'` 改为异步 `import('../markdown-tables')`（与 APP 侧 `@mud/markdown` 动态 chunk 做法对齐），并跑 `pnpm gate` 验证产物预算 |

---

## 5. 分阶段实施计划

> 每个阶段独立可交付、独立可回退；阶段内先改共享逻辑（D1）再改端侧，最后补测试。

### Phase 1 · 共享下沉 + 治理与健壮性（P1）
1. 新增 `@mud/core/ai` 的 `model-choices.ts`（`buildModelChoices` + `findAgentBoundModelKey` + `resolveEffectiveModelKey`），并从 `index.ts` 导出。
2. PC：`views/model-options.ts` 改薄包装（label 文案等价）；`use-ai-dialog-runtime.ts` 改用 core 函数；**删除** `ai-dialog/agent-model.ts`。
3. 迁移/新增测试（D1）；PC 旧测试精简为 label 组装断言。
4. 修复 A1（含 R3 作用域条件）、A3、A2（含非当前会话放行）。
5. 补测试 D2/D3/D7（A 组相关部分）。
- **验证**：`pnpm --filter @mud/core test`、`@mud/ai` 测试、APP 单测；PC 对话页模型下拉行为不回归。

### Phase 2 · APP 能力补齐（P2）
1. B3（覆盖确认/恢复默认/来源标注，R6 明确空 bound 隐藏）、B4（判等边界）。
2. B1（编辑重发）、B2（清空对话）。
3. B5 仅记录评估结论（不实施）。
4. 补测试 D4。
- **验证**：APP 端到端冒烟（切模型/覆盖确认/编辑重发/清空），三端行为对照。

### Phase 3 · 交互一致性（P2/P3）
1. C1（智能体选择改下拉+图标，R5）、C3（角色标识）、C4（操作按钮弱化）。
2. C2（用量位置统一）、C5/C6/C7/C8。
3. 补测试 D7 其余断言。
- **验证**：设计走查 + 移动端真机/模拟器回归；PC 窄屏回归。

### Phase 4 · 测试与性能收尾（P3）
1. D5 知识库浏览测试补齐；D6 composable 测试补齐。
2. E1 PC 表格抽取异步化。
- **验证**：全量前端门禁绿 + `pnpm gate`（产物预算）。

---

## 6. 风险与回滚

| 风险 | 影响 | 应对 |
| --- | --- | --- |
| 下沉 `model-choices` 改动 PC 模型下拉 | PC 回归风险 | 保持返回 label 文案与现有测试语义等价；纯函数无副作用，易回退 |
| 删除 PC `agent-model.ts` 与改用 core 解析链 | PC 行为变化 | 迁移前以现有测试为基线；core 函数携带等价性单测 |
| APP 智能体选择重构 | 首屏交互变化 | 独立小 PR，先加新组件并保留旧 chip 一键切回，验证后移除 |
| 三端文案/i18n 不一致 | APP 新增中文硬编码 | APP 所有新增文案统一走 `$t` + `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/app/ai.json` 加 key；PC 维持既有中文口径 |
| 用量位置统一引起跨端认知 | 用户习惯 | 作为整体决策一次到位（项目未发布，无兼容包袱） |

回滚策略：按 Phase 独立分支/PR，任一阶段异常可单独 revert；共享下沉保持纯函数可短期「新旧并存」再切换（未发布亦可不并存）。

---

## 7. 验收标准与门禁

**功能验收**
- 三端在「模型锁定（含库内作用域豁免）、工具护栏、覆盖确认、编辑重发、清空对话、来源标注」上行为一致（端专属项明确标注）。
- APP 删除当前会话在生成中被正确拦截，不再出现服务端唯一索引冲突；非当前会话删除不受影响。
- B5 调度提案：本期不做，验收标注为端专属差异。

**测试验收**
- 新增/迁移单测覆盖 A1/A2/A3/B1/B2/B3/B4 与 D1~D7。
- 核心状态机与共享逻辑覆盖率不下降。

**门禁命令（前端，cwd=`frontend/`）**
```powershell
pnpm lint && pnpm typecheck && pnpm test:unit
pnpm check:boundaries        # 改到共享包/APP 边界时必跑
pnpm gate                    # Phase 4（含产物/体积预算）必跑
```
后端无改动，无需 `gate.ps1`；若触及 `@mud/contracts` 类型（本方案不改），再追加前端三端构建冒烟。

---

## 8. 附录 A · 修复后能力矩阵（目标态）

| 能力 | PC | APP（修复后） |
| --- | --- | --- |
| 智能体选择 | 下拉+图标 | 下拉/选择器+图标（C1） |
| 模型来源标注（智能体默认/我的默认/系统默认） | ✅ | ✅（B3） |
| 智能体锁定模型（库内作用域豁免） | ✅ | ✅（A1） |
| 模型工具护栏 | ✅ | ✅（A3） |
| 模型覆盖确认 / 恢复默认 | ✅ | ✅（B3） |
| 编辑重发 | ✅ | ✅（B1） |
| 清空对话 | ✅ | ✅（B2） |
| 删除会话流式拦截（仅当前会话） | ✅ | ✅（A2） |
| 附件/引用/保存文档/提案/历史 | ✅ | ✅ |
| 调度类提案 | ✅ | 端专属差异，本期不做（B5/R6） |

## 9. 附录 B · 涉及文件清单

**新增**
- `packages/core/src/ai/model-choices.ts`
- `packages/core/src/ai/__tests__/model-choices.test.ts`
- `app/src/views/ai/components/AiChatAgentSheet.vue`（C1）
- `packages/ai/src/views/__tests__/ai-knowledge-browser.test.ts`（D5）
- `app/src/views/ai/composables/__tests__/use-knowledge-view.test.ts`（D6）

**修改**
- `packages/core/src/ai/index.ts`（导出 `buildModelChoices` / `findAgentBoundModelKey` / `resolveEffectiveModelKey` / `AiModelChoiceItem`）
- `packages/ai/src/views/model-options.ts`（薄包装，语义等价）
- `packages/ai/src/views/model-options.test.ts`（精简为 label 组装断言，语义迁移至 core）
- `packages/ai/src/views/ai-dialog/agent-model.ts`（**删除**，改用 core）
- `packages/ai/src/views/ai-dialog/composables/use-ai-dialog-runtime.ts`（改用 core 函数）
- `app/src/views/ai/composables/use-ai-runtime.ts`（A1/A3/B3/B4、接入 `buildModelChoices` / `resolveEffectiveModelKey`）
- `app/src/views/ai/composables/use-ai-session-navigation.ts`（A2）
- `app/src/views/ai/composables/use-ai-chat-ui.ts`（B1/B2）
- `app/src/views/ai/components/AiChatHeader.vue`（A1/B2/B3/C1/C2）
- `app/src/views/ai/components/AiChatModelSheet.vue`（A1/A3/B3）
- `app/src/views/ai/components/AiChatMessageArea.vue`（B1/C3/C4）
- `app/src/views/ai/components/AiChatComposer.vue`（C5/C8）
- `app/src/views/ai/AiChatView.vue`（B2 装配）
- `app/src/views/ai/ai-chat.css`（C1/C2/C3/C4 样式）
- `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/app/ai.json`（新增文案 key）
- `packages/ai/src/views/ai-dialog.vue`（C6 额度告警语义）
- `packages/ai/src/views/components/chat-header.vue`（C7）
- `packages/ai/src/views/components/document-save-dialog.vue`（E1）
- 测试：`app/.../composables/__tests__/use-ai-runtime.test.ts`、`use-ai-session-navigation.test.ts`、`use-ai-chat-ui.test.ts`（D2/D3/D4 扩充）；`app/.../components/__tests__/` 相关组件测试（D7）
