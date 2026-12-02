# AI 配置治理与多模型能力方案（缺陷修复 + 功能完善）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。
>
> **修订（2026-11-30）**：编排策略已退出配置层。`Ai:UseMultiAgent`、`Ai:UseSpecialistRouting`、`Ai:PlannerPrompt` 与 `MultiAgentAssistantWorkflow`、`SpecialistRouter` 已整体删除，编排固定为智能体发布快照中的单一 Agent；本文 §1 与 §9 关于"编排开关属部署形态""双开关同时开启告警"的描述为历史快照，现行口径见 [ai-maf-integration.md](./ai-maf-integration.md)。

- 版本：v2.0（2026-11-22，评审后重写；v1.0 的"文件兜底 + 两阶段删键"已整体撤销）
- 对应评审：`AiOptions` 配置评审（模型参数应从 `appsettings.json` 迁至数据库、支持前端切换模型）
- 关联文档：`docs/ai-maf-integration.md`（MAF 集成现状与能力边界）
- 落地范围：后端 `backend/`（Domain/Application/Infrastructure/Api + 种子 + 测试）、前端 `frontend/admin/`（管理页 + 对话页）
- 门禁影响：配置清单、权限基线、OpenAPI 基线、种子 ID 段（详见 §11）
- **前提**：项目未发布，不承担存量数据兼容；v1.0 的双轨/兜底/两阶段删键**全部删除**，一次到位。

---

## 0. 评审结论（先给裁定，再给依据）

| 视角 | 裁定 |
| --- | --- |
| 产品经理 | 方向成立且**必要**：模型是运营资源（价格/能力/可用性随厂商变动），不能钉死在部署文件里。但"文件兜底模型"是伪需求（未发布、无存量），它把一套逻辑拆成两套语义，应当删除。B7 属误报。 |
| 系统架构师 | 主体链路成立，但 v1.0 有 4 处**落地级缺口**：① 列加密 AOP 从未被任何实体使用过，且仓储统一用 `Set(列,值)` 更新（不触发 `AuditValue`）⇒ 密钥加密很可能静默失效；② 全仓**没有 PubSub 订阅方先例**，且 Redis 未配置时 `Publish/Subscribe` 会抛异常 ⇒ 失效服务必须自带降级；③ `OssProviderResolver` 的 static 指纹缓存**只增不减**，照抄即泄漏；④ `/ai/config` 与 Registry 会形成两份查询+两份缓存。 |
| 高级程序员 | 无功能重复，但存在**范式照抄**风险（`sys_oss_config` 用 `status` 兼作"默认"，本方案不该继承这个历史包袱）。真正需要复用而不是重写的是：`AiRuntimeInfoProvider` 必须改成 Registry 的消费者，否则同一份模型数据有两套读路径。 |
| 测试 | v1.0 的测试矩阵方向对，但**引用了不存在的能力**：`SeedPermissionCoverageTests` 位于 `tests/RuoYi.Modules.Workflow.Tests`，只覆盖 workflow 模块，核心种子没有"权限码 ↔ 控制器"一致性门禁。另需补"加密 AOP 生效"的离线单测，否则 R1 无守门人。 |

---

## 1. 结论摘要

需求成立，但要精确化为**三层配置模型**（v1.0 只有两份，因为把"兜底"当成了层）：

| 层 | 载体 | 内容 | 变更时机 |
| --- | --- | --- | --- |
| 部署层（不可热更） | `appsettings*.json` | `Ai:Enabled`（总开关/熔断）、`Ai:McpServers`、`Ai:McpAllowAnonymous`、编排开关（`UseMultiAgent`/`UseSpecialistRouting`）、护栏上限（`MaxMessages`/`SessionTtlMinutes`/`TimeoutSeconds`） | 发版/运维改文件 + 重启 |
| 运营层（可热更） | 新表 `sys_ai_model` | 模型条目：key/展示名/供应商/端点/密钥(加密)/上游模型名/超时/上下文/指令/工具开关/启停/默认 | 管理端页面，秒级生效 |
| 用户层 | 请求参数 `modelKey` | 本轮对话使用的模型（仅限启用集合内） | 每次对话 |

关键决策（与 v1.0 的差异已标注）：

| 编号 | 决策 | 理由 |
| --- | --- | --- |
| ADR-1 | 模型清单入独立表 `sys_ai_model`，不复用 `sys_config` | `sys_config` 值上限 500 字符（`SysConfig.MaxConfigValueLength`），无法承载结构化条目与密文 |
| ADR-2 | 复用 `sys_oss_config` 的「默认项 + 指纹缓存」范式 | 同构先例已过门禁，减少新概念 |
| ADR-3 | **（v1.0 撤销）** 不设文件兜底模型；`Ai:BaseUrl/ApiKey/Model` 三个键一次性删除 | 项目未发布，兜底只带来双源歧义、启动期写库迁移、两阶段删键三份成本 |
| ADR-4 | 模型选择为**请求级 + 会话内绑定**，切换模型即重置会话 | 避免跨模型复用历史导致上下文超限/工具调用失败 |
| ADR-5 | `api_key` 走 `[EncryptField(Aes)]` 列加密，接口永不回明文 | 密钥入库扩大泄露面，必须与加密/脱敏/审计同时落地（**含 §8.5 的生效性验证**） |
| ADR-6 | 不新开 `/ai` 之外的路由前缀 | `/ai/**` 已归属 OpenAPI `resource` 分组（`OpenApiGroupExtensions`），管理端模型页挂在 `system` 菜单下不影响路由分组（`/resource/oss/config` 已是先例） |
| ADR-7 | **（v1.0 撤销）** `AgentCode` 直接删除，不标 `[Obsolete]` 保留一版 | 未发布、无外部消费；保留一个死字段反而要维护基线 diff |
| ADR-8 | 默认项用独立列 `is_default`，不复用 `status` | `sys_oss_config` 用 `status` 兼作"是否默认"是历史包袱，无法表达"启用但非默认" |

---

## 2. 现状与技术债（逐条复核）

### 2.1 现状链路

```
POST /ai/chat(.stream) → IAiChatClient(StreamClient) → MafAiChatClient
    ├─ IOptionsMonitor<AiOptions>      每请求读配置（Enabled/SystemPrompt/MaxMessages/编排开关）
    ├─ IEnumerable<AIFunction>         内置工具（get_current_user / get_server_time）
    ├─ IMcpClientToolSource            外部 MCP 工具（10 分钟缓存，失败降级）
    ├─ IAiChatClientProvider.GetClient()  ← 无参数，只有「一个」模型槽位
    └─ ICacheStore                     ai:session:{userId}:{sessionId} 快照（TTL 120 分钟）
```

单槽位实现见 `backend/src/RuoYi.Infrastructure/Ai/OpenAiChatClientProvider.cs:31-61`：按
`BaseUrl|Model|ApiKey|TimeoutSeconds` 指纹缓存**一个** `IChatClient`。前端仅只读展示模型名
（`frontend/admin/src/views/ai/assistant/index.vue:127`）。

### 2.2 缺陷清单（复核结论）

| 编号 | 缺陷 | 证据（已复核） | 级别 | 裁定 |
| --- | --- | --- | --- | --- |
| B1 | 未启用时向终端用户展示 `Ai:Enabled`/`Ai:BaseUrl`/`Ai:ApiKey` 运维术语 | `frontend/admin/src/views/ai/assistant/index.vue:159-168` | P0 | 确认 |
| B2 | 系统物理上只能有一个模型，切换需改文件 + 重启 | `OpenAiChatClientProvider.cs:29-61`、`AiOptions.cs:16-23` | P1 | 确认 |
| B3 | 配置分散在各实例 `appsettings.json`，多实例可能落到不同模型 | `InfrastructureExtensions.cs:135` | P1 | 确认（单实例部署下影响有限，价值在"可热更"） |
| B4 | `/ai/config` 只返回单个 `Model` 字符串，前端无法渲染模型选择 | `backend/src/RuoYi.Api.Contracts/Ai/AiDtos.cs:24-30` | P1 | 确认 |
| B5 | 契约字段 `AiChatRequest.AgentCode` 从未被后端消费 | `AiDtos.cs:15`、`frontend/admin/src/api/ai/chat/model.d.ts:14` | P2 | 确认 → 直接删除（ADR-7） |
| B6 | `McpAllowAnonymous` 启动期一次性读取，热更无效 | `backend/hosts/RuoYi.Api/Program.cs:322-329` | P2 | 确认，仅文档化（安全开关不应热更） |
| B7 | `OpsKeywords/OpsPrompt/GeneralPrompt` 有代码默认值但未登记配置清单 | `AiOptions.cs:63-73` vs `backend/config.manifest.json:146-164` | P2 | **误报**。manifest 门禁是双向的（文件有键必须登记、登记的键必须存在）；这三项一旦写进 appsettings 就会被门禁拦下，属"代码默认值不可文件覆盖"，是**预期行为**，只需文档说明 |
| B8 | AI 启用但缺密钥/端点只有启动 Warning | `ConfigConsistencyValidator.cs:153-167` | P2 | 确认 → 改写为"缺模型"语义（键已删除） |
| B9 | 流式异常直接把上游 `ex.Message` 回传前端 | `AiChatController.cs:68-72` | P1 | 确认 |
| B10 | 无模型维度的用量/成本可观测 | 全链路无落点 | P2 | 确认 → 移入 P3 |
| B11 | 会话快照与模型无绑定，换模型后历史兼容性不可控 | `MafAiChatClient.cs:142-147` | P1 | 确认 |
| B12 | 流式中途断开跳过 `SaveSessionAsync` | `MafAiChatClient.cs:86`（在 `await foreach` 之后） | P2 | 确认 |
| **N1** | **列加密从未被任何实体使用过**：`[EncryptField]` 全仓 0 个实体标注；`EncryptFieldAop` 挂 `Aop.AuditValue`，而仓储统一用 `fsql.Update<T>().Set(列, 值)` | `EncryptFieldAop.cs:17-33`、`SysOssConfigRepository.cs:43-64`、`SysClientOss.cs:273`（OSS 密钥本就是明文列） | **P0** | 新增。方案必须给出可离线验证手段（§8.5、§11.1） |
| **N2** | `OssProviderResolver` 的 `static ConcurrentDictionary` 指纹缓存只增不减 | `OssProviderResolver.cs:18` | P2 | 新增。照抄即泄漏 + 指纹换 key 后旧 client 永不释放，本方案改为按 `model_key` 索引并支持淘汰 |
| **N3** | 全仓 **无 PubSub 订阅方先例**；`RedisPubSub` 懒连接，Redis 未配置时 `Publish/Subscribe` 抛异常 | `RedisPubSub.cs:18-33`、`UserSessionManager.cs:51`（只有 publish） | P1 | 新增。跨实例失效服务必须「尽力而为 + TTL 兜底 + 启动不失败」 |
| **N4** | `/ai/config`（`AiRuntimeInfoProvider`）与 Registry 若各读一次库，会形成两套查询与两套缓存 | `AiRuntimeSupport.cs:20-35` | P1 | 新增。`AiRuntimeInfoProvider` 改为 Registry 消费者 |
| **N5** | 核心种子没有「权限码 ↔ 控制器」一致性门禁（`SeedPermissionCoverageTests` 只在 `Modules.Workflow.Tests`，只管 workflow） | `backend/tests/RuoYi.Modules.Workflow.Tests/SeedPermissionCoverageTests.cs`、`RuoYi.ArchTests/*` | P2 | 新增。补一条 Contract 门禁 |

> v1.0 把 B2/B3/B4/B11 当四个独立缺陷，实际同根因：**模型维度缺失**。P1 一次改造全部消除。

---

## 3. 评审细节（四视角结论的展开）

### 3.1 产品经理：必要性与完整性

- **必要性**：成立。当前"换模型 = 改文件 + 重启"在运营上不可接受（厂商限流/涨价/下线是常态）。
- **业务链完整性**：v1.0 缺一段——"管理员停用全部模型后，用户看到什么、怎么办"只在回滚场景里出现。本版补齐：`/ai/config` 返回 `models=[]` 且 `enabled=false`，前端引导"请联系管理员在《AI 模型配置》中启用模型"，并给有 `ai:model:list` 权限的人一个「前往 AI 模型配置」直达按钮（侧边栏入口由「AI 管理」目录提供，见 `ai-menu-permission-restructure-plan.md`）。
  - 实现口径修正：`enabled = Ai:Enabled && 模型数 > 0`（§7.2）**不再区分**"总开关关闭"与"没有启用模型"——两者在契约上同形（`enabled=false` + `models=[]`），故共用同一段文案（文案同时覆盖"没有可用模型/需管理员启用"），而不是 v1.0 设想的"两种文案"。
- **非最优设计**：文件兜底模型（已删）。它让"AI 能力是否可用"有三个判定源（`Ai:Enabled`、文件三元组、DB 启用行），排障成本高于收益。
- **范围裁剪**：用户默认偏好、按模型配额、故障自动降级（fallback 链）列为 P3（已由 §15 落地）；会话持久化（`sys_ai_session`/`sys_ai_message`）与历史会话列表不在本方案范围。

### 3.2 系统架构师：链路与冲突

- **分层不冲突**：AI 代码现居核心 `src/`（Domain/Application/Infrastructure/Api.Contracts），模型配置属系统级基础设施配置，继续放核心，不新增模块工程 ⇒ `moduleAssemblies`、权限扫描程序集、OpenAPI 分组零改动。
- **前后端链路完整**：管理端（列表/抽屉/设默认/连通性测试）→ 命令/查询 → 仓储 → 表；对话端（`/ai/config` 拉模型列表）→ 请求带 `modelKey` → Registry 解析 → Provider 取 client → 会话包装绑定 modelKey。无断点。
- **命名空间分组**：`AiModelController` 放 `RuoYi.Api.Controllers.Ai`、路由 `ai/model`，仍落 `/ai` 前缀 ⇒ `OpenApiGroupExtensions` 的 `resource` 分组无需改动（与 `/resource/oss/config` + `system` 菜单的既有组合同构）。
- **架构红线核对**：`ITransactionalCommand` 用于多写命令（设默认 = 先清零再置位）；仓储不注入 `IUnitOfWork`；不裸读配置（走 `IOptions`）；表格不写 DDL（`UseAutoSyncStructure(true)` 自动建表）。

### 3.3 高级程序员：重复与冗余

| 检查项 | 结论 |
| --- | --- |
| 与 `sys_oss_config` 功能重复？ | 不重复。OSS 是存储端点，AI 是模型端点，字段与语义不同；只复用**范式**（默认项 + 唯一 key + 指纹缓存）。 |
| `IAiModelRegistry` 与 `IAiRuntimeInfoProvider` 重复？ | 改前会重复（两份查询/两份缓存）。本版让 `AiRuntimeInfoProvider` **只做聚合**（Registry 提供模型，MCP 提供工具名），不再直读 `AiOptions.Model`。 |
| 与 `SmsSenderRouter` 的多配置重复？ | 不重复。SMS 多配置只读文件、无管理页、无加密；AI 多模型需入库 + 加密 + 热更。 |
| 连通性测试是否重复？ | 除 `InstallService` 的安装探测外，全仓无"连接测试"端点，不重复；但**复用 `IChatClient` 管道**而不是另写 HttpClient，避免第二套超时/重试语义。 |
| 前端页面是否冗余？ | 页面结构复用 `system/oss-config` 的 VxeGrid + 抽屉范式，不是复制业务逻辑（列定义/表单各自独立）。 |
| 可否删代码？ | 可以：`OpenAiChatClientProvider` 的单槽位 `_current` 字段、`AiOptions.BaseUrl/ApiKey/Model`、`AiChatRequest.AgentCode`、前端 `agentCode` 字段。 |

### 3.4 测试工程师：门禁缺口

- v1.0 承诺的 `SeedPermissionCoverageTests` 覆盖 4 个权限码 —— **不成立**（Workflow 专用）。本版要求新增核心段一致性门禁（§11.1）。
- v1.0 未给"加密是否真的生效"任何验证手段 —— 本版要求 sqlite 离线单测（§8.5）。
- v1.0 未覆盖"停用默认模型被拒""删除默认模型被拒""设默认两步同事务" —— 本版列入单测。

---

## 4. 目标架构

### 4.1 组件图

```
                      ┌──────────────────────────────┐
 管理端 system/ai-model │ AiModelController /ai/model/* │ 权限 ai:model:*
                      └───────────────┬──────────────┘
                                      │ Mediator（命令：ITransactionalCommand）
                      ┌───────────────▼──────────────┐
                      │ SysAiModel 聚合 + 命令/查询    │
                      └───────────────┬──────────────┘
                                      │ ISysAiModelRepository
                      ┌───────────────▼──────────────┐    [EncryptField(Aes)] 列加密
                      │    sys_ai_model (FreeSql)     │◄── EncryptFieldAop
                      └───────────────┬──────────────┘
                                      │ 读（TTL 60s 快照 + 变更失效）
                      ┌───────────────▼──────────────┐
   对话链路 ──────────►│ IAiModelRegistry              │──► AiModelDescriptor
   MafAiChatClient    │  ResolveAsync / ListEnabled   │
                      └───────────────┬──────────────┘
                                      │
                      ┌───────────────▼──────────────┐
                      │ IAiChatClientProvider         │ ConcurrentDictionary<modelKey,…>
                      │  GetClient(descriptor) / Release │
                      └──────────────────────────────┘
```

### 4.2 决策要点

1. **不做"用户自定义 BaseUrl/Key"**：模型准入由管理员维护，用户只在启用集合内选择——安全与成本边界。
2. **不双轨**：DB 是模型清单的唯一来源。`Ai:Enabled` 只做总熔断（与"存在启用模型"取 AND）。
3. **不做启动写库迁移**：未发布，无需 `AiModelBootstrapper`。首次安装后由管理员在页面上添加模型。

---

## 5. 数据模型

### 5.1 `sys_ai_model`（FreeSql CodeFirst 自动同步）

| 列 | 类型/长度 | 说明 |
| --- | --- | --- |
| `id` | bigint PK，`IsIdentity(false)` | 应用侧雪花（`AuditAop` 自动填充） |
| `model_key` | varchar(50) | 内部标识，唯一（用例校验）；前端选择值与请求参数值 |
| `display_name` | varchar(100) | 展示名（如"DeepSeek 对话"） |
| `provider` | varchar(50) | 供应商标识（openai/deepseek/qwen/ollama），仅展示与统计 |
| `base_url` | varchar(255) | OpenAI 兼容根地址（含 `/v1`） |
| `api_key` | varchar(1000) | `[EncryptField(Algorithm = Aes)]`，密文膨胀后留足长度 |
| `model_name` | varchar(100) | 传给上游的 model 参数（如 `deepseek-chat`），与 `model_key` 解耦 |
| `timeout_seconds` | int | 默认 60；运行时取 `min(本列, Ai:TimeoutSeconds)` |
| `max_context_messages` | int | 默认 0 = 继承 `Ai:MaxMessages`；非 0 时只能更小 |
| `system_prompt` | varchar(2000) | 可空，空则继承 `Ai:SystemPrompt` |
| `supports_tools` | char(1) | Y/N，默认 Y；N 时不挂任何工具 |
| `status` | char(1) | 0 启用 / 1 停用（复用 `sys_normal_disable`） |
| `is_default` | char(1) | Y/N，默认 N；同一时刻最多一项为 Y |
| `remark` | varchar(500) | 备注 |
| 审计 5 列 + `del_flag` | — | 与 `AuditableEntity` / `LogicalDeleteEntity` 对齐 |

索引：`idx_sys_ai_model_model_key(model_key)`、`idx_sys_ai_model_status(status)`。

**不建唯一索引**：`del_flag` 逻辑删除后同一 `model_key` 仍占着行，唯一索引会让"删了重建"必然失败；唯一性由用例校验（`ExistsByKeyAsync`），与 `sys_oss_config` 同口径。这比 v1.0 的理由（"跨方言差异"）更准确——各库都支持唯一索引，真正冲突的是逻辑删除。

### 5.2 聚合不变量（`SysAiModel` 领域方法）

1. `model_key` 非空、≤50、匹配 `^[a-z0-9][a-z0-9_-]{0,49}$`（用于日志/缓存键，避免注入）。
2. `base_url` 必须是绝对 `http/https` URI；`model_name` 非空；`display_name` 空则回退 `model_name`。
3. 只有启用（`status=0`）的条目才允许设为默认。
4. 同一时刻最多一个 `is_default=Y`：`SetAllDefaultAsync(false)` + `MarkDefault(true)` 在同一 `ITransactionalCommand` 内完成。
5. 停用/删除当前默认模型 → 拒绝（提示"请先将其他模型设为默认"）。
6. 修改时 `api_key` 传空/null = 保持原值（显式实现，避免误清空）。
7. `timeout_seconds` 夹在 `[5, 600]`；`max_context_messages` 夹在 `[0, 200]`。

### 5.3 P3 治理表（已落地，2026-11-22）

- `sys_ai_usage`：**追加型日志，一次用户请求一行**（不是逐 token 一行），用于成本归因/失败率/配额计数。
  `id, user_id, model_key, model_name, session_id, degraded_from, input_tokens, output_tokens, duration_ms, success, is_stream, 审计列`。
  - 索引 `(user_id, model_key, create_time)`（配额计数）与 `(create_time)`（看板区间）。
  - `model_key` 是**实际服务**的模型：降级后即被降级到的模型，与配额/计费口径一致；`degraded_from` 记录主模型，主模型故障仍可追溯。
  - `success=false` 时 token 记 0；上游不回传用量时也记 0（不估算）。
  - **不继承 `LogicalDeleteEntity`**：日志无删除语义，也不允许 `del_flag` 全局过滤器把统计行过滤掉。
- `sys_ai_user_pref`：`user_id`（主键）+ `default_model_key`，一人一行。
  - 只作 `/ai/config` 的"初始选中项"；模型停用/删除后成为**悬空偏好**，由 `/ai/config` 自动忽略（回落系统默认），不报错。
  - 不落 `sys_config`：那是全局键值配置，按用户分区语义不匹配。
- `sys_ai_model` 新增两列：`fallback_model_key`（降级模型标识，可空）、`daily_quota`（每用户每日调用上限，0 = 不限）。
  - 跨聚合不变量放用例层：降级目标必须**存在且启用**；改标识/删除模型时同事务清理指向它的降级链（避免悬空降级）。
  - 域内校验：降级标识格式、禁止指向自身、配额夹在 `[0, 100000]`。

---

## 6. 分层落位

### 6.1 后端新建

| 层 | 文件 | 内容 |
| --- | --- | --- |
| Domain | `src/RuoYi.Domain/System/SysAiModel.cs` | 聚合 + `Create`/`UpdateDetails`/`ChangeStatus`/`MarkDefault`/`ValidateModelKey` |
| Application | `src/RuoYi.Application/System/Ports/ISysAiModelRepository.cs` | 仓储端口（`GetAsync`/`GetByKeyAsync`/`GetDefaultAsync`/`ListEnabledAsync`/`ExistsByKeyAsync`/`AddAsync`/`UpdateAsync`/`SetAllDefaultAsync`/`DeleteAsync`） |
| Application | `src/RuoYi.Application/Ai/Ports/IAiModelRegistry.cs` | 运行时解析端口 + `AiModelDescriptor` |
| Application | `src/RuoYi.Application/System/SysAiModelCommands.cs` | Add/Update/ChangeStatus/SetDefault/Delete + Page/Detail 查询与 Handler |
| Contracts | `src/RuoYi.Api.Contracts/Dtos/System/SysAiModelDtos.cs` | `SysAiModelVo`（`apiKeyMasked`/`hasApiKey`，**无明文**）、`SysAiModelBo`、`SysAiModelQueryBo` |
| Contracts | `src/RuoYi.Api.Contracts/Ai/AiDtos.cs`（修改） | `AiModelOption`、`IAiModelProbe`、`AiModelTestResult` |
| Infrastructure | `src/RuoYi.Infrastructure/Persistence/Repositories/SysAiModelRepository.cs` | FreeSql 实现（`ScopedSelect()` 统一入口，`del_flag` 全局过滤器生效） |
| Infrastructure | `src/RuoYi.Infrastructure/ReadModels/System/SysAiModelQueryHandlers.cs` | 分页 + 详情（`PageRequest.Of` + `PageResult.Build`） |
| Infrastructure | `src/RuoYi.Infrastructure/Ai/AiModelRegistry.cs` | TTL 快照 + DB 异常回落 + 变更失效 + 实体→descriptor 映射 |
| Infrastructure | `src/RuoYi.Ai/AiModelInvalidationService.cs` | `IHostedService`：订阅 `ai:model:changed`（**失败不阻断启动**；仅 Web 宿主注册，见 `AddRuoYiAiModelInvalidation`） |
| Infrastructure | `src/RuoYi.Infrastructure/Ai/AiModelProbe.cs` | 连通性测试（复用 Provider 的 `IChatClient`，`MaxOutputTokens=1`）；**实现合并进 `AiRuntimeSupport.cs`**（与 `AiRuntimeInfoProvider`/`AiSessionStore` 同文件，避免小文件碎片化） |
| Api | `hosts/RuoYi.Api/Controllers/Ai/AiModelController.cs` | 管理端端点（`[OperLog("AI 模型配置")]`） |

### 6.2 后端修改

| 文件 | 改动 |
| --- | --- |
| `src/RuoYi.SharedKernel/Options/AiOptions.cs` | **删除** `BaseUrl`/`ApiKey`/`Model`；其余保留并补注释（护栏/编排/部署层语义） |
| `src/RuoYi.Infrastructure/Ai/OpenAiChatClientProvider.cs` | `GetClient()` → `GetClient(AiModelDescriptor)`；`ConcurrentDictionary<string, (指纹, IChatClient)>` + `Release(modelKey)` |
| `src/RuoYi.Infrastructure/Ai/MafAiChatClient.cs` | Registry 解析 → Provider 取 client；工具按 `SupportsTools` 裁剪；`MaxMessages`/`SystemPrompt` 模型值回退全局；会话包装 `{modelKey, state}`；`SaveSessionAsync` 移入 `finally`（用 `CancellationToken.None`） |
| `src/RuoYi.Infrastructure/Ai/AiRuntimeSupport.cs` | `AiRuntimeInfoProvider` 改为 Registry 消费者：返回 `Models[]` + 默认 key；`enabled = Ai:Enabled && models.Any()` |
| `src/RuoYi.Api.Contracts/Ai/AiDtos.cs` | `AiChatRequest` 增 `ModelKey`、**删** `AgentCode`；`AiRuntimeInfo` 改为 `Enabled/DefaultModelKey/Models/MaxMessages/SessionTtlMinutes/MultiAgent/Tools` |
| `hosts/RuoYi.Api/Controllers/Ai/AiChatController.cs` | 错误帧脱敏（业务异常透传、未知异常统一文案 + 日志） |
| `src/RuoYi.Infrastructure/InfrastructureExtensions.cs` | 注册仓储/Registry/失效服务/Probe；Provider 仍 Singleton |
| `src/RuoYi.Infrastructure/Persistence/EntityMappings/EntityMappings.System.cs` | `Map<SysAiModel>(fsql, "sys_ai_model", ["DomainEvents"], …)` |
| `src/RuoYi.Infrastructure/Install/InstallSeedData.cs` | 新增隐藏菜单 + 4 个按钮（ID 见 §11.2） |
| `src/RuoYi.Infrastructure/Configuration/ConfigConsistencyValidator.cs` | 删除 `Ai:ApiKey/BaseUrl` 规则；新增"AI 已启用但未开启列加密"Warning |
| `hosts/RuoYi.Api/appsettings.json` | `Ai` 段删除 `BaseUrl`/`ApiKey`/`Model` 三键 |
| `backend/config.manifest.json` | `Ai` 段删除三键 |
| `tests/RuoYi.UnitTests/ConfigConsistencyValidatorTests.cs` | 同步删除/改写相关断言 |

### 6.3 前端新建/修改

| 文件 | 改动 |
| --- | --- |
| `src/api/system/ai-model/{index.ts,model.d.ts}` | 增删改查 + 设默认 + 启停 + 连通性测试 |
| `src/views/system/ai-model/{index.vue,data.tsx,ai-model-search.vue,ai-model-drawer.vue}` | 列表（key/展示名/供应商/上游模型/状态/默认）+ 抽屉（apiKey 掩码、"留空不修改"提示、测试连通性按钮） |
| `src/api/ai/chat/{index.ts,model.d.ts}` | 请求增 `modelKey`、删 `agentCode`；`AiRuntimeInfo` 增 `models`/`defaultModelKey` |
| `src/views/ai/assistant/index.vue` | 顶部模型下拉（默认置首）；切换确认"将开始新会话"；引导态文案改人话 |
| `src/views/ai/assistant/hooks/use-ai-chat.ts` | 请求体带 `modelKey`；切换模型时清空本地消息与 `sessionId` |

> 路由无需改动：`src/router/access.ts` 按菜单种子 `component` 动态映射（`system/ai-model/index` → `views/system/ai-model/index.vue`）。

---

## 7. 接口契约

### 7.1 管理端（`AiModelController`，`[Route("ai/model")]`，`[Authorize]`）

| 方法 | 路径 | 权限码 | 说明 |
| --- | --- | --- | --- |
| GET | `/ai/model/list` | `ai:model:list` | 分页（`modelKey`/`displayName`/`modelType`/`status` 筛选，`keyword` 覆盖标识/展示名/上游模型名/供应商） |
| GET | `/ai/model/{id}` | `ai:model:list` | 详情（`apiKeyMasked="sk-****abcd"`、`hasApiKey`） |
| POST | `/ai/model` | `ai:model:add` | 新增（`modelKey` 唯一；`isDefault=Y` 时同事务清零其它默认） |
| PUT | `/ai/model` | `ai:model:edit` | 修改（`apiKey` 空 = 不变） |
| PUT | `/ai/model/changeStatus` | `ai:model:edit` | 启停（停用默认模型 → 拒绝） |
| PUT | `/ai/model/setDefault` | `ai:model:edit` | 设默认（要求已启用） |
| POST | `/ai/model/test` | `ai:model:edit` | 连通性测试：一次 `MaxOutputTokens=1` 调用，返回耗时与上游错误摘要（截断 200 字符）。带 `baseUrl`+`modelName` 时测**未落库草稿**（不写库/不记用量/不进客户端缓存），只带 `id` 时测已落库模型（见 ai-model-config-ux-remediation-plan.md v2.0 §3.2） |
| DELETE | `/ai/model/{ids}` | `ai:model:remove` | 批量逻辑删除（默认模型不可删） |

审计：控制器级 `[OperLog("AI 模型配置")]`；新增/修改/删除/设默认显式 `BusinessType`；密钥字段 `ExcludeParamNames = "apiKey"`。

### 7.2 对话端（`AiChatController`）

```jsonc
// GET /ai/config
{
  "enabled": true,               // Ai:Enabled && 至少一个启用模型
  "defaultModelKey": "deepseek-chat",
  "maxMessages": 20,
  "sessionTtlMinutes": 120,
  "multiAgent": false,
  "tools": ["get_current_user", "get_server_time"],
  "models": [
    { "modelKey": "deepseek-chat", "displayName": "DeepSeek 对话", "provider": "deepseek",
      "supportsTools": true, "isDefault": true }
  ]
}
```

```jsonc
// POST /ai/chat 与 /ai/chat/stream 请求体新增可空 modelKey（空 = 默认模型）
{ "sessionId": null, "messages": [{ "role": "user", "content": "你好" }], "modelKey": "qwen-plus" }
```

错误语义：

| 场景 | 文案（前端可见） |
| --- | --- |
| `modelKey` 不存在/已停用 | `所选模型不可用，请刷新页面后重选` |
| 无启用模型（或 `Ai:Enabled=false`） | `AI 能力未启用：请在「AI 模型配置」中启用一个模型` |
| 上游调用失败 / 未知异常 | `AI 服务调用失败，请稍后重试`（原始异常仅写日志，含 modelKey/耗时/上游 status） |
| 切换模型 | 服务端重建会话并回传新 `sessionId`（前端提示"已切换模型，上下文已重置"） |

---

## 8. 运行时设计

### 8.1 解析与缓存

```
ResolveAsync(modelKey):
  modelKey 为空 → 默认项（is_default=Y 且 status=0）
  快照未过期 → 直接返回；过期 → 读库刷新（仅 status=0）
  库异常 → 返回最后一次成功快照（Warning 日志）；无快照 → ServiceException
  命中快照但 key 不在其中 → ServiceException("所选模型不可用…")
```

- TTL 60 秒（常量 + 注释，不新增配置键）：多实例下最坏 60 秒漂移；写命令额外广播 `ai:model:changed` 立即失效。
- 快照只存**启用**条目；刷新时对比上一版，消失的 key 调 `provider.Release(key)` 释放连接（N2）。

### 8.2 `IChatClient` 缓存

`ConcurrentDictionary<string, (string Fingerprint, IChatClient Client)>`：

- key = `model_key`；指纹 = `BaseUrl|ModelName|ApiKey|TimeoutSeconds`（含密钥 ⇒ 轮换后立即重建）。
- 指纹变化 → `Dispose` 旧实例并重建；`Release(key)` 用于模型停用/删除。
- 键空间受模型数量约束（数十级），不会无序增长。

### 8.3 会话与模型绑定

Redis 值改为包装结构（**唯一格式，不做旧格式兼容**）：

```jsonc
{ "modelKey": "deepseek-chat", "state": { /* SerializeSessionAsync 原样 */ } }
```

- 读取：`modelKey` 与本次解析结果一致 → 复用；不一致或解析失败 → 新建会话（不报错）。
- 流式与非流式都把 `SaveSessionAsync` 放进 `finally`，且使用 `CancellationToken.None`（客户端 abort 时 `ct` 已取消，用它会立即失败），B12 修复。

### 8.4 工具能力降级

`supports_tools=N`：`ChatOptions.Tools = []`，`/ai/config` 对该模型返回 `supportsTools:false`，对话页展示"该模型不支持工具调用"。编排开关是全局语义，不改。

### 8.5 列加密的生效性（N1，方案硬要求）

`EncryptFieldAop` 只挂 `Aop.AuditValue`，**对 `fsql.Update<T>().Set(列, 值)` 不生效**（这也是全仓至今没有一个实体使用 `[EncryptField]` 的原因）。因此：

1. `SysAiModelRepository.UpdateAsync` **必须**用实体更新（`fsql.Update<SysAiModel>().SetSource(entity).UpdateColumns(...)`）而不是逐列 `.Set(...)`；
2. 必须有一条 **sqlite 离线单测**证明"写入后库里是 `ENC_` 前缀、读出来是明文"（§11.1），否则 R1 无守门人；
3. `Encryption:Enabled=false` 时 AOP 不挂载，密钥以明文落库 —— 由启动 Warning 提示（§9.3）。

---

## 9. 配置治理

### 9.1 分层归属（最终态）

| 配置项 | 归属 | 说明 |
| --- | --- | --- |
| `Ai:Enabled` | 文件 | 紧急熔断，与"存在启用模型"取 AND |
| `Ai:TimeoutSeconds` | 文件 | 全局上限；模型级 `timeout_seconds` 取 `min` |
| `Ai:MaxMessages` `Ai:SessionTtlMinutes` | 文件 | 成本/内存护栏；模型级 `max_context_messages` 只能更小 |
| `Ai:SystemPrompt` | 文件 | 全局默认指令；模型级 `system_prompt` 覆盖 |
| `Ai:UseMultiAgent` `Ai:UseSpecialistRouting` `Ai:PlannerPrompt` `Ai:OpsKeywords` `Ai:OpsPrompt` `Ai:GeneralPrompt` | 文件/代码默认 | 编排策略，属部署形态，不入库；`OpsKeywords`/`OpsPrompt`/`GeneralPrompt` 保持"代码默认值"（B7，写进文件会被 manifest 门禁拦下） |
| `Ai:McpAllowAnonymous` | 文件（启动期） | 安全开关，热更无效（B6 已文档化） |
| `Ai:McpServers` | 文件 | 含远端凭据，属部署期 |

已删除：`Ai:BaseUrl`、`Ai:ApiKey`、`Ai:Model`（ADR-3）。

### 9.2 `config.manifest.json`

`Ai` 段删除上述三键，`consumer` 描述更新为"AI 部署层护栏与编排策略（模型清单见 sys_ai_model）"。`ArchTests.ConfigManifestArchitectureTests` 双向校验会自动拦截漏改。

### 9.3 启动自检（`ConfigConsistencyValidator`）

| 规则 | 级别 | 说明 |
| --- | --- | --- |
| `Encryption:Enabled=false` 且 `Ai:Enabled=true` | Warning | AI 密钥将以明文落库，生产必须开启列加密 |
| `Ai:UseMultiAgent` 与 `Ai:UseSpecialistRouting` 同时为 true | Warning | 专家路由被静默忽略（多智能体优先），既有规则 |
| 模型级 `timeout_seconds` 超过 `Ai:TimeoutSeconds` | 运行时取 `min` + Debug 日志 | 不做启动校验（依赖库） |

> B8 的落地修正：原规则"`Ai:Enabled=true` 但 `ApiKey/BaseUrl` 为空 → Warning"随三元组删键一并删除。
> "缺模型"**无法在启动期静态校验**（模型清单在 `sys_ai_model`，`ConfigConsistencyValidator` 是纯配置函数、不查库），
> 该场景由两处兜住：`/ai/config` 返回 `enabled=false`（前端引导态）与对话启动即抛
> `AI 能力未启用：请在「AI 模型配置」中启用一个模型`。因此启动期只保留"加密未开启"这一条可判定的风险。


### 9.4 裸读约束

新代码一律走 `IOptions<AiOptions>`；`AiModelRegistry`/`AiModelProbe` 不得 `configuration["Ai:X"]`（`ConfigConsumptionArchitectureTests` 拦截）。

---

## 10. 安全与成本

| 项 | 措施 |
| --- | --- |
| 密钥存储 | `[EncryptField(Aes)]`；依赖 `Encryption:Enabled=true`，未开启时启动 Warning；写入路径必须是实体更新（§8.5） |
| 密钥读取 | 仅 Infrastructure 内部解密使用；DTO 只返回 `apiKeyMasked`/`hasApiKey` |
| 密钥审计 | `[OperLog(..., ExcludeParamNames = "apiKey")]`；日志/异常不含密钥 |
| 权限 | 管理端 `ai:model:*`（默认仅超管）；对话侧仍为 `ai:chat:use`（含偏好保存与用量查看复用 `ai:model:list`） |
| 越权 | 模型只是"在用集合的选择"，不改变数据权限；`supports_tools` 只影响挂载，不放大工具权限 |
| 成本 | 管理员准入 + 对话限流（30 次/60 秒/用户）+ **按模型每用户每日配额** + `sys_ai_usage` 用量归因（P3） |
| 上游错误 | 前端只看统一文案；服务端记录 `modelKey`、耗时、异常摘要（截断 200 字符） |

---

## 11. 测试与门禁

### 11.1 测试矩阵

| 层 | 用例 |
| --- | --- |
| Unit `tests/RuoYi.UnitTests/AiModelTests.cs`（新建） | 聚合不变量（key 格式/URL 绝对/超时夹取/`apiKey` 留空不变/停用默认拒绝）；命令 Handler（重复 key、设默认先清零、删除默认拒绝、`isDefault=Y` 新增同时清零）；Registry（默认解析、停用不可选、TTL 命中不重复读库、DB 异常回落快照、刷新时 `Release` 消失的 key）；Provider（同 key 指纹变化重建、多模型并存、`Release` 后重建） |
| Unit `tests/RuoYi.UnitTests/AiTests.cs`（扩展） | 传 `modelKey` 使用对应模型；`supportsTools=false` 不挂工具；模型级 `maxContextMessages`/`systemPrompt` 覆盖全局；会话包装 modelKey 不一致时重建；流式 abort 仍保存会话（B12）；`SaveSessionAsync` 用未取消 token |
| Unit `tests/RuoYi.UnitTests/AiModelEncryptionTests.cs`（新建，sqlite 离线） | `[EncryptField]` 写入后库内为 `ENC_` 前缀、读取为明文、再次写回不二次加密（N1 生效性证明） |
| Unit `ConfigConsistencyValidatorTests`（改） | 删除 `Ai:ApiKey/BaseUrl` 断言；新增"AI 启用但加密关闭"Warning |
| Contract `SchedulerAiEndpointTests`（扩展） | `/ai/model/*` 匿名 → 200+401；`/ai/config` 含 `models`/`defaultModelKey`；`/ai/model/list` 出现在 OpenAPI |
| Contract `PermissionCatalogTests` | 权限基线重生成（精确相等），diff 只多 `AiModelController.*` 与 `ai:model:*` |
| Contract（**新增** `SeedPermissionCoverageTests` 核心版，N5） | 核心种子中 `F` 类按钮权限码必须出现在权限目录基线；反之 `ai:model:*` 必须在种子中有按钮（防孤儿权限） |
| Integration `DiSmokeTests`（离线） | 新增端口/服务可解析（`ISysAiModelRepository`、`IAiModelRegistry`、`IAiModelProbe`） |
| ArchTests | 配置清单双向一致；`InstallSeedValidator`（ID 段/父级/重复）；`ConfigConsumptionArchitectureTests`（无裸读）；`TransactionArchitectureTests`（无 DbTransaction/泛型仓储） |
| 前端 | `pnpm typecheck`、`pnpm lint`、`pnpm test:unit`（模型下拉切换 → 请求体含 `modelKey`；切换后本地消息与 sessionId 清空） |
| **P3** Unit `AiUsageStoreTests`（新增，sqlite） | 用量落库走真实映射（`is_stream`/`degraded_from`）、按用户+模型隔离计数、昨天及更早不计入今日配额 |
| **P3** Unit `AiTests`（扩展） | 用量行（成功/失败/流式/不触达模型不落行）、配额超限拒绝且不落行、配额未超限放行、非流式与流式首帧前降级、已产出后失败不降级、降级目标不可用抛原异常 |
| **P3** Unit `AiModelTests`（扩展） | 降级自环拒绝/空串清除/非法标识拒绝、配额夹取、降级目标必须存在且启用、改标识与删除清理降级链 |
| **P3** Contract `SchedulerAiEndpointTests`（扩展） | `/ai/usage/overview`、`/ai/preference` 匿名 → 200+401 且出现在 OpenAPI |

### 11.2 种子与 ID 分配（已核对未被占用）

| 项 | ID | 说明 |
| --- | --- | --- |
| 菜单「AI 模型」 | `1761400000000000134L` | 挂「AI 管理」一级目录（`AiDirId=1761400000000000005L`），`C` 类型，`path=model`，`component=ai/model/index`，`perms=ai:model:list`，可见（结构见 `ai-menu-permission-restructure-plan.md`） |
| 按钮「模型查询」 | `1761400000000001630L` | `ai:model:list` |
| 按钮「模型新增」 | `1761400000000001631L` | `ai:model:add` |
| 按钮「模型修改」 | `1761400000000001632L` | `ai:model:edit` |
| 按钮「模型删除」 | `1761400000000001633L` | `ai:model:remove` |

> 全部落在核心段（`< 1761400000000020000`）；`setDefault`/`changeStatus`/`test` 复用 `ai:model:edit`，不额外建按钮，避免权限码孤儿。

### 11.3 基线重生成

```powershell
# backend/ 下执行（权限基线精确比对，必须重生成；OpenAPI 一并纳入便于对删除/类型变更设防）
$env:RUOYI_CONTRACT_UPDATE=1; dotnet test tests/RuoYi.ContractTests
```

审查 diff：只应多出 `AiModelController.*`、`ai:model:*`，以及 `AiRuntimeInfo` 字段变化、`/ai/model/*` 路径。

---

## 12. 分期实施（任务清单）

> 前提变更：未发布 ⇒ P0 不再单独"止血"，避免同一批文件改两遍；P1 一次到位（含删除文件三元组）。
> **状态（2026-11-22）**：P1 + P2 已落地，门禁全绿（见 §12.1 / §12.2）；P3 待评审。

### P1 模型注册表 + 对话链路（后端）

- [x] `SysAiModel` 聚合 + 不变量 + 单测（`src/RuoYi.Domain/System/SysAiModel.cs`、`tests/RuoYi.UnitTests/AiModelTests.cs`）
- [x] 实体映射 `sys_ai_model`（含审计/del_flag/索引；计算属性显式忽略）
- [x] `ISysAiModelRepository` + FreeSql 实现（**实体更新路径** `SetSource`，§8.5）
- [x] 命令/查询 + Handler（`ITransactionalCommand`：新增带默认、修改、启停、设默认、删除）
- [x] `SysAiModelVo/Bo/QueryBo`（掩码 `apiKeyMasked`/`hasApiKey`，无明文）
- [x] `AiModelController` + `[OperLog]`（`ExcludeParamNames="apiKey"`）
- [x] `AiModelRegistry`（TTL 快照 + `_lastGood` 回落 + Release 消失模型）
- [x] `AiModelInvalidationService`（`IHostedService` 订阅，失败不阻断启动）
- [x] `OpenAiChatClientProvider` 多模型改造 + `Release`
- [x] `MafAiChatClient` 模型解析/工具裁剪/会话包装/B12
- [x] `AiRuntimeInfoProvider` 改 Registry 消费者（唯一读路径）
- [x] `AiModelProbe` 连通性测试
- [x] `AiOptions`/`appsettings.json`/`config.manifest.json`/`ConfigConsistencyValidator` 删键与改写
- [x] `AiChatController` 错误脱敏
- [x] 种子（菜单 + 4 按钮）+ 权限/OpenAPI 基线重生成
- [x] 新增门禁：核心种子权限码 ↔ 权限目录一致性（N5）

### P2 前端

- [x] `api/system/ai-model` + `views/system/ai-model`（列表/搜索/抽屉/测试连通性/设默认/启停）
- [x] `api/ai/chat` 契约同步（`modelKey`，删 `agentCode`）
- [x] 对话页模型下拉 + 切换确认 + 引导态人话化
- [x] `use-ai-chat` 携带 `modelKey`，切换即清空本地上下文
- [x] `pnpm typecheck` / 新增文件 `eslint`+`prettier` 通过 / `vitest run` 全绿

### P3 治理增强（已落地，2026-11-22）

- [x] `sys_ai_usage` 用量与成本归因：实体/映射/索引 + `IAiUsageStore`（追加写 + 当日计数）+ 对话链路收尾记录（流式/非流式、成功/失败、token/耗时/降级来源）+ `GET /ai/usage/overview` 聚合看板
- [x] 按模型配额：`sys_ai_model.daily_quota`（每用户每日次数，0=不限）+ 调用前校验（超限拒绝、**不**降级）+ sqlite 计数口径单测
- [x] 用户默认偏好：`sys_ai_user_pref` + `POST /ai/preference` + `/ai/config.userDefaultModelKey`（悬空偏好自动忽略）+ 对话页切换模型即记住
- [x] 故障自动降级（fallback 链）：`sys_ai_model.fallback_model_key`，**仅调用阶段失败且首字节前**、**单层**、**显式可见**（`AiChatReply.degradedFrom` / SSE 帧 `modelKey`+`degradedFrom` / 页面红色 Tag）
- [x] 前端：模型抽屉新增「每日配额 / 降级模型」+ 列表列 + 「用量统计」弹窗（近 7/30/90 天）

### 12.1 实施记录（与原方案的偏差，均已落地）

| 偏差 | 原因 |
| --- | --- |
| `AiModelRegistry` 注册为 **Singleton + `IServiceScopeFactory`**（不是 Scoped） | 仓储依赖 Scoped 的 `IFreeSql`，Singleton 不能构造注入 Scoped（captive dependency）；每次加载建独立作用域，与 `McpSessionStore`/发件箱中继同口径 |
| 快照额外保留 `_lastGood` | 仅靠 `_snapshot` 时，"写命令失效 → 紧接着库抖动"会直接失败；`_lastGood` 让"库异常回落到最后成功快照"真正成立 |
| 列加密需要**实体更新**（`SetSource`） | `EncryptFieldAop` 只挂 `Aop.AuditValue`，逐列 `Set(列, 值)` 不触发加密；已用 sqlite 单测钉死（`AiModelEncryptionTests`） |
| 删除 4 个历史孤儿种子按钮（`monitor:operlog:query`、`monitor:logininfo:query`、`monitor:online:query`、`monitor:online:batchLogout`） | 新门禁（N5）首跑即发现这些权限码没有任何控制器使用；未发布直接清理，前端也未引用 |
| `AiRuntimeInfoProvider` 在模型清单读取失败时降级为 `enabled=false` + 空清单 | 让前端走引导态而非报错页；异常只进日志 |
| `AiModelInvalidationService` 用 `Task.Run` 起订阅并全程 try-catch | `RedisPubSub` 懒连接，无 Redis 环境下订阅会抛；不得拖垮启动（N3） |
| 前端字典选项在 `script setup` 内取好（`yesNoOptions`/`statusOptions`） | 模板内直接调用 `getDictOptions(DictEnum.X)` 会被 `vue-tsc` 误判为 ref 解包而报 `TS2339` |
| `AiModelProbe` 并入 `AiRuntimeSupport.cs` | 与 `AiRuntimeInfoProvider`/`AiSessionStore` 同属"AI 运行时支撑件"，单文件三段比 3 个小文件更好读；端口契约仍在 `AiDtos.cs` |
| 编辑抽屉不再提供"状态"单选（仅新增可选） | `PUT /ai/model` 按契约不改状态（启停只有 `changeStatus` 一条写路径，且要执行"停用默认模型→拒绝"保护）；若抽屉里改状态就会变成静默不生效 |
| 引导态加「前往 AI 模型配置」按钮 | 侧边栏入口已由「AI 管理」目录提供（路径 `/ai/model`）；按钮保留为对话页内的快捷入口 |
| `AiModelProbe` 把 `GetClient` 放进 try | 缺密钥/端点时 `GetClient` 抛业务异常；连通性测试的契约是返回 `success=false` + 摘要，不应把接口打成错误响应 |

### 12.2 门禁结果（2026-11-22 本机，P3 落地后）

| 套件 | 结果 |
| --- | --- |
| `dotnet build RuoYi.Net.slnx` | 0 error |
| `dotnet test tests/RuoYi.ArchTests` | 58 通过 |
| `dotnet test tests/RuoYi.ContractTests`（含基线重生成） | 80 通过 |
| `dotnet test tests/RuoYi.UnitTests` | 814 通过 |
| `dotnet test tests/RuoYi.Modules.Demo.Tests` | 22 通过 |
| `dotnet test tests/RuoYi.Modules.Workflow.Tests` | 331 通过 |
| 离线 `RuoYi.IntegrationTests`（§AGENTS 过滤项，含 `DiSmokeTests`） | 196 通过 |
| `pnpm typecheck` | 通过 |
| 新增/改动文件 `eslint` + `prettier` | 通过（仓库既有文件存在与本次无关的 lint 报错，未顺手修改以控制 diff） |
| `vitest run` | 55 个测试文件 / 378 例全绿（含新增 `chat-request.test.ts` 4 例） |

### 12.3 二次验证记录（2026-11-22，逐条复核 P1/P2）

复核范围：文档 §12 任务清单逐项对照代码、前后端链路闭环、单测/契约基线/文档同步。结论：**P1/P2 全部落地，门禁全绿**；发现并修复 5 处问题：

| # | 问题 | 影响 | 修复 |
| --- | --- | --- | --- |
| V1 | 编辑抽屉提供"状态"单选，但 `PUT /ai/model` 按契约不改状态 | 管理员在抽屉里改状态会**静默不生效** | 编辑态隐藏状态单选，改为"请在列表中启停"提示（新增态仍可选） |
| V2 | `AiModelProbe.GetClient` 在 `try` 之外 | 缺密钥/端点的模型点"测试"时接口返回错误体，而不是 `success=false` + 原因 | `GetClient` 移入 `try`；补单测 `连通性测试缺密钥应返回失败结果而非抛异常` |
| V3 | 「AI 模型配置」是隐藏菜单且无任何入口 | 管理员无法从界面进入（只能手输 URL），引导态文案指向一个侧边栏里不存在的路径 | 对话页引导态增加「前往 AI 模型配置」按钮（`ai:model:list` 门控）；后续已由「AI 管理」目录彻底解决，见 `ai-menu-permission-restructure-plan.md` |
| V4 | 审计排除字段只加在新增/修改 | `changeStatus`/`setDefault` 的 `SysAiModelBo` 理论上可夹带 `apiKey` 进操作日志 | 两个端点补 `ExcludeParamNames = "apiKey"` |
| V5 | 文档与实现不一致：§3.1 的"两种文案"、§9.3 的启动期"缺模型"告警、§6.1 的 Probe 文件路径 | 后续维护者会按文档找到不存在的行为/文件 | 见 §3.1 / §9.3 / §6.1 / §12.1 的修正说明；另补"写回不二次加密"sqlite 单测（§11.1 承诺项） |

> 未改动但已评估为可接受：写命令的 `registry.Invalidate()`（含跨节点广播）发生在事务提交前——广播与提交存在毫秒级竞态，
> 最坏情况被 60 秒 TTL 兜住（不影响 DoD 5 的"≤60 秒生效"）；如需严格"提交后广播"，应把失效挂到工作单元提交后回调，属后续优化。

### 12.4 P3 落地记录（2026-11-22）

| 项 | 落地口径 |
| --- | --- |
| 新增表 | `sys_ai_usage`（追加型日志，16 列 + 2 索引）、`sys_ai_user_pref`（一人一行，`user_id` 主键） |
| `sys_ai_model` 新列 | `fallback_model_key`（varchar 50，可空）、`daily_quota`（int，默认 0 = 不限） |
| 新增端口 | `IAiUsageStore`（`RecordAsync` / `CountTodayAsync`）、`IAiUserPreferenceStore`（读/写偏好）；`IAiModelRegistry` 增 `FindAsync`（找不到返回 null，供降级与偏好校验） |
| 新增端点 | `GET /ai/usage/overview?days=7`（`ai:model:list`）、`POST /ai/preference`（`ai:chat:use`） |
| 契约扩展 | `AiChatReply`+`modelKey`/`degradedFrom`、`AiChatStreamChunk`+`modelKey`/`degradedFrom`、`AiRuntimeInfo`+`userDefaultModelKey`、`SysAiModelVo/Bo`+`fallbackModelKey`/`dailyQuota` |
| 前端 | 抽屉「治理策略」分组（配额/降级）、列表两列、工具栏「用量统计」弹窗、对话页降级 Tag + 偏好记忆 |
| 单测 | `AiModelTests`（降级自环/清除/夹取/目标存在且启用/改标识与删除清理降级链）、`AiTests`（用量成功/失败/流式、配额拒绝与放行、非流式与流式首帧前降级、已产出不降级）、`AiUsageStoreTests`（sqlite：真实映射列名、隔离用户/模型、昨日不计入今日） |
| 契约基线 | `permissions.baseline.json` 仅多 `AiChatController.SavePreference`、`AiUsageController.Overview`（复用既有权限码，**无新增权限码**）；`openapi.baseline.json` 多 2 个路径与相关 schema 字段 |
| 未做（不在本方案范围） | `sys_ai_session`/`sys_ai_message` 会话持久化与历史列表 |


> 已修（原"非本次引入"的偶发）：`RuoYi.UnitTests.SnowflakeIdTests.单实例生成应单调递增` 曾与并行集合里经 DI 构建 FreeSql 的用例竞争
> 进程级 `SnowflakeId.Initialize()`，偶发不单调。已在 `SnowflakeIdCollection` 上标 `DisableParallelization = true`
> （该集合不与任何其它集合并行），连跑 4 次全绿；代价是全量单测多 1~2 秒。
> 已知遗留（**非本次引入**）：`pnpm lint` 在 `views/_core/oauth-common.tsx`、`views/system/dict/data/data.ts`、`views/system/user/data.tsx`、
> `views/tool/gen/table-import-modal.vue`、`views/workflow/processDefinition/design.vue` 等既有文件报 36 处 error（imports 排序/non-null 断言）。

### 验收标准（DoD）

1. 管理员在「AI 模型配置」新增两个模型并分别设默认，对话页下拉即时反映；无需重启、无需改文件。
2. 切换模型后首帧返回新 `sessionId`，旧上下文不串味；`/ai/config` 的 `defaultModelKey`/`models` 与实际调用一致。
3. 停用默认模型、删除默认模型均被拒绝并给出可执行提示。
4. `api_key` 在数据库为 `ENC_` 前缀密文，接口返回掩码，操作日志无明文（sqlite 单测 + 手工抽查各一次）。
5. 多实例：A 节点改默认后 B 节点 ≤60 秒生效（广播可达时立即生效）；Redis 未配置时功能不受影响（仅 TTL 生效）。
6. 表为空时 `/ai/config` 返回 `enabled=false` + `models=[]`，页面引导"请联系管理员启用模型"（不再出现 `Ai:ApiKey` 等术语）。
7. 全部后端测试套件与前端 `lint`/`typecheck`/`test:unit` 绿；`permissions.baseline.json` diff 仅含预期新增。

P3 追加验收：

8. 每轮对话在 `sys_ai_usage` 落**一行**（`model_key` 为实际服务模型）；失败/中断也落行且 `success=false`；配置错误与配额拒绝不落行。
9. 把某模型 `daily_quota` 设为 1，同一用户第二次对话被拒绝并提示上限；`0` 时不限制。
10. 给 A 配 `fallback_model_key=B` 后断开 A（或填错 A 的端点）：回复仍成功，前端显示"已降级至 B（原 A 不可用）"；A 已产出内容后中途失败**不**换模型。
11. 用户在对话页切换模型后刷新页面，下拉仍停在刚选的模型；把该模型停用后刷新，自动回落系统默认且不报错。
12. 「用量统计」弹窗能按 7/30/90 天看到调用数/成功率/降级次数与按模型明细。

---

## 13. 风险登记册

| 编号 | 风险 | 影响 | 对策 |
| --- | --- | --- | --- |
| R1 | 密钥入库扩大泄露面（备份、只读账号） | 高 | 列加密 + 仅超管权限 + 永不回明文 + 审计排除字段；生产强制 `Encryption:Enabled=true` |
| R2 | 多实例缓存漂移导致"切了没生效" | 高 | 60 秒 TTL + 广播失效（尽力而为）+ 页面显示默认模型便于自查 |
| R3 | 模型能力差异（工具调用/上下文）导致行为突变 | 中 | `supports_tools` 降级 + `max_context_messages` 只能收敛 + 切换即新会话 |
| R4 | 成本失控（用户选高价模型） | 中 | 管理员准入 + 限流 + **每用户每日配额**（P3 已落地）+ 用量看板归因 |
| R5 | **加密 AOP 静默失效**（`.Set()` 不触发 + Encryption 默认关闭） | **高** | 仓储强制实体更新 + sqlite 单测门禁 + 启动 Warning（N1，§8.5） |
| R6 | 会话包装结构变更导致历史上下文丢失 | 低 | 未发布，直接换格式；不一致即新建会话，不报错 |
| R7 | 契约基线重生成放过路由删除 | 中 | 审查 `permissions.baseline.json` / `openapi.baseline.json` diff；`OpenApiContractTests` 硬断言仍在 |
| R8 | 广播订阅在无 Redis 环境拖垮启动 | 中 | 订阅放 `IHostedService` 且全程 try-catch；失败只打日志（N3） |
| R9 | 模型行被误删后前端仍缓存旧 `modelKey` | 低 | 解析失败返回"所选模型不可用，请刷新页面后重选" |

---

## 14. 实施顺序（提交切分）

1. **提交 1**：`SysAiModel` 聚合 + 映射 + 仓储 + 命令/查询 + DTO + Controller + 种子 + 基线（管理端可用，对话未接入）。
2. **提交 2**：Registry + Provider + `MafAiChatClient` + `AiRuntimeInfoProvider` + Probe + 失效服务 + 删键（对话默认走 DB）。
3. **提交 3**：前端管理页 + 对话页下拉 + 文案（P2）。
4. **提交 4（P3）**：`sys_ai_usage` + `sys_ai_user_pref` + `daily_quota`/`fallback_model_key` + 用量看板 + 偏好端点 + 降级链路。

每个提交独立通过：`dotnet build` → `RuoYi.ArchTests` → `RuoYi.ContractTests` → `RuoYi.UnitTests` → 前端 `lint`/`typecheck`/`test:unit`。

---

## 15. P3 治理增强（实现口径，2026-11-22 落地）

### 15.1 用量归因（`sys_ai_usage`）

| 项 | 口径 |
| --- | --- |
| 粒度 | **一次用户请求一行**（不是逐 token/逐增量）。同一轮里 MAF 可能调用模型多次（多智能体规划+回答、工具回环），但对外是一次请求 |
| 记为哪一行 | 只有"**触达模型**"的请求才写：配置错误（缺密钥/模型不可用）与配额拒绝**不写**（否则拒绝会持续累加，用户当天被自己越锁越死） |
| `model_key` / `degraded_from` | 分别记**实际服务**模型与**降级来源**；未降级时 `degraded_from=NULL` |
| token | 非流式汇总 `AgentResponse` 各消息的 `UsageContent`；流式汇总各增量。上游不回传则 0（不估算） |
| 耗时 | 整轮（含工具调用与降级重投） |
| 失败/取消 | 上游失败记 `success=false`；客户端 abort 也记 `success=false`（真实消耗过上游配额，不能漏计） |
| 写失败 | 只告警，绝不影响已生成的回复 |

看板：`GET /ai/usage/overview?days=7`（权限复用 `ai:model:list`），返回总调用/成功率/失败/降级次数/平均耗时 + 按模型分组；聚合在数据库侧完成，不用方言相关的条件聚合。

### 15.2 配额（`daily_quota`）

- 维度：**每用户 · 每模型 · 每日**次数（`0` = 不限）；计数来自 `sys_ai_usage` 当日行数（`(user_id, model_key, create_time)` 索引）。
- 日界取 `Display:TimeZone`（与导出/调度同源），不是 UTC 日界——否则 UTC+8 用户的"今天"会错位 8 小时。
- 超限返回 `ServiceException`（文案给出上限与替代动作），**不降级**：配额是确定性拒绝，静默换模型只会让人更困惑。
- 降级到 fallback 时对 fallback **重新校验配额**（两个模型各自计数）。

### 15.3 用户默认偏好（`sys_ai_user_pref`）

- 保存：`POST /ai/preference { modelKey }`（`ai:chat:use`）；模型必须存在且启用；空值 = 清除偏好。
- 读取：`/ai/config.userDefaultModelKey`；**悬空（已停用/删除）或读失败返回 null**，前端回落系统默认——偏好问题不能让对话页变报错页。
- 前端：初始选中顺序 = 用户偏好 > 系统默认 > 首个启用项；切换模型成功后静默保存（失败不影响本轮对话）。

### 15.4 降级链（`fallback_model_key`）

**答 v1.0 遗留问题**："降级会让用户拿到和所选不同的模型是否可接受" → **可接受，但必须显式可见**：响应/每个 SSE 帧都带 `modelKey` + `degradedFrom`，页面显示"已降级至 X（原 Y 不可用）"。

| 约束 | 说明 |
| --- | --- |
| 触发时机 | **只在"首字节前"**：非流式=整个调用失败；流式=`RunStreamingAsync` 的第一个增量之前失败。已下发增量后失败**不换模型**（避免"半句话换人"） |
| 失败类型 | 只覆盖**调用阶段**（连接/超时/上游 5xx/鉴权）；配置阶段（缺密钥/端点非法）直报，不掩盖配置问题 |
| 深度 | **单层**：A→B 失败即失败，不递归（因此 A→B→A 的环也不会无限重试） |
| 目标可用性 | 目标必须存在且启用（运行时 `FindAsync` 返回 null 即视为"没有降级链"，只告警） |
| 生命周期 | 改标识/删除模型时同事务清理指向它的降级链，避免悬空配置 |
| 会话 | 降级后按 fallback 的 `model_key` 装载会话：与主模型快照不一致即新建上下文（不会串味），沿用同一 `sessionId` |

### 15.5 前端

- 模型抽屉：「治理策略」分组新增 **每日配额**（InputNumber）与 **降级模型**（Select，候选为其它已启用模型）。
- 模型列表：新增「降级模型」「每日配额」两列。
- 模型列表工具栏：「用量统计」→ 弹窗（近 7/30/90 天）：总量卡 + 按模型明细表。
- 对话页：顶部降级 Tag；切换模型即保存偏好。

---

## 16. 附录：关键接口签名

```csharp
// RuoYi.Application/Ai/Ports/IAiModelRegistry.cs
public interface IAiModelRegistry
{
    /// <summary>解析本次对话使用的模型（modelKey 为空取默认；不可用抛业务异常，不静默回落）</summary>
    Task<AiModelDescriptor> ResolveAsync(string? modelKey, CancellationToken ct = default);

    /// <summary>当前可选的启用模型（供 /ai/config）</summary>
    Task<IReadOnlyList<AiModelDescriptor>> ListEnabledAsync(CancellationToken ct = default);

    /// <summary>本机快照失效 + 广播其它节点（广播失败仅告警）</summary>
    void Invalidate();
}

public sealed record AiModelDescriptor(
    long Id, string ModelKey, string DisplayName, string? Provider,
    string BaseUrl, string ModelName, string? ApiKey, int TimeoutSeconds,
    int MaxContextMessages, string? SystemPrompt, bool SupportsTools, bool IsDefault);
```

```csharp
// RuoYi.Infrastructure/Ai/OpenAiChatClientProvider.cs
public interface IAiChatClientProvider
{
    IChatClient GetClient(AiModelDescriptor model);

    /// <summary>释放某个模型的缓存连接（模型停用/删除时调用）</summary>
    void Release(string modelKey);
}
```

```csharp
// RuoYi.Api.Contracts/Ai/AiDtos.cs
public interface IAiModelProbe
{
    /// <summary>连通性测试：一次最小调用，返回耗时与上游错误摘要（仅管理员可见）</summary>
    Task<AiModelTestResult> TestAsync(long id, CancellationToken ct = default);
}

public sealed record AiModelTestResult(bool Success, long LatencyMs, string? Message);
```

---

## 17. 与既有文档的关系

- `docs/ai-maf-integration.md`：§4 配置表删除 `BaseUrl`/`ApiKey`/`Model` 并指向 `sys_ai_model`；§5.3 能力表补"多模型选择（`/ai/model`）"。
- 与调度/AI 助手相关的历史方案文档已并入本方案与 `ai-maf-integration.md`，不再单独维护。
- `AGENTS.md`：不新增模块工程、不新增配置键（只删键）、不写 DDL 脚本，符合现有硬约束。
