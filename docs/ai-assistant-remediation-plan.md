# AI 助手缺陷修复与功能完善方案（止血 + 会话入库 + 多模态 + 工具治理 + 交互重建）

- 版本：**v1.2（2026-11-25，四维代码核验评审 + 一步到位重构，删除过渡方案）**
- 前序版本：v1.1（2026-11-25，产品决策定稿）、v1.0（2026-11-25，首次评审）
- 输入：《AI 助手功能全链路验证分析报告》（2026-11-25，静态代码审查）
- 约束来源：`AGENTS.md`、`backend/AGENTS.md`、`docs/ai-config-remediation-plan.md`、`docs/ai-maf-integration.md`、`docs/config-governance-remediation-plan.md`、`docs/scheduling` 相关先例（`OperLogCleanJob` / `JobLogCleanJob`）
- 关联增量文档：`docs/ai-model-config-ux-remediation-plan.md`

---

## 0. 决策定稿与评审裁定

### 0.0 五项产品决策（v1.1 已定稿，替代 v1.0 §12）

| 编号 | 决策项 | **定稿结论** | 落地位置 |
| --- | --- | --- | --- |
| D-1 | 上传内容进模型是否需显式同意 | **需显式同意**（服务端强制，非仅前端弹窗） | ADR-12 / §4.2 `sys_ai_user_pref` 增列 / `POST /ai/consent` |
| D-2 | PDF 文本抽取 | **引入 `UglyToad.PdfPig`**（Apache-2.0，纯托管） | ADR-14 / `Documents/Extraction/` |
| D-3 | 会话历史 | **会话入库，支持历史记录加载**（入库为唯一真相，Redis 不再存会话） | ADR-02 / ADR-11 / `sys_ai_chat_session` + `sys_ai_chat_turn` |
| D-4 | 业务工具暴露范围 | **按角色白名单**（默认不授权，超管始终可见；内置无害工具不受限） | ADR-13 / `sys_ai_tool_grant` |
| D-5 | 富媒体 + 无视觉模型 | **显式拒绝**（不静默剥离图片） | ADR-06 / §4.4 错误文案 |
| D-6 | 多智能体/专家路由是否下放给用户 | **不下放**（保持部署级；v1.0 建议保留） | 不变 |

> 决策带来的连锁影响（本节先行声明，避免实施时被动返工）：
> 1. **会话入库**使 `AiOptions.SessionTtlMinutes` 语义变更（见 ADR-11 §语义），并**必须**新增清理 Job（ADR-15），否则表无限增长。
> 2. **显式同意**与 **PdfPig** 各引入新的部署级配置键，必须按 `config.manifest.json` 双向门禁同步（§9）。
> 3. **工具角色白名单**新增 2 个权限码与 1 张表 + 1 个管理页，触发权限基线重生成与门禁 N5（§9 有专门提示）。
> 4. 新增清理 Job 会让 `SchedulingSmokeTests` 的"执行器总数 = 12"断言失败，**必须同步改 13**（§9 坑点 C1）。

### 0.1 产品裁定（沿用 v1.0，不变）

| 结论 | 判定 |
| --- | --- |
| 「不支持流式输出」 | **不成立**。SSE 前后端闭环已存在，4 组后端用例覆盖流式语义；用户感知的"不流式"来自渲染层（Markdown 每帧全量重解析）与网关缓冲 |
| 「Markdown 不友好」 | **成立**。当前仅 `:content` + 主题 class，无代码高亮/复制/链接增强，主题取值非响应式 |
| 「不支持多模态/文件」 | **成立且是契约层缺失**（`AiChatMessage` 仅 `Role`+`Content`，无 `DataContent`/`UriContent`，模型表无视觉能力位） |
| 「交互简陋」 | **成立**（单文件 371 行、无消息级操作、无会话列表、刷新即丢、无工具可视化、核心交互 0 测试） |
| 真正的能力瓶颈 | **工具面只有 2 个演示级工具**；配合本次「角色白名单」决策，业务工具必须同时具备"可授予"与"默认不可见"两重语义 |

### 0.2 架构裁定

1. **不推翻现有 AI 管道**：多模型注册表、配额、降级链、用量归因、专家路由、MCP 双通道全部保留。
2. **会话从"框架私有快照"升级为"应用自有数据"**（ADR-02/ADR-11）。这是上下文治理、重试回滚、历史加载、附件归属、工具白名单审计的**唯一共同前置**。
3. **附件字节永不进库/缓存**，只存 `ossId` 引用（ADR-04）。
4. **文档抽取落 `MudAdmin.Documents`**（ADR-05/ADR-14），`MudAdmin.Ai` 只消费 Contracts 端口。
5. **多模态晚于会话记录化**（ADR-06），否则 base64 图片会直接进历史表。

### 0.3 对首轮审查的三处修正（沿用，防误执行）

| # | 首轮结论 | 修正 | 依据 |
| --- | --- | --- | --- |
| V1 | 「`/ai/config` 带 `[OperLog]` 应去掉」 | **不能去掉**：业务 GET 必须动作级 `[OperLog]`；只降采集（`IsSaveResponseData=false`） | `backend/AGENTS.md` |
| V2 | 「给 x-markdown 配 plugins 做代码高亮」 | 改为**用已装的 `prismjs` 自绘 code 组件**（`@antdv-next/x-markdown@0.3.0` 插件 API 未经验证） | `views/tool/gen/code-preview-modal.vue` 已在用 |
| V3 | 「刷新丢会话 → 加 localStorage」 | v1.1 已升级为**会话入库 + 历史加载**，持久化问题由服务端解决 | D-3 决策 |

### 0.4 明确不做

- 不换前端 Markdown 库、不重写 SSE 解析（`parseSseFrames` 已按 WHATWG 语义实现，注释帧天然兼容心跳）。
- 不做会话全文检索（P3 视诉求再评估）。
- 不给普通用户开放「多智能体 / 专家路由」开关。
- 不做图片 OCR（扫描件走"上传截图给视觉模型"的产品路径，见 ADR-14）。
- 不为 AI 单独建权限体系：工具白名单用**独立授权表**，不与菜单按钮权限码混用（§ADR-13 有明确区分）。
- **不做 A-3「Redis 快照止血」**：项目未发布，直接以 B-3「会话入库」替换，避免实现一套随即删除的过渡逻辑（评审 R-3）。
- **不做 LLM 摘要压缩、SSE 敏感词滑窗掩码、Redis 配额预扣**（v1.2 时降为 P3 可选；后续实施轮已补齐 E-5/E-6/E-7，见 §7.5 与 §14）。

---

## 0.5 四维评审结论（v1.2，基于 2026-11-25 代码逐条核验）

### 0.5.1 事实核验（文档断言 ↔ 代码证据）

| # | 文档断言 | 核验结果 | 证据位置 |
| --- | --- | --- | --- |
| F1 | 可注入 `system` 角色 | **真实** | [MafAiChatClient.cs](file:///e:/temp/RuoYiPlusNet/backend/framework/MudAdmin.Ai/MafAiChatClient.cs#L518-L524) `ToRole` 原样映射 `ChatRole.System` |
| F2 | 入参只有条数上限、无字符上限 | **真实** | 同文件 `BuildMessages`（只按 `MaxMessages` 截断） |
| F3 | 失败轮也会写快照 | **真实** | `ChatAsync`/`ChatStreamAsync` 的 `finally` 无条件 `SaveSessionAsync` |
| F4 | SSE 无心跳 | **真实** | [AiChatController.cs](file:///e:/temp/RuoYiPlusNet/backend/hosts/MudAdmin.Api/Controllers/Ai/AiChatController.cs#L53-L86) 仅逐帧转发 |
| F5 | `/ai/config` 已带 `[OperLog]` | **真实**（V1 修正成立） | 同文件 L89 |
| F6 | 前端无 IME 保护、主题非响应式 | **真实** | [index.vue](file:///e:/temp/RuoYiPlusNet/frontend/admin/src/views/ai/assistant/index.vue#L55-L59) / L183-L189 |
| F7 | `aiChat()` 为死代码 | **真实** | [api/ai/chat/index.ts](file:///e:/temp/RuoYiPlusNet/frontend/admin/src/api/ai/chat/index.ts#L22-L24) 无调用方 |
| F8 | 无 `supports_vision` / 无同意字段 | **真实** | `SysAiModel`、`SysAiUserPreference`、`SysAiModelDtos` 均无 |
| F9 | 仅 2 个演示级工具 | **真实** | [AiToolService.cs](file:///e:/temp/RuoYiPlusNet/backend/framework/MudAdmin.Ai/AiToolService.cs) + `AiToolRegistration` |
| F10 | `SchedulingSmokeTests` 断言 12 | **真实，但有 2 处** | [SchedulingSmokeTests.cs](file:///e:/temp/RuoYiPlusNet/backend/tests/MudAdmin.Modules.Demo.Tests/SchedulingSmokeTests.cs#L36) 与 L73 |
| F11 | `NPOI` 已在 `Print/` 使用 | **真实**，`backend/AGENTS.md` 表述过时 | `Documents/Print/PrintDocumentRenderer.cs` |
| F12 | `/ai` 已在 OpenAPI `resource` 分组 | **真实**，无需新增分组 | `OpenApiGroupExtensions.cs` L24 |
| F13 | 种子 ID 137/1640 可用 | **真实未占用** | `InstallSeedData.cs`（136=敏感词菜单，1630-1633=AI 模型按钮） |
| F14 | `prismjs` / `x-markdown` / `vitest` / `happy-dom` 已装 | **真实**，无需加前端依赖 | `frontend/admin/package.json` |
| F15 | `system:oss:upload` 权限码存在 | **真实** | `InstallSeedData.cs` L263 |
| F16 | 前端「单文件 371 行」 | **不准确**：`index.vue` 371 行，但交互已抽到 `use-ai-chat.ts`(253 行) + `chat-request.ts`；真实问题是"状态机无测试、页面仍承担布局+逻辑" | 见前端目录 |

### 0.5.2 产品经理视角

1. **问题真实性**：F1/F2/F3/F5/F8/F9 全部成立；F16 需修正表述但不影响结论。
2. **方案必要性**：会话入库（D-3）是 U3/U5/U6/U8/U9 五项需求的共同前置，**必要且不可拆**；显式同意（D-1）是附件上线的合规前门，必要。
3. **业务逻辑完整性**：v1.1 有两个产品级缺口——
   - **服务端历史与客户端历史的真相冲突**：会话入库后，若仍允许客户端携带完整 `messages`，会出现"客户端历史 + 库内历史"双份真相，且客户端可伪造 assistant 消息。产品口径必须改为：**库内历史是唯一上下文，客户端每轮只提交本轮 1 条 user 消息**（见 ADR-01 增补）。
   - **附件消息被静默丢弃**：现有 `BuildMessages` 过滤空 `Content`，而"只发图片/只发文件"的提问正文为空，会被整条丢弃。必须在 B-3 明确"有附件时允许空正文"。
4. **优先级裁定**：M5 的 E-5/E-6/E-7 属"锦上添花"，在未发布阶段**不投入**；先把 P0/P1 闭环。P2 只保留工具白名单与管理页（E-1~E-4、E-8）。
5. **结论**：方向正确；本次评审将总范围从 22~27 人日收敛到 **18~22 人日**，并删除 A-3 这一"实现即废弃"的过渡任务。

### 0.5.3 系统架构师视角

| # | 问题 | 裁定与修正 |
| --- | --- | --- |
| R-1 | ADR-04 要求校验 `sys_oss.create_by == 当前用户`，但 `IStoredFileReader` 只返回字节、不返回归属；`MudAdmin.Ai` 又不能依赖 Persistence，**该校验在 Ai 适配器内无法落地** | **修正**：`StoredFileContent` 增加 `long? OwnerId`，由 Platform 的 `StoredFileReader` 填充（同一次查询顺带取出）；`AiAttachmentContentLoader` 用 `OwnerId == currentUser.UserId` 判定。不新增端口、不在 Ai 内查库 |
| R-2 | §6.1 把 `AiToolGrantProvider` 放在 `MudAdmin.Ai`，但授权读取需要 `sys_ai_tool_grant` 落库，而 **`MudAdmin.Ai` 禁止依赖 FreeSql/Persistence**（AGENTS.md 明确） | **修正**：`IAiToolCatalog`（工具元数据聚合，无库依赖）放 `Ai/`；`IAiToolGrantProvider` 的**实现放 `Persistence.FreeSql/Repositories/AiToolGrantRepository.cs`**，由组合根注册。`Ai` 只注入端口 |
| R-3 | A-3 与 B-3 是同一问题的两套实现，M2 一到即删 | **删除 A-3**，M1 只做不依赖会话存储的止血（角色/上限/心跳/前端） |
| R-4 | 错误帧只有 `message` 无业务码，A-7 让前端"按 `SseStreamError.code` + 文案关键字分流"，而 `SseStreamError.code` 是 HTTP 状态码，**文案关键字分流不可维护** | **修正**：`error` 帧载荷扩为 `{ code, message }`，`code` 取值 `rate_limited` / `quota_exceeded` / `model_unavailable` / `consent_required` / `upstream_error`；前端只按 `code` 分流。`phase` 中删除冗余的 `consent_required`（同意被拒走 error 帧） |
| R-5 | 会话写入是"2 行 + 1 更新"，`MafAiChatClient` 不在 Mediator 事务内，多语句可能部分成功 | **修正**：`AppendTurnAsync` 在仓储内用 FreeSql 异步事务包裹；**本轮 user+assistant 在产出后一次性写入**（不再"先写 user 再回滚删除"），失败/取消且无产出 = 零写入（ADR-07 简化） |
| R-6 | `IAiChatSessionStore.FindIdleAsync` 无消费方（清理 Job 直接查实体） | **删除**该端口方法，减少表面积 |
| R-7 | `AiSessionKeys.Key` 在 Redis 路径删除后无调用方 | 只保留 `IsValid`；`Key` 一并删除，避免死代码 |
| R-8 | `DeleteAiSessionCommandHandler` 自行校验 `Contains(':')`，与 `AiSessionKeys.IsValid` 重复 | 统一调用 `AiSessionKeys.IsValid` |

**兼容性结论**：模型注册表、配额、降级链、用量归因、专家路由、MCP 双通道**全部保留**；新增能力均落在既有 `/ai` 前缀、既有适配器边界与既有种子/权限体系内，无架构破窗。

### 0.5.4 高级程序员视角（重复与冗余）

1. **A-3 整套快照止血逻辑**：删除（R-3）。
2. **`chat-request.ts` 的"有 sessionId 只发最后一条 user"**：会话入库后必须改为"永远只发本轮消息"，旧分支删除，否则库里会重复追加历史。
3. **`AiRuntimeInfoProvider.CollectToolNamesAsync` 与 `MafAiChatClient.PrepareAsync` 各拼一次工具集**：统一到 `IAiToolCatalog`（ADR-13 已有，本次明确"只此一处合并"）。
4. **`use-ai-chat.regenerate` 本地重发**：改为先调 `POST /ai/session/{id}/rollback` 再重发；本地"弹出末尾 assistant 气泡"的兜底逻辑删除。
5. **`AiSessionStore`（Redis）与 `IAiSessionStore`**：随 ADR-02 整体删除，连同 `AiSessionKeys.Key`。
6. **`AiChatRole` 前端类型含 `system`**：后端已拒绝，前端类型同步删除该成员。
7. **`AiSessionCommands` 的重复校验**：统一 `IsValid`（R-8）。
8. **`AiSessionQueries` 与 `AiSessionQueryHandlers`**：只保留实际端点需要的查询（列表、轮次），不预置"全文检索/导出"。

### 0.5.5 质量保障视角（用例缺口补齐）

v1.1 测试矩阵方向正确，但缺以下**可失败**用例，本次补入 §8：

| 缺口 | 补充用例 |
| --- | --- |
| 写入原子性 | `B2_追加轮次中途失败应整体回滚`（会话计数与轮次不脏） |
| 重试幂等 | `B2_同一请求重复提交不应重复追加轮次`（以 sessionId + 本轮 user 内容幂等判定可选，至少断言不会双写） |
| 分页 | `B4_轮次分页应返回hasMore且beforeSeq生效` |
| 回滚边界 | `B4_无轮次时回滚应幂等不报错`、`B4_回滚不应影响更早轮次` |
| 标题/空正文 | `B1_首轮仅附件时标题取附件名`、`B3_仅附件消息不应被过滤` |
| 降级落库 | `B3_降级轮次应记录实际模型与degraded_from` |
| 同意幂等 | `C4_重复同意应保持首次时间` |
| 工具默认拒绝 | `E2_新增角色默认无任何工具授权` |
| 刷新恢复 | 前端 `index.spec.ts` 增 `刷新后应加载历史并续聊同一会话`（桩 API） |
| 配置门禁 | 由 `ConfigManifestArchitectureTests` 覆盖，不另写 |

### 0.5.6 评审后方案变更汇总（v1.1 → v1.2）

| 变更 | 说明 |
| --- | --- |
| 删除 A-3 | 直接由 B-3 覆盖；M1 工作量 -0.5 人日 |
| ADR-01 增补"客户端消息只能 1 条 user" | 服务端历史唯一真相；防伪造 assistant |
| ADR-04 改用 `StoredFileContent.OwnerId` | 归属校验可落地，不越适配器边界 |
| ADR-07 改为"产出后一次性写入" | 去掉"先写后删"，天然满足失败不落库 |
| ADR-13 授权实现移到 Persistence | 修正适配器依赖方向 |
| 错误帧增 `code` | 前端错误分流可维护；`phase` 删除 `consent_required` |
| 删除 `FindIdleAsync` / `AiSessionKeys.Key` / 重复校验 | 降冗余 |
| E-5/E-6/E-7 降为 P3 | 本次不实施，文档保留 |
| 测试矩阵补 10 条 | 见 §0.5.5 与 §8 |

---

## 1. 目标与非目标

### 1.1 用户故事

| ID | 角色 | 故事 | 优先级 |
| --- | --- | --- | --- |
| U1 | 用户 | 答案逐字出现、长回答不卡顿，能看到"正在调用工具" | P0 |
| U2 | 用户 | 中文输入法按回车确认候选词不会误发送 | P0 |
| U3 | 用户 | 长对话不报"上下文超限"，也不会莫名重复上一句问题 | P0 |
| U4 | 用户 | 可上传截图 / PDF / Word / Excel 让助手基于内容回答（首次需显式同意条款） | P1 |
| U5 | 用户 | 左侧能看到历史会话并点开继续；刷新不丢 | P1 |
| U6 | 用户 | 可复制答案、对任意一轮重新生成、编辑提问后重发 | P1 |
| U7 | 用户 | 出错时能区分限流 / 配额 / 模型不可用 / 需同意条款 | P1 |
| U8 | 管理员 | 能按角色精确控制"哪些角色能用哪些 AI 业务工具" | P2 |
| U9 | 运维 | 助手能真正查到系统数据（用户/部门/任务/日志），而非只会报时间 | P2 |

### 1.2 验收口径（DoD）

1. **P0 全部先红后绿**：每条缺陷先补会失败的用例，修复后转绿，用例名 = 任务编号。
2. **上下文可控**：单会话 50 轮后送模型估算 token 不超预算；触发重置时**显式提示**。
3. **会话可加载**：刷新页面后侧栏能列出历史会话并恢复上下文继续对话（同一 `sessionId` 续聊），落库轮次与前端显示一致。
4. **显式同意闭环**：未同意时后端**拒绝**含附件请求（可绕过前端直接调 API 验证）；同意后 `sys_ai_user_pref.attachment_consent_time` 有值，跨端生效。
5. **PDF 可抽取**：文本型 PDF 抽取成功；扫描件返回明确"请上传截图"文案（用例覆盖判定分支）。
6. **工具白名单**：白名单为空的普通角色看不到业务工具（`/ai/config.tools` 与实际挂载工具一致）；超管始终可见；内置 2 个无害工具不受限。
7. **门禁全绿**：`tools/gate.ps1`、`contract-gate.ps1`（基线重生成后审查 diff）、`pnpm lint` / `typecheck` / `test:unit`。
8. **文档同步**（§13）。

---

## 2. 现状能力矩阵（v1.1 目标列）

| 能力 | 现状 | 目标 |
| --- | --- | --- |
| 流式文本 | ✅ | 保持 + 心跳 + 状态帧 |
| 流式工具/思考进度 | ❌ | P1：`phase` 帧 + 时间线 |
| 会话上下文 | ⚠️ 框架快照、无上限 | P1 入库 + 预算裁剪（不做 P0 快照止血） |
| 会话历史加载 | ❌ | P1：入库 + 列表/轮次分页 + 侧栏 |
| 重试语义 | ⚠️ 会重复提问 | P0 失败轮不落库 → P1 回滚端点 |
| 入参安全 | ❌ 可注入 `system`、无上限 | P0 白名单 + 上限 |
| 图片输入 | ❌ 全链缺失 | P1：能力位 + `DataContent` + 显式同意 |
| 文档分析 | ❌ | P1：txt/md/csv/json/docx/xlsx/**pdf(PdfPig)** |
| 上传合规 | ❌ | P1：服务端强制显式同意 + 部署级开关 |
| 工具治理 | ❌ 全员同权 | P2：角色白名单 + 管理页 + 默认不授权 |
| Markdown | ⚠️ 基础 | P1：prism 高亮 + 复制 + 响应式主题 |
| 敏感词 | ❌ SSE 放行 | P2：增量掩码 |
| 前端测试 | ❌ 核心 0 覆盖 | P0/P1 补齐 |

---

## 3. 架构决策（ADR）

### ADR-01 入参白名单 + 服务端历史唯一真相（拒绝 `system` 与客户端历史）

`AiChatMessage.Role` 只接受 `user`/`assistant`，其它抛 `DomainException("不支持的消息角色")`。理由：当前 `system` 会原样映射 `ChatRole.System`，可覆盖模型级/全局指令与专家路由，属提示注入面。

**ADR-02 落地后追加约束**：`AiChatRequest.Messages` 的语义从"完整对话历史"改为"**本轮输入，必须且只能是 1 条 `user` 消息**"（新会话同样）。服务端：
- `sessionId` 非空 → 从 `sys_ai_chat_turn` 读取历史，**忽略**客户端已有的 assistant/多条消息；
- 条数 ≠ 1 或角色 ≠ `user` → `DomainException("请求只能包含一条用户消息，历史由服务端维护")`。

理由：库内历史是唯一真相，否则客户端历史与库内历史会双份追加，且客户端可伪造 assistant 消息绕过服务端指令。前端契约随之简化为"只发当前输入"。

### ADR-02 会话入库为唯一真相（替代框架私有快照）

- **决策**：删除 MAF `SerializeSessionAsync/DeserializeSessionAsync` + Redis 会话快照路径；会话与轮次落 `sys_ai_chat_session` / `sys_ai_chat_turn`；每轮读最近 N 轮 → 组消息 → 用**无状态** `AgentSession` 调用 → 写回本轮。
- **理由**：框架快照不可读、不可裁剪、不可枚举 → 上下文不可控（A1）、重试不可回滚（A3）、历史不可加载（D-3）、附件无处归属。四项需求同一前置。
- **代价**：`MafAiChatClient` 的会话装配重写；`AiTests` 3 条会话语义用例改写；`AiSessionKeys` 只保留 `IsValid`（键生成与缓存读写删除）；`DELETE /ai/session/{id}` 语义改为"逻辑删除会话 + 物理删除轮次"。
- **迁移**：未发布可硬切；Redis 中残留的 `ai:session:*` 键不再被读取，随 TTL 自然过期（不写迁移代码）。

### ADR-03 SSE 协议 v2（只增不改）

- `AiChatStreamChunk` 增 `Phase`/`PhaseText`：`Phase` 非空且 `Delta` 为空 = 状态帧；帧名仍为 `message`。
- 心跳：控制器每 15s 写注释帧 `: ping`（`parseSseFrames` 已忽略注释与无 `data:` 块，前端零改动兼容）。
- 状态取值：`tool` / `thinking` / `context_reset`（"同意被拒"不占 `phase`，走 `error` 帧的 `code=consent_required`，避免一义两途）。
- `error` 帧载荷由 `{ message }` 扩为 `{ code, message }`；`code ∈ rate_limited | quota_exceeded | model_unavailable | consent_required | upstream_error`，前端只按 `code` 分流（`rate_limited` 提示稍后重试、`consent_required` 弹同意框、`quota_exceeded` 提示配额、其余走通用错误 + 重试）。
- 多智能体模式下，非回答 Agent 的状态帧同样按 `AnswerAgentId` 过滤。

### ADR-04 附件只存引用

请求只带 `ossId` + 元数据；服务端经 `IStoredFileReader.ReadAsync(ossId)` 取字节（端口已存在于 `Api.Contracts/Documents`，实现于 `Platform/Storage/StoredFileReader.cs`，按 `sys_oss_config` 选本地/S3）。

**归属校验（评审 R-1 修正）**：`StoredFileContent` 增加 `long? OwnerId`（同一次 `sys_oss` 查询顺带取出 `create_by`），`AiAttachmentContentLoader` 用 `OwnerId == currentUser.UserId`（超管放行）判定；**不在 `MudAdmin.Ai` 内直接查库**，也不新增端口。不匹配一律按"附件读取失败或无权访问"处理（不泄露存在性）。

### ADR-05 文档抽取落 Documents 适配器

端口 `Api.Contracts/Documents/IDocumentTextExtractor.cs`，实现 `Documents/Extraction/DocumentTextExtractor.cs`，在 `AddMudAdminDocuments` 注册。`MudAdmin.Ai` 只注入端口（适配器禁止互引，`InfrastructureBoundaryTests` 守门）。

### ADR-06 多模态落地顺序 + 无视觉显式拒绝

- 顺序：**M2 会话入库 → M3 附件**（附件元数据要落 `sys_ai_chat_turn`，字节按需重取）。
- 拒绝语义：`SupportsVision=false` 且请求含 `Image` → `ServiceException("该模型不支持图片输入，请切换支持视觉的模型或移除图片")`；**不**静默剥离（符合既有"降级必须显式可见"原则）。
- 前端同源：`supportsVision=false` 时禁用图片选择（文件仍可选），并提示原因。

### ADR-07 失败轮零写入 + 回滚语义（评审 R-5 简化）

**本轮 user + assistant 两行不预先落库**：先在内存累积模型输出，**产出过可见内容后**才在仓储内用一次异步事务同时写入两行并更新 session（`turn_count += 1`、`last_message_at`、累计 token）。因此：

| 场景 | 行为 |
| --- | --- |
| 首字节前失败 / 配额拒绝 / 未同意 | **零写入**（不产生 user 行，也不需"写了再删"） |
| 用户中止但已有增量 | 写入 user + 已生成的 assistant 片段（保留用户可见内容） |
| 用户中止且零增量 | **零写入** |
| 正常完成 | 写入 user + assistant，更新会话计数/用量 |

配套 `POST /ai/session/{id}/rollback`：删除该会话**最后一轮**（以最后一条 user 的 `seq` 为界，删除 `seq >= lastUserSeq` 的所有行），并回退 `turn_count`；无轮次时幂等返回成功。供 `regenerate` / 编辑重发使用，不再"重发同一句"。

### ADR-08 闸门常量 + 最小配置面

常量（`AiAttachmentLimits` / `AiSessionLimits`）：`MaxAttachmentCount=5`、`MaxImageCount=4`、`MaxAttachmentBytes=10MB`、`MaxExtractedChars=32000`、`MaxPromptChars`(=按 `MaxMessages` 推导)、`MaxPdfPages=200`。
**仅新增 2 个部署级开关**（业务方确需按部署调整，且属合规开关）：`Ai:Attachment:Enabled`、`Ai:Attachment:RequireConsent`。其余不建配置节。

### ADR-09 前端历史与附件状态

历史由服务端提供（`GET /ai/session/list`、`GET /ai/session/{id}/turns`）；前端 `sessionStorage` 只存"当前会话 id + 未提交草稿"，避免整段消息双份真相。

### ADR-10 渲染增强复用现有依赖

`prismjs`（已装，含 toolbar/copy-to-clipboard 插件，`code-preview-modal.vue` 验证过）+ XMarkdown `components` 覆盖 `code`；主题改 `usePreferences().isDark`（对齐 `views/_core/changelog/index.vue`）；增量按 80ms 节流 + 末帧必刷。

### ADR-11 会话表模型与语义

**表结构**（FreeSql CodeFirst，显式映射）：

`sys_ai_chat_session`（`LogicalDeleteEntity`：支持用户删除会话）

| 列 | 类型 | 说明 |
| --- | --- | --- |
| `id` | bigint PK | 应用侧雪花 |
| `user_id` | bigint not null | 会话归属（IDOR 防线） |
| `session_id` | varchar(64) not null | 业务会话标识（沿用 `AiSessionKeys.MaxSessionIdLength=64` 与"不含 `:`"约束） |
| `model_key` | varchar(50) not null | 会话绑定的模型（切换模型 = 新会话） |
| `title` | varchar(100) | 首轮用户提问前 30 字（不调用模型生成） |
| `summary` | varchar(2000) null | 超预算历史的压缩摘要（M5 接 LLM，M2 用规则拼接） |
| `turn_count` | int not null | 轮次计数（预算判定与列表展示） |
| `input_tokens`/`output_tokens` | int not null | 累计用量（列表展示省一次聚合） |
| `last_message_at` | datetime not null | 排序与保留期清理基准 |
| 审计列 | — | `create_dept/create_by/create_time/update_by/update_time/del_flag` |

索引：唯一 `(user_id, session_id)`；普通 `(user_id, last_message_at)`。

`sys_ai_chat_turn`（`AuditableEntity`，**物理删除**：明细无删除语义，同 `sys_ai_usage` 先例）

| 列 | 类型 | 说明 |
| --- | --- | --- |
| `id` | bigint PK | 雪花 |
| `session_pk` | bigint not null | 指向 session.id（用主键而非 session_id，避免二级索引回表） |
| `seq` | int not null | 轮内序号（回滚 = 删 seq > X） |
| `role` | varchar(16) not null | `user`/`assistant` |
| `content` | longtext not null | 正文（用户/助手文本） |
| `attachments_json` | longtext null | 附件元数据数组（`kind/ossId/name/mimeType`，**不含字节**） |
| `model_key`/`degraded_from` | varchar(50) null | 该轮实际服务模型 |
| `input_tokens`/`output_tokens`/`duration_ms` | int | 该轮用量（可选，与 `sys_ai_usage` 互补） |
| 审计列 | — | `create_dept/create_by/create_time/update_by/update_time` |

索引：`(session_pk, seq)`。

**写入与序号语义**：
- `seq` 为会话内**消息级**自增（user=1, assistant=2, user=3…），由仓储在事务内取 `max(seq)` 后递增，不依赖前端。
- 「一轮」= 一条 user + 其后所有 assistant 消息；回滚以最后一条 user 的 `seq` 为界（见 ADR-07）。
- 标题取**首轮 user 的可见文本**前 30 字；若首轮正文为空（仅附件），取首个附件 `Name`（无名称则取 `Kind` 的中文名），仍为空则用"新会话"。

**语义变更（必须在文档与前端文案同步）**：
| 配置 | 原语义 | 新语义 |
| --- | --- | --- |
| `Ai:SessionTtlMinutes` | Redis 快照 TTL（过期即丢） | **上下文活跃窗口**：`last_message_at` 距今超过该值 → 续聊时不携带历史（但仍可从列表查看/进入新上下文），前端提示"已开启新上下文" |
| `Scheduling:AiChatSessionRetentionDays`（**新增**） | — | 历史记录保留期（默认 90 天，≤0 不清理），由 `aiChatSessionClean` 清理 |

**标题/摘要不做模型调用**（M2）：标题取首条 user 文本截断；`summary` 规则拼接（`主题：…；已确认：…`），M5 再评估 LLM 摘要（E-2）。

### ADR-12 上传内容显式同意（服务端强制）

- **配置**：`Ai:Attachment:Enabled`（默认 `true`，关闭则全站禁用附件入口与后端接收）、`Ai:Attachment:RequireConsent`（默认 `true`）。
- **同意存储**：`sys_ai_user_pref` 增列 `attachment_consent_time`（datetime null）——复用"一人一行"表，避免新表；跨端跨设备一致。
- **端点**：
  | 方法 | 路径 | 权限 | 说明 |
  | --- | --- | --- | --- |
  | POST | `/ai/consent` | `ai:chat:use` | 记录同意时刻（幂等：已存在则保持首次时间） |
  | DELETE | `/ai/consent` | `ai:chat:use` | 撤回同意（置 null，P2 可选实现） |
- **`GET /ai/config` 新增字段**：`attachmentEnabled`、`attachmentConsentRequired`、`attachmentConsentGranted`。
- **强制校验点**：`MafAiChatClient.PrepareAsync`（附件校验之前）：请求含附件 && `RequireConsent` && 用户未同意 → `ServiceException("请先确认上传内容使用条款后再发送附件")`；流式路径在首帧前抛出 → 控制器转 `error` 帧且 `code=consent_required`（前端据 `code` 弹同意框并重试，不解析文案）。
- **前端**：首次选择附件即弹 `consent-dialog.vue`（含条款要点：内容将发送至第三方模型服务、可能被上游留存、请勿上传敏感信息），勾选后才能选文件；同意后调 `POST /ai/consent`。

### ADR-13 业务工具按角色白名单

- **与菜单按钮权限码的区别（关键，防混淆）**：
  - `ai:tool:list` / `ai:tool:edit` 只控制**管理页访问**（C/M 菜单 + F 按钮，走既有角色-菜单权限体系）；
  - 「哪些角色能用哪些工具」由**独立授权表** `sys_ai_tool_grant` 决定，**不复用权限码**。原因：仓库门禁 N5 要求"种子 F 类按钮权限码必须被控制器动作使用"，把每个工具做成权限码会大量制造孤儿权限点（见 §9 坑点 C2）。
- **授权表** `sys_ai_tool_grant`：`id`(PK) / `tool_name`(varchar 100) / `role_id`(bigint) / 审计列；唯一索引 `(tool_name, role_id)`。
- **默认策略（安全默认）**：
  | 工具类别 | 默认可见性 |
  | --- | --- |
  | 内置无害工具（`get_current_user`/`get_server_time`） | 全部登录用户（`RequiresGrant=false`，不受白名单影响） |
  | 业务只读工具（M5 新增）与外部 MCP 工具 | **默认不可见**，需显式授权；`IsSuperAdmin` 始终可见 |
- **单一计算点**：新增 `IAiToolCatalog`（全量工具 + 元数据：`Name`/`Source`/`RequiresGrant`）+ `IAiToolGrantProvider.GetGrantedNamesAsync(user, ct)`；`MafAiChatClient`（实际挂载）与 `AiRuntimeInfoProvider`（`/ai/config.tools` 展示）**必须共用同一计算结果**，否则出现"页面说有、实际没挂"的经典不一致。
- **实现落位（评审 R-2 修正）**：
  | 类型 | 程序集 | 原因 |
  | --- | --- | --- |
  | `IAiToolCatalog` / `AiToolCatalog` | `MudAdmin.Ai` | 只聚合 `IEnumerable<AIFunction>` + `IMcpClientToolSource`，无库依赖 |
  | `IAiToolGrantProvider`（端口） | `MudAdmin.Application/Ai/Ports` | 用例层契约 |
  | `AiToolGrantRepository`（实现） | `MudAdmin.Persistence.FreeSql` | 读 `sys_ai_tool_grant`；`MudAdmin.Ai` 禁止依赖 FreeSql（AGENTS.md） |
  | 注册 | 组合根 / `AiServiceCollectionExtensions` 只注册 catalog | 授权实现随 Persistence 统一注册 |
- **端点**：`GET /ai/tool/list`（工具清单 + 已授权角色）、`PUT /ai/tool/grant`（按 `toolName` 覆盖式保存 `roleIds`）；权限 `ai:tool:list` / `ai:tool:edit`。
- **管理端页面**：`system/ai-tool`（隐藏菜单，与 `ai-model` 同款），左工具清单（标注来源与"是否需授权"）右角色多选；页面顶部提示"未授权的业务工具对所有非超管角色不可见"。

### ADR-14 PDF 抽取（PdfPig）

- **依赖**：`UglyToad.PdfPig`（Apache-2.0，纯托管，netstandard 兼容 net10）。版本在实施时以 `dotnet add package` 解析的最新稳定版写入 `backend/Directory.Packages.props`（CPM，csproj 不写版本），并核验许可证与 `LICENSE` 政策一致。
- **抽取**：`PdfDocument.Open(stream)` → 逐页 `page.Text` 拼接；`MaxPdfPages=200`、字符上限 `32000`（复用 `MaxExtractedChars`）。
- **扫描件判定**：全部页 `Text` 空白（或去空白后字符数 < 阈值）→ `ServiceException("该 PDF 未包含可提取文本（可能是扫描件），请上传页面截图由视觉模型识别")`。
- **异常收口**：加密/损坏/不支持版本 → `ServiceException("PDF 解析失败：…")`（原始异常进日志），绝不让第三方异常冒到 `error` 帧原文。
- **资源保护**：字节上限 10MB（读取前）+ 页数上限 + 每页循环检查 `CancellationToken`；**不** `Task.Run` 包裹（避免线程池饥饿，与 `PrintDocumentRenderer` 同口径）。
- **文档表述修正**：`backend/AGENTS.md` 现写「NPOI 只在 `Excel/` 子目录」，但 `Documents/Print/PrintDocumentRenderer.cs` 已用 `NPOI.XWPF`；本次新增 `Documents/Extraction/`（NPOI + PdfPig），需一并修正该表述（§13）。

### ADR-15 会话清理任务（入库的必要配套）

- `[JobExecutor("aiChatSessionClean", Group = "mudadmin", Description = "清理超期 AI 会话")]`，继承 `MudAdminJob`，参照 `OperLogCleanJob`：
  - 保留期 `Scheduling:AiChatSessionRetentionDays`（默认 90，≤0 跳过）；
  - 按 `last_message_at < cutoff` 升序**分批**（`BatchSize=2000`）删除：**先删 turn 再删 session**（物理删除，不受 `del_flag` 全局过滤器影响时需显式使用 `IgnoreQueryFilters` 语义确认）；
  - 单批中断可重跑（幂等）。
- **注册**：`Scheduling:Jobs` 配置挂 Cron（部署侧），执行端为 JobWorker。
- **坑点（§9 C1）**：`tests/MudAdmin.Modules.Demo.Tests/SchedulingSmokeTests.cs` 断言"核心 2 + Demo 10 = 12 个执行器"，新增后必须改 13。

---

## 4. 契约与数据模型变更

### 4.1 DTO（`framework/MudAdmin.Api.Contracts/Ai/AiDtos.cs`）

```csharp
/// <summary>附件种类（决定装配方式：图片 → DataContent；文档/文本 → 抽取文本注入）</summary>
public enum AiAttachmentKind { Image = 1, Document = 2, Text = 3 }

/// <summary>附件引用（只带 ossId 与元数据，字节由服务端按需读取并校验归属）</summary>
public sealed record AiChatAttachment(AiAttachmentKind Kind, long OssId, string? Name = null, string? MimeType = null);

/// <summary>聊天消息（role 仅 user/assistant；system 由服务端注入）</summary>
public sealed record AiChatMessage(string Role, string Content, IReadOnlyList<AiChatAttachment>? Attachments = null);

/// <summary>流式增量：Phase 非空且 Delta 为空 = 状态帧（tool/thinking/context_reset/consent_required）</summary>
public sealed record AiChatStreamChunk(
    string SessionId, string Delta, bool Done,
    string? ModelKey = null, string? DegradedFrom = null,
    string? Phase = null, string? PhaseText = null);

/// <summary>可选模型：视觉能力位</summary>
public sealed record AiModelOption(
    string ModelKey, string DisplayName, string? Provider,
    bool SupportsTools, bool IsDefault, bool SupportsVision = false);

/// <summary>运行时信息新增附件合规字段</summary>
public sealed record AiRuntimeInfo(
    bool Enabled, string? DefaultModelKey, int MaxMessages, int SessionTtlMinutes,
    bool MultiAgent, IReadOnlyList<string> Tools, IReadOnlyList<AiModelOption> Models,
    string? UserDefaultModelKey = null,
    bool AttachmentEnabled = false, bool AttachmentConsentRequired = false, bool AttachmentConsentGranted = false);
```

会话相关 DTO（新增文件 `Api.Contracts/Ai/AiSessionDtos.cs`）：

```csharp
public sealed record AiSessionSummaryItem(long Id, string SessionId, string Title, string ModelKey,
    int TurnCount, int InputTokens, int OutputTokens, DateTime LastMessageAt);
public sealed record AiSessionTurnItem(int Seq, string Role, string Content,
    IReadOnlyList<AiChatAttachment>? Attachments, string? ModelKey, DateTime CreateTime);
public sealed record AiSessionDetail(long Id, string SessionId, string Title, string ModelKey,
    int TurnCount, IReadOnlyList<AiSessionTurnItem> Turns, bool HasMore);
```

工具授权 DTO（新增 `Api.Contracts/Ai/AiToolDtos.cs`）：

```csharp
public sealed record AiToolItem(string Name, string Source /* builtin|mcp */, bool RequiresGrant,
    bool EnabledForCurrentUser, IReadOnlyList<long> RoleIds);
public sealed record AiToolGrantRequest(string ToolName, IReadOnlyList<long> RoleIds);
```

### 4.2 端点清单（新增/变更）

| 方法 | 路径 | 权限码 | 说明 | 标注 |
| --- | --- | --- | --- | --- |
| POST | `/ai/consent` | `ai:chat:use` | 记录附件使用同意（幂等） | `[OperLog]` 写操作 |
| DELETE | `/ai/consent` | `ai:chat:use` | 撤回同意（P2） | `[OperLog]` |
| GET | `/ai/session/list` | `ai:chat:use` | 当前用户会话分页（按 `lastMessageAt` desc） | `[OperLog]`（业务 GET，`IsSaveResponseData=false`） |
| GET | `/ai/session/{sessionId}/turns` | `ai:chat:use` | 轮次分页（`beforeSeq`+`limit`，默认取最近 20） | 同上 |
| DELETE | `/ai/session/{sessionId}` | `ai:chat:use` | 逻辑删除会话 + 物理删除轮次（原端点语义升级） | `[OperLog]` |
| POST | `/ai/session/{sessionId}/rollback` | `ai:chat:use` | 回滚最后一轮（`[RepeatSubmit]`） | `[OperLog]` |
| GET | `/ai/tool/list` | `ai:tool:list` | 工具清单 + 已授权角色 | `[OperLog]` |
| PUT | `/ai/tool/grant` | `ai:tool:edit` | 覆盖式保存工具的角色授权 | `[OperLog]` + `[RepeatSubmit]` |
| GET | `/ai/config` | `ai:chat:use` | **变更**：增 3 个附件合规字段、`models[].supportsVision` | 保持标注（V1） |

> 全部落在 `/ai` 前缀下 → 自动归入 OpenAPI `resource` 分组（`OpenApiGroupExtensions`），无需登记新分组。
> 所有会话端点强制 `user_id == 当前用户`，越权一律 404 语义（不泄露存在性）。

### 4.3 数据模型变更汇总

| 表/列 | 变更 | 实体 | 映射位置 |
| --- | --- | --- | --- |
| `sys_ai_model.supports_vision` | 新增列 char(1) not null default 'N'，Position 23 | `SysAiModel.SupportsVision` + 计算属性 `SupportsImageInput`（加入忽略列表） | `EntityMappings.System.cs` |
| `sys_ai_user_pref.attachment_consent_time` | 新增列 datetime null | `SysAiUserPreference.AttachmentConsentTime` | 同上 |
| `sys_ai_chat_session` | **新表**（见 ADR-11） | 新建 `SysAiChatSession : LogicalDeleteEntity` | 同上 |
| `sys_ai_chat_turn` | **新表**（见 ADR-11） | 新建 `SysAiChatTurn : AuditableEntity` | 同上 |
| `sys_ai_tool_grant` | **新表**（见 ADR-13） | 新建 `SysAiToolGrant : AuditableEntity` | 同上 |

DDL 由 `UseAutoSyncStructure(true)` 自动同步，无需脚本。

### 4.4 用户可见错误文案（统一收口到常量）

| 场景 | 文案 |
| --- | --- |
| 无视觉能力收到图片 | `该模型不支持图片输入，请切换支持视觉的模型或移除图片` |
| 未同意条款传附件 | `请先确认上传内容使用条款后再发送附件` |
| 附件总开关关闭 | `管理员已关闭附件功能` |
| 附件超限 | `单个附件不能超过 10MB，单次最多 5 个（图片最多 4 张）` |
| PDF 扫描件 | `该 PDF 未包含可提取文本（可能是扫描件），请上传页面截图由视觉模型识别` |
| 文档格式不支持 | `暂不支持该文件类型，请上传图片、PDF、Word、Excel 或纯文本` |
| 附件不可读 | `附件读取失败或无权访问` |
| 工具无授权（不提示用户） | 工具直接不挂载，`/ai/config.tools` 不展示（不向用户暴露"存在但无权限"） |

---

## 5. SSE 协议 v2 速查

| 帧 | data | 前端处理 |
| --- | --- | --- |
| `event: message` | `AiChatStreamChunk`（`phase` 空） | 追加 `delta` |
| `event: message` | `AiChatStreamChunk`（`phase` 非空、`delta` 空） | 更新时间线；`context_reset` 显示重置提示条 |
| `event: done` | `[DONE]` | 结束、解除 `streaming`、触发历史刷新 |
| `event: error` | `{"code":"…","message":"…"}` | 按 `code` 分流：`rate_limited` 稍后重试、`quota_exceeded` 配额提示、`consent_required` 弹同意框、其余通用错误 + 重试 |
| `: ping`（注释） | — | 忽略（解析器已按规范处理） |

心跳实现：`PeriodicTimer(15s)` + 后台 `Task` 调 `sse.SendCommentAsync("ping")`（`SseClient` 内部 `SemaphoreSlim` 已串行化）；`finally` 取消并 `await` 后台任务收敛。

---

## 6. 分层落位（逐文件）

### 6.1 后端

| 文件 | 改动 |
| --- | --- |
| `Api.Contracts/Ai/AiDtos.cs` | 附件三类记录；`AiChatMessage`/`AiChatStreamChunk`/`AiModelOption`/`AiRuntimeInfo` 扩字段 |
| `Api.Contracts/Ai/AiSessionDtos.cs` | **新建**（会话/轮次/工具授权 DTO） |
| `Api.Contracts/Documents/IDocumentTextExtractor.cs` | **新建**（端口 + `DocumentTextResult`） |
| `Api.Contracts/Dtos/System/SysAiModelDtos.cs` | Vo/Bo 增 `SupportsVision` |
| `Application/Ai/Ports/IAiChatSessionStore.cs` | **新建**（Get/AppendTurn/Rollback/List/GetTurns/Delete；**不含** `FindIdleAsync`，清理 Job 直查实体） |
| `Application/Ai/Ports/IAiAttachmentContentLoader.cs` | **新建** |
| `Application/Ai/Ports/IAiToolCatalog.cs` / `IAiToolGrantProvider.cs` | **新建** |
| `Application/Ai/AiSessionCommands.cs` | 新增 `RollbackAiSessionTurnCommand`、`DeleteAiSessionCommand` 改调仓储、`SetAiAttachmentConsentCommand` |
| `Application/Ai/AiSessionQueries.cs` | **新建**（列表/轮次查询定义；实现落 ReadModels） |
| `Application/Ai/AiToolCommands.cs` / `AiToolQueries.cs` | **新建**（授权保存/查询） |
| `Domain/System/SysAiModel.cs` | `SupportsVision` + `SupportsImageInput` + `Create/UpdateDetails` 增参 |
| `Domain/System/SysAiUserPreference.cs` | `AttachmentConsentTime` + `GrantAttachmentConsent(nowUtc)` / `RevokeAttachmentConsent()` |
| `Domain/System/SysAiChatSession.cs` / `SysAiChatTurn.cs` / `SysAiToolGrant.cs` | **新建**（含不变量：sessionId 合法、title 截断、seq 递增、tool 名非空） |
| `Persistence.FreeSql/Persistence/EntityMappings/EntityMappings.System.cs` | 2 列 + 3 表映射（显式 Column Position/长度/索引；计算属性入忽略列表） |
| `Persistence.FreeSql/Persistence/Repositories/AiChatSessionStore.cs` | **新建**（实现 `IAiChatSessionStore`，写走事务内 `IFreeSql`，CAS 不适用于 append 场景需说明） |
| `Persistence.FreeSql/Persistence/Repositories/AiToolGrantRepository.cs` | **新建** |
| `Persistence.FreeSql/ReadModels/System/AiSessionQueryHandlers.cs` | **新建**（`ISelect` 直出 DTO；按 `user_id` 过滤） |
| `Persistence.FreeSql/Persistence/Repositories/AiUserPreferenceStore.cs` | 增同意时间读写（沿用既有实现的实体更新路径） |
| `Ai/MafAiChatClient.cs` | ① 角色白名单 ② 入参上限 ③ 附件装配 ④ 会话入库读写（ADR-02） ⑤ 失败轮不写（ADR-07） ⑥ 状态帧 ⑦ 预算裁剪 ⑧ 同意校验 |
| `Ai/AiAttachmentContentLoader.cs` | **新建**（`IStoredFileReader` + 抽取器 + 归属校验） |
| `Ai/AiToolCatalog.cs` | **新建**（`IEnumerable<AIFunction>` + `IMcpClientToolSource` 归一为工具元数据；**不查库**） |
| `Persistence.FreeSql/Persistence/Repositories/AiToolGrantRepository.cs` | **新建**（实现 `IAiToolGrantProvider`，读 `sys_ai_tool_grant`；评审 R-2） |
| `Ai/AiRuntimeSupport.cs` | `AiModelOption` 增 `SupportsVision`；`/ai/config` 增 3 字段；`tools` 改用 catalog+grant；`AiModelProbe` 草稿描述符补参；`AiSessionStore` 改为仓储删除 |
| `Ai/AiModelRegistry.cs` | `ToDescriptor` 增 `SupportsVision` |
| `Ai/AiServiceCollectionExtensions.cs` | 注册 loader / catalog / grant provider |
| `Documents/Extraction/DocumentTextExtractor.cs` | **新建**（txt/md/csv/json/log、docx、xlsx、**pdf(PdfPig)**；扫描件判定；上限） |
| `Documents/DocumentsServiceCollectionExtensions.cs` | 注册 `IDocumentTextExtractor` |
| `Platform/Scheduling/AiChatSessionCleanJob.cs` | **新建**（参照 `OperLogCleanJob`；分层删除 turn→session） |
| `SharedKernel/Options/AiOptions.cs` | 嵌套 `AiAttachmentOptions`（Enabled/RequireConsent） |
| `SharedKernel/Options/SchedulingOptions.cs` | `AiChatSessionRetentionDays`（默认 90） |
| `Infrastructure/Configuration/ConfigConsistencyValidator.cs` | 可选 Warning：`Attachment:RequireConsent=true` 但 `Attachment:Enabled=false`（无意义组合） |
| `Api/Controllers/Ai/AiChatController.cs` | 心跳；`/ai/consent` 两端点（或拆 `AiConsentController`） |
| `Api/Controllers/Ai/AiSessionController.cs` | **新建**（列表/轮次/删除/回滚） |
| `Api/Controllers/Ai/AiToolController.cs` | **新建**（`GET /ai/tool/list`、`PUT /ai/tool/grant`） |
| `Infrastructure/Install/InstallSeedData.cs` | 新菜单「AI 工具授权」（隐藏，`ai:tool:list`）+ 按钮 `ai:tool:edit`（ID 见 §9 建议段） |

### 6.2 前端

```
views/ai/assistant/
├── index.vue                       # 布局壳（< 200 行）
├── components/
│   ├── chat-header.vue             # 模型下拉 / 能力 Tag / 降级提示 / 新会话
│   ├── session-sidebar.vue         # 历史会话列表（分页、删除、切换）
│   ├── chat-message-list.vue       # 列表 + 自动跟随 + 「回到最新」
│   ├── chat-message-item.vue       # 气泡 + 操作条（复制/重试/编辑重发）+ 附件区
│   ├── chat-markdown.vue           # XMarkdown + prism 高亮 + 复制 + 响应式主题
│   ├── chat-composer.vue           # 输入 + 附件按钮 + 快捷键 + 发送/停止
│   ├── attachment-chip.vue         # 缩略图 / 文件卡 / 进度 / 删除
│   ├── consent-dialog.vue          # 首次上传前的条款确认（勾选后才可选文件）
│   └── tool-status-timeline.vue    # 工具与思考过程
├── hooks/
│   ├── use-ai-chat.ts              # 对话状态机（可单测）
│   ├── use-ai-sessions.ts          # 历史列表/加载/删除（可单测）
│   ├── use-attachments.ts          # 上传/校验/同意门控（可单测）
│   ├── use-chat-scroll.ts
│   └── use-chat-shortcuts.ts       # Enter/Shift+Enter（IME 安全）
└── model/
    ├── chat-request.ts             # 构造请求（含 attachments）
    ├── chat-message.ts             # delta 合并 + 状态帧归并（可单测）
    └── chat-storage.ts             # sessionStorage：当前会话 id + 草稿

views/system/ai-tool/
├── index.vue                       # 工具清单 + 角色多选 + 保存
└── role-select.vue                 # 角色选择器（复用 system/role 数据源）
```

| 文件 | 改动 |
| --- | --- |
| `api/ai/chat/model.d.ts` | 消息/流式/模型/运行时信息扩字段；新增会话与工具授权类型 |
| `api/ai/chat/index.ts` | 删死代码 `aiChat()`；增 `grantConsent`/`listAiSessions`/`getAiSessionTurns`/`rollbackAiSessionTurn`/`deleteAiSession`（已有）/`listAiTools`/`saveAiToolGrant` |
| `api/system/ai-model/model.d.ts` | 增 `supportsVision` |
| `views/system/ai-model/ai-model-drawer.vue` + `index.vue` | 「支持图片输入」开关 + 列表列 |
| 路由/菜单 | 由种子驱动（`system/ai-tool`），无需改 `router/access.ts` |

---

## 7. 任务清单（按里程碑，含验收）

> 命名：`A-*` 止血 / `B-*` 会话入库与历史 / `C-*` 多模态与同意 / `D-*` 交互 / `E-*` 工具治理与运营。
> 每条任务**必须**有对应用例（用例名建议直接用任务编号）。

### 7.1 分支 A：缺陷止血（M1，2~3 人日）

> **A-3 已删除**（v1.2 评审 R-3）：Redis 快照止血与 B-3 会话入库是同一问题的两套实现，项目未发布，直接由 B-3 覆盖。

- [ ] **A-1** 角色白名单：`Role ∉ {user, assistant}` → `DomainException("不支持的消息角色")`。用例：`A1_客户端下发system角色应被拒绝`。
- [ ] **A-2** 入参上限：单条 ≤ 8000 字符、条数 ≤ `MaxMessages`、附件数/大小符合 ADR-08。用例：`A2_超长内容应被拒绝`、`A2_消息条数超上限应被拒绝`。
- [ ] **A-4** SSE 心跳 15s `: ping`。用例：`A4_长首帧期间应有心跳帧`。
- [ ] **A-5** 失败轮不落库（ADR-07）。用例：`A5_首字节前失败不应写入会话`、`A5_用户中止且无产出不应写入`。
- [ ] **A-6** 前端四项：IME `isComposing`、`onBeforeUnmount(stop)`、`clear()` 重置降级标记、Markdown 主题改 `usePreferences().isDark`。
- [ ] **A-7** 错误分流：按 `SseStreamError.code` + 文案关键字分流（401 交回全局 / 403 无权限 / 限流稍后重试 / 需同意条款弹框）。用例：`A7_限流错误应提示稍后重试`。
- [ ] **A-8** `/ai/config` 保留 `[OperLog]` 但置 `IsSaveResponseData=false`（V1）。

### 7.2 分支 B：会话入库与历史加载（M2，5~6 人日）

- [ ] **B-1** 实体 + 映射：`SysAiChatSession`/`SysAiChatTurn` + `sys_ai_user_pref.attachment_consent_time` + `supports_vision`（预留，M3 用）。
- [ ] **B-2** 仓储与端口：`IAiChatSessionStore`（Get/AppendTurn/Rollback/List/GetTurns/Delete）+ FreeSql 实现（`AppendTurn` 内异步事务）+ ReadModels 查询实现。
- [ ] **B-3** 上下文装配：`MafAiChatClient` 改为"读最近 N 轮 → 无状态 `AgentSession` → 产出后一次性追加轮次"；`MaxTurns = MaxMessages/2`、`MaxPromptChars` 预算裁剪；超 `SessionTtlMinutes` 空闲 → 不带历史并下发 `phase=context_reset`。
  - **入参单条约束**：非空 `sessionId` 且客户端消息 ≠ 1 条 user → 拒绝（ADR-01 增补）。
  - **附件空正文**：过滤空内容时保留"有附件"的消息（产品评审 3.3）。
  - **标题**：首轮 user 文本前 30 字，空正文回退附件名（ADR-11）。
- [ ] **B-4** 端点：`GET /ai/session/list`、`GET /ai/session/{id}/turns`、`DELETE /ai/session/{id}`（语义升级）、`POST /ai/session/{id}/rollback`；全部 `ai:chat:use` + 强制归属校验。
- [ ] **B-5** 清理 Job `aiChatSessionClean` + `Scheduling:AiChatSessionRetentionDays` + `Scheduling:Jobs` 配置样例；**同步 `SchedulingSmokeTests` 两处计数 12→13**（坑点 C1）。
- [ ] **B-6** 前端 `use-ai-sessions` + `session-sidebar.vue` + 加载历史后继续对话（复用同一 `sessionId`）+ 删除会话二次确认。
- [ ] **B-7** 用例：`B2_追加轮次中途失败应整体回滚`、`B3_超预算应按最近K轮裁剪`、`B3_空闲超时不应携带历史`、`B3_仅附件消息不应被过滤`、`B3_降级轮次应记录实际模型`、`B4_他人会话不可见`（IDOR）、`B4_回滚应删除最后一轮`、`B4_无轮次回滚应幂等`、`B4_轮次分页应返回hasMore`、`B5_清理任务应分批且幂等`（sqlite）、`B6_加载历史后新消息应追加同会话`。
- [ ] **B-8** 前端请求收敛：`chat-request.ts` 删除"有 sessionId 只发最后一条"分支，**永远只发本轮 1 条 user 消息**；`model.d.ts` 的 `AiChatRole` 删除 `system`；`use-ai-chat.regenerate` 改为"先 rollback 再重发"。

### 7.3 分支 C：多模态 + 显式同意 + PDF（M3，5~6 人日，依赖 B）

- [ ] **C-1** 视觉能力位全链：`supports_vision`（实体/映射/DTO/命令/Registry/`AiModelOption`/`/ai/config`）+ 管理端抽屉开关 + 列表列。
- [ ] **C-2** 抽取器：txt/md/csv/json/log + docx(NPOI XWPF) + xlsx(NPOI) + **pdf(PdfPig)**；扫描件判定；`MaxExtractedChars=32000`；`MaxPdfPages=200`。
      用例：`C2_txt/docx/xlsx/pdf应能抽取文本`、`C2_扫描件PDF应提示上传截图`、`C2_超长应截断`、`C2_非法扩展名应拒绝`、`C2_损坏文件应转可读文案`。
- [ ] **C-3** 附件加载器：`AiAttachmentContentLoader`（`IStoredFileReader` + 抽取器 + **归属校验**）。
      用例：`C3_他人附件应被拒绝`、`C3_图片应返回字节`、`C3_文档应返回文本`。
- [ ] **C-4** 同意闭环后端：`Ai:Attachment:Enabled/RequireConsent` 配置 + `POST/DELETE /ai/consent` + `PrepareAsync` 强制校验 + `/ai/config` 三字段。
      用例：`C4_未同意时含附件请求应被拒绝`、`C4_同意后应放行`、`C4_总开关关闭时应拒绝`（可绕过前端直调 API 验证）。
- [ ] **C-5** 装配与拒绝：图片 → `DataContent(bytes, mime)`；文档 → `TextContent`（带 `【附件 名称】` 标题）；`SupportsVision=false` + 图片 → 显式拒绝。
      用例：`C5_无视觉能力模型收到图片应拒绝`、`C5_文本附件应注入为TextContent`、`C5_附件不应写入轮次表字节`（断言 `attachments_json` 只含 ossId）。
- [ ] **C-6** 前端上传与同意：`use-attachments` + `consent-dialog.vue` + `attachment-chip.vue` + 10MB/5 个/4 张校验 + 无 `system:oss:upload` 权限时禁用并在 tooltip 说明。
      用例：`C6_超过10MB应被拦截`、`C6_超过4张图应被拦截`、`C6_未同意应先弹条款`、`C6_无上传权限应禁用入口`。
- [ ] **C-7** 图片灯箱 + 用户气泡附件区 + 会话历史中附件回显（缩略图从 `ossId` 取，懒加载）。

### 7.4 分支 D：交互重建（M4，4~5 人日，依赖 B-4 的回滚）

- [ ] **D-1** 组件拆分（§6.2），`index.vue` 降为布局壳（拆分前先补 `use-ai-chat` 用例作为回归网）。
- [ ] **D-2** Markdown 增强：prism 高亮 + 复制按钮 + 响应式主题 + 80ms 节流（末帧必刷）。用例：`D2_代码块应渲染高亮与复制按钮`。
- [ ] **D-3** 消息操作：复制、重新生成（调 `POST /ai/session/{id}/rollback` 后重发本轮）、编辑重发（rollback 后按编辑内容重发；编辑内容作为新的单条 user 消息提交）。
- [ ] **D-4** 工具/思考时间线（消费 `phase`），结束自动收起。
- [ ] **D-5** 滚动策略 + 「回到最新」悬浮按钮 + 切会话自动到底。
- [ ] **D-6** a11y（`role="log"` + `aria-live="polite"`、发送后焦点回输入框）+ 窄屏布局。
- [ ] **D-7** 用例：`use-ai-chat.test.ts`（≥8 例：流式累积/中止保留/首字失败回滚/切模型清空/降级标记/401 交回/状态帧归并/空闲超时提示）+ 组件冒烟 5 例（空态/引导态/错误态/附件态/历史态）。

### 7.5 分支 E：工具治理与运营（M5，5~6 人日）

- [ ] **E-1** 授权表与端口：`sys_ai_tool_grant` + `IAiToolCatalog`/`IAiToolGrantProvider`（内置无害工具 `RequiresGrant=false`；超管旁路；默认不授权）。
- [ ] **E-2** 统一计算点：`MafAiChatClient` 与 `AiRuntimeInfoProvider` 共用过滤结果；`/ai/config.tools` 只展示当前用户可见工具。
      用例：`E2_无授权角色不应挂载业务工具`、`E2_config工具清单应与实际挂载一致`、`E2_超管应看到全部工具`、`E2_内置无害工具不受白名单限制`。
- [ ] **E-3** 管理端点 + 页面：`GET /ai/tool/list`、`PUT /ai/tool/grant` + `views/system/ai-tool`（隐藏菜单）+ 按钮 `ai:tool:edit`；权限基线重生成。
- [ ] **E-4** 业务只读工具（价值补强）：新增 3~5 个（部门树、在线用户数、最近失败任务、字典项、缓存概览），全部经 `IAiToolService`/`ISystemDirectory` 只读端口；**写工具永不挂**（注释固化 + 代码审查项）。
- [x] **E-5** 摘要压缩（LLM）：超预算历史生成 `summary`（`AiContextSummarizer`，内部调用不计用户配额、不写用量），失败回退规则拼接（不落缓存）；摘要以 user 前缀消息并入上下文，库内摘要按 `summary_seq` 判定复用（`sys_ai_chat_session.summary/summary_seq`）。
- [x] **E-6** 敏感词增量掩码：`IAiContentMasker`（Ai 层直通默认，Web 宿主用规则快照实现）+ 滑窗流式掩码（保跨帧词边界、最长词优先、已定稿区域不重掩码）；用户输入与助手回复（流式与非流式）在送模型/落库/下发前统一掩码；`SseEndpointAttribute` 语义收敛为"流式端点自行脱敏"，不再作为内容免脱敏依据。
- [x] **E-7** 配额原子化：`IAiQuotaReserver`（Redis `INCR` 预扣 + Lua `DECR` 钳负归还），失败/零产出调用归还预留；Redis 不可用降级为 sys_ai_usage 当日计数。
- [ ] **E-8** 气泡脚注：model / token / 耗时（消费 `/ai/usage/overview` 或流式末帧统计）。
- [x] **E-9** 文档同步（§13、§14）。

---

## 8. 测试矩阵

### 8.1 后端新增

| 层 | 用例（编号 = 任务） | 说明 |
| --- | --- | --- |
| Unit `AiTests` | A1/A2/A5×2、C5×3、E2×2 | 桩 `IChatClient`，全程离线；构造签名变更需同步测试工厂方法 |
| Unit `AiChatSessionStoreTests`（新，sqlite） | B1/B2/B3/B4：追加、事务回滚、读最近 N 轮、预算裁剪、回滚（含无轮次幂等）、分页 `hasMore`、标题截断/附件回退、按用户隔离 | 参照 `AiUsageStoreTests` 的 sqlite 现状（`ConfigureCoreEntityMappings` + `SyncStructure`） |
| Unit `DocumentTextExtractorTests`（新） | C2：txt/docx/xlsx/pdf 抽取、扫描件判定、超长截断、非法扩展名、损坏文件 | docx/xlsx/pdf 用 NPOI/PdfPig **代码生成最小样例**，不引入二进制测试资产 |
| Unit `AiAttachmentContentLoaderTests`（新） | C3：归属拒绝、图片字节、文档文本、记录不存在 | 桩 `IStoredFileReader` |
| Unit `AiToolGrantProviderTests`（新） | E2：白名单命中、默认拒绝、超管旁路、内置豁免 | 桩仓储 |
| Unit `AiRuntimeInfoProviderTests`（新，补历史缺口） | 偏好悬空回落、MCP 工具去重、Registry 异常降级、附件三字段、`tools` 与授权一致 | v1.0 审查发现的"行为无断言" |
| Unit `AiChatSessionCleanJobTests`（新，sqlite） | B5：保留期清理、≤0 跳过、分批不误伤、重复执行幂等 | 参照 `OperLogCleanJobTests` |
| Contract `SchedulerAiEndpointTests`（扩展） | 新端点匿名 → 200+401、OpenAPI 存在性（consent/session/tool 共 8 条） | 表驱动加行 |
| Contract `SeedPermissionCoverageTests`（扩展） | `ai:tool:list`/`ai:tool:edit` 有按钮且被控制器使用；菜单挂在系统目录且隐藏 | 门禁 N5 |
| Integration（离线） | SSE 帧序（message…→done）、错误帧含 `code`、心跳注释帧、`context_reset` 状态帧 | 桩 `IAiChatStreamClient`，补 HTTP 层缺口 |
| Contract `AiErrorCodeTests`（新） | `error` 帧 `code` 取值与前端分流表一致（限流/配额/无权限/需同意/上游） | 表驱动，防止文案改动破坏前端分流 |

### 8.2 前端新增

| 文件 | 用例 |
| --- | --- |
| `hooks/__tests__/use-ai-chat.test.ts` | 流式累积、停止保留、首字失败回滚、切模型清空（含服务端删除）、降级标记与 clear 重置、401 交回、状态帧归并、空闲超时提示（≥8） |
| `hooks/__tests__/use-ai-sessions.test.ts` | 列表分页、加载轮次、删除二次确认、越权 404 提示 |
| `hooks/__tests__/use-attachments.test.ts` | 类型白名单、10MB、4 张图、同意门控（未同意先弹框）、上传失败重试、无权限禁用 |
| `model/__tests__/chat-message.test.ts` | delta 合并、状态帧不污染正文、`context_reset` 提示条、附件占位 |
| `components/__tests__/chat-markdown.test.ts` | 代码块高亮 + 复制按钮、主题随 `isDark` 变化 |
| `views/ai/assistant/__tests__/index.spec.ts` | 空态/引导态/错误态/附件态/历史态（`@vue/test-utils` + `happy-dom` 已装） |

> `docs/ai-config-remediation-plan.md` §11.1 承诺的"切模型 → 请求体含 modelKey；切换后本地消息与 sessionId 清空"由 `use-ai-chat.test.ts` 兑现。

---

## 9. 门禁与命令（含三个必踩坑点）

```powershell
# 后端（backend/ 下）
dotnet build MudAdmin.slnx
./tools/gate.ps1
./tools/contract-gate.ps1 -UpdateBaseline      # OpenAPI + 权限基线重生成，审查 diff：只应新增
dotnet test tests/MudAdmin.ArchTests

# 前端（frontend/admin/ 下）
pnpm lint ; pnpm typecheck ; pnpm test:unit
```

### 坑点 C1：执行器计数断言

新增 `aiChatSessionClean` 后，`tests/MudAdmin.Modules.Demo.Tests/SchedulingSmokeTests.cs` 的"核心 2 + Demo 10 = **12** 个执行器"断言必红 → **两处**（`registry.All.Count` 与 `jobs.Count`）同步改 **13**，并检查 `Scheduling:Jobs` 配置样例是否需补一条（否则 Job 不会自动挂 Cron）。

### 坑点 C2：权限码孤儿门禁（N5）

`SeedPermissionCoverageTests.种子按钮权限码必须被控制器使用` 要求**每个 F 类按钮权限码都有控制器动作使用**。因此：

- **工具可见性不要做成权限码**（会制造大量孤儿权限点）；
- 只新增 2 个权限码：`ai:tool:list`（`AiToolController` 类级或 `GET /ai/tool/list` 使用，作 C 类菜单 perms）、`ai:tool:edit`（`PUT /ai/tool/grant` 的 `[RequirePermission]`，作 F 类按钮）；
- 新增后必须 `contract-gate -UpdateBaseline` 重生成 `permissions.baseline.json`，并跑 `SeedPermissionCoverageTests` 复核。

### 坑点 C3：配置键三处同步

| 新键 | 落盘文件 | 必改处 |
| --- | --- | --- |
| `Ai:Attachment:Enabled` | `hosts/MudAdmin.Api/appsettings.json`（`Ai` 节） | `config.manifest.json` 的 `Ai` 条目 `keys` + `AiOptions.AiAttachmentOptions` |
| `Ai:Attachment:RequireConsent` | 同上 | 同上 |
| `Scheduling:AiChatSessionRetentionDays` | `backend/appsettings.Shared.json`（`Scheduling` 节，与 `OperLogRetentionDays` 同处） | `config.manifest.json` 的 `Scheduling` 条目 + `SchedulingOptions` |

漏登 `manifest` 会被 `ConfigManifestArchitectureTests` 双向校验拦下（叶子键必须登记 / 登记键必须存在）。

### 其他门禁关注点

- **时间**：会话时间戳一律 `TimeProvider.GetUtcNow()`，禁 `DateTime.Now`（ArchTests 扫描）。
- **日志**：一律 `[LoggerMessage]` 源生成（CA1848 门禁）。
- **事务**：`RollbackAiSessionTurnCommand`/`DeleteAiSessionCommand`/`SaveAiToolGrantCommand` 涉及多表（session+turns、授权覆盖）→ 实现 `ITransactionalCommand`；纯缓存/幂等单表写可不加。
- **分层**：`MudAdmin.Ai` 只依赖 Contracts/Application 端口；`Documents`/`Platform` 不互相引用（`InfrastructureBoundaryTests`）。
- **操作日志**：所有业务 GET（会话列表/轮次/工具清单）必须动作级 `[OperLog]`；SSE 端点豁免。
- **OpenAPI**：`/ai` 归 `resource` 分组，无需新增分组登记。

### 菜单/按钮种子 ID 建议（核心段 `< 1761400000000020000`）

| 项 | 建议 ID | 说明 |
| --- | --- | --- |
| 菜单「AI 工具授权」 | `1761400000000000137L` | `C` 类，`Hidden: true`，`component = system/ai-tool/index`，`perms = ai:tool:list`，挂 `SystemDirId` |
| 按钮「工具授权修改」 | `1761400000000001640L` | `ai:tool:edit`（`1630~1633` 已被 AI 模型占用；实施前用 `InstallSeedValidatorTests` 复核未占用） |

---

## 10. 风险登记册

| # | 风险 | 影响 | 缓解 |
| --- | --- | --- | --- |
| R1 | 会话入库后表无限增长 | 库膨胀、列表变慢 | `aiChatSessionClean` + 保留期 90 天 + 索引 `(user_id, last_message_at)`；清理分批 |
| R2 | 会话入库写入放大（每轮 2 行 + 1 更新） | 写压力、事务时长 | 单事务内 3 次轻量写；turn 不建多余索引；禁用不必要的翻译/审计回填（仅审计列） |
| R3 | 显式同意被前端绕过 | 合规风险 | 后端 `PrepareAsync` 强制校验（用例 `C4_未同意时含附件请求应被拒绝` 直调 API 验证） |
| R4 | 上传内容含敏感信息外流 | 合规/泄露 | 条款文案明示"将发送至第三方模型服务"；`Attachment:Enabled` 可一键关闭；E-6 敏感词掩码 |
| R5 | PdfPig 解析 CPU/内存放大（畸形 PDF） | 接口超时 | 字节 10MB + 页数 200 + 字符 32000 + `CancellationToken` 检查点；异常统一转 `ServiceException` |
| R6 | 附件 `ossId` 越权 | 私有文件泄露 | `sys_oss.create_by == 当前用户` 校验 + 用例守门 |
| R7 | 附件字节误入库 | 库/内存爆 | 只落 `attachments_json` 元数据；用例 `C5_附件不应写入轮次表字节` 断言 |
| R8 | 工具白名单默认放行导致越权 | 数据泄露 | 安全默认"业务工具不授权即不可见"；超管旁路；`/ai/config` 与实际挂载同源 |
| R9 | 心跳与业务写帧并发 | 帧错乱 | 复用 `SseClient` 内部 `SemaphoreSlim`；`finally` 等待后台任务收敛 |
| R10 | Markdown 渲染模型输出 XSS | 存储/反射型 XSS | 禁 raw HTML + 链接协议白名单（`http/https/mailto`）+ 渲染用例；`[SkipXss]` 保持不变（聊天内容需保留代码原文） |
| R11 | 组件拆分引入行为回归 | 体验倒退 | `A-6 → D-1` 顺序不可颠倒（先有用例网） |
| R12 | 会话入库与旧 Redis 快照并存期不一致 | 用户看到"历史消失" | 硬切 + 前端提示"历史记录已统一到服务端"；旧键随 TTL 自然过期 |

---

## 11. 里程碑与工作量

| 里程碑 | 内容 | 人日（含测试与文档） | 依赖 |
| --- | --- | --- | --- |
| **M1（P0）** | 分支 A：角色/上限/心跳/前端四项/错误分流/hook 用例（**不含 A-3**） | 2~3 | — |
| **M2（P1-1）** | 分支 B：会话入库 + 历史加载 + 上下文预算 + 回滚 + 清理 Job + 侧栏 + 请求收敛 | 5~6 | M1 |
| **M3（P1-2）** | 分支 C：视觉能力位 + 抽取器（含 PdfPig）+ 附件装配 + 显式同意 + 上传 UI | 5~6 | M2 |
| **M4（P1-3）** | 分支 D：组件拆分 + Markdown 增强 + 消息操作 + 时间线 + a11y | 4~5 | M2（回滚） |
| **M5（P2）** | 分支 E：工具白名单 + 管理页 + 业务只读工具 + 用量脚注（E-5/E-6/E-7 本次不实施） | 3~4 | M2 / M3 |

**合计 ≈ 19~24 人日**（v1.2 删除 A-3、E-5/E-6/E-7 后较 v1.1 减少约 3~4 人日）。

顺序硬约束：`A-6 → D-1`（先用例后拆分）、`B-3 → C-5`（附件不进历史表字节）、`B-4 → D-3`（编辑重发依赖回滚）、`E-1 → E-3`（页面依赖授权端口）。

**本次执行范围**：M1 → M5 已全部实施（项目未发布，按"一步到位"执行，无过渡方案）；各阶段收尾均跑全量门禁。

---

## 12. 决策记录

### 12.1 已定稿（v1.1）

见 §0.0 五项。补充实施约定：

| 决策 | 实施约定 |
| --- | --- |
| 显式同意 | 同意记录放 `sys_ai_user_pref.attachment_consent_time`（不新建表）；撤回同意 P2 实现 |
| PdfPig | 首版即支持文本型 PDF；扫描件走"上传截图"路径（不引入 OCR） |
| 会话入库 | 入库为唯一真相，Redis 不再存会话；`SessionTtlMinutes` 降级为"上下文活跃窗口" |
| 工具白名单 | 独立授权表 + 安全默认（业务工具不授权即不可见）；不复用权限码 |
| 富媒体拒绝 | 显式报错，不静默剥离；前端同源禁用入口 |
| 多智能体 | 保持部署级，不下放 |
| 历史真相（v1.2） | 库内历史唯一；客户端每轮只提交 1 条 user 消息，多条/非 user 一律拒绝 |
| 附件归属（v1.2） | `StoredFileContent.OwnerId` 由 Platform 填充，Ai 适配器内比对，不跨适配器查库 |
| 失败轮（v1.2） | 产出后一次性事务写入；失败/零产出零写入，不再"先写后删" |
| 错误分流（v1.2） | `error` 帧带业务 `code`；前端只按 `code` 分流，不解析文案 |
| 范围收敛（v1.2） | A-3 删除；E-5/E-6/E-7 降为 P3，本次不实施 |

### 12.2 仍需产品确认（不阻塞 M1/M2）

| # | 议题 | 建议 |
| --- | --- | --- |
| O-1 | 会话历史是否允许用户手动删除单条轮次 | 仅整会话删除（轮次删除易破坏上下文连贯性） |
| O-2 | 历史保留期默认 90 天是否满足合规 | 待安全/法务确认；键已可配（`Scheduling:AiChatSessionRetentionDays`） |
| O-3 | 是否需要"导出会话"（JSON/Markdown） | P3；实现成本低，但涉及数据外带合规 |
| O-4 | 业务工具清单最终范围 | M5 前由业务方给出 3~5 个高价值只读工具优先级 |

---

## 13. 与既有文档的关系（需同步）

| 文档 | 同步内容 |
| --- | --- |
| `docs/ai-maf-integration.md` | §5.3 能力表补：会话入库、附件与多模态、PDF 抽取、工具白名单、心跳与状态帧、上下文预算；§6 测试表补新用例文件；删除"会话持久化到数据库 ⏳ 未接"行 |
| `docs/ai-config-remediation-plan.md` | §8.3「会话与模型绑定」改为指向本文 ADR-02/ADR-11（快照结构已废弃）；§11.1 前端 test:unit 承诺项改为指向新用例文件 |
| `docs/ai-model-config-ux-remediation-plan.md` | §4.1/§4.2 补 `supports_vision` 字段与抽屉/列表 UI |
| `backend/AGENTS.md` | ① 文档索引已登记本文；② "NPOI 只在 `Excel/` 子目录"修正为「NPOI 用于 `Excel/`、`Print/`、`Extraction/`；PDF 抽取用 PdfPig」；③ AI 段落补"AI 会话落库（`sys_ai_chat_session`/`sys_ai_chat_turn`）与清理 Job" |
| `AGENTS.md`（根） | 后端命令段落若新增 AI 相关测试过滤项则补充（当前无需变更） |
| 本文 | 实施完成后补 §14 落地记录（与 `ai-config-remediation-plan.md` §12 同款格式） |

---

## 14. 落地记录（实施后填写）

| 里程碑 | 状态 | 偏差与原因 | 门禁结果 |
| --- | --- | --- | --- |
| M1 | 已完成 | ① A-3 已删除，直接由 B-3 会话入库覆盖；② 错误帧落地为 `{ code, message }`，`code` 取值与 §0.5.3 R-4 一致；③ 前端只按 `code` 分流。 | 后端 ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests 全绿；前端 `typecheck` 0 error |
| M2 | 已完成 | ① 会话唯一真相落 `sys_ai_chat_session` + `sys_ai_chat_turn`，Redis 会话端口与 `AiSessionKeys.Key` 一并删除；② 每轮仅接受 1 条 user（ADR-01）；③ 产出后一次性写 user+assistant（ADR-07）；④ 清理 Job 已接入，执行器总数断言同步更新。 | 同上 |
| M3 | 已完成 | ① 运行时字段命名采用 `attachmentEnabled/attachmentMaxFiles/attachmentRequireConsent/attachmentConsented`（与 DTO C# 属性一致，非文档初稿的 `attachmentConsentRequired`）；② 历史气泡的图片附件仅展示文件名 Tag，**本次会话内**上传的图片用本地 `url` 显示缩略图（不新增 OSS 查询权限/端点）；③ 文档抽取落 `MudAdmin.Documents`，PDF 用 PdfPig 0.1.16，xlsx 需显式引用 SkiaSharp（NPOI 标了 `exclude=Runtime`）。 | 同上（新增附件/抽取用例 24 条） |
| M4 | 已完成 | ① 页面拆分为 `chat-header/chat-message-list/chat-message-item/chat-composer/chat-markdown/attachment-chip/consent-dialog/tool-status-timeline` 八个展示组件，状态仍集中在 `index.vue`；② D-4 的阶段提示用 `ToolStatusTimeline`（可折叠 Timeline）呈现，错误统一用 `Alert`；③ Markdown 用 Prism 高亮 + 复制按钮（`x-markdown` 无内置高亮，遵循 V2 修正）。 | 同上；前端 AI 单测 31 通过 |
| M5 | 已完成 | ① 授权表 `sys_ai_tool_grant`（工具 × 角色，唯一键 + 角色索引），默认不授权、超管旁路；② 工具目录 `AiToolCatalog` 是**唯一**合并/过滤点，`MafAiChatClient` 与 `AiRuntimeInfoProvider` 共用，避免两处口径漂移；③ 业务只读工具落地 3 个：`get_department_tree`、`search_system_users`、`get_dict_items`，只依赖 `ISystemDirectory` / `IDictService` 只读端口，**写工具永不挂载**；业务工具不进入 API 的 `IEnumerable<AIFunction>`，因此不会被 MCP 服务端无条件暴露；④ 命令/查询处理器随目录放在 `MudAdmin.Ai`（工具是否存在只有运行时目录知道），Application 只保留契约；授权读取 `IAiToolGrantProvider` 实现放 Persistence；⑤ 管理端隐藏菜单 `system/ai-tool`，权限码 `ai:tool:list` / `ai:tool:edit`（种子 ID 137 + 1640/1641，避开模块段）；⑥ 授权页角色选项随清单接口返回，前端不需要额外的角色查询权限；⑦ E-5/E-6/E-7 由后续 P3 实施轮补齐。 | 同上；新增 `AiToolCatalogTests` 8 条，OpenAPI/权限基线已重生成 |
| P3（E-5/E-6/E-7） | 已完成 | ① **E-5**：`AiContextSummarizer`（内部调用 15s 超时、不走配额/用量），会话上下文读取返回 `Dropped/DroppedThroughSeq/CachedSummary`，摘要按 `summary_seq` 缓存复用，LLM 失败回退规则拼接（不落缓存）；② **E-6**：`IAiContentMasker` 端口（Ai 层 `NoOpAiContentMasker` 直通默认，宿主 `SensitiveTermAiContentMasker` 覆盖注册），滑窗流式掩码以"最长词长-1"为尾窗、起点安全线定稿，保证跨帧词不漏掩码、已下发区域不重掩码；用户输入在 PrepareAsync 掩码后送模型/落库，流式增量过滑窗、收尾 Flush；③ **E-7**：`IAiQuotaReserver`（Redis INCR 预扣，超限即 Lua DECR 归还不留痕；归还钳负），`MafAiChatClient` 预扣-降级归还-失败归还闭环；**语义变更：失败/零产出调用不再消耗配额**（旧口径失败也计数）；Redis 故障降级为 sys_ai_usage 当日计数；④ E-8 气泡脚注仍未实施（P3 遗留）。 | ArchTests 75 / ContractTests 101 / UnitTests 1003 / Modules.Demo 23 / Modules.Workflow 615 / 离线 IntegrationTests 232 全绿（含新增 `AiQuotaReserverTests`、`SensitiveAiContentMaskerTests`、E-5 存储/客户端用例） |
