# PRD-42 AI 智能体编辑、编排与发布链路缺陷验证分析报告

- 文档性质：缺陷验证与逻辑链路分析（产品经理 + 系统架构师视角），不替代验收基线
- 文档状态：已完成多维方案评审并修订实施口径，实施状态见第八节
- 分析范围：管理端智能体编辑页与编排工作区（`frontend/admin/src/views/ai/agent/**`）、智能体 API（`frontend/admin/src/api/ai/agent/**`）、后端智能体用例与仓储（`backend/framework/MudAdmin.Application/System/AiGovernance`、`AiAgentPublish`、`AiAsset`；`backend/framework/MudAdmin.Domain`；`backend/framework/MudAdmin.Persistence.FreeSql`；`backend/hosts/MudAdmin.Api/Controllers/AI/AiAgentController.cs`）
- 分析方式：前后端源码链路逐段走查、状态机与乐观锁推演、接口契约比对；结论均附代码证据
- 结论：**存在功能缺陷与逻辑断层，且已形成“保存草稿 / 发布后无法继续编辑或发布、需强制刷新页面才能恢复”的确定性死路径**；主干设计（版本快照 + 发布体检单一事实源 + 事务管道默认开启 + 仓储 CAS）方向正确，问题集中在**编辑页会话状态与乐观锁版本生命周期管理、版本历史/发布后的状态同步、编排视图生命周期以及图模式配置与发布校验的一致性**。

---

## 一、结论摘要

| 结论 | 判定 |
| --- | --- |
| 前后端逻辑链条是否完整 | 部分完整：正常单窗口、刷新后重新进入的主路径可通；跨操作/并发/发布后/图模式的分支存在断裂 |
| 是否存在功能缺陷 | 存在。P0 级 4 项、P1 级 8 项、P2 级 6 项（见第三节） |
| 用户反馈“保存草稿后不能再次编辑、也不能发布”是否成立 | 成立，可由多条独立路径触发（见第四节） |
| 是否需要进一步完善 | 需要。建议先修 P0 状态机闭环，再补编排生命周期与图模式一致性，最后补自动化回归 |

**一句话根因**：编辑页的草稿主键、资产版本、草稿版本、表单基线是**分散在多个 composable 中的可变引用**，没有单一会话状态机统一管理；前端在保存成功后主动清空版本号、失败/冲突/版本历史操作/发布成功后又不重建会话，叠加后端“每次保存都同时对资产行与草稿行做强 CAS、且草稿更新强依赖前端提交的旧版本标识”，导致乐观锁一旦失效就进入**无法自愈的 601 死循环或“非草稿版本不可修改”的永久拒绝态**；同时编排工作区在 KeepAlive/智能体切换下缺少历史栈、快捷键、编译态的复位，图模式又锁定配置分节但发布校验仍强依赖被锁定字段。

---

## 二、现状流程与状态模型梳理

### 2.1 编辑页加载链路

入口：`frontend/admin/src/views/ai/agent/index.vue`（列表页“编辑配置 / 编排 / 版本历史 / 发布 / 启停 / 删除”）→ 路由 `/ai/agent-edit/index/:agentId`（或 `/new`、`?templateKey=`、`?view=graph`）→ `edit/index.vue`。

加载顺序：

1. `onMounted` → `page.openFromRoute()`（`composables/use-agent-edit-page.ts:187`）
2. `draft.open(agentId)`（`composables/agent-draft-open.ts:60`）：复位表单与本地锁版本 → 拉取选项 → `aiAgentInfo(agentId)` → 若 `draftVersionId` 存在，按**草稿快照**回填（携带 `agentVersionId`、`draftVersion` 乐观锁）；否则若有 `publishedVersionId`，按**已发布快照**回填并要求保存时由后端新建下一版草稿（并清空 `promptVersion`）
3. `openFromRoute` 在调用 `open()` **之前**就把 `loadedRouteId` 写为当前路由 id（`use-agent-edit-page.ts:190`），后续 `reconcileRoute` 仅在路由身份变化时重新加载（`use-agent-edit-page.ts:209-228`）
4. 编辑页由标签页 KeepAlive 缓存（`onActivated` 置 `active=true` 并尝试校正路由，`onDeactivated` 仅置 `active=false`，`use-agent-edit-page.ts:230-236`）

### 2.2 草稿保存状态机

前端（`use-agent-autosave.ts` + `agent-draft-save.ts`）：

- 表单任意变更 → `saveState=unsaved` → 1.5s 防抖 `flushAutosave()`（`validate=false`）
- 手动“保存草稿”/“发布”/向导完成 → `performSave(true)`（`validate=true`）
- 保存入参：每次更新必带 `agentId`、`version`（智能体资产 CAS）、`agentVersionId`（草稿版本主键）、`draftVersion`（草稿行 CAS）
- 更新成功后将 `assetVersion`、`draftVersion` **同时置为 `undefined`**，下一次保存前由 `refreshLockState` 重新拉取（`agent-draft-save.ts:143-146, 69-77, 130-135`）
- 601 冲突：`saveState=conflict`，自动保存永久停止（`use-agent-autosave.ts:103-111`），但**不刷新版本号也不恢复**；手动保存/发布不检查该状态
- 编排私有保存 `saveOrchestrationQuietly`（`edit/orchestration/use-orchestration-trial.ts:13-27`）绕过自动保存状态机直接调用 `draft.saveDraft`

后端（`SysAiAgentCommands.cs`）：

- `PUT /ai/agent/draft` → `UpdateSysAiAgentDraftCommand`（默认走事务管道，`TransactionPipelineBehavior`）
- 一次保存依次写：智能体资产行（强 CAS，`agent.MarkExpectedVersion(body.Version)`）→ 草稿版本行（仅当 `body.DraftVersion` 存在时强 CAS）→ 知识/MCP/子智能体/技能四张引用关系表
- 无草稿且 `agentVersionId` 为空时回退取已发布快照并新建一条 Draft 版本（`ResolveUpdateSourceAsync` / `SaveVersionAsync`）
- 每次保存都会递增**资产行版本**与**草稿行版本**

### 2.3 发布链路

- 列表页发布与编辑页发布共用 `publish-action.ts:46-94`：
  1. 用 `row.draftVersionId` 拉取 `aiAgentVersionInfo` 取 `version`（草稿行 CAS）
  2. `publish-check` 体检（blocking 阻断 / warning 确认）
  3. `PUT /ai/agent/{id}/publish`，body `{ agentVersionId, version }`
- 后端 `PublishSysAiAgentCommandHandler`（`SysAiAgentCommands.cs:344-410`）：强 CAS（`version.MarkExpectedVersion(command.Version)`）→ 复用 `AiAgentPublishValidator`（与体检同一套规则）→ 冻结提示词与配置 → 归档旧发布版 → 发布当前草稿（`SysAiAgentRepository.cs:145-205`）
- 编辑页发布先 `performSave(true)` 再发布，且 `publishAgent(row, { refresh: async () => {} })`（`edit/index.vue:209-221`）——发布成功后不刷新编辑页任何会话状态；随后 `aiAgentInfo` 仅用于取发布前的行数据

### 2.4 版本历史与编排视图

- 版本历史弹窗（`agent-version-modal.vue`）：快照查看、语义对比、回滚为新草稿、归档已发布版、丢弃草稿；成功后 `emit('reload')`
- 列表页 `@reload="() => refresh()"`；**编辑页 `@reload="() => {}"`**（`edit/index.vue:556`）
- 编排视图：config / graph 两视图，`graph` 时 knowledge/runtime/skills 三分节被“接管”（`use-agent-edit-page.ts:53-57`，`edit/index.vue:124-128, 512` 只加 `pointer-events-none opacity-60`），配置表单值仍随草稿提交
- 配置式 → 编排图通过 `project` 只读投影生成初始 DSL 后写回草稿（`orchestration-workspace.vue:123-158`）
- 画布撤销/重做历史栈（`use-workflow-history.ts`）、全局快捷键（`use-workflow-shortcuts.ts`）、组件/编译态（`use-workflow-editor.ts`）均为工作区组件内生命周期持有

---

## 三、缺陷清单

> 分级：P0 阻断主流程/造成不可恢复状态或静默数据丢失；P1 功能缺陷或明显逻辑断层；P2 一致性与体验风险。

### P0（阻断 / 不可恢复 / 数据丢失）

#### P0-1 乐观锁失效后进入“不可自愈”的 601 死循环，直接表现为保存草稿后再也无法保存、发布按钮点了无反应

- 证据：
  - 版本号仅在 `undefined` 时才补拉：`frontend/admin/src/views/ai/agent/composables/agent-draft-save.ts:130-142`
  - 601 冲突不刷新版本号、不清理旧值，自动保存随后被 `conflict` 状态永久跳过：`use-agent-autosave.ts:89-95, 103-114`
  - 手动“保存草稿”/“发布”不校验 `conflict`，仍携带旧版本提交 → 再次 601：`edit/index.vue:167-172, 209-221`
- 触发场景（均为真实可达）：
  1. 编辑页被 KeepAlive 缓存期间，用户在列表页切换该智能体启停状态（`index.vue:234-247` 走 `aiAgentUpdate`，递增资产行版本）；切回编辑页时同路由身份不重新加载（`use-agent-edit-page.ts:209-228`），`assetVersion` 与库内版本不一致 → 下一次自动保存 601 → 之后所有保存/发布持续 601
  2. 编辑页打开期间通过版本历史执行丢弃草稿 / 回滚 / 归档（`edit/index.vue:556` reload 为空实现），编排页/其他窗口保存导致版本前进
  3. 自动保存与编排“试跑/预览/移除编排图”的直接保存并发（见 P0-3）
  4. 同一智能体在两个浏览器窗口/两个管理员同时编辑
- 影响：用户编辑内容滞留本地、无法落库、无法发布，界面只提示“请刷新后重试”，没有刷新入口；刷新后编辑内容（dirty 仅停留在内存）丢失。

#### P0-2 发布成功后编辑页仍持有“原草稿版本 ID”，再次保存被后端以“只有草稿版本可以修改配置”永久拒绝

- 证据：
  - 编辑页发布传入 `refresh: async () => {}`，发布成功后不刷新 `agentVersionId` / `assetVersion` / `draftVersion`、不重新加载：`edit/index.vue:209-221`
  - 发布后该版本状态由 Draft 变为 Published（`SysAiAgentVersion.Publish`），草稿槽为空
  - 下次保存时 `refreshLockState` 仍按旧 `agentVersionId` 拉取（此时已是已发布行）并提交给 PUT draft：`agent-draft-save.ts:69-77, 130-142`
  - 后端仅接受草稿版本：`SysAiAgentCommands.cs:288-297`（非 Draft 抛“只有草稿版本可以修改配置”）
- 影响：发布成功即“锁死”当前编辑页会话；保存草稿、再次发布都先经过保存而失败，必须手动刷新页面重新进入。列表页发布后再打开编辑页不受影响，因此表现为“有时候”。
- 同源问题：版本历史弹窗的 reload 在编辑页是空实现（P0-4），归档/回滚/丢弃草稿同样会让编辑页持有失效版本。

#### P0-3 编排私有保存绕过保存状态机，与自动保存/手动保存并发产生 601，并破坏保存状态显示

- 证据：
  - `saveOrchestrationQuietly` 直接调用 `draft.saveDraft({ validate:false })`，不经过 `performSave`、不检查 `draft.saving`、不维护 `saveState`：`edit/orchestration/use-orchestration-trial.ts:13-27`
  - `save()` 入口没有 `if (saving.value)` 单飞保护，只在被 `performSave` 调用时才检查 `saving`：`agent-draft-save.ts:90-112`
  - `flushAutosave` 与编排保存可同 tick 竞态：前者先发 PUT 未返回时后者再次携带同一组 `version/draftVersion` 提交
- 影响：一方成功、一方 601；插图/拖拽画布后 1.5s 自动保存恰与“试跑/移除编排图”重叠即可触发 P0-1 死循环；且编排侧保存失败后本地 `form` 已被改写（如移除编排图先改 `orchestrationMode='config'` 再保存，失败也继续 `emit('config')`，`orchestration-workspace.vue:160-175`），形成前后端配置分叉。

#### P0-4 版本历史操作在编辑页不刷新会话；丢弃草稿/回滚/归档后续保存必然失败或写错版本

- 证据：`edit/index.vue:556` `<AgentVersionModalComponent @reload="() => {}" />`
- 影响链：
  - 丢弃草稿：编辑页 `agentVersionId` 指向已删除/失效版本，后续 PUT 报“智能体版本不存在”
  - 回滚为新草稿：后端新建 Draft 版本，编辑页仍持有旧版本 ID
  - 归档已发布版：编辑页按已发布快照打开的会话不感知
  - 列表页同一弹窗有 `refresh`，两处行为不一致，属明显逻辑断层

### P1（功能缺陷 / 逻辑断层）

#### P1-1 保存过程中的用户编辑被静默标记为“已保存”

- 证据：`agent-draft-save.ts:114-123` 在请求前组装 payload；`:154-155` 在请求返回后调用 `markPristine()`，而 `markPristine` 用**当前** `form` 快照覆盖基线（`use-agent-draft.ts:67-69`）；请求期间表单并未锁定（`callbacks.lock` 在编辑页是空函数，`edit/index.vue:67`）
- 影响：保存期间继续输入的内容不在本次 payload 中，却随新基线变为 `dirty=false`，不会触发自动保存，直接丢失；用户以为已保存。

#### P1-2 `performSave` 在保存进行中返回 `undefined`，保存与发布入口无任何反馈

- 证据：`use-agent-autosave.ts:80-82`；`edit/index.vue:167-172` 与 `:209-221` 均直接 `if (!outcome) return`
- 影响：点击“保存草稿”或“发布”时若自动保存正在进行，按钮无 loading 态（发布按钮 `:loading` 未绑定 `saving`，`:disabled` 也未禁用），点击后无提示、无动作，用户只能反复点击；与“不能发布”的主观现象一致。

#### P1-3 版本历史/列表启停与编辑会话的资产版本相互干扰

- 证据：`index.vue:234-247` 启停用整行回传 `version` 做资产 CAS；草稿保存也会更新资产行（`SysAiAgentCommands.cs:266-274`）
- 影响：资产级字段（名称/状态/适用端）与草稿配置共用一个资产 CAS 版本号，任何一侧保存都会使另一侧会话失效；这是“有时候”出现 P0-1 的核心结构性原因。应拆分“资产信息保存”和“草稿配置保存”的并发语义，或编辑页在每次保存前/冲突后强制刷新版本。

#### P1-4 后端草稿更新强 CAS 依赖可选字段 `DraftVersion`，缺失即退化为弱 CAS

- 证据：校验器仅在 `HasValue` 时校验（`SysAiAgentValidators.cs:120-121`）；处理器仅在 `body.DraftVersion.HasValue` 时 `MarkExpectedVersion`（`SysAiAgentCommands.cs:323-326`）
- 影响：调用方漏传 `draftVersion` 时不报错，按加载瞬间版本更新，陈旧客户端可覆盖他人刚保存的草稿（丢失更新）；与仓库“强 CAS”约定不一致。前端在 `refreshLockState` 取不到版本等边界情况下会以 `undefined` 提交。

#### P1-5 编排工作区跨智能体复用时不复位撤销栈、选中态与编译态，可把 A 智能体的图“撤销”进 B 智能体

- 证据：
  - `useWorkflowHistory` 仅初始化一次 `lastSerialized`，无“外部载入新图”的复位入口；`reset()` 只在进入/移除编排时调用（`orchestration-workspace.vue:146, 171`）
  - `open()` 重新加载另一智能体后 `form.workflow` 被整体替换，历史观察器会把旧图压入 `past`（`use-workflow-history.ts:47-57`）
  - 工作区监听仅 `[form.orchestrationMode, !!form.workflow]`（`orchestration-workspace.vue:97-112`），智能体切换后同值不重编译、不重新 fitView；`compiledOnEntry` 恒为 true
  - `selectedNodeId`、`selectedEdgeIndex`、`trialPayload`、`trialNodeStates` 同样未复位
- 影响：在缓存标签内切换智能体时，画布撤销可把上一个智能体的 DSL 写回并自动保存到当前智能体（跨智能体配置污染）；编译问题清单与试跑状态串用。

#### P1-6 编排全局快捷键与自动保存定时器在 KeepAlive 停用页仍生效

- 证据：`useWorkflowShortcuts.ts:17-39` 只在 `onMounted/onBeforeUnmount` 挂载/卸载 window keydown，无 `onDeactivated/onActivated`；`useAgentAutosave` 只在 `onBeforeUnmount` 清定时器（`use-agent-autosave.ts:156-163`），编辑页停用时 `active=false` 不阻止定时器触发
- 影响：用户切到列表/其他页时，按 Delete/Ctrl+Z 可能仍作用于隐藏画布并改写隐藏表单，随后后台自动保存落库；`beforeunload` 与 `onBeforeRouteLeave` 只在激活路由生效，隐藏页的未保存修改缺保护。

#### P1-7 编排图模式锁定配置分节，但发布校验仍强制校验被锁定字段，形成“无法修复的阻断”

- 证据：
  - `AGENT_EDIT_TAKEN_OVER_KEYS = knowledge/runtime/skills` 只做 `pointer-events-none opacity-60`（`use-agent-edit-page.ts:53-57`、`edit/index.vue:512`）；模型/提示词/知识库配置的唯一编辑入口在 `AgentRuntimeTab.vue` / `AgentKnowledgeTab.vue`，图中仅只读展示 `form.modelKey`（`orchestration-workspace.vue:209`）
  - 后端发布规则无差别注册并执行：`ModelPublishRule` 校验 `draft.ModelKey`、`PromptPublishRule` 校验 `draft.Prompt`、`KnowledgePublishRule` 校验配置级 `knowledgeIds`，`OrchestrationPublishRule` 再校验图节点（`ApplicationExtensions.cs:35-43`）
- 影响：图模式智能体一旦顶层模型被停用、提示词升版触发 `prompt_version_conflict`、配置级知识库停用，编辑页既无法修改被接管分节（仅能移除编排图，丢失整个图），也无法发布；提示“请刷新后改选最新版本”在图上无处可改。配置级与图级两套事实源同时参与发布体检，语义应明确：图模式仅以图节点/顶层运行参数为准，或提供可编辑入口。

#### P1-8 编排移除/进入失败后本地状态与后端分叉

- 证据：
  - `removeOrchestration`：先改 `form.orchestrationMode='config'`、`form.workflow=null`，调用 `saveOrchestrationQuietly` 但**忽略返回值**继续 `emit('config')`（`orchestration-workspace.vue:160-175`）
  - `enterOrchestration`：先把本地写成 `graph + result.workflow`，第二次保存失败直接 `return`，不回滚本地（`orchestration-workspace.vue:139-145`）
- 影响：保存失败后 UI 与库内配置不一致；未处理的 `dirty` 会被后续自动保存落库或留在本地造成误操作。

#### P1-9 详情加载失败后的缓存状态导致再次进入同一智能体无法加载，且可能误建新智能体

- 证据：
  - `openFromRoute` 在 `draft.open` 之前就写入 `loadedRouteId`（`use-agent-edit-page.ts:187-195`）
  - `open()` 捕获异常后复位表单、`isUpdate=false`，调用 `close` 跳回列表（`agent-draft-open.ts:118-124`）；`currentAgentId` 在 try 之前已赋值且未回滚（`agent-draft-open.ts:66`）
  - 再次进入同一 `agentId` 时 `reconcileRoute` 判定身份相同直接返回（`use-agent-edit-page.ts:217-221`）
- 影响：网络抖动等一次加载失败后，该缓存实例永久停留在空白表单状态，用户看到空白“新建”表单却挂在既有 `agentId` 路由下，保存会按新建逻辑创建新智能体。

#### P1-10 发布后列表与编辑页的草稿/已发布标签停留在旧值；发布失败无恢复引导

- 证据：`publish-action.ts:76-93` 的 `onOk` 无 try/catch、无失败态、无成功后状态刷新约定；编辑页 `refresh` 为空（同 P0-2）；`publish-check` 的 blocking 问题只弹文本，不带 `nodeId/field` 定位（`publish-action.ts:62-74`，模型定义见 `api/ai/agent/model.d.ts:56-66`），图模式编译问题无法一键跳到出问题节点
- 影响：发布被阻断时用户只能看到一段文案，需要自行进编排图逐节点排查；发布并发失败（CHECK 与 Publish 之间有人改了提示词）时后端把 `prompt_version_conflict` 复用为 601 冲突码（`SysAiAgentCommands.cs:373-376`），前端无对应引导，与“数据版本冲突”语义混淆。

#### P1-11 “保存草稿”成功提示文案与自动成功提示重复/语义错位

- 证据：`putWithMsg` 本身带成功提示（`packages/core/src/runtime/http.ts:477-479`）；`edit/index.vue:167-172` 又弹出 `publishAfterSaveTitle`（实际文案为“草稿已保存”，见语言包）——重复提示；且 `save()` 成功时 `close` 默认 `true`，而编辑页调用时强传 `close:false`，`confirm()` 与 `callbacks.close` 在编辑页已成死代码，说明该组合式函数仍保留弹窗时代语义，后续维护易误用。

### P2（一致性与体验风险）

#### P2-1 图模式提交的 `config` 与图节点参数并存，草稿/发布快照中存在两套模型、知识、技能声明

- 证据：`buildAgentConfig` 全量提交扁平表单（`agent-draft-config.ts:194-251`）；`OrchestrationPublishRule` 校验节点参数，`ModelPublishRule/KnowledgePublishRule/SkillPublishRule/PromptPublishRule/SubAgentPublishRule` 仍按配置字段校验；发布冻结同时写入两者（`AiAgentConfigCodec.Freeze`）
- 风险：归档快照与版本对比语义膨胀，配置哈希受图布局坐标与无关配置字段影响；后续规则改一处漏一处。

#### P2-2 回滚草稿携带冻结提示词正文，发布时跳过提示词版本冲突校验

- 证据：`RollbackSysAiAgentCommandHandler` 原样复制源快照 `ConfigJson`（含 `prompt.content` 冻结正文，`SysAiAgentCommands.cs:452-458`）；`PromptPublishRule` 只要读到冻结正文就直接采用并跳过版本比对（`PromptPublishRule.cs:15-20`）；`UpdateSysAiAgentDraftCommandHandler` 保存时若键/版本匹配会继续保留冻结正文（`AiAgentConfigCodec.cs:54-74`）
- 风险：回滚生成的草稿在提示词资产发生改版后仍可静默用旧正文发布，且编辑页表单不解析 `prompt.content`，用户无感知；应改为草稿一律剥离冻结正文，发布时再按引用/锁定版本解析。

#### P2-3 并发首建草稿依赖唯一索引兜底，缺少友好冲突语义

- 证据：`GetNextVersionNoAsync` 为读最大值 +1（`SysAiAgentRepository.cs:108-113`），并发时由 `uk_sys_ai_agent_version_agent_no` 唯一索引报错（`AiAssetEntityMappings.cs:84`）；`CreateSysAiAgentDraftCommand` 未做幂等键/单飞，`ExistsByKeyAsync` 检查亦为 TOCTOU
- 风险：双击保存/模板页重入/两窗口同时编辑“仅已发布”的智能体时，前端收到数据库异常类错误而非可重试的 409/601 冲突；同一智能体理论可能出现多条草稿（受版本号唯一约束只挡住同版本号，不挡两条不同 versionNo 的 Draft，`GetDraftAsync` 仅取最大 versionNo，另一条残留会导致回滚被“已有草稿”永久拒绝）。

#### P2-4 后端草稿保存与版本发布缺少“是否与当前发布快照一致/有无实质变更”的语义，发布可重复制造无变更新版本

- 证据：编辑页发布前无条件 `performSave(true)`（`edit/index.vue:209-210`），即使无 dirty；后端 `PublishSysAiAgentCommandHandler` 未比较 `ConfigHash` 与已发布快照
- 风险：每次点发布都递增资产与草稿版本、制造新的版本号与归档记录，版本历史噪音增大、并发窗口扩大。

#### P2-5 前端保存校验只覆盖当前挂载分节

- 证据：编辑页仅渲染 `activeComponent` 一个分节（`edit/index.vue:123, 513`）；Ant Design Form 只注册当前已挂载的 `FormItem`，`instance.validate()` 不会校验未挂载分节；且 `formRules.orchestrationMode` 找不到对应 `FormItem`（`agent-draft-rules.ts:171` 无消费方）
- 风险：校验失败定位与保存拦截只在当前分节生效；自动保存本来就 `validate=false`，会先把不完整配置落库，最终发布体检才暴露，前后端校验口径不一致。

#### P2-6 编辑页未区分“资产字段差异”和“草稿配置差异”，自动保存写放大

- 证据：任意表单变化（含拖拽画布坐标、切换折叠面板外部状态除外）都会触发整包草稿 PUT，同时重写资产行与四张关系表（`SysAiAgentCommands.cs:266-340`）
- 风险：1.5s 节流在画布拖动中持续落库，写库与版本递增频率高，冲突概率与审计噪音显著上升；布局位置变动也会改变配置哈希。

---

## 四、“保存草稿后不能再次编辑、也不能发布”专项根因

按可达性与确定性排序：

1. **601 冲突死循环（P0-1）**：任一外部版本推进（列表启停、另一窗口保存、版本历史操作、编排私有保存并发）使编辑页持有的资产/草稿版本过期。首次失败后前端不刷新版本且自动保存停摆，之后所有保存与发布都带走旧版本，持续 601。用户观感即“保存草稿后无法再编辑、发布点击无效/报冲突”。（`agent-draft-save.ts:130-142`、`use-agent-autosave.ts:103-114`、`edit/index.vue:167-221`）
2. **发布/版本历史后的会话失效（P0-2、P0-4）**：发布成功后草稿已转为 Published，编辑页仍持有旧版本 ID；版本历史在编辑页 reload 为空实现，丢弃草稿/回滚/归档后同样持有失效版本。后续保存被后端明确拒绝“只有草稿版本可以修改配置/智能体版本不存在”，发布入口又会先执行保存而必然失败。（`edit/index.vue:556, 209-221`、`SysAiAgentCommands.cs:288-297`）
3. **并发保存撞车（P0-3）**：编排“试跑/移除编排图”绕过状态机直接 PUT，与自动保存或手动保存叠加时同版本提交，一方 601 并进入路径 1。（`use-orchestration-trial.ts:13-27`、`agent-draft-save.ts:90-112`）
4. **点击被静默吞掉（P1-2）**：自动保存进行中点击“保存草稿/发布”，`performSave` 返回 `undefined`，页面无任何反馈，直观像“不能保存/不能发布”。
5. **图模式锁定导致的无解阻断（P1-7）**：进入编排图后 runtime/knowledge/skills 被接管无法编辑，但发布校验仍强制检查配置级模型/提示词/知识库；模型停用、提示词升版或知识库停用后发布被阻断，且无处修复，只能移除编排图。
6. **加载失败后的死缓存（P1-9）**：首次打开失败后同一缓存实例不再重载，再次从列表点“编辑”看到空白表单，表现为“不能再次编辑”。

---

## 五、前后端逻辑链条完整性评估矩阵

| 环节 | 前端 | 后端 | 链条结论 | 缺口 |
| --- | --- | --- | --- | --- |
| 读取草稿/快照回填 | 有草稿读草稿，无草稿读已发布并清空 `promptVersion` | Vo 同时回填 draft/published id 与 version | 基本闭环 | 加载失败缓存不重试（P1-9）；快照冻结正文对前端不可见（P2-2） |
| 草稿保存并发控制 | 资产+草稿双版本，成功即清空待补拉，冲突不自愈 | 资产强 CAS、草稿 CAS 可选，事务覆盖资产+版本+引用 | 有缺口 | 601 无恢复（P0-1）；`DraftVersion` 可选弱化 CAS（P1-4）；写放大（P2-6） |
| 草稿保存一致性 | 1.5s 自动保存、手动保存、编排私有保存三套入口 | 同一 PUT draft 接口 | 有缺口 | 无单飞（P0-3）；保存中编辑被并入基线（P1-1）；静默返回（P1-2） |
| 编排图编辑 | 全量写入 `form.workflow`，撤销栈/快捷键/选中态/编译态组件内持有 | 投影只读计算；编译独立端点；`graph` 模式发布走专用规则 | 有缺口 | 跨智能体状态串用（P1-5）；停用页快捷键/定时器（P1-6）；进入/移除失败分叉（P1-8）；锁定与校验冲突（P1-7） |
| 发布前体检 | publish-check → blocking 弹错 / warning 确认 | 体检与发布共用 `AiAgentPublishValidator`（好） | 基本闭环 | blocking 问题无法定位到节点（P1-10）；编辑页与列表页发布体验不一致 |
| 发布执行 | 编辑页先保存再发布，refresh 空实现；列表页发布后刷新 | 冻结提示词/配置、归档旧版、发布新版、全事务 + 强 CAS | 有缺口 | 发布后会话不刷新（P0-2）；提示词冲突复用 601（P1-10）；无变更重复发布（P2-4） |
| 版本历史 | 弹窗内回滚/归档/丢弃并 emit reload | 回滚要求无草稿；归档仅已发布；丢弃清理引用 | 有缺口 | 编辑页 reload 空实现（P0-4）；弹窗未前置提示“已有草稿不可回滚” |
| 资产治理字段 | 列表启停与编辑保存都改资产行 | 资产级字段保存即生效 | 有缺口 | 与草稿共享 CAS 版本互相作废（P1-3） |
| 权限与审计 | 页面按钮按 `ai:agent:*` 控制 | 控制器权限+OperLog 齐全 | 闭环 | — |

---

## 六、完善建议（按优先级）

### 6.1 P0 修复（必须先做，阻断主流程）

1. **建立编辑页会话状态机（唯一事实源）**
   - 将 `currentAgentId / agentVersionId / draftVersion / assetVersion / dirty 基线 / saveState / inFlight` 收口为一个 `AgentEditorSession` 状态机；所有保存入口（自动、手动、编排、试运行、发布前保存、版本历史后）都经同一 `commit()`，内部做单飞队列（in-flight 时合并/排队并返回明确结果，而不是 `undefined`）。
   - 保存成功后不再简单清空版本号，而是**带回服务端返回的新版本或立即 `refreshLockState()` 原子更新**；601 冲突统一走“刷新最新版本 → 保留本地未提交 diff → 提示并允许一键重载/覆盖重试”，自动保存进入 `conflict` 后仍允许手动“刷新并重试”，禁止静默死循环。
2. **保存成功后的基线以“提交时的 payload 快照”为准**
   - 请求前记录提交快照，成功后只把该快照设为基线；若期间表单又发生变化，保持 `dirty=true` 并继续调度自动保存；保存期间可选锁定表单或至少保留未保存标记。
3. **发布与版本历史后强制重建会话**
   - 编辑页 `publishAgent` 成功后：重新 `aiAgentInfo` + 刷新版本锁状态/重新加载编辑页（或明确清空 `agentVersionId` 走“已发布快照 → 保存时新建草稿”路径）；发布按钮展示 loading，失败给出可操作提示。
   - 编辑页版本历史 `@reload` 改为重新加载草稿锁状态（保留或放弃本地未保存修改需二次确认），与列表页行为一致；丢弃/回滚/归档后失效的 `agentVersionId` 必须重置。
4. **编排保存统一入口**
   - `saveOrchestrationQuietly` 改走会话状态机的 `commit()`；移除编排/进入编排失败必须回滚本地表单或停止后续状态切换（保存成功后再 `emit('config')`）。
5. **编辑页加载失败可重试**
   - 先调用 `open()` 成功后再写 `loadedRouteId`；失败时不跳回列表（或标记 `loadFailed` 并在下次激活强制重试），并回滚 `currentAgentId`。

### 6.2 P1 修复（逻辑闭环与生命周期）

1. **编排工作区生命周期复位**：监听“当前会话身份（agentId + 草稿版本 ID）”变化，切换时重置 `useWorkflowHistory.reset()`、`compiledOnEntry=false`、选中态、编译 issue、试跑状态并按新图重新编译/`fitView`；`useWorkflowShortcuts` 与自动保存定时器改为 `onActivated/onDeactivated` 启停（或判断编辑页激活态）。
2. **图模式事实源统一**：明确 graph 模式下发布校验只校验图运行时实际消费的字段（节点参数 + 必需的会话级基本配置）；要么在编排侧提供顶层模型/提示词/知识库的编辑入口，要么让发布校验在 graph 模式下跳过被接管配置分节，并在切换时给出字段归属说明。`PromptPublishRule` 的版本冲突提示必须附带可达的修复路径。
3. **后端强 CAS 收紧**：`UpdateSysAiAgentDraftCommandValidator` 要求存在草稿时 `DraftVersion` 必填（或由服务端直接以请求内 `AgentVersionId` 读到的版本作为强 CAS 期望并校验客户端一致性）；草稿首建增加幂等/单飞与友好冲突码（唯一索引冲突转 409/601 可重试），数据库层保证“同一智能体至多一条 Draft”（或用版本号事务内锁定）。
4. **发布失败语义**：`prompt_version_conflict` 不要复用 601，新增明确错误码/结构化 payload；`publish-check` blocking 问题在前端渲染为可点击条目，编辑页/编排页按 `nodeId + field` 定位节点并聚焦参数。
5. **提示词冻结分离**：草稿 ConfigJson 一律不写 `prompt.content`；`PromptPublishRule` 仅在 `version.Status != Draft` 时接受冻结正文；回滚生成的草稿剥离冻结正文，按当前提示词引用重新解析。
6. **发布入口统一**：抽一个“保存并发布”用例（前端或后端一次接口/一次事务：保存草稿并校验发布），避免编辑页与列表页两套流程；无变更不重复制造新版本。
7. **资产与草稿保存解耦**：`PUT /ai/agent/draft` 仅更新草稿维度字段，资产治理字段（名称/说明/图标/状态/适用端）走独立资产更新接口与独立版本号；编辑页仅在资产字段 dirty 时才调用资产更新，避免列表启停直接作废草稿会话。

### 6.3 P2 完善

1. 明确版本号/哈希只覆盖语义配置（排除 `layout` 坐标），或版本对比时忽略布局差异。
2. 表单校验改为整表/多分节规则统一注册（或保存时按配置 Schema 做一次全量校验），避免只校验当前挂载分节；移除或接线无用规则 `orchestrationMode`。
3. 统一成功提示：`WithMsg` 与页面自定义 toast 去重，清理编辑页死代码（`confirm()` / `callbacks.onPublish` / 重复提示文案）。
4. 版本历史弹窗：草稿存在时禁用/提示“回滚需先丢弃草稿”，归档前展示受影响端列表，并统一从编辑页/列表页触发同一刷新协议。
5. 保存按钮/发布按钮统一 `in-flight` 禁用与 loading 态，冲突时提供明确“刷新最新版本并保留本地修改”动作。
6. 为编辑页增加“草稿已过期/版本已变更”横幅并支持一键重载（区分“资产信息变化”和“配置冲突”）。

### 6.4 建议补充的自动化回归

1. 保存 601 后再次点击保存/发布：必须触发版本刷新并成功（或给出可恢复提示），不得静默失败。
2. 发布成功后不刷新页面继续编辑并再次发布：应自动生成新草稿并成功发布（或明确引导重新加载），不得报“只有草稿版本可以修改配置”。
3. 编辑页执行版本历史丢弃/回滚/归档后继续保存：会话自动对齐最新草稿。
4. 自动保存进行中点击保存/发布：有明确等待/合并结果，无静默返回。
5. 保存请求在途期间修改表单：修改不被 `markPristine` 吞掉，自动保存再次触发。
6. 编排工作区在缓存标签下从智能体 A 切到 B：撤销栈/选中态/编译问题/试跑态已复位，撤销不会写出 A 的图。
7. 停止激活编辑页期间按 Delete/Ctrl+Z：不修改隐藏画布，不触发后台保存。
8. graph 模式模型停用/提示词升版场景：发布体检给出与图节点一致的可修复诊断，不产生“提示去改但改不了”的死阻断。
9. 列表启停与编辑页并存：不因资产版本递增导致草稿会话进入不可恢复冲突。
10. 图模式发布体检与发布命令诊断一致（同一 validator 已具备，补 UI 定位回归）。

---

## 七、需要人工/环境复核的冒烟清单

以下为静态走查结论，建议在测试环境按顺序执行并记录：

1. 新建 → 自动保存创建草稿 → 保存草稿 → 发布 → 不刷新继续编辑 → 再次保存/发布（验证 P0-2）。
2. 编辑页保持打开 → 列表页切换同一智能体启停 → 回到编辑页修改并保存（验证 P0-1）。
3. 编辑页保持打开 → 版本历史丢弃草稿 → 返回编辑页保存（验证 P0-4）。
4. 编排图页面连续拖拽节点或添加节点，恰在自动保存窗口点击“试运行/移除编排图”（验证 P0-3）。
5. 标签页缓存下从智能体 A 编排图切到智能体 B 编排图后按 Ctrl+Z / Delete，再回看 A/B 草稿（验证 P1-5、P1-6）。
6. 配置式智能体进入编排图后停用其顶层模型/升级提示词，尝试发布并按提示修复（验证 P1-7）。
7. 网络断开时打开编辑页一次，恢复后再次从列表进入同一智能体（验证 P1-9）。

---

## 附：关键证据索引

- `frontend/admin/src/views/ai/agent/edit/index.vue:167-172, 209-221, 556`
- `frontend/admin/src/views/ai/agent/index.vue:234-247`
- `frontend/admin/src/views/ai/agent/publish-action.ts:46-94`
- `frontend/admin/src/views/ai/agent/composables/agent-draft-save.ts:90-188`
- `frontend/admin/src/views/ai/agent/composables/use-agent-autosave.ts:77-185`
- `frontend/admin/src/views/ai/agent/composables/agent-draft-open.ts:60-128`
- `frontend/admin/src/views/ai/agent/composables/use-agent-edit-page.ts:53-57, 187-236`
- `frontend/admin/src/views/ai/agent/edit/orchestration/orchestration-workspace.vue:97-175`
- `frontend/admin/src/views/ai/agent/edit/orchestration/use-orchestration-trial.ts:13-94`
- `frontend/admin/src/views/ai/agent/edit/orchestration/use-workflow-history.ts:6-95`
- `frontend/admin/src/views/ai/agent/composables/use-workflow-shortcuts.ts:17-39`
- `frontend/admin/src/views/ai/agent/composables/agent-draft-rules.ts:171-182`
- `backend/framework/MudAdmin.Application/System/AiGovernance/SysAiAgentCommands.cs:248-410, 412-461`
- `backend/framework/MudAdmin.Application/System/AiGovernance/SysAiAgentValidators.cs:100-135`
- `backend/framework/MudAdmin.Application/System/AiAgentPublish/*.cs`
- `backend/framework/MudAdmin.Application/System/AiAsset/AiAgentConfigCodec.cs:54-74`
- `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/AiGovernance/SysAiAgentRepository.cs:108-113, 121-205`
- `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/EntityMappings/AiAssetEntityMappings.cs:68-86`
- `backend/hosts/MudAdmin.Api/Controllers/AI/AiAgentController.cs:30-168`

---

## 八、多维方案评审结论与修订实施口径

评审结论：报告识别的 P0 死路径（601 死循环、发布后会话锁死、编排私有保存绕过状态机、版本历史不刷新）与 P1 逻辑断层均经源码复核成立，方案方向正确，但需在实现口径上做三处修订并收敛为一次性重构（项目未发布，不保留兼容过渡分支）。

### 8.1 产品经理视角

- 问题真实性成立：保存草稿/发布后无法继续编辑是四条独立路径叠加的确定性结果，用户感知一致。
- 最优解判断：不引入额外接口层“保存并发布”组合用例的复杂度，而是先修会话状态机（版本号随保存结果原子回写、冲突可自愈、保存与发布使用同一单飞队列），并让资产治理字段与草稿配置各自持有乐观锁，避免列表启停作废编辑会话。图模式不做“跳过校验”的妥协：后端运行期仍消费顶层模型、提示词与知识配置（`AiAgentTurnResolver` 与 `AiOrchestrationRunContextProvider`），因此修订为**移除图模式对运行配置/知识召回/技能工具分节的编辑锁定**，让发布体检的修复路径可达。
- 业务语义修订：提示词版本冲突不再复用 601 通用“数据被修改”语义，改为可读的业务拒绝；草稿不再保存冻结提示词正文，发布时统一按引用与锁定版本解析并冻结，回滚草稿改为重新解析当前提示词，避免静默沿用旧正文。

### 8.2 系统架构师视角

- 前后端闭环：`SysAiAgentDraftResult` 增加 `draftVersion`（草稿行乐观锁版本）随保存响应原子回写，前端不再在保存成功后清空版本号再补拉；草稿更新强 CAS 收紧为“草稿版本必填，否则拒绝”，去掉可选字段弱化通道。
- 资产与草稿解耦：`PUT /ai/agent/draft` 仅更新草稿配置、版本行与关系表，不再写资产行；资产字段（名称/说明/图标/状态/适用端）走既有 `PUT /ai/agent` 与独立资产 CAS，前端仅在资产字段相对加载基线有变化时调用。
- 并发一致性：保存入口在草稿保存层做请求队列单飞（自动保存、手动保存、编排保存、试运行前保存、发布前保存共用），消除同版本并发 PUT；版本号创建的唯一索引冲突转换为可重试的 601 语义。
- 编排生命周期：编排工作区按会话身份（`sessionKey` + 当前智能体）复位撤销栈、选中态、编译态、试跑态与投影告警；快捷键与自动保存定时器随 KeepAlive 激活态启停。
- 加载失败可重试：`openFromRoute` 仅在加载成功后记录 `loadedRouteId`，失败后保留错误态并提供重试入口，不再跳回列表或产生死缓存。

### 8.3 高级程序员视角（重复与冗余清理）

- 删除弹窗时代残留：`confirm()`、`callbacks.onPublish`、`callbacks.onReload`、`callbacks.lock`、`publishAfterSave*` 引导与 `save({ close, publishGuide })` 分支；保存层只保留 `{ validate }`。
- 删除编辑页重复成功提示（`putWithMsg` 已提示），清理 `AgentDraftCallbacks` 无用回调与 Publish 页空 `refresh: async () => {}`。
- 编排保存不再自建 `saveOrchestrationQuietly` 旁路状态机，改为经编辑页注入的同一 `commit` 队列。

### 8.4 质量保障视角

可落地回归均补为自动化用例（前端 Vitest 组件/hook 单测 + 后端 xUnit 单测）：

1. 601 冲突后刷新版本并允许手动静默重试成功；自动保存停止但手动保存/发布可自愈。
2. 保存响应回写草稿版本，连续保存不再额外补拉锁版本。
3. 保存请求在途期间修改表单不被 `markPristine` 吞掉。
4. 发布成功后重建会话（重新加载智能体与草稿/发布快照），不刷新页面可继续编辑并再次发布。
5. 版本历史操作后在编辑页触发会话重载，失效版本号被重置。
6. 资产启停与草稿会话解耦：列表启停不再导致草稿保存冲突。
7. 编排切换到另一智能体时撤销栈/选中/编译/试跑复位；停用页快捷键与定时器不生效。
8. 图模式运行配置/知识/技能分节可编辑，发布阻断可修复；图节点发布阻断携带 `nodeId` 时可定位。
9. 后端：草稿保存强 CAS（缺 `DraftVersion` 拒绝）、草稿不写资产行、草稿/回滚不携带冻结提示词、提示词冲突不再返回 601、保存响应返回 `draftVersion`。

### 8.5 实施批次

- 第一批（后端）：契约结果字段、草稿保存强 CAS 与资产解耦、提示词冻结分离、发布语义、并发唯一冲突转换与后端单测。
- 第二批（前端）：保存/会话状态机、资产独立更新、发布与版本历史会话重建、加载失败重试、图模式分节解锁。
- 第三批（前端编排）：编排保存统一入口、进入/移除失败回滚、会话身份复位、激活态快捷键与定时器。
- 第四批：前端回归单测、前后端门禁与文档/状态收口。

### 8.6 实施状态

已按 8.5 四批口径完成一次性重构，未保留兼容过渡分支：

- 后端：`SysAiAgentDraftResult` 增加 `DraftVersion` / `AssetVersion`，草稿保存强 CAS 且不写资产行，草稿/回滚不携带冻结提示词，发布阻断改为业务异常，唯一索引冲突转 601 语义，配置对比忽略 `$.workflow.layout`；OpenAPI 基线已同步新增响应字段。
- 前端编辑会话：保存请求队列单飞、响应原子回写版本号、601 冲突自愈、在途编辑保持未保存、资产字段独立 CAS、发布与版本历史操作重建会话、加载失败可重试、移除图模式分节锁定。
- 前端编排：编排保存统一经编辑页注入的 `saveNow`，进入/移除失败回滚本地状态，按会话身份复位撤销/选中/编译/试跑状态，快捷键与自动保存随 KeepAlive 激活态启停，发布阻断携带 `nodeId` 时可定位。
- 回归：后端智能体相关单测 80 条通过；前端智能体模块单测 190 条通过；前端 `typecheck`、`lint`（含全部门禁脚本）与相关构建预算检查通过。

### 8.7 验收复核与补充修复

复核四批实施后补充修复以下遗留问题（同步回归用例与需求说明）：

- 自动保存冲突态不再被表单监听器改写为未保存，冲突后继续编辑不会自动恢复保存并静默覆盖远端最新草稿；离开页面时同样跳过冲突态自动保存，只允许显式手动保存或放弃，手动保存成功后状态机恢复。
- 编排工作区按会话身份复位时额外清空编译问题/错误/结果态，并用请求序号丢弃旧图在途编译响应；移除编排图保存失败时保留试跑态；进入编排图在保存成功后的本地异常不再回写已落库配置。
- 草稿保存中资产字段落库成功即更新资产基线，避免后续草稿失败时重复提交同一批资产变更；发布按钮不再因暂无草稿版本而禁用，编辑页可直接经保存新建草稿后再次发布。
- 文档同步：`docs/需求说明-05-AI.md` 更新双版本并发口径、提示词冻结分离口径，以及 graph 模式配置分节可编辑与发布阻断可修复的字段归属说明。
- 最终验证：补充修复后前端智能体模块单测 28 文件 187 条通过、`typecheck` 通过；`pnpm lint` 的静态门禁脚本、ESLint（0 error）、stylelint 均通过，本次改动文件 Prettier 全通过，仓库整体 `lint` 退出码 1 仅由 `packages/core` 18 个既有未格式化文件触发（与本次改动无关）；后端 `dotnet test` 首轮 330 条 ×2 TFM 全通过。
