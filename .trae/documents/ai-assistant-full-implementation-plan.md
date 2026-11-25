# AI 助手 v1.2 方案全阶段实施计划（M1–M5）

## Context

`docs/ai-assistant-remediation-plan.md` 已完成四维评审并定稿 v1.2（§0.5 记录了 F1–F16 事实核验与 R-1–R-8 修正）。本次按用户确认的范围 **M1–M5 全量实施**，且项目未发布，可硬切重构，不保留过渡方案（删除 Redis 会话快照、无兼容分支）。

目标：把 AI 助手从"框架私有快照 + 演示级工具 + 单文件交互"升级为"服务端会话入库 + 多模态附件 + 角色工具白名单 + 完整交互"的可用形态，并以测试与门禁闭环。

---

## 关键设计裁定（实施时统一遵守）

1. **事务边界只走管道**：仓储不自开事务、不注入 `IUnitOfWork`（ArchTests 守门）。所有多表写（追加轮次、回滚、删除、工具授权保存）实现 `ITransactionalCommand`，由 `TransactionPipelineBehavior` 包裹；`MafAiChatClient` 通过 `IMediator` 发送 `AppendAiChatTurnCommand` 完成"产出后一次性写入"。
2. **服务端历史唯一真相**：`AiChatRequest.Messages` 必须且只能是 1 条 `user`（新会话同样），否则 `DomainException`；`system` 角色一律拒绝。`seq` 为会话内消息级自增，由仓储在事务内取 `max(seq)` 递增。
3. **失败零写入**：先内存累积输出，产出可见内容后才写 user+assistant 两行；首帧失败/配额/未同意/零产出不写。用户中止且已有增量则写部分内容。
4. **适配器边界**：`Ai` 只依赖 Contracts/Application 端口；附件归属由 `StoredFileContent.OwnerId`（Platform 的 `StoredFileReader` 顺带查 `create_by`）提供，`Ai` 不查库；`IAiToolGrantProvider` 实现放 `Persistence.FreeSql`。
5. **错误帧**：`{ code, message }`，`code ∈ rate_limited|quota_exceeded|model_unavailable|consent_required|upstream_error`；前端只按 `code` 分流，不解析文案。新增 `AiChatException(code, message)` 承载业务码，禁止关键字匹配。
6. **时间/日志**：一律 `TimeProvider.GetUtcNow()` 与 `[LoggerMessage]` 源生成。
7. **删除旧路径**：`IAiSessionStore`/`AiSessionStore`/`NullAiSessionStore`/`AiSessionKeys.Key`/`FindIdleAsync` 全部删除，只保留 `AiSessionKeys.IsValid`。

---

## M1 — 缺陷止血（P0）

### 后端
- `framework/MudAdmin.Ai/MafAiChatClient.cs`
  - `PrepareAsync` 入口校验：角色 ∈ {user, assistant}；单条 ≤ 8000 字符；条数 ≤ `AiOptions.MaxMessages`。
  - 配额拒绝改抛 `AiChatException(QuotaExceeded, ...)`；未启用模型抛 `ModelUnavailable`。
- `framework/MudAdmin.Api.Contracts/Ai/AiDtos.cs`
  - 新增 `AiChatErrorCodes` 常量与 `AiChatException : ServiceException`（带 `Code`）。
- `hosts/MudAdmin.Api/Controllers/Ai/AiChatController.cs`
  - SSE 路径 `PeriodicTimer(15s)` + `SendCommentAsync("ping")` 心跳任务，`finally` 取消并等待收敛。
  - 异常转 `{ code, message }`；`AiChatException` 直取 code，`DomainException`/其他归 `upstream_error`。
  - `/ai/config` 的 `[OperLog]` 增 `IsSaveResponseData = false`。

### 前端
- `views/ai/assistant/index.vue`：Enter 发送加 `event.isComposing` 保护；`onBeforeUnmount(stop)`；`clear()` 重置降级标记；Markdown 主题改 `usePreferences().isDark` 响应式。
- `hooks/use-ai-chat.ts`：错误事件按 `code` 分流（429/限流、配额、模型不可用、通用 + 重试）；`SseStreamError` 状态码兜底。
- `api/ai/chat/index.ts`：删除死代码 `aiChat()`。

### 测试
- `backend/tests/MudAdmin.UnitTests/AiTests.cs`：`A1_客户端下发system角色应被拒绝`、`A2_超长内容应被拒绝`、`A2_消息条数超上限应被拒绝`、`A4_...`（心跳若无法离线测则放 IntegrationTests）。
- `frontend/.../hooks/__tests__/use-ai-chat.test.ts`：首字失败、401 交回、错误码分流、停止保留。

---

## M2 — 会话入库与历史（P1-1）

### 数据与持久化
- `Domain/System/SysAiChatSession.cs`（`LogicalDeleteEntity`）与 `SysAiChatTurn.cs`（`AuditableEntity`），字段与索引按 ADR-11：
  - session：`user_id/session_id/model_key/title/summary/turn_count/input_tokens/output_tokens/last_message_at`，唯一 `(user_id, session_id)`、索引 `(user_id, last_message_at)`。
  - turn：`session_pk/seq/role/content/attachments_json/model_key/degraded_from/input_tokens/output_tokens/duration_ms`，索引 `(session_pk, seq)`；物理删除。
  - `SysAiChatSession.BuildTitle(content, attachments)`：前 30 字 → 首个附件名 → "新会话"。
- `Persistence.FreeSql/Persistence/EntityMappings/EntityMappings.System.cs`：显式列/长度/索引映射。
- `Application/Ai/Ports/IAiChatSessionStore.cs`：`FindContextAsync`（最近 N 轮 + 空闲窗口 + 模型变更判定）、`AppendTurnAsync`、`RollbackLastTurnAsync`、`DeleteAsync`、`ListAsync`（分页）、`GetTurnsAsync`（beforeSeq+limit+hasMore）。
- `Persistence.FreeSql/Persistence/Repositories/AiChatSessionStore.cs`：纯写操作（事务由命令管道提供）；`seq` 取 max+1；`AppendTurn` 内更新会话计数/用量/时间。
- `Persistence.FreeSql/PersistenceServiceCollectionExtensions.cs`：注册 `IAiChatSessionStore`；删除 `Infrastructure` 里的 `NullAiSessionStore`。

### 应用层
- `Application/Ai/AiSessionCommands.cs`：
  - `AppendAiChatTurnCommand : ITransactionalCommand`（供 `MafAiChatClient` 发送）；
  - `RollbackAiSessionTurnCommand : ITransactionalCommand`；
  - `DeleteAiSessionCommand : ITransactionalCommand`，统一 `AiSessionKeys.IsValid`。
- `Application/Ai/AiSessionQueries.cs` + `Persistence.FreeSql/ReadModels/System/AiSessionQueryHandlers.cs`：列表、轮次分页。
- `Api.Contracts/Ai/AiSessionDtos.cs`：`AiSessionSummaryItem`/`AiSessionTurnItem`/`AiSessionDetail`。

### AI 适配器
- `MafAiChatClient`：
  - 删除 Redis 快照（`ICacheStore` 依赖、`SessionJson`、`Load/SaveSessionAsync`、`MafConversation.SessionKey`）。
  - `PrepareAsync` 读服务端历史 → `Agent.CreateSessionAsync`（无状态）→ 组装 `ChatMessage` 列表；`MaxTurns = MaxMessages/2` + 字符预算裁剪；空闲超 `SessionTtlMinutes` 或模型变更 → 不带历史并标记 `ContextReset`。
  - 流式首帧前 yield `phase=context_reset` 状态帧；非流式同理不携带历史。
  - 输出累积后 `mediator.Send(new AppendAiChatTurnCommand(...))`；异常/零产出不发送；写失败仅告警，不影响 `done` 帧。
- 删除 `AiRuntimeSupport.AiSessionStore` 与 `AiSessionKeys.Key`。

### 端点
- `AiChatController`：移除 `DELETE /ai/session/{id}`。
- 新建 `Api/Controllers/Ai/AiSessionController.cs`：`GET /ai/session/list`、`GET /ai/session/{id}/turns`、`DELETE /ai/session/{id}`、`POST /ai/session/{id}/rollback`；全部 `ai:chat:use`，GET 带 `[OperLog(IsSaveResponseData = false)]`，回滚 `[RepeatSubmit]`；越权按 404 语义。

### 清理任务
- `Platform/Scheduling/AiChatSessionCleanJob.cs`：`[JobExecutor("aiChatSessionClean", Group="mudadmin", ...)]`，保留期 ≤0 跳过；按 `last_message_at` 分批（2000）先删 turn 再删 session，支持 `IgnoreQueryFilters`。
- `SchedulingOptions.AiChatSessionRetentionDays`（默认 90）+ `appsettings.Shared.json` + `config.manifest.json`。
- `SchedulingSmokeTests` 两处 12 → 13；`Scheduling:Jobs` 配置样例补 `aiChatSessionClean`。
- `AiChatSessionCleanJobTests`（sqlite）。

### 前端
- `hooks/use-ai-sessions.ts`、`components/session-sidebar.vue`：列表分页、切换加载轮次、删除二次确认、首轮发送后刷新。
- `model/chat-request.ts`：签名为 `buildChatRequest(text, sessionId, modelKey)`，永远只发 1 条 user（含附件）。
- `model.d.ts`：删除 `system`；补会话/轮次类型与 `phase`。
- `use-ai-chat.ts`：`regenerate` 先 `POST rollback` 再重发；`switchModel` 清空并删除旧会话；`clear` 重置状态。
- 历史加载后复用同一 `sessionId` 续聊；`SessionTtlMinutes` 文案改为"上下文活跃窗口"。

### 测试
- `AiChatSessionStoreTests`（sqlite）：追加/回滚/幂等/分页 hasMore/标题/用户隔离/模型切换/空闲重置。
- 改写 `AiTests` 会话语义（单条 user、无 Redis 快照）。
- 前端 `use-ai-sessions.test.ts`、`use-ai-chat.test.ts`（刷新恢复、切模型清空、回滚重发）。

---

## M3 — 多模态 + 显式同意 + PDF（P1-2）

### 契约与模型
- `AiDtos.cs`：`AiAttachmentKind`、`AiChatAttachment`、`AiChatMessage.Attachments`、`AiChatStreamChunk.Phase/PhaseText`、`AiModelOption.SupportsVision`、`AiRuntimeInfo` 增附件三字段。
- `SysAiModel.SupportsVision` + `SupportsImageInput`（忽略列）+ `Create/UpdateDetails` 增参；映射 Position 23；DTO/命令/Registry/`AiModelOption` 全链透传。
- `SysAiUserPreference.AttachmentConsentTime` + `GrantAttachmentConsent/RevokeAttachmentConsent`；`sys_ai_user_pref` 增列。
- `IAiUserPreferenceStore` 增读取同意时间与 `SaveConsentAsync`。

### 文档抽取（Documents）
- `Api.Contracts/Documents/IDocumentTextExtractor.cs` + `DocumentTextResult`。
- `Documents/Extraction/DocumentTextExtractor.cs`：txt/md/csv/json/log（BOM 识别）、docx（NPOI XWPF）、xlsx（NPOI）、pdf（PdfPig）；`MaxExtractedChars=32000`、`MaxPdfPages=200`；扫描件判定；异常统一 `ServiceException`。
- `Directory.Packages.props` 增 `UglyToad.PdfPig`（用 `dotnet add package` 解析稳定版，CPM 写法）；`DocumentsServiceCollectionExtensions` 注册。
- `DocumentTextExtractorTests`：代码生成最小 docx/xlsx/pdf 样例，覆盖成功/扫描件/截断/非法扩展名/损坏文件。

### 附件加载与装配
- `StoredFileContent` 增 `OwnerId`；`Platform/Storage/StoredFileReader.cs` 同查询取 `create_by`。
- `Application/Ai/Ports/IAiAttachmentContentLoader.cs`；`Ai/AiAttachmentContentLoader.cs`：数量/大小/类型校验、归属校验（超管放行）、图片返回字节、文档返回文本。
- `MafAiChatClient`：图片 → `DataContent`，文档 → `TextContent`（带【附件 名称】）；`SupportsVision=false` + 图片显式拒绝；附件元数据只写 `attachments_json`（不含字节）。
- `Ai:Attachment:Enabled/RequireConsent` 配置 + `ConfigConsistencyValidator` 组合告警。
- 同意：`POST/DELETE /ai/consent`（幂等）、`/ai/config` 三字段、`PrepareAsync` 强制校验（`code=consent_required`）。

### 前端
- `hooks/use-attachments.ts`：类型白名单、10MB、5 个/4 张、无 `system:oss:upload` 权限禁用、上传进度/失败重试。
- `components/consent-dialog.vue`、`attachment-chip.vue`、图片灯箱；历史轮次附件回显。
- `chat-request` 带 `attachments`；无视觉模型禁用图片选择并提示。

### 测试
- `AiAttachmentContentLoaderTests`、`C4_未同意/总开关关闭/同意后放行`、`C5_无视觉拒绝/TextContent 注入/附件不写字节`。
- 前端 `use-attachments.test.ts`。

---

## M4 — 交互重建（P1-3）

- 组件拆分（`index.vue` < 200 行）：`chat-header`、`session-sidebar`、`chat-message-list`、`chat-message-item`、`chat-markdown`、`chat-composer`、`attachment-chip`、`consent-dialog`、`tool-status-timeline`。
- Markdown：XMarkdown `components` 覆盖 `code` + prismjs 高亮 + 复制按钮；主题随 `isDark`；链接协议白名单；80ms 节流、末帧必刷（`model/chat-message.ts` 纯函数合并）。
- 消息操作：复制、重新生成（rollback 后重发）、编辑重发（rollback 后按编辑内容重发）。
- 工具/思考时间线消费 `phase`，结束自动收起。
- 滚动跟随 + 「回到最新」；a11y（`role="log"`、`aria-live="polite"`、发送后焦点回输入框）。
- 测试：`use-ai-chat.test.ts` ≥8 例、`chat-message.test.ts`、`chat-markdown.test.ts`、`index.spec.ts` 5 态冒烟。

---

## M5 — 工具治理与运营（P2，E-5/E-6/E-7 不做）

- `SysAiToolGrant`（`tool_name/role_id`，唯一索引）+ 映射。
- `IAiToolCatalog`（`MudAdmin.Ai`，无库依赖）统一本地 `AIFunction` + MCP 工具元数据；内置无害工具（`get_current_user`/`get_server_time`）不受限。
- `IAiToolGrantProvider`（Application 端口）— `AiToolGrantRepository`（Persistence）读 `sys_ai_tool_grant`，用 `LoginUser.Roles` 的 RoleId 判定，`IsSuperAdmin` 全放行、默认不授权。
- `MafAiChatClient` 与 `AiRuntimeInfoProvider` 共用同一过滤结果（`/ai/config.tools` 与实际挂载一致）。
- 端点：`GET /ai/tool/list`（`ai:tool:list`）、`PUT /ai/tool/grant`（`ai:tool:edit`，`[OperLog]`+`[RepeatSubmit]`，`ITransactionalCommand`）。
- 前端 `views/system/ai-tool`（隐藏菜单）：工具清单 + 来源/需授权标注 + 角色多选保存。
- 种子：菜单 `1761400000000000137`（C 类、隐藏、`system/ai-tool/index`、`ai:tool:list`）+ 按钮 `1761400000000001640`（`ai:tool:edit`）；`contract-gate -UpdateBaseline` 重生成权限基线，跑 `SeedPermissionCoverageTests`。
- 业务只读工具 3~5 个：部门树、在线用户数、最近失败任务、字典项、缓存概览，全部经现有只读端口；写工具永不挂载。
- 气泡脚注：model/token/耗时。
- 文档同步：`docs/ai-maf-integration.md`、`docs/ai-config-remediation-plan.md`、`docs/ai-model-config-ux-remediation-plan.md`、`backend/AGENTS.md`（NPOI 表述 + AI 会话表）；本文档 §11「本次执行范围」改为 M1–M5，完成后补 §14 落地记录。

---

## 验证门禁（每阶段收尾执行）

```powershell
# backend
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|..."
./tools/contract-gate.ps1 -UpdateBaseline   # M3/M5 端点与权限变化时

# frontend/admin
pnpm lint ; pnpm typecheck ; pnpm test:unit
```

阶段顺序硬约束：M1 → M2 → M3 → M4 → M5；`A-6` 用例网先于 M4 拆分；`B-3` 先于 `C-5`；`B-4` 先于 D-3；`E-1` 先于 E-3。

## 预期偏差与应对

- PdfPig 版本：按 `dotnet add package` 解析最新稳定版并核验许可证；若 net10 兼容性异常，回退到最近稳定版。
- XMarkdown 组件 API：先读 `changelog` 既有用法，`components` 覆盖失败则改用独立 `<pre><code>` 渲染块。
- 前端组件测试：`@vue/test-utils` 已装；若模块 mock 成本过高，把可测逻辑下沉到 `model/*.ts` 纯函数并补纯函数用例。
- 全量门禁耗时较长：每阶段先跑定向测试，收尾跑全量；构建 warning 为既有 400+，不扩大 diff。
