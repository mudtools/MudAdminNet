# PRD-33 · AI 对话工具栏功能完善方案

> 版本：v1.2　状态：已按 §8 一步到位实施，前后端全门禁通过（2026-12-22）　日期：2026-12-22
> 角色：产品经理 + 系统架构师 + 高级程序员 + 质量保障
> 关联需求基线：`docs/需求说明-05-AI.md`（FR-1 对话与流式、FR-5.4 模型选择、FR-5.6 默认与降级、FR-7 配额用量、FR-8 三端形态）、`docs/需求说明-01-系统基础设施.md`
> 关联文档：`docs/PRD/PRD-32-知识召回前端显示完善方案.md`
> 落地策略：项目未发布，本次**一步到位重构**：直接调整契约与表结构，不兼容旧响应、不保留过渡开关、不维护双套组件、不写历史数据迁移脚本（表结构由 CodeFirst 自动同步）。

---

## 0. 评审结论摘要

对照 CodeBuddy 对话工具栏（`复制 / 赞 / 踩 / 转发 / 更多 / 积分 / Tokens / 相对时间 / 模型名`）与本项目现状，结论如下：

| 编号 | 结论 | 处理 |
| --- | --- | --- |
| C1 | 当前工具栏只有 `复制 / 保存为文档 / 重新生成`，且靠 hover 才显示；触屏端（app）无 hover，操作发现性差 | 重构为常驻元信息 + 操作区，桌面端支持 hover/focus 显隐，触屏端常驻 |
| C2 | 缺乏用户侧回答反馈，无法沉淀差回答样本用于知识库补录、提示词与模型调优 | 新增「赞 / 踩」全链路（前端交互 + 后端存储 + 管理端统计） |
| C3 | 动作随功能增加会无限膨胀 | 新增「更多」菜单收纳低频动作 |
| C4 | 后端 `SysAiChatTurn` 已持久化 `ModelKey / InputTokens / OutputTokens / DurationMs / DegradedFrom`，但历史契约与流式结束帧未透出，气泡只能显示正文 | 补齐契约与前端字段，展示「模型 + 时间」次要元信息，耗时/Token 放入悬浮详情与调试视图 |
| C5 | CodeBuddy 的「积分」是商业化计费口径，本项目无对话计费模型 | 不照搬；如展示消耗统一用 Token，不使用「积分」 |
| C6 | CodeBuddy 的「分享/转发」在内部知识库场景会引入越权访问面（引用内容按用户权限过滤） | 不照搬；在「更多」菜单提供「复制引用」，不提供公开分享链接 |
| C7 | 流式新消息缺少服务端轮次标识（`seq`）与完成时间，反馈无法定位到当轮消息 | 结束帧一次性下发 `assistantSeq / completedAt / modelKey / degradedFrom / inputTokens / outputTokens / durationMs` |

---

## 0.1 四视角评审结论（2026-12-22 代码复核后并入）

评审方式：通读本方案全文，并对照后端 `MudAdmin.Domain / Api.Contracts / Application / AI / Persistence.FreeSql / hosts` 与前端 `packages/contracts|core|ai`、`app`、`admin` 的最新实现逐条核验。以下结论已直接回写本文档对应章节（§6.1、§6.3、§6.4、§7.1、§9.4）。

### 0.1.1 产品经理视角

问题真实、方案必要、业务闭环完整：C1–C7 与代码现状一致；复用 `sys_ai_chat_turn` 承载 1:1 反馈、不建独立表，是当前能力下的最优解；不照搬积分与公网分享符合内部知识库定位。两点需修正：

1. 「保存为文档 / 重新生成」迁入「更多」后仍是高频能力，必须完整保留既有出现条件（权限 `canSaveDocument`、仅最后一条助手消息且 `canRegenerate`），并提供键盘可达路径；「查看消息详情」必须作为**菜单项**存在，不能只有悬浮提示（触屏无 hover）。
2. §7.1 点踩浮层「关闭即提交无原因 bad」的口径存在误触风险，会制造低质量样本。定为：**点踩单击仅进入选中态并展开浮层，不落库；点击「提交反馈」才提交（可带原因/备注）；点击「取消」或 Esc/点击外部关闭浮层则撤销本次点踩选中态，不产生任何反馈**。用户想「只点踩不填原因」时，点踩后再点一次「踩」即提交 `rating=bad`（与 FR-3 再次点击取消语义区分：提交前是撤销，提交后再次点击是取消反馈）。

### 0.1.2 系统架构师视角

前后端闭环成立，但有三处原方案未写清、实施时必须落实的细节：

1. **落库与结束帧时序**：结束帧要携带 `assistantSeq`，而 `AiChatTurnRecorder.AppendTurnAsync` 现在返回 `Task` 且异常仅告警吞掉；流式主路径当前在 `finally` 才落库（`AiTurnEngine.cs` L515→L517→L527），done 帧早于落库，无法携带 seq。实施必须改为：端口 `AppendTurnAsync` 返回本轮 user/assistant seq（新增 `AiChatTurnWriteResult(int UserSeq, int AssistantSeq)`）；引擎主路径**先落库取 seq，再 `OnCompletedAsync`**，并用 `turnAppended` 标志防止 `finally` 重复追加；no-hit 分支已有 `noHitAppended` 同款模式可直接复用。落库失败时返回 null，done 帧不带 `assistantSeq`，前端按 FR-7 隐藏反馈入口——绝不阻塞回复，也绝不伪造 seq。
2. **命令签名与门禁**：`AppendAiChatTurnCommand` 由 `ICommand<bool>` 改为 `ICommand<AiChatTurnWriteResult>`。写命令只能出现在 `AiChatTurnRecorder.cs`（ArchTests `G_AI_3` 金丝雀明确禁止 `Chat/Turns` 下其他文件出现 `AppendAiChatTurnCommand` 字符串），因此**不得**把落库调用上移到引擎或控制器。
3. **字段透传链**：`AiChatStreamChunk` / `AiChatReply` 新增字段后，`AiTurnChunkMapper.Build` 与 `AiChunkWriter.OnCompletedAsync` 必须把 reply 的新字段透传进 done 帧；`completedAt` 用 `TimeProvider`，禁止 `DateTime.Now`。非流式三条早退路径（`AiTurnEngine.cs` L125/L185/L205）已是「先落库后 BuildReply」，只需让 `BuildReply` 接收 seq/duration 即可，无需重排。
4. **映射 Position**：`sys_ai_chat_turn` 现有 `ReasoningContent` 与 `ContextGeneration` 同为 `Position(13)`（既存缺陷，会导致 CodeFirst 列序不确定）。本次一步到位一并修正为不重复序号（建议 `ReasoningContent=13`、`ContextGeneration=19`），新增反馈列使用 `Position(20~23)`；实体属性、`EntityMappings` fluent 映射两处同改，漏配由启动门禁拦截。
5. **查询落位**：管理端 overview/list 为只读查询，实现必须放 `*ReadModels`（Application 内禁 `ISelect`）；`(FeedbackRating, FeedbackTime)` 组合索引支撑筛选排序；对外长整型 ID 继续字符串化（`sessionId` 已是字符串，`userId/agentId` 在 DTO 中用字符串）。

### 0.1.3 高级程序员视角

未发现必须新建的重复能力，但有三处「必须单一下沉、禁止两端各写一份」的点，以及一处需要删除旧实现：

1. **复制引用**：`@mud/core/ai` 现只有去重（`chat-citation.ts`），无引用文本拼装。新增纯函数 `buildCitationCopyText(citations)` 下沉 core，PC/app 共用；编号按正文角标顺序，格式见 FR-4。
2. **消息详情**：app 的 `AiChatUsageSheet.vue` 是「上下文用量」面板，语义不同，**不可复用**为消息详情；新建轻量详情弹层/浮层。
3. **格式化函数**：`formatRelativeTime` / `formatTokenSummary` 单一下沉 core；admin 用量页已有 `usage/format.ts`，不得复制其逻辑，必要时提取到共享包或保持各自领域但禁止交叉引用。
4. **去冗余**：「保存为文档 / 重新生成」迁入菜单后，删除原常驻按钮实现，不允许新旧两套并存（呼应「一步到位重构」约束）。
5. **反馈逻辑下沉**：乐观更新、失败回滚、请求中防重统一放 `useAiFeedback`（core），三端只做渲染与事件转发。

### 0.1.4 质量保障视角

原 §9.2 只有概述，可落地性不足。现补齐可执行的测试矩阵（见 §9.4）：后端覆盖 Store 反馈读写、命令校验（枚举/标签数/备注长度/角色）、查询口径、控制器越权与权限；ArchTests/ContractTests 增量明确；前端覆盖纯函数（时间/Token/引用文本/缺失兜底）与组件交互（显隐、赞踩切换与回滚、原因上限、备注超长、菜单条件项、降级与缺失兜底、触摸端常驻）。所有用例须可在无真实 LLM/真实数据库的前提下运行（fake store / fake http）。

---

## 0.2 实施与门禁结果（2026-12-22）

已按 §8 步骤 1–7 完成一步到位重构（后端契约/领域/存储/命令查询/API、前端 contracts+core、PC `@mud/ai` 操作区与浮层、app 移动端操作区与弹层、admin「回答反馈」页签），并按步骤 8 执行全门禁，结果如下。

后端 `backend/tools/gate.ps1`（Fast，net10.0）：构建 0 警告 0 错误；8 个测试工程全部通过——ArchTests 288、ContractTests 180、AiKnowledge 792（跳过 3）、Demo 28、DocumentLibrary 148、Workflow 1086、UnitTests 3165（跳过 2）、IntegrationTests(Fast) 628（跳过 2），合计通过 6315、跳过 7，套件总耗时 1017.5s，结论「全部门禁通过」。反馈与引擎时序用例已补齐并纳入门禁：UnitTests 新增 `AiTurnEngineAppendTimingTests`（先落库后 done 帧、done 帧携带 `assistantSeq/completedAt/inputTokens/outputTokens/durationMs`、落库失败不含 seq 且不阻塞回复、finally 不重复追加、上游中断仅补记一次部分产出、非流式同字段），ContractTests 新增 3 例结束帧/回复/反馈 DTO 的 JSON 名与前端契约夹具逐字一致断言，ArchTests 288 例含 `G_AI_3` 写命令唯一实现点与 `DateTime.Now`/`ISelect` 边界断言。

前端（`frontend/`）：

| 门禁 | 结果 |
| --- | --- |
| `pnpm lint` | 通过：0 error（293 warning 均为存量风格类告警）；`pnpm check` 全项通过（边界 2035 个源码文件、重复 1543 个源码文件、API 漂移 374 个端点、权限码 344 处、密钥扫描 2405 个文件、i18n 721/1608、结构预算 322 个文件、字典登记/硬编码、业务表单清单） |
| `pnpm typecheck` | 通过：contracts/core/ai/ui/foundation/stores/shell/workflow/documents/markdown/selectors/styles/app/home/admin 全部 0 错误 |
| `pnpm test:unit` | 通过：admin 1128、app 528、packages/core 298、packages/workflow 382、packages/ai 170、packages/foundation 164、packages/ui 142、home 114、packages/markdown 69、packages/shell 41、packages/stores 23、packages/selectors 17、packages/documents 10、packages/styles 7、packages/contracts 6，共 3099 例全绿 |
| `pnpm check:boundaries` | 通过（仅输出共享包导出的既有提示） |

补充说明：本次将新增测试与重构组件中的 41 处 `@typescript-eslint/no-non-null-assertion` 与 1 处 `vue/no-unused-refs` 全部消除（测试改用「取不到即抛错」的 `must()`/`at()` 断言助手，组件 ref 改回调绑定），最终 lint 为 0 error。

复验修复（2026-12-23）：全链路复审发现并直接修复两处缺陷与一处冗余。其一，状态条「×」关闭按钮此前只清聊天提示，未撤销反馈成功 toast 的自动消退计时，反馈提示会被「弹回」；现由 `useAiFeedback.clearNotice()` 统一清除文案并撤销计时（`use-ai-dialog-status` 消费）。其二，app 端浮层关闭后焦点固定回退到「更多」，未区分真实触发键；现按 PC `lastTrigger` 同口径记录 `:more`/`:dislike`/`:meta` 触发键，并为元信息按钮注册 ref 以还原焦点。其三，清理 `useAiFeedback` 中无任何生产路径调用的 `toggleFeedback` 冗余 API 及其 2 个专属用例，避免未生效逻辑误导后续维护。同时按 §9.4 补齐引擎时序与契约字段用例（见上文）。修复后复跑：后端 Fast 全门禁通过（构建 0 警告 0 错误，6315 例通过 / 7 跳过），前端 `pnpm lint`（0 error）、`pnpm typecheck`、`pnpm test:unit`（3099 例全绿）、`pnpm check:boundaries` 与 `pnpm check` 全部通过。

---

## 1. 背景与问题

### 1.1 现状盘点

| 层面 | 现状 | 证据 |
| --- | --- | --- |
| PC 工具栏 | `ChatMessageItem` 底部操作条仅 `复制 / 保存为文档 / 重新生成`，整条 `opacity-0 group-hover:opacity-100` | `frontend/packages/ai/src/views/components/chat-message-item.vue` |
| 消息元信息 | 气泡只有角色、正文、引用、思考过程；模型/时间/Token/耗时全部无展示 | `frontend/packages/core/src/ai/chat.ts` 的 `AiChatBubble` |
| 历史契约 | `AiSessionTurnItem` 返回 `seq/role/content/modelKey/degradedFrom/createTime/attachments/citations`，**缺 Token 与耗时** | `frontend/packages/contracts/src/ai/index.ts`、`backend/framework/MudAdmin.Api.Contracts/Ai/AiSessionDtos.cs` |
| 后端存储 | `SysAiChatTurn` 已存 `ModelKey / DegradedFrom / InputTokens / OutputTokens / DurationMs` | `backend/framework/MudAdmin.Domain/AI/SysAiChatTurn.cs` |
| 流式结束帧 | `AiChatStreamChunk` 下发 `sessionId/delta/done/modelKey/degradedFrom/citations/...`，**不含 seq、完成时间、Token、耗时** | `backend/framework/MudAdmin.Api.Contracts/Ai/AiChatContracts.cs` |
| 反馈能力 | 前后端均无对话反馈表、端点与 UI | 全仓无 `AiChatFeedback` 实现 |
| 移动端 | app 独立实现 `AiChatMessageArea`，操作条与 PC 不一致，同样无反馈与元信息 | `frontend/app/src/views/ai/components/AiChatMessageArea.vue` |

### 1.2 产品问题

1. **触屏不可用**：app 上 hover 不存在，用户看不到任何消息操作入口；PC 上操作条在鼠标移出后消失，复制前需再次悬停定位。
2. **质量反馈断层**：运营/知识库管理员无法知道哪些回答被用户否定、为什么否定，知识库补录和提示词迭代缺少闭环输入。
3. **消息溯源弱**：用户看到一条长回答，无法确认是哪个模型生成的、是否发生过降级、什么时候生成的。
4. **工具栏可扩展性差**：每增加一个动作就直接占用一行横向空间，最终与正文争夺视觉注意力。
5. **主次失焦风险**：CodeBuddy 样式里积分、Token、时间、模型全部平铺，企业用户对这些运行指标无感；直接照搬会让消息区更嘈杂。

---

## 2. 目标与非目标

### 2.1 目标

1. **统一工具栏结构**：三端一致采用「复制 + 赞 + 踩 + 更多」主操作 + 「模型 · 时间」次要元信息，操作与运行指标分层展示。
2. **建立反馈闭环**：用户可对任一助手消息点赞/点踩（点踩带原因标签与备注），可修改或取消；管理端提供反馈统计与差回答明细。
3. **消息可溯源**：每条助手消息展示实际服务模型（含降级标识）与生成时间；悬浮/详情展示精确时间、Token、耗时。
4. **交互可达**：桌面端 hover/focus 加速操作但键盘可达；移动端操作区常驻；所有操作有明确状态反馈。
5. **一步到位重构**：契约、存储、组件、样式一次到位，不保留旧操作条形态与过渡字段。

### 2.2 非目标

- **不做积分/费用展示**：不引入对话计费单位。
- **不做公网分享/转发链接**：避免引用内容权限泄漏面。
- **不做 TTS、编辑消息、重新编辑已生成回答**等本轮之外能力。
- **不做反馈标签的后台自定义配置**：标签使用稳定枚举，后续如有运营需求再独立设计。
- **不做跨用户会话浏览**：管理端反馈明细只展示脱敏摘要，不提供打开他人会话正文的入口。
- **不做旧数据/旧接口兼容**：不保留 `AiSessionTurnItem` 旧结构、不维护旧工具栏组件、不需要数据回填脚本。

---

## 3. 名词与术语

| 术语 | 含义 |
| --- | --- |
| 助手轮次 | 一次问答中的 assistant 消息行，对应 `sys_ai_chat_turn` 一行，`seq` 在会话内唯一递增 |
| 反馈 | 用户对某条助手消息的赞/踩及可选原因标签、备注，一条助手消息至多一条当前反馈 |
| 元信息 | 模型名、时间、Token、耗时等运行信息，展示权重低于操作按钮与正文 |
| 降级 | 主模型首字节前失败后切换到备用模型，`degradedFrom` 记录来源 |
| 主次层级 | 正文 > 引用来源 > 操作按钮 > 元信息（模型/时间） > 调试信息（Token/耗时精确值） |

---

## 4. 用户角色与核心场景

| 角色 | 场景 | 期望 |
| --- | --- | --- |
| 普通用户（admin/home） | 阅读回答后复制内容 | 鼠标移入或键盘聚焦即见操作；点击复制有成功反馈 |
| 普通用户（app） | 触屏浏览历史消息，复制或反馈 | 无需 hover 即可看到操作入口，点击区域 ≥44px |
| 普通用户 | 对回答不满意 | 点踩后可选原因标签并提交，下次打开历史仍能看到自己的反馈状态 |
| 普通用户 | 反馈提交失败/网络断开 | 给出明确失败提示并恢复原状态，不出现“假成功” |
| 管理端管理员 | 查看某模型/时间段的差回答 | 在 AI 用量分析页查看反馈概览与明细，按模型、评级、时间筛选 |
| 管理员/运维（调试） | 排查回答耗时/token 异常 | 管理端调试视图可直接看到本轮 Token 与耗时 |

---

## 5. 功能需求

### FR-1 工具栏布局与信息层级

1. 助手消息气泡下方固定两行结构：
   - **操作行**：左侧 `复制`、`赞`、`踩`、`更多（…）`；右侧次要元信息 `模型名 · 相对时间`。
   - 移动端（app）操作行与元信息允许分两行排布，操作按钮常驻可见。
2. 视觉层级：
   - 操作按钮默认使用次要色（`text-muted-foreground`），hover/active 时高亮；已点赞/已点踩状态使用主色或语义色常亮。
   - 元信息使用 `text-xs text-muted-foreground`，字号不大于操作按钮，不添加背景块。
   - 调试信息（精确 Token/耗时）不默认平铺，只在悬浮提示或调试视图出现。
3. 显隐策略：
   - PC 端：操作行在消息组 hover 或 `focus-within` 时显示（保持现有交互习惯）；元信息行常驻可见。
   - 触屏端：操作行常驻可见，不使用 `opacity: 0`。
   - 流式生成中：消息尚未完成时隐藏反馈与更多菜单，仅保留「停止」等输入区主操作；生成结束后出现工具栏。
   - 用户消息：不展示赞/踩与更多菜单，保留既有编辑能力（改排到气泡自身操作）。
4. 工具栏宽度自适应：窄屏时元信息允许截断模型名（tooltip 展示全名），操作按钮不换行挤压。

### FR-2 复制

1. 保留「复制」主按钮，复制助手消息正文原文（Markdown 源文本，与现有行为一致）。
2. 成功后按钮短暂切换为「已复制」并带 `Check` 图标（1.5 秒恢复）；失败提示「复制失败」。
3. 复制不包含思考过程、不包含引用来源卡片、不包含工具栏文案。
4. 渲染中的消息允许复制当前已生成内容；内容为空时禁用。

### FR-3 赞 / 踩反馈

1. **交互**：
   - 点赞：单击即提交 `rating=good`；再次点击取消反馈。
   - 点踩：单击选中 `bad` 并立即展开原因选择浮层/弹层；用户可仅提交点踩（不选原因），也可多选原因标签（最多 3 个）并填写备注后提交。点踩状态在提交前即视为已选，取消选择则撤销本轮反馈操作。
   - 在已点赞状态点踩：直接切换为点踩并进入原因选择；在已点踩状态点赞：切换为点赞并清空原因与备注。
   - 再次点击已选中的「踩」：取消反馈，不再展开原因弹层。
2. **原因标签**（稳定码 + 中文文案，前后端共享常量，禁止自由录入未知码）：

   | 码 | 文案 |
   | --- | --- |
   | `incorrect` | 内容错误 |
   | `irrelevant` | 答非所问 |
   | `incomplete` | 回答不完整 |
   | `outdated` | 信息过时 |
   | `citation_mismatch` | 引用不匹配 |
   | `other` | 其他 |

3. **备注**：选填，纯文本，最大 200 字符；前端即时计数与超限提示；服务端再次校验并做空白裁剪。
4. **一致性**：
   - 一次反馈操作只发一个请求（点赞 `PUT`；点踩带标签 `PUT`；取消 `DELETE`）。
   - 乐观更新：点击后立即更新本地选中态；请求失败回滚到操作前状态并提示「反馈提交失败，请重试」。
   - 同一消息请求进行中禁用按钮防重复提交。
   - 历史消息加载时回显已有反馈状态与原因，再编辑时保留原选择。
   - 反馈仅针对助手消息；用户消息、流式中的消息、失败无产出的占位消息不可反馈。
5. **权限**：仅会话归属人可对本人会话消息反馈；跨用户/不存在消息按不存在处理，不泄漏存在性。

### FR-4 更多菜单（…）

1. 菜单结构（按消息状态与权限动态渲染，空菜单不显示「更多」按钮）：

   | 菜单项 | 出现条件 | 行为 |
   | --- | --- | --- |
   | 复制引用 | 消息存在有效 `citations` | 复制生成的引用文本 |
   | 保存为文档 | 既有条件（`canSaveDocument && item.content`） | 走既有保存文档流程 |
   | 重新生成 | 既有条件（仅最后一条助手消息且 `canRegenerate`，非流式） | 走既有重新生成流程 |
   | 分隔线 + 查看消息详情 | 消息有模型/Token/耗时任一元信息 | 打开消息详情浮层（见 FR-5） |

2. 「保存为文档」「重新生成」从常驻工具栏迁入更多菜单，不再单独占用一行。
3. 「复制引用」格式：每条引用一行，按正文角标编号顺序输出，例如：
   `[1] 《文档名》（知识库名）片段 18`；无引用时不显示该项。
4. 菜单支持键盘上下选择、Enter 触发、Esc 关闭；点击外部关闭。
5. 移动端使用底部动作面板（ActionSheet）承载相同菜单项，带图标与文案。

### FR-5 元信息展示

1. **模型名**：
   - 展示当前消息实际服务的模型显示名（按模型配置 `displayName` 映射；找不到时兜底显示 `modelKey` 原文）。
   - 历史消息取该轮 `modelKey`；流式消息在结束帧更新为实际模型。
   - `degradedFrom` 非空时，模型名后展示降级标识（如小图标/「降级」标签），悬浮/点击提示「主模型 X 不可用，已降级为 Y」，且展示原模型显示名。
2. **时间**：
   - 展示相对时间（`刚刚 / N 分钟前 / N 小时前 / 昨天 HH:mm / MM-DD HH:mm`，超过 7 天展示 `YYYY-MM-DD HH:mm`）；服务端完成时间优先，缺失兜底本地完成时间。
   - 悬浮/长按展示完整时间 `YYYY-MM-DD HH:mm:ss`。
3. **Token 与耗时**：
   - 悬浮模型/时间徽标或打开「消息详情」时展示：输入 Token、输出 Token、总 Token、耗时（ms 自动换算为 `s`）、降级来源（若有）。
   - 上游未返回 Token（值为 0 且属于旧/失败/未统计情形）时不显示 0，显示「—」或隐藏该项；耗时缺省时同样不渲染为 0。
   - 管理端开启「参数调试」时，可在消息详情中额外展示本轮生效采样参数（复用既有 `effectiveParameters` 能力，不改变参数调试入口）。
4. 元信息行在无任何可用字段时隐藏整行，不显示空白占位。

### FR-6 管理端反馈分析

1. 入口：AI 用量分析页（`ai:usage:list` 权限）新增「回答反馈」页签，与现有总览/明细并列，不新增一级菜单与独立权限码。
2. 指标卡（统计窗口支持 7/30/90 天，复用用量页窗口切换）：
   - 助手回答总数（窗口内 assistant 轮次数）；
   - 已评价数（good + bad）；
   - 好评数、差评数；
   - 好评率 = 好评数 / 已评价数（无评价时显示「—」）；
   - 反馈覆盖率 = 已评价数 / 助手回答总数（无回答时显示「—」）。
3. 差回答/反馈明细列表：
   - 字段：时间、用户、模型（含降级来源）、智能体、评级、原因标签、备注、回答摘要（≤200 字，超出省略）、引用数量；
   - 筛选：时间区间、评级（全部/好评/差评）、模型、智能体、原因标签；
   - 分页（`pageNum/pageSize`，默认 20），排序默认反馈时间倒序；
   - 仅做只读展示，不提供进入他人会话正文的入口。
4. 空态、加载失败态与既有列表页一致，失败不白屏。

### FR-7 错误与边界状态

| 场景 | 行为 |
| --- | --- |
| 流式生成中 | 不渲染反馈与更多；生成结束立刻出现工具栏 |
| 模型为流式未收到结束帧 | 不展示工具栏中的反馈/元信息，仅保留已生成内容与停止入口 |
| 反馈请求中 | 对应赞/踩按钮 loading 或禁用，防重复提交 |
| 反馈请求失败 | 回滚选中态 + 顶部/气泡附近错误提示，允许重试 |
| 更多菜单动作失败 | 由各动作自身既有逻辑提示，菜单先关闭 |
| 历史消息缺模型/Token/耗时 | 对应字段隐藏 + 整个详情项按需展示，不出现 `undefined`/`0` 假值 |
| 复制引用时引用为空 | 不显示「复制引用」菜单项 |
| 备注超长 | 前端阻止提交并提示；服务端拒绝并返回明确中文错误 |

### FR-8 三端一致性

| 能力 | admin / home（共用 `@mud/ai`） | app（Vant + 独立实现） |
| --- | --- | --- |
| 主操作 | 复制 / 赞 / 踩 / 更多（Dropdown 菜单） | 常驻复制 / 赞 / 踩 / 更多（ActionSheet） |
| 反馈原因 | Popover 多选标签 + 备注输入 | 底部弹层多选标签 + 备注输入 |
| 元信息 | 模型 + 降级标识 + 相对时间；悬浮/详情展示 Token/耗时 | 模型 + 相对时间（小字）；点击元信息打开详情弹层 |
| 复制引用 | 更多菜单项 | 更多菜单项 |
| 反馈状态 | 历史加载与本地操作同源渲染 | 同左 |

PC 共享组件改动统一落在 `@mud/ai`；移动端通过 `@mud/core/ai` 复用同一反馈逻辑与文案常量，保持行为语义一致。

### FR-9 可访问性与安全

1. 所有图标按钮具备 `aria-label` 与 `title`；赞/踩具备 `aria-pressed` 状态。
2. 操作区支持 Tab 到达与 Enter/Space 触发；反馈浮层关闭后焦点返回触发按钮；Esc 关闭浮层。
3. 移动端触控目标 ≥44×44px。
4. 反馈备注只按纯文本渲染（`{{ }}` 插值，禁止 `v-html`）；服务端存储前裁剪与长度校验。
5. 反馈接口做会话归属校验与消息角色校验，越权与不存在同语义；不暴露他人会话/消息。
6. 管理端反馈明细需 `ai:usage:list`，回答摘要截断，不提供完整正文/文件下载跳转。
7. 日志只记录操作元信息，不打印回答正文与反馈备注原文。

---

## 6. 系统架构设计

### 6.1 数据模型（一步到位重构）

**复用 `sys_ai_chat_turn`，直接增加反馈列**（不新建独立反馈表）：

| 列 | 类型建议 | 说明 |
| --- | --- | --- |
| `FeedbackRating` | string，长度 ≤16，可空 | `good` / `bad`；未反馈为 `null` |
| `FeedbackReasonTagsJson` | string，可空 | JSON 数组，最多 3 个稳定码 |
| `FeedbackComment` | string，长度 ≤200，可空 | 用户备注（已裁剪） |
| `FeedbackTime` | DateTime? | 最近一次反馈时间（UTC） |

理由：会话归属唯一用户，一条助手轮次最多被会话所有者反馈一次，天然 1:1；删除/回滚轮次时反馈随行物理删除，无需额外级联清理；不引入额外 join 与孤儿数据。

配套约束：
- 仅 `Role = assistant` 的行允许写入反馈列；user 行恒为空。
- 增加 `(FeedbackRating, FeedbackTime)` 组合索引支撑管理端筛选排序（CodeFirst 映射中声明）。
- 新列在映射中使用未占用序号 `Position(20~23)`；同时修正既存缺陷：`ReasoningContent` 与 `ContextGeneration` 当前同为 `Position(13)`，改为 `ReasoningContent=13`、`ContextGeneration=19`（项目未发布，一步到位修正列序）。
- 实体属性与 `EntityMappings` fluent 映射必须同步更新（`SystemAiEntityMappings.cs`），漏配由启动失败门禁拦截；无手写 DDL。
- 反馈原因码常量放入领域常量（如 `MudAdmin.SharedKernel.Domain.AiFeedbackRatings / AiFeedbackReasons`），对外 DTO 使用同名字符串，避免魔法字符串散落。

### 6.2 契约变更（`backend/framework/MudAdmin.Api.Contracts/Ai` + `frontend/packages/contracts/src/ai` 同步）

1. `AiChatStreamChunk`（结束帧 `done=true`）新增字段：

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `assistantSeq` | int? | 本轮助手消息 seq，供即时反馈定位 |
| `completedAt` | DateTime?（ISO） | 服务端完成时间（UTC，`TimeProvider`） |
| `inputTokens` | int? | 本轮输入 Token |
| `outputTokens` | int? | 本轮输出 Token |
| `durationMs` | int? | 本轮耗时毫秒 |

2. `AiSessionTurnItem` 新增字段：`inputTokens`、`outputTokens`、`durationMs`、`feedback`（`AiTurnFeedback | null`）。
   - `AiTurnFeedback`：`rating('good'|'bad')`、`reasonTags: string[]`、`comment: string | null`、`updateTime: DateTime`。
   - 流式结束帧同时在 `done=true` 时携带 `citations`（既有）与上述元信息，前端一次落盘到气泡。
3. 新增反馈请求/响应契约：
   - `SetAiTurnFeedbackRequest { rating: 'good' | 'bad', reasonTags?: string[] | null, comment?: string | null }`（`PUT`，幂等 upsert）
   - `DELETE` 清空反馈。
   - `PUT/DELETE` 均返回更新后的 `AiTurnFeedback | null`，前端以服务端结果为准校准本地。
4. 管理端反馈契约：
   - `AiFeedbackOverview { totalAssistantTurns, ratedCount, goodCount, badCount, likeRate, feedbackRate }`
   - `AiFeedbackRecordItem { sessionId, seq, userId, userName, modelKey, modelName, agentId, agentName, rating, reasonTags, comment, contentSnippet, citationCount, feedbackTime }`
   - 分页查询参数：`rating?`, `modelKey?`, `agentId?`, `reasonTag?`, `beginTime?`, `endTime?`, `pageNum`, `pageSize`。
5. `AiChatReply`（非流式）补齐 `assistantSeq`、`durationMs`；token 字段已有。
6. 所有长整型 ID 按既有 JSON 管线字符串化；前端契约中 ID 类型使用 `AiChatId`。

### 6.3 后端分层与 CQRS

1. **Domain**：`SysAiChatTurn` 增加反馈列与常量类；无领域事件（反馈为瞬态治理数据，不需要跨模块事件）。
2. **Store 端口**（`backend/framework/MudAdmin.Application/Ai/Ports/IAiChatSessionStore.cs`）：
   - `AppendTurnAsync` 返回值由 `Task` 改为 `Task<AiChatTurnWriteResult>`，其中 `AiChatTurnWriteResult(int UserSeq, int AssistantSeq)` 为本轮落库的 user/assistant seq（供结束帧下发 `assistantSeq`）；
   - `SetTurnFeedbackAsync(userId, sessionId, seq, feedback)`：按 `userId + sessionId + seq + Role=assistant` 更新；不存在/越权返回 false；
   - `ClearTurnFeedbackAsync(userId, sessionId, seq)`；
   - `GetTurnsAsync` 读取反馈列并映射到 `AiSessionTurnItem`。
3. **Application 命令/查询**：
   - `SetAiTurnFeedbackCommand` / `ClearAiTurnFeedbackCommand` 实现 `ITransactionalCommand`（单行更新但仍遵守事务管道，写操作必须经过事务标记）；校验枚举、标签数量（≤3）、备注长度（≤200）、角色。
   - `GetAiFeedbackOverviewQuery` / `GetAiFeedbackListQuery` 为只读查询，实现放在 `*ReadModels`（Application 内禁止 `ISelect`）。
   - 查询使用 `ApplyDataPermissionAsync` 或明确按 `ai:usage:list` 权限管理员范围取数（不暴露普通用户数据范围外内容）。
4. **Persistence.FreeSql**：实现 Store 新方法；管理端查询走只读仓储；映射在 `SystemAiEntityMappings.cs`。
5. **API**（`backend/hosts/MudAdmin.Api/Controllers/Ai/AiSessionController.cs` 等现有控制器扩展，确保落入既有 OpenAPI 分组）：
   - `PUT /ai/session/{sessionId}/turns/{seq}/feedback`（`ai:chat:use`，`[OperLog]`，返回 `R<AiTurnFeedback?>`）
   - `DELETE /ai/session/{sessionId}/turns/{seq}/feedback`（`ai:chat:use`，`[OperLog]`）
   - `GET /ai/feedback/overview`、`GET /ai/feedback/list`（`ai:usage:list`，`[OperLog]`）
   - 沿用 `AiSessionController` 的 `ClientAccess("admin,biz","pc,app")` 与 `@SkipXss` 配置口径；新增端点的权限与越权语义遵循现有会话查询。
6. **流式与落库时序**（关键修正，见 §0.1.2）：
   - `AppendTurnAsync` 必须先于 done 帧执行并返回 seq：`AiTurnEngine` 流式主路径由「finally 落库」改为「主路径先 `AppendIfNeededAsync` 取 seq → `BuildReply`（携带 `AssistantSeq/DurationMs/CompletedAt`）→ `OnCompletedAsync`」，并引入 `turnAppended` 标志保证 `finally` 不重复追加；no-hit 分支复用既有 `noHitAppended` 模式。
   - `AiTurnChunkMapper.Build` / `AiChunkWriter.OnCompletedAsync` 把 reply 的新字段透传进 `done` 帧，统一携带 `assistantSeq/completedAt/modelKey/degradedFrom/inputTokens/outputTokens/durationMs`；`completedAt` 取 `TimeProvider`。
   - `AiChatTurnRecorder` 仍通过 `mediator.Send(new AppendAiChatTurnCommand(...))` 落库（写命令唯一实现点，ArchTests G_AI_3），并把失败结果以 null 返回、仅告警；绝不阻塞回复、绝不伪造 seq。
   - 失败/零产出/未登录轮次不落库，结束帧不返回 `assistantSeq`，前端不展示反馈入口。
7. **日志与时间**：只用源生成 `[LoggerMessage]`；所有时间通过 `TimeProvider`；禁止 `DateTime.Now`。反馈更新操作按既有日志源生成方式记录操作摘要（不打印正文/备注原文）。

### 6.4 前端分层

1. **`@mud/contracts/ai`**：更新上述接口/类型与反馈原因常量（建议同时导出 `AI_FEEDBACK_REASONS` 常量对象供三端文案一致）。
2. **`@mud/core/ai`**：
   - `AiChatBubble` 增加：`seq`（已有可选，扩展为服务端返回的助手/用户 seq）、`modelKey?`、`degradedFrom?`、`completedAt?`、`inputTokens?`、`outputTokens?`、`durationMs?`、`feedback?: AiTurnFeedback | null`。
   - `client.ts` 增加 `setTurnFeedback(sessionId, seq, payload)` 与 `clearTurnFeedback(sessionId, seq)`；统一走运行时 `runtime.http`（禁止新建 axios/实例）。
   - `sessions.ts` 的 `loadTurns` 映射 turn 元信息与反馈到气泡；`chat.ts` 流式 `done` 帧把 `assistantSeq/completedAt/modelKey/degradedFrom/inputTokens/outputTokens/durationMs` 写入当前 assistant 气泡；非流式同理。
   - 提供 `useAiFeedback` 或 `chat.setFeedback(message, payload)` 统一处理乐观更新、回滚与错误文案，供 admin/home/app 复用。
   - 工具函数：`formatRelativeTime`、`formatTokenSummary`、`buildCitationCopyText(citations)`（纯函数，不依赖 DOM）。
3. **`@mud/ai` 组件层**：
   - 新增 `chat-message-actions.vue`（操作行 + 元信息 + 更多菜单 + 反馈浮层触发）或重构 `chat-message-item.vue` 内部；保持 `ChatMessageItem` 对外 props/emits 简洁，通过事件上抛 `feedback`、`copy-citation`、`open-detail` 等，由 `chat-message-list.vue` → `ai-dialog.vue` 汇总调用 core 能力。
   - 复用既有 `copyText`（`clipboard.ts`），不再新建剪贴板实现。
   - 反馈浮层：Popover（PC）使用 antdv-next 能力；原因标签多选 + 备注 TextArea；最多 3 个标签，超出禁用其他标签并提示。
   - 消息详情浮层（Popover/Modal）：展示模型、降级、完整时间、Token、耗时；管理端调试权限下追加生效采样参数（从 `effectiveParameters` 映射，仅管理端有该数据）。
   - 样式与国际化遵循现有规范（中文文案、Tailwind token、不引入新 UI 库）。
4. **三端接入**：
   - admin/home 共用 `ai-dialog` 与 `ChatMessageItem`，只需透传 `feedback` 事件到 `useAiChat` 方法。
   - app 在 `AiChatMessageArea.vue` 实现常驻操作区与 ActionSheet 菜单/反馈弹层，复用 core 的反馈逻辑与文案；不要引入 antdv-next/@mud/ui。
   - 平台边界：`@mud/ai` 不读 `import.meta.env`、不使用 `@/` 别名；app 不依赖 PC UI 包。
5. **前端门禁口径**（评审补充，见 §0.1.3）：
   - 文案常量与纯函数（反馈原因码、相对时间、Token 汇总、引用文本）单一来源放 `@mud/core/ai` + `@mud/contracts/ai`，三端只消费；禁止在 `.vue` 内重复实现格式化逻辑。
   - `@mud/ai` 现有组件为中文硬编码风格，本次保持该现状（不为本需求引入 i18n 框架）；但反馈原因文案必须来自 contracts 常量，保证三端一致。admin/app 若已有 i18n 命名空间，新增文案需并入既有命名空间，不得新建平行词条文件。
   - 组件预算与 `check:dict-hardcode`：views 下不得新增硬编码枚举数组；反馈原因等枚举一律从 contracts 常量导入。新增组件需纳入既有预算清单。

### 6.5 数据流

```
用户点击赞/踩/提交原因
  → ChatMessageItem emit('feedback', { messageId, rating, reasonTags, comment })
  → ai-dialog / ai-chat page 调用 chat.setFeedback(...)（core 乐观更新 + 请求）
  → PUT/DELETE /ai/session/{sessionId}/turns/{seq}/feedback
  → Application Command → IAiChatSessionStore → sys_ai_chat_turn
  → 返回 AiTurnFeedback? → 前端以服务端响应校准气泡 feedback 状态
```

```
流式完成
  → done 帧 { assistantSeq, completedAt, modelKey, degradedFrom, inputTokens, outputTokens, durationMs }
  → chat.ts 写入当前 assistant 气泡元信息
  → 工具栏出现，元信息行展示模型 + 相对时间；悬浮/详情展示 Token/耗时
```

### 6.6 权限、兼容与门禁

- 新增端点：`ai:chat:use`（反馈）、`ai:usage:list`（管理端反馈分析）；复用既有权限码与种子菜单，不新增菜单项时需确认权限点已存在于权限目录。
- ArchTests：事务命令必须 `ITransactionalCommand`；查询实现只能在 `*ReadModels`；事件必须有消费者（本期不新增领域事件）；禁止 `DateTime.Now`；禁止非 `JsonDefaults` 序列化；长整型对外字符串化。
- 契约与文档：`docs/contracts/*.json` 若包含受影响 DTO 夹具，同步更新并通过 ContractTests/前端 `check:api-drift`。
- 前端门禁：`pnpm lint && pnpm typecheck && pnpm test:unit`；改共享包后再跑 `pnpm check:boundaries`，交付前按 `pnpm gate` 跑全量。
- 前端组件单测补充：工具栏显隐、赞/踩切换与乐观回滚、原因选择与备注校验、更多菜单条件项、元信息降级/缺失兜底、触摸端常驻操作。

---

## 7. 交互与视觉规范

### 7.1 PC 布局示意

```
AI 助手
┌──────────────────────────────────────────────┐
│ 回答正文……                                    │
└──────────────────────────────────────────────┘
[复制] [赞] [踩] [更多…]             模型名 · 刚刚
                                       ↑ 悬浮显示完整时间与 Token/耗时
```

- 赞选中态：主色/成功色图标 + 高亮底色；踩选中态：警示色图标；未选中为次要灰。
- 点踩浮层（浮层挂在「踩」按钮右上/上方）：
  ```
  哪里不满意？
  [内容错误] [答非所问] [回答不完整] [信息过时]
  [引用不匹配] [其他]
  ┌──────────────────────────────┐
  │ 补充说明（选填，0/200）       │
  └──────────────────────────────┘
              [取消] [提交反馈]
  ```
  标签最多选 3 个，选满后其余置灰。**口径（评审后确定）**：点踩单击仅进入选中态并展开浮层，**不落库**；点击「提交反馈」才提交（可带标签与备注）；点击「取消」、Esc 或点击浮层外部关闭时撤销本次点踩选中态，不产生任何记录。若用户希望「只点踩不填原因」，在点踩已选中（未提交）时再次点击「踩」即提交 `rating=bad`（无标签无备注）；提交后再点击「踩」为取消反馈。
- 更多菜单：标准下拉/浮层，右对齐。

### 7.2 Mobile（app）布局示意

```
[正文气泡]
[复制] [赞] [踩] [更多…]     模型名 · 刚刚
```

- 操作按钮常驻，最小点击区 44px；元信息点击打开消息详情弹层；更多与反馈原因使用底部 ActionSheet/弹层，避免 hover 依赖。
- 同一消息的点击态、反馈成功提示使用轻提示（toast），不遮挡正文。

### 7.3 文案

| 场景 | 文案 |
| --- | --- |
| 复制成功/失败 | 已复制 / 复制失败 |
| 点赞/点踩 aria | 点赞 / 点踩 / 取消点赞 / 取消点踩 |
| 反馈成功 | 反馈已提交 / 已取消反馈 |
| 反馈失败 | 反馈提交失败，请重试 |
| 更多菜单 | 复制引用 / 保存为文档 / 重新生成 / 查看消息详情 |
| 降级提示 | 已从 {原模型} 降级为 {当前模型} |
| 元信息缺失兜底 | 输入 Token — / 输出 Token — / 耗时 — |

---

## 8. 实施步骤（一次性完成，无过渡态）

1. **后端契约与领域**：更新 `AiChatContracts`、`AiSessionDtos`、新增反馈 DTO；实体增加反馈列与索引；常量类。
2. **后端存储与引擎**：`IAiChatSessionStore`/FreeSql 实现、`AppendTurnAsync` 返回 `AiChatTurnWriteResult`、`AppendAiChatTurnCommand` 签名调整、`AiTurnEngine` 改为「先落库后 done 帧」并加 `turnAppended` 防重、`AiTurnSinks`/`AiChunkWriter` 透传新字段、`AiChatTurnRecorder` 返回 seq；映射更新（含反馈列 Position 与 `Position(13)` 重复修正）。
3. **后端命令/查询/API**：反馈 upsert/clear，管理端 overview/list，控制器与权限、OperLog、契约夹具；单测/ArchTests/ContractTests。
4. **前端契约与 core**：更新 contracts 类型与常量；core client/sessions/chat 映射和反馈方法；纯函数工具 + 单测。
5. **前端共享组件**：`chat-message-item.vue` 操作区重构 + 反馈浮层 + 详情浮层 + 菜单；`chat-message-list.vue`/`ai-dialog.vue` 事件串联；单测。
6. **app 端**：`AiChatMessageArea.vue` 操作区常驻化、ActionSheet 菜单/反馈弹层、元信息展示；复用 core 逻辑；单测。
7. **管理端反馈分析页**：AI 用量分析页新增「回答反馈」页签、指标卡、筛选与明细分页；请求走现有 runtime http；单测。
8. **联调与门禁**：后端 `./tools/gate.ps1`；前端 `pnpm lint && pnpm typecheck && pnpm test:unit`、`pnpm check:boundaries`，必要时 `pnpm gate`；按 §9.4 补齐测试用例并执行；三端手测矩阵（见 §9.3）。

---

## 9. 验收标准

### 9.1 功能验收

1. PC 端悬浮/键盘聚焦助手消息可见操作行；离开消息后操作行隐藏、元信息仍可见；app 无需 hover 始终可见操作。
2. 复制正文成功提示 1.5 秒恢复；空内容禁用。
3. 点赞单击即提交并持久化，刷新页面/重新打开历史仍显示点赞；再次点击取消。
4. 点踩可选择 ≤3 个原因并填写 ≤200 字备注；提交成功后重开历史回显；切换点赞后原因与备注清空。
5. 反馈请求失败时回滚选中态并提示；请求进行中不重复提交。
6. 更多菜单按条件展示允许项：无引用不显示复制引用、无权限不显示保存为文档、非最后一条不显示重新生成。
7. 每条助手消息展示实际模型与相对时间；降级消息显示降级标识及原模型信息；Token/耗时在悬浮或详情可见且缺失时不显示 0。
8. 流式消息生成完成后工具栏出现且带 `assistantSeq` 等元信息；生成中不出现反馈入口。
9. 管理端「回答反馈」页签展示指标、可筛选分页查看明细，数据与用户端提交一致。
10. 用户只能反馈自己的助手消息；他人会话/不存在轮次返回统一不存在结果；备注按纯文本展示无 XSS。

### 9.2 架构与门禁验收

1. 后端 `dotnet test`/`./tools/gate.ps1` 全绿：分层、事务、日志源生成、时间、JSON 序列化、契约门禁通过。
2. 前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 通过；`pnpm check:boundaries` 通过；契约漂移检查通过。
3. 新增测试覆盖：反馈 upsert/取消/越权/非法标签/超长备注；结束帧元信息；历史映射；管理端指标与分页；前端交互与降级兜底。具体清单见 §9.4。

### 9.3 手测矩阵（三端）

| 用例 | admin | home | app |
| --- | --- | --- | --- |
| hover/常驻操作入口 | 桌面 hover/focus | 同左 | 常驻可达 |
| 复制 + 复制引用 | ✓ | ✓ | ✓ |
| 赞/踩/取消 & 原因备注 | ✓ | ✓ | 底部弹层 |
| 历史回显反馈与元信息 | ✓ | ✓ | ✓ |
| 降级模型展示 | ✓ | ✓ | ✓ |
| 更多菜单权限条件 | ✓ | ✓ | ActionSheet |
| 管理端反馈分析 | ✓（admin） | — | — |

### 9.4 测试矩阵（可落地清单）

所有用例须可在无真实 LLM、无真实数据库的前提下运行（fake store / fake http / 内存断言）。

**后端**

| 对象 | 用例 |
| --- | --- |
| `AiChatSessionStore`（FreeSql 实现） | 追加返回 user/assistant seq 且递增；反馈 upsert 仅命中 assistant 行；越权 userId 更新 0 行；清空反馈幂等 |
| 反馈命令 | 合法 good/bad + 标签；未知原因码拒绝；标签 >3 拒绝；备注 >200 拒绝并裁剪空白；非 assistant 轮次拒绝；未登录拒绝 |
| 反馈查询 | overview 指标口径（总数/已评价/good/bad/两个比率，分母 0 显示「—」）；list 筛选（rating/modelKey/agentId/reasonTag/时间窗）+ 分页 + 默认反馈时间倒序；摘要 ≤200 字截断 |
| 引擎时序 | 流式主路径先落库后 done 帧；done 帧携带 `assistantSeq/completedAt/inputTokens/outputTokens/durationMs`；落库失败时 done 帧不含 seq 且不阻塞回复；`finally` 不重复追加（计数断言） |
| 控制器 | `PUT/DELETE /ai/session/{id}/turns/{seq}/feedback` 归属校验与 `[OperLog]`；管理端端点需 `ai:usage:list` |
| ArchTests / ContractTests | `G_AI_3` 仍绿（写命令只在 Recorder）；新增断言：新字段 JsonPropertyName 与契约夹具一致；无 `DateTime.Now`；无 `ISelect` 泄漏进 Application |

**前端**

| 对象 | 用例 |
| --- | --- |
| core 纯函数 | `formatRelativeTime`（刚刚/N 分钟前/昨天/MM-DD/YYYY-MM-DD 边界）；`formatTokenSummary`（undefined/null/0 走缺失态不显示 0）；`buildCitationCopyText`（编号顺序、空引用）；`sessions.loadTurns` 映射 token/耗时/反馈到气泡 |
| `useAiFeedback` | 乐观更新、失败回滚、请求中防重、切换 good↔bad 清空标签备注 |
| `chat-message-item.vue` | hover/focus 显隐、触屏常驻；更多菜单条件项；降级标识与缺失兜底；复制成功态 |
| app `AiChatMessageArea` | 常驻操作区、ActionSheet 菜单、反馈弹层提交流程（点踩→提交/取消/再次点击） |
| admin 回答反馈页签 | 指标卡渲染、筛选联动、明细分页与空/失败态 |

---

## 10. 风险与对策

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| 结束帧新增字段与前端流式处理时序不一致 | 元信息/反馈入口缺失或错位 | 仅以 `done=true` 帧写入；`assistantSeq` 缺失则不显示反馈入口；单测覆盖 done 前/后状态 |
| 反馈接口越权或消息归属校验遗漏 | 跨用户篡改反馈/泄漏存在性 | Store 以 `userId + sessionId + seq + role` 联合条件更新；不存在与越权同返回 `false` |
| 管理端反馈列表查询放大数据量 | 慢查询/隐私面扩大 | 强制分页、默认时间窗口、列表正文截断 ≤200 字；组合索引 `(FeedbackRating, FeedbackTime)` |
| 工具栏重排导致旧截图/手测用例失效 | 回归成本 | 同步更新 `chat-message-item.test.ts`、`chat-message-list.test.ts`、app 单测与 PRD-32 相关交互约定 |
| PC 与 app 实现漂移 | 三端体验不一致 | 反馈逻辑、文案常量、纯函数下沉 `@mud/core/ai` + contracts；共享组件覆盖 admin/home，app 只做壳 |
| Token/耗时为 0 或缺失被误渲染 | 展示假数据 | 统一格式化函数：`undefined/null/0` 走缺失态，不显示 0 |
| 管理端展示他人回答摘要的合规风险 | 内容敏感 | 截断摘要、仅 `ai:usage:list` 可见、不提供全文与会话跳转入口 |

---

## 11. 关键文件清单

### 后端

- `backend/framework/MudAdmin.Domain/AI/SysAiChatTurn.cs`（反馈列）
- `backend/framework/MudAdmin.SharedKernel/Domain/`（反馈评级/原因常量）
- `backend/framework/MudAdmin.Api.Contracts/Ai/AiChatContracts.cs`（结束帧字段、`AiChatReply` 补充）
- `backend/framework/MudAdmin.Api.Contracts/Ai/AiSessionDtos.cs`（turn 元信息与反馈）
- `backend/framework/MudAdmin.Api.Contracts/Ai/AiFeedbackDtos.cs`（新增管理端反馈契约）
- `backend/framework/MudAdmin.Application/Ai/Ports/IAiChatSessionStore.cs`（seq 返回、反馈读写方法）
- `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnSinks.cs`、`AiTurnEngine.cs`、`AiChatTurnRecorder.cs`（结束帧与落库对齐）
- `backend/framework/MudAdmin.Application/Ai/`（反馈命令与 `*ReadModels` 查询实现）
- `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/Ai/AiChatSessionStore.cs`（反馈更新与历史映射）
- `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/EntityMappings/SystemAiEntityMappings.cs`
- `backend/hosts/MudAdmin.Api/Controllers/Ai/AiSessionController.cs`（反馈端点）、AI 用量控制器（管理端反馈查询）

### 前端

- `frontend/packages/contracts/src/ai/index.ts`（契约、反馈常量）
- `frontend/packages/core/src/ai/chat.ts`、`sessions.ts`、`client.ts`、`citation-*` 同级工具（元信息、反馈、格式化、复制引用）
- `frontend/packages/ai/src/views/components/chat-message-item.vue`（工具栏重构）
- `frontend/packages/ai/src/views/components/chat-message-list.vue`、`frontend/packages/ai/src/views/ai-dialog.vue`（事件串联）
- `frontend/packages/ai/src/views/components/__tests__/chat-message-item.test.ts` 等（单测）
- `frontend/app/src/views/ai/components/AiChatMessageArea.vue`（移动端操作区与反馈弹层）
- `frontend/app/src/views/ai/components/AiChatUsageSheet.vue` 等（移动端消息详情/菜单）
- `frontend/admin/src/views/ai/usage/`（「回答反馈」页签及组件，配套 `frontend/admin/src/api/ai/usage`）

---

## 附录 A　接口示例

### A.1 提交点踩反馈

`PUT /ai/session/{sessionId}/turns/{seq}/feedback`

```json
{
  "rating": "bad",
  "reasonTags": ["incorrect", "citation_mismatch"],
  "comment": "引用片段与结论不一致"
}
```

响应（`R<AiTurnFeedback?>`）：

```json
{
  "code": 200,
  "msg": "操作成功",
  "data": {
    "rating": "bad",
    "reasonTags": ["incorrect", "citation_mismatch"],
    "comment": "引用片段与结论不一致",
    "updateTime": "2026-12-22T08:30:00Z"
  }
}
```

### A.2 流式结束帧（`done=true` 节选）

```json
{
  "sessionId": "s-123",
  "delta": "",
  "done": true,
  "modelKey": "m-default",
  "degradedFrom": "m-primary",
  "assistantSeq": 12,
  "completedAt": "2026-12-22T08:29:55Z",
  "inputTokens": 2314,
  "outputTokens": 512,
  "durationMs": 4820,
  "citations": []
}
```

### A.3 历史轮次（`GET /ai/session/{sessionId}/turns` 节选）

```json
{
  "seq": 12,
  "role": "assistant",
  "content": "……",
  "modelKey": "m-default",
  "degradedFrom": "m-primary",
  "createTime": "2026-12-22T08:29:55Z",
  "inputTokens": 2314,
  "outputTokens": 512,
  "durationMs": 4820,
  "feedback": {
    "rating": "bad",
    "reasonTags": ["incorrect"],
    "comment": "",
    "updateTime": "2026-12-22T08:30:00Z"
  }
}
```

## 附录 B　反馈指标口径

- 助手回答总数：窗口内 `sys_ai_chat_turn` 中 `Role = assistant` 且已落库的行数（失败/零产出不落库，天然排除）。
- 已评价数：`FeedbackRating IN ('good','bad')` 的助手行数。
- 好评数 / 差评数：按 `FeedbackRating` 分组计数。
- 好评率：`good / (good + bad)`，分母为 0 展示「—」。
- 反馈覆盖率：`rated / totalAssistantTurns`，分母为 0 展示「—」。
- 所有窗口时间按服务端 UTC 边界换算为本地展示口径（与用量看板一致）。
