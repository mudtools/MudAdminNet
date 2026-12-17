# AI 用量配额功能完善方案

| 项 | 内容 |
|---|---|
| 文档版本 | v1.1 |
| 状态 | 已归档：额度配置部分（用户/部门单主体、枚举来源）已被 `Token额度按角色分配与策略化方案.md` v2.0 取代并实施，本方案仅保留用量归因、看板与掩码等仍有效的结论 |
| 适用代码 | `backend/framework/MudAdmin.Domain/System/SysAiModel.cs`、`SysAiUsage.cs`、`SysAiQuota.cs`【新增】、`backend/framework/MudAdmin.Api.Contracts/Ai/**`、`backend/framework/MudAdmin.Application/Ai/**`、`backend/framework/MudAdmin.Ai/Quota/**`、`Chat/MafAiChatClient.cs`、`Retrieval/**`、`backend/hosts/MudAdmin.Api/Controllers/Ai/**`、`backend/framework/MudAdmin.Seeding/InstallSeedData.cs`、`frontend/admin/src/views/ai/**`、`frontend/admin/src/api/ai/**`、`frontend/packages/contracts/src/ai/**` |
| 依据 | 配额链路通读审查（`IAiQuotaReserver` / `AiQuotaReserver` / `MafAiChatClient.ReserveQuotaAsync` / Rerank·抽取·转录消费点 / `sys_ai_usage` / 用量看板）；`docs/需求说明-05-AI.md` FR-7；用户三项决策（部门额度取模式 A、token 维度、非对话不限额） |
| 交付定义 | 后端 `./tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿（动了构建产物再跑 `pnpm gate`）；ArchTests / ContractTests 不回退；`docs/需求说明-05-AI.md` FR-7 同步更新 |

---

## 0. 结论摘要

1. **需求成立**：现状只有「模型级、每用户每日调用次数、默认 0=不限」，既不能按部门/用户差异化，也没有 token 维度，成本确实不可控。
2. **三项决策已固化**：部门额度取模式 A（各自默认值，非共享池）；token 维度纳入；非对话链路（索引/检索/记忆）不做限额。
3. **对「是否只做 token 维度」的评估结论：不建议。** 保留「次数 + token」双维度，理由见 §2.2；两者相互独立配置、任一超限即拒绝，管理成本可控。
4. **核心设计**：额度 = 「目标（用户 / 部门 / 模型）× 模型（具体 / 通配）」上的 `{每日次数上限, 每日 token 上限}`；解析按 **用户级 > 部门级（沿部门树就近）> 模型级默认** 取值；计数始终按用户个人（部门额度只是上限来源，不是共享池）。
5. **token 记账策略**：输入 token 调用前精确预扣（复用既有 tokenizer），输出 token 调用成功后按上游实返追加，失败/零产出归还输入部分。单次调用最多超出「一次输出 token」的量，产品可接受（§5.2）。

---

## 1. 需求背景与问题陈述

### 1.1 用户诉求

> 当前项目已有 AI 用量分析功能，但缺失 AI 用量额度管理功能，不能为部门、用户配置 LLM 用量，用户可以无限制地使用。

### 1.2 现状能力盘点

| 能力 | 现状 | 证据 |
|---|---|---|
| 配额机制 | **模型级**「每用户每日调用次数上限」`SysAiModel.DailyQuota`，0=不限（**默认不限**），仅管理端模型页可配 | `SysAiModel.cs`；`ai-model-drawer.vue` |
| 原子预扣 | 已实现 Redis INCR 预扣 + 失败归还，按 `用户 × 模型 × 展示时区日` 计数 | `MudAdmin.Ai/Quota/AiQuotaReserver.cs` |
| 计量维度 | 仅调用次数；`sys_ai_usage` 已记录 `InputTokens`/`OutputTokens` 但**不参与任何管控** | `SysAiUsage.cs` |
| 配额消费点 | ① 聊天链路 `MafAiChatClient.ReserveQuotaAsync`（超限抛 `QuotaExceeded`，不降级）；② Rerank / 元数据抽取 / 视觉转录（超限跳过该步骤） | `MafAiChatClient.cs:1393`；`OpenAiRerankClient.cs`；`MetadataExtractor.cs`；`KnowledgeVisionTranscriber.cs` |
| 用量看板 | 仅「模型 + 场景」汇总 + 下钻明细，无用户 / 部门维度 | `usage/index.vue`；`AiDtos.cs:268-288` |
| 登录态 | `ICurrentUser.DeptId` 已携带部门 ID；`SysDept.Ancestors` 祖级列表可用 | `ICurrentUser.cs:22`；`SysDept.cs:31` |
| token 计数 | `IAiTokenCounter` / `TokenCounter` 已存在，与知识分块、上下文用量同口径 | `MudAdmin.Ai/Usage/AiTokenCounter.cs` |

### 1.3 差距结论

- **粒度差距**：全用户共享模型级一个值，无法做到「部门统一管控 + 用户个例调整」。
- **维度差距**：只有次数，无法表达成本主体（token），长上下文对话与短问答同为 1 次，成本可能差 50~100 倍。
- **可见性差距**：看板只能看「模型花了多少」，回答不了「谁花的、哪个部门花的、是否触顶」。
- **默认漏洞**：`DailyQuota` 默认 0 = 不限，若不主动配置则任何人无限用。

---

## 2. 决策记录

### 2.1 已确认决策

| 编号 | 决策 | 影响 |
|---|---|---|
| D-1 | 部门额度取**模式 A（各自默认值）**：部门额度是该部门成员的默认上限，部门下每个用户各自计数、各自享用，**不做部门共享池** | 计数键保持 `用户 × 模型 × 日` 不变；部门只参与「上限值解析」，实现复杂度显著降低 |
| D-2 | 纳入 token 维度（详见 §2.2 评估） | 新增每日 token 上限；引入输入预扣 / 输出实记策略 |
| D-3 | 非对话场景（Scene = index / retrieval / memory）**不做限额** | 删除 Rerank / 元数据抽取 / 视觉转录的配额检查与相关测试；这些调用继续记 `sys_ai_usage`（归因口径不变） |
| D-4 | 项目未发布，一步到位重构，不保留旧字段语义与迁移 | `DailyQuota` 直接拆分/改名；旧测试直接改写 |

### 2.2 评估：能否「只做 token 维度」？

**结论：不建议，保留「次数 + token」双维度。** 理由如下：

| # | 只做 token 的硬伤 | 说明 |
|---|---|---|
| 1 | **输出 token 不可预知，无法精确前置硬拦** | 输出 token 要等响应结束才知道。纯 token 方案要么「调用后累加」（一次超长响应可直接击穿上限，拦截滞后），要么「预估预扣 + 修正差额」（引入多退少补的并发一致性负担）。次数是调用前可原子判定的硬闸 |
| 2 | **防高频滥用只能靠次数** | 高频短请求 token 消耗极低，但会打爆上游 RPM / 并发额度；只有次数维度能拦住这类滥用 |
| 3 | **成本口径与速率口径是两件事** | token 对应「花了多少钱」，次数对应「调了多少回」；合并成一个维度必然互相妥协 |
| 4 | **边际成本低** | 次数预扣机制已上线且稳定，重构为统一额度服务时天然复用同一套 Redis 计数器；删掉反而重写 |

**落地形态**：`{每日次数上限, 每日 token 上限}` 两个独立字段，任一超限即拒绝（AND 语义）。管理员可以只配其中一个（另一个填 0 = 不限），等效于「只用 token」或「只用次数」，但平台能力不缺失。

---

## 3. 事实基线与硬约束

| 编号 | 事实 | 证据 |
|---|---|---|
| F-1 | 配额预扣端口签名 `TryReserveAsync(userId, modelKey, dailyQuota, ct)`，0/负数不限；失败/零产出由调用方 `ReleaseAsync` 归还 | `Application/Ai/Ports/IAiQuotaReserver.cs` |
| F-2 | Redis 计数键 `用户 × 模型 × 展示时区日`，日界与 key 过期跟随平台展示时区 | `AiQuotaReserver.cs` |
| F-3 | 聊天链路超限抛 `AiChatErrorCodes.QuotaExceeded`，确定性拒绝、不走降级（降级重投时先归还再重扣） | `MafAiChatClient.cs:1391-1408` |
| F-4 | 非对话消费点对配额的态度是「不足则跳过该步骤」，不阻断业务 | `OpenAiRerankClient.cs:67-75`；`MetadataExtractor.cs:52-57`；`KnowledgeVisionTranscriber.cs:69-74` |
| F-5 | `sys_ai_usage` 已有 `UserId`，**无 DeptId**；看板聚合维度仅模型+场景 | `SysAiUsage.cs`；`AiUsageQueries.cs` |
| F-6 | 场景常量 `AiUsageScenes`：`chat` / `index` / `retrieval` / `memory` | `Api.Contracts/Ai/AiUsageScenes.cs` |
| F-7 | 登录态携带 `UserId` / `DeptId`；部门有 `Ancestors` 祖级列表（逗号分隔，根为 0） | `ICurrentUser.cs`；`SysDept.cs:31` |
| F-8 | token 计数已具备（`IAiTokenCounter.Count` / `CharsToTokens`），与分块、上下文用量同口径 | `AiTokenCounter.cs` |
| F-9 | 分层门禁：Application 只可引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions；查询实现只能放 `*ReadModels`；核心程序集禁引 `Modules.*` | `backend/AGENTS.md` §分层 / §CQRS；`InfrastructureBoundaryTests` |
| F-10 | 时间硬约束：禁 `DateTime.Now/Today/DateTimeOffset.Now`，注入 `TimeProvider` | ArchTests 源码扫描 |
| F-11 | 种子数据单一来源：菜单/按钮只以 C# 类实例声明于 `InstallSeedData`；新模块菜单 ID ≥ `1761400000000020000` | `AGENTS.md` §6；`SeedDataArchitectureTests` |
| F-12 | 新增控制器必须落入 OpenAPI 六分组（auth/system/resource/workflow/document/tool），显式返回 `R<T>`，授权过滤器内禁止抛异常 | `ContractTests`；`AGENTS.md` §4 |
| F-13 | 持久化：实体映射显式声明（`EntityMappings.*.cs`）；Update/Delete 必须叠 `ApplyDataPermissionAsync`；分页排序经 `OrderByMapper` 白名单 | `AGENTS.md` §4 |
| F-14 | 前端请求只走 `@mud/core` 的 `runtime.http`；接口模块放各端 `src/api/`；共享包禁读 `import.meta.env`、禁用 `@/` 别名 | `AGENTS.md` §5；`pnpm check:boundaries` |
| F-15 | 日志只用 `[LoggerMessage]` 源生成；JSON 一律 `JsonDefaults.Web`；常量/枚举 PascalCase | ArchTests |
| F-16 | 模型清单变更已有「缓存失效广播 + TTL 兜底」范式可复用（FR-5.5） | `MudAdmin.Ai/Models/AiModelRegistry.cs` |

---

## 4. 目标与非目标

### 4.1 目标

1. 建立**三层额度模型**：用户级覆盖 > 部门级（沿部门树就近）> 模型级默认。
2. 额度包含**双维度**：每日调用次数、每日 token 数；任一超限即拒绝。
3. 提供管理端「额度管理」页：按用户 / 按部门配置，支持批量默认下发。
4. 用量看板支持**按用户 / 按部门**聚合与下钻，支撑成本中心核算。
5. 非对话链路解除限额（D-3），消除「索引被配额卡掉」的隐性故障。
6. 堵住「默认不限」漏洞：模型级默认值要求显式设定并纳入检查。

### 4.2 非目标（本期不做）

- 部门**共享池**（模式 B）：不做合计计数、不做子树消耗归集（D-1 已否决）。
- **金额/费用**维度：需先建模型单价表，且 token 已能近似成本，暂不做。
- 周/月周期额度：仅自然日维度（与现有计数键、FR-7.1 口径一致）。
- 配额预警通知（站内信/邮件）：先看板与触顶数据，二期再议。
- 用户自助申请提额流程：一期只做管理端配置。

---

## 5. 总体设计

### 5.1 额度模型

额度记录 = `(目标类型, 目标ID, 模型键)` → `{每日次数上限, 每日 token 上限}`。

- **目标类型**：`User` / `Dept`；**模型键**：具体模型标识，或 `null` 表示该目标的**全部模型通配**。
- **上限语义**：0 = 不限（沿用现有口径）；两个维度独立判定，任一超限即拒绝。
- **三层解析优先级**（对某用户 U、某模型 M）：

```
① 用户级·具体模型   TargetType=User, TargetId=U, ModelKey=M
② 用户级·通配       TargetType=User, TargetId=U, ModelKey=null
③ 部门级·具体模型   沿 U 的部门链（主部门 → 祖先，就近优先）命中的第一个 TargetType=Dept, ModelKey=M
④ 部门级·通配       同一条部门链上命中的第一个 TargetType=Dept, ModelKey=null
⑤ 模型级默认       sys_ai_model.DailyCallLimit / DailyTokenLimit
```

- 同层内「具体模型」优先于「通配」；部门链按 `SysDept.Ancestors`（从近到远）逐层查找，命中即停。
- 用户主部门取登录态 `ICurrentUser.DeptId`；部门链查询走部门缓存（复用现有部门读取设施，避免每次回查）。

> 设计说明（架构取舍）：保留「具体 / 通配」两档是为了支持「贵模型限额低、便宜模型限额高」的真实运营场景；若只做通配，配置粒度将无法表达模型间成本差异。解析矩阵共 5 档，逻辑收敛在一个解析器内，不分散。

### 5.2 计量维度与 token 记账策略（核心）

**计数载体**：Redis，按维度分键，均按「用户 × 模型 × 展示时区日」切分（沿用 F-2 时区口径），TTL 两天，次日自动过期重置：

- 次数键：`ai:quota:{userId}:{modelKey}:{day}`（沿用现有键名，语义不变）
- token 键：`ai:quota:t:{userId}:{modelKey}:{day}`（新增，避免与次数键 `INCR`/`INCRBY` 混用语义）

| 维度 | 调用前 | 调用后 | 失败/零产出 |
|---|---|---|---|
| 次数 | INCR 预扣 +1 | 不动 | 归还 -1 |
| token（输入部分） | 用 tokenizer 计算「实际装配后 messages」的输入 token，INCRBY 预扣 | 不动 | 归还（减去输入部分） |
| token（输出部分） | 不预扣（不可预知） | 按上游实返输出 token 追加 INCRBY | 不记 |

- **超限判定**（调用前）：`已用次数 + 1 > 次数上限` 或 `已用 token + 本次输入 token > token 上限` → 拒绝（`QuotaExceeded`，不降级）。
- **流式口径**：用户中止 / 中途断开但已有增量内容 → 视为成功，输出按已产出实际值记；零产出 → 归还输入部分（与 FR-2.3 写入时机一致）。
- **误差边界**：单次调用实际消耗最多超出上限「一次输出 token」的量（输出不可预知所致）。这是刻意的取舍——换取无修正事务、无并发一致性负担；验收按「超出量 ≤ 单次输出上限」度量（§14）。
- **token 口径**：输入 = 真实发送给模型的消息（含历史裁剪/知识注入/系统提示词）经 `IAiTokenCounter.Count` 计数；输出 = 上游 usage 返回值（无 usage 返回时按 0 处理，与 `sys_ai_usage` 口径一致）。

### 5.3 解析流程

```
聊天请求（用户 U，模型 M）
  └─ AiQuotaResolver.ResolveAsync(U, M)
       ├─ 查缓存：key = quota:{U}:{M}（TTL 短 + 失效广播，复用 F-16 范式）
       ├─ 未命中 → 查库：用户级(具体→通配) → 部门链(具体→通配) → 模型默认
       └─ 返回 AiQuotaLimit { CallLimit, TokenLimit, Source }
  └─ AiQuotaReserver.TryReserveAsync(U, M, limit, inputTokens)
       ├─ 次数/token 任一不足 → false → 抛 QuotaExceeded（文案含维度与剩余）
       └─ 成功 → 占用（次数+1，token += 输入）
  └─ 模型调用（含降级重投：归还旧模型占用 → 重新解析预扣新模型）
  └─ 结束：成功 → 追加输出 token；失败/零产出 → 归还次数与输入 token
```

### 5.4 生效范围

| 链路 | Scene | 是否限额 | 说明 |
|---|---|---|---|
| 对话（含智能体、子轮、会话内嵌调用） | chat | **限额** | 本方案唯一管控面 |
| 知识库索引（增强/抽取/转录/向量化） | index | 不限 | 移除既有配额检查（D-3） |
| 检索（召回向量化/查询扩展/重排） | retrieval | 不限 | 移除既有配额检查（D-3） |
| 长期记忆向量化 | memory | 不限 | 移除既有配额检查（D-3） |

> 非对话配额消费点共 **6 处**（评审补全，原方案漏列 3 处）：`OpenAiRerankClient`、`MetadataExtractor`、`KnowledgeVisionTranscriber`、`KnowledgeQueryExpander`、`ChunkEnhancer`、`DocumentRegionDescriber`。全部移除后不得残留任何 `IAiQuotaReserver` 注入与「配额不足」降级文案。

> 「计量归计量，配额归配额」：所有链路的 `sys_ai_usage` 落行口径不变（FR-7.4），只是非对话链路不再查/占额度。

---

## 6. 数据模型设计

### 6.1 新增实体 `sys_ai_quota`（额度配置）

| 字段 | 类型 | 说明 |
|---|---|---|
| Id | long | 主键（雪花） |
| TargetType | string(16) | `User` / `Dept` |
| TargetId | long | 用户 ID 或部门 ID |
| ModelKey | string? | 具体模型标识；null = 全部模型通配 |
| DailyCallLimit | int | 每日调用次数上限；0 = 不限 |
| DailyTokenLimit | int | 每日 token 上限；0 = 不限 |
| Remark | string? | 备注（如「2026 事业部预算」） |
| 审计字段 | — | 继承 `AuditableEntity`（创建/更新人、时间） |

- 唯一索引：`(TargetType, TargetId, ModelKey)`（`ModelKey` 为 null 时由数据库唯一索引语义保证，SQL 侧需确认 NULL 行为，实现上用「空串」存储通配以规避 NULL 唯一性歧义）。
- 约束：`DailyCallLimit`、`DailyTokenLimit` 至少一个 > 0（用例层校验，禁止全 0 的无效配置）。
- 归属 `MudAdmin.Domain.System`，映射登记于 `EntityMappings.System.cs`（漏配启动即失败）。

### 6.2 `sys_ai_model` 改造

| 变更 | 说明 |
|---|---|
| `DailyQuota` → `DailyCallLimit` | 改名明确语义；0 = 不限（模型级默认） |
| 新增 `DailyTokenLimit` | 模型级默认 token 上限；0 = 不限 |
| 约束 | 仅对 Chat 模型生效（非 Chat 模型前端隐藏该组字段，服务端忽略） |

### 6.3 `sys_ai_usage` 改造

| 变更 | 说明 |
|---|---|
| 新增 `DeptId` | 调用发生时的用户部门快照（后台任务无用户时为 null），供看板按部门聚合、保证历史口径不随部门调动漂移 |
| 其余不变 | `UserId` / `ModelKey` / `Scene` / tokens / `Success` 等保持 |

---

## 7. 后端架构与代码落点

### 7.1 代码落点清单

```
Api.Contracts（契约层）
├── Ai/AiQuotaDtos.cs                 【新增】额度配置 BO/VO、我的额度 VO、解析结果 DTO
└── Ai/AiUsageDtos.cs                 【修改】总览支持用户/部门维度条目

Domain（领域层）
├── System/SysAiQuota.cs              【新增】额度配置实体（含 Create 工厂与校验）
├── System/SysAiModel.cs              【修改】DailyQuota → DailyCallLimit，新增 DailyTokenLimit
└── System/SysAiUsage.cs              【修改】新增 DeptId 快照

Persistence.FreeSql
└── EntityMappings.System.cs          【修改】三处映射登记

Application（应用层，只依赖 Contracts）
├── Ai/Ports/IAiQuotaResolver.cs      【新增】额度解析端口（ResolveAsync）
├── Ai/Ports/IAiQuotaStore.cs         【新增】额度配置读取端口（用户/部门/通配三档查询，实现入 Persistence.FreeSql）
├── Ai/Ports/IAiQuotaReserver.cs      【修改】双维度预扣 / 追加输出 / 归还
├── Ai/AiQuotaCommands.cs             【新增】新增/修改/删除命令（ITransactionalCommand）
├── Ai/AiQuotaQueries.cs              【新增】分页/详情/我的额度查询
├── Ai/AiQuotaCommandHandler.cs       【新增】命令处理器（OperLog、审计、ApplyDataPermission）
└── Ai/ReadModels/AiQuotaQueryHandler.cs 【新增】查询处理器（落 *ReadModels，白名单排序）

Persistence.FreeSql
└── ReadModels/Ai/AiQuotaStore.cs     【新增】IAiQuotaStore 实现（额度表读取 + 模型默认值聚合）

MudAdmin.Ai（AI 适配层，实现端口）
├── Quota/AiQuotaResolver.cs          【新增】解析实现（缓存 + 失效广播 + 部门链查找；经 IAiQuotaStore 读库，不直连 ORM）
├── Quota/AiQuotaReserver.cs          【修改】双维度记账
├── Chat/MafAiChatClient.cs           【修改】预扣改用 resolver；新增输出实记；文案带维度
├── Models/OpenAiRerankClient.cs      【修改】移除配额检查
├── Retrieval/MetadataExtractor.cs    【修改】移除配额检查
└── Retrieval/KnowledgeVisionTranscriber.cs 【修改】移除配额检查

Hosts/MudAdmin.Api
└── Controllers/Ai/AiQuotaController.cs 【新增】管理端 CRUD（OpenAPI 归 tool 组，R<T>，OperLog）

Seeding
└── InstallSeedData.cs                【修改】额度管理菜单 + 按钮权限
```

### 7.2 聊天链路改造要点（`MafAiChatClient`）

1. `ReserveQuotaAsync` 改为：`resolver.ResolveAsync(user.Id, model.ModelKey)` → `reserver.TryReserveAsync(user.Id, model.ModelKey, limit, inputTokens)`。
2. 新增输入 token 计算：在装配完成、调用前，对实际 messages 调 `IAiTokenCounter.Count`（一次性求和，不做中间缓存以免与装配漂移）。
3. 调用结束：成功 → `reserver.RecordOutputAsync(user, model, outputTokens)`；失败/零产出 → 既有 `ReleaseReservedAsync`（语义扩展为「归还次数 + 输入 token」）。
4. 降级重投：先归还旧模型，再对新模型重新解析 + 预扣（现有「归还—重投」结构不变）。
5. 错误文案：区分「次数今日已达上限（N 次）」与「token 今日已达上限（X）」，可操作（明天再试 / 切换其他模型 / 联系管理员）。
6. 子轮/子智能体调用：沿用同一用户维度（不另立计数主体），`ParentTurnId/Depth` 归因口径不变。

### 7.3 非对话链路清理（D-3）

- 删除 `OpenAiRerankClient` / `MetadataExtractor` / `KnowledgeVisionTranscriber` 中的 `TryReserveAsync` 分支及降级提示语，恢复为「无条件执行」。
- 删除对应单测（如 `RerankQuotaTests`），避免保留与新模型冲突的断言。
- `sys_ai_usage` 在这些链路照写（Scene 不变），保证成本归因完整。

### 7.4 管理端 CQRS 与控制器

- 命令：`CreateAiQuotaCommand` / `UpdateAiQuotaCommand` / `DeleteAiQuotaCommand`，均标 `ITransactionalCommand`（不标会静默无事务）。
- 校验：目标存在性（用户 / 部门）、模型键存在且为 Chat 模型、双上限至少一个 > 0、同 `(TargetType, TargetId, ModelKey)` 唯一。
- 查询：`GetAiQuotaPageQuery`（分页，支持目标类型 / 关键字过滤）、`GetMyAiQuotaQuery`（业务端「我的额度」，P2）。
- 控制器 `AiQuotaController`：`GET /ai/quota/page`、`GET /ai/quota/{id}`、`POST/PUT/DELETE /ai/quota/{id}`；权限码 `ai:quota:list` / `ai:quota:edit`；写操作与业务 GET 均 `[OperLog]`；显式 `R<T>`。
- OpenAPI 分组：`/ai/**` 已被 `resource` 组前缀覆盖（`OpenApiGroupExtensions`），新控制器自动归入，**无需改分组定义**。原 v1.0 写“归入 tool”有误（`tool` 组前缀是 `/tool`）；只需保证 `resource` 组前缀 `/ai` 不被移除。

### 7.5 缓存与多实例

- 解析结果缓存：key `quota:{userId}:{modelKey}`，短 TTL；额度配置变更后经 `CacheInvalidationBus` 广播失效（复用 F-16 模型清单范式）。
- 计数仍在 Redis 原子操作，多实例天然一致；缓存不可用时回退直查 DB（解析结果与计数解耦，缓存故障不阻断对话）。

### 7.6 用量归因 DeptId 快照

- 写 `sys_ai_usage` 时从登录态取 `DeptId` 一并落库（后台任务为 null）。
- 历史行不迁移（项目未发布，无历史数据）。
- 看板按部门聚合一律基于快照，**不实时 join 用户当前部门**。

---

## 8. 管理端前端方案

### 8.1 新增「额度管理」页（`admin/src/views/ai/quota/`）

- 菜单位置：AI 目录下（与「用量分析」相邻，排序置于其后），路由 `ai/quota/index`。
- 双 Tab：
  - **按用户**：表格列 = 用户昵称 / 账号 / 部门 / 模型 / 每日次数 / 每日 token / 状态 / 操作；顶部筛选（部门树选择 + 用户关键字 + 模型）。
  - **按部门**：表格列 = 部门 / 模型 / 每日次数 / 每日 token / 覆盖人数（该部门在职人数，辅助决策）/ 操作。
- 抽屉表单：目标选择（用户选择器 / 部门树选择器）→ 模型选择（Chat 模型下拉 + 「全部模型」选项）→ 次数上限 / token 上限（0 = 不限，联动校验至少一项 > 0）→ 备注。
- 交互细节：
  - 模型管理页的模型卡片/抽屉同步改造：`dailyQuota` → `每日次数上限` + `每日 token 上限`（仅 Chat 模型显示）。
  - 支持「按部门批量下发」：保存部门级配置即对该部门全部成员生效（仅作默认值，不逐人生成记录）。
  - 列表显示「生效来源」标记（用户级 / 部门级 / 模型默认），便于排查「为什么这个用户是这个额度」——建议在行内或悬浮提示中暴露解析来源。

### 8.2 API 模块

- `admin/src/api/ai/quota.ts`：`getAiQuotaPage` / `updateAiQuota` / `createAiQuota` / `deleteAiQuota`（`requestWithAudit`）、`getAiModels` 复用既有模型接口。
- 契约类型入 `packages/contracts/src/ai/`（前后端共享，遵循 AGENTS §5）。

### 8.3 i18n

- 新增 `pages.ai.quota.*` 语言键（zh-CN / zh-TW / en-US），文案中文优先。

---

## 9. 业务端方案（P2，可后置）

- 端点：`GET /ai/quota/my`（权限 `ai:chat:use`），返回当前用户在**当前会话绑定模型**下的 `{callLimit, tokenLimit, usedCalls, usedTokens, remains}`。
- 交互：聊天输入区上方展示「今日剩余：N 次 / X token」轻量提示条；接近上限（≥80%）变色；用尽可能复用 FR-2.11 context-usage 的进度条视觉。
- 三端一致：`@mud/ai` 共享交互组件，APP 同步适配（沿用 FR-1.x 三端一致原则）。
- 若 P2 暂缓，管理端方案不受影响（额度照常生效，仅缺用户侧感知）。

---

## 10. 权限、菜单与种子数据

| 项 | 内容 |
|---|---|
| 菜单 | 「额度管理」，挂 AiDirId 下，排序 9（现为：模型1/提示词2/智能体3/技能4/记忆5/工具6/MCP7/用量8）。**ID 必须小于 `InstallSeedIdRanges.CoreMenuEnd`（`1761400000000020000`，不含）**，取核心段空位：菜单 `1761400000000001680L`、按钮 `1761400000000001681L` / `1761400000000001682L`（现有 AI 按钮占 `...1630~1672`）。原 v1.0 写的 `≥ 1761400000000020000` 属新模块段，会被 `SeedDataArchitectureTests` 拦截。 |
| 按钮 | `ai:quota:list`（查询）、`ai:quota:edit`（新增/修改/删除合并为一个编辑权，与工具授权页 `ai:tool:edit` 风格一致） |
| 声明位置 | `Seeding/InstallSeedData.cs`（C# 类实例，禁止 SQL）；同步 `SeedDiff` 对账 |
| 数据权限 | `sys_ai_quota.TargetId` 为多态外键，无法套标准 `ApplyDataPermissionAsync` 谓词。改为：功能权限（`ai:quota:list/edit`）+ 目标归属存在性用例校验；管理端不做行级数据隔离（额度是全局治理配置） |
| 注释 | 中文、无工单号 / 装饰线（CommentHygiene G-1/G-2） |

---

## 11. 用量看板扩展

- `GET /ai/usage/overview` 增加维度参数 `Dimension`（`model` 默认 / `user` / `dept`）与可选过滤（`UserId` / `DeptId`）。
- `AiUsageItem` 扩展：`UserId` / `UserName` / `DeptId` / `DeptName`（由翻译链路回填，复用 `TranslationTypes`）。
- 前端 `usage/index.vue` 顶部增加维度切换 Segmented；「按用户 / 按部门」Tab 的汇总行下钻复用现有明细弹窗（明细查询同步增加过滤条件）。
- 权限：沿用 `ai:usage:list`，不新增权限码。
- 注意 FR-7.5 既有口径（子调用计 Token 不计次数、父行聚合去重）在新维度下保持不变。

---

## 12. 门禁影响与硬约束核对清单

| 门禁 | 影响与动作 |
|---|---|
| `InfrastructureBoundaryTests` | 端口入 `Application/Ai/Ports`，实现入 `MudAdmin.Ai`；实体在 Domain；控制器在宿主。不越层 |
| ArchTests（CQRS / Query 位置） | 查询实现必须落 `Application/Ai/ReadModels`；Application 内禁 `ISelect` |
| ArchTests（时间） | 日界计算用 `TimeProvider`；禁 `DateTime.Now/Today/DateTimeOffset.Now` |
| ArchTests（JSON / 日志 / 命名） | `JsonDefaults.Web`；`[LoggerMessage]` 源生成 + 宿主类 `partial`；常量 PascalCase |
| `ContractTests` | `/ai/**` 已由 OpenAPI `resource` 组覆盖；显式 `R<T>`；新增端点会触发 OpenAPI 基线 diff，需 `-UpdateBaseline` 重写并复核 |
| `SeedDataArchitectureTests` / `SeedDiff` | 菜单/按钮在 `InstallSeedData` 声明；ID 段合规 |
| `ConfigManifestArchitectureTests` | **不新增配置键**（token 记账策略固定，无需配置） |
| `JsonSerializationArchitectureTests` | long 型 ID 对外字符串（契约层既有约定，DTO 显式转换） |
| 前端边界 | 请求走 `runtime.http`；新页面不放共享包；`pnpm check:boundaries` |
| 单测 | 改写 `AiQuotaReserverTests`；删 `RerankQuotaTests`；新增 `AiQuotaResolverTests`（解析矩阵全档）、命令处理器测试 |

---

## 13. 测试方案

**单元**
- `AiQuotaResolver`：5 档优先级矩阵逐档命中 / 未命中回落 / 部门链就近命中（含跨两级祖先）/ 全未命中走模型默认 / 全 0 视为不限。
- `AiQuotaReserver`：次数超限拒绝、token 输入预扣后超限拒绝、成功后输出实记、失败后归还次数 + 输入 token、归还不为负（重复归还幂等）、跨日键过期。
- `SysAiQuota.Create`：双 0 拒绝、非法 TargetType 拒绝。

**集成**
- 对话链路：配额耗尽后 SSE/非流式返回 `QuotaExceeded` 且不写 `sys_ai_usage`；失败调用不占额度（重试可成功）；降级重投时旧模型占用归还。
- 非对话链路：删除配额后 Rerank/抽取正常执行且照写 `sys_ai_usage`。
- 管理端 CRUD：唯一性冲突、越权删除（数据范围外）拒绝、OperLog 落审计。

**契约 / 回归**
- OpenAPI 分组断言通过；既有 FR-1.8 误差分流文案测试适配新文案。
- `pnpm typecheck` / 边界检查 / 单测全绿；补 `pages.ai.quota.*` 三语键（zh-CN / zh-TW / en-US）。

**补强（评审 R16/R17）**
- resolver 缓存失效与多实例一致性：变更后同 key 不再返回旧值；缓存不可用时直查 DB 且对话不阻断。
- token 误差边界度量：构造 token 上限 = 输入 token 的用例，断言成功调用后实际占用 ≤ 上限 + 单次输出 token（验收第 3 条）。
- 非对话链路解除限额需参数化覆盖 **6 处**消费点（Rerank / MetadataExtractor / KnowledgeVisionTranscriber / KnowledgeQueryExpander / ChunkEnhancer / DocumentRegionDescriber），断言「不注入 IAiQuotaReserver 也能正常执行且照写 sys_ai_usage」。
- DeptId 快照：对话与非对话两条入口均落库正确；后台任务为 null。

---

## 14. 验收标准

1. 用户 / 部门 / 模型三层均可配置双维度额度，解析优先级与 §5.1 一致（可用管理端「生效来源」复核）。
2. 任一维度超限即拒绝，且不降级、不写 `sys_ai_usage`；失败 / 零产出调用不消耗额度。
3. 单次成功调用的 token 超出量 ≤ 该次输出 token 上限（误差边界可度量）。
4. 部门额度为「各自默认值」：同部门两用户互不影响各自计数（A 用满不影响 B）。
5. 非对话链路不再出现「配额不足跳过」行为；其 `sys_ai_usage` 记录完整。
6. 看板可按用户 / 部门聚合，数字与明细可对账（沿用 FR-7.5 对账口径）。
7. 所有硬约束门禁全绿；需求基线 FR-7 同步更新，每条需求可在代码或门禁中找到对应实现。

---

## 15. 里程碑与交付物

| 阶段 | 交付物 |
|---|---|
| **P1 额度内核** | `SysAiQuota` + 模型字段改造；`IAiQuotaResolver`/`IAiQuotaReserver` 重构；聊天链路改造；非对话清理；管理端「额度管理」页 + CRUD + 权限菜单种子；单测改写 |
| **P2 可观测** | `sys_ai_usage.DeptId` 快照；看板用户 / 部门维度（后端聚合 + 前端 Tab）；`GET /ai/quota/my` 与业务端剩余额度提示 |
| **P3 收尾** | FR-7 基线更新；`SeedDiff` 对账；门禁全绿；管理端「生效来源」排查能力强化 |

---

## 16. 风险与对策

| 风险 | 影响 | 对策 |
|---|---|---|
| 输出 token 不可预知导致超限滞后 | 单调用超出上限一次输出量 | 已在 §5.2 明示并接受；验收按误差边界度量；后续如需严格硬拦，再加「预估输出缓冲 + 修正」 |
| 部门链解析导致缓存键爆炸 | 缓存命中率下降 | 缓存 key 仅 `quota:{userId}:{modelKey}`；部门链查询走部门缓存；TTL 短 + 失效广播兜底 |
| 管理员误以为部门额度是共享池 | 预期偏差、配置失真 | 页面文案与提示明确「部门额度为部门内每位成员各自的默认上限」；PRD 验收第 4 条固化 |
| 双 0 无效配置 / 通配唯一性 | 数据脏 | 用例层双 0 拒绝；通配以空串存储规避 NULL 唯一索引歧义；唯一索引覆盖 |
| 非对话链路误删用量归因 | 成本统计缺失 | 仅删配额检查，`sys_ai_usage` 写入路径保持不变，并在测试中显式断言 |
| 模型页字段改造遗漏前端展示 | 配置项不可见 | 卡片 / 抽屉 / 表格列三处同步改造并列入门禁回归 |

---

## 附：关键流程时序图

```mermaid
sequenceDiagram
    participant U as "客户端"
    participant O as "AiChatOrchestration"
    participant R as "AiQuotaResolver"
    participant Q as "AiQuotaReserver"
    participant M as "LLM 模型"

    U->>O: "发起对话（用户U，模型M）"
    O->>O: "装配 messages"
    O->>R: "ResolveAsync(U, M)"
    R-->>O: "Limit{CallLimit, TokenLimit}"
    O->>O: "tokenizer 计算输入 token"
    O->>Q: "TryReserveAsync(U, M, Limit, InputTokens)"
    alt "次数或 token 超限"
        Q-->>O: false
        O-->>U: "QuotaExceeded（含维度与剩余）"
    else "占用成功"
        Q-->>O: true（次数+1，token+=输入）
        O->>M: "调用（含降级链）"
        alt "成功产出"
            M-->>O: "回复 + 输出 token"
            O->>Q: "RecordOutputAsync(OutputTokens)"
            O-->>U: "回复"
        else "失败或零产出"
            M-->>O: "异常"
            O->>Q: "ReleaseAsync（归还次数+输入）"
            O-->>U: "错误分流"
        end
    end
```

---

## 17. 评审结论（v1.1，四视角）

> 评审基于代码事实基线核对（`AiQuotaReserver` / `MafAiChatClient` / 6 处非对话消费点 / `EntityMappings.System.cs` / `InstallSeedIdRanges` / `ApplyDataPermissionAsync`）。下列 R 编号在正文已同步修订。

### 17.1 产品经理视角

- **问题真实性：成立。** 现状仅「模型级 / 每用户每日次数 / 默认 0=不限」，无法按部门差异化、无 token 维度、看板无法回答「谁花的」。
- **必要性：成立。** 三项决策评估正确；§2.2「只做 token 不可行」的四条硬伤（输出不可预知、防高频滥用、成本与速率是两件事、边际成本低）论证充分，保留双维度是最优解。
- **业务完整性缺口**：
  - **R1** 「部门额度 = 部门内每位成员各自的默认上限（非共享池）」必须在页面常驻提示，不能只写在 PRD；否则运营按共享池配置会直接失真。
  - **R2** 需区分「未配置（回落模型默认）」与「配置为 0（不限）」的展示语义，避免误判为“已限制”。
  - **R3** 删非对话限额后索引/检索失去成本闸口，属已接受决策（D-3），但须写入 FR-7 基线与页面说明。
- **最优性**：双维度 + 三层解析是当前能力下的合理解；「具体 / 通配」两档保留合理（表达模型间成本差异），但需在 UI 明确「通配”语义。

### 17.2 系统架构师视角

- **R4（事实性错误，必须改）** §10 菜单 ID 写「取新段 `176140000000002xxx`（≥ `1761400000000020000`）」与代码相悖：`InstallSeedIdRanges.CoreMenuEnd = 1761400000000020000` 为**不含上界**，核心菜单必须小于该值，否则 `SeedDataArchitectureTests` 直接红。已改为核心段空位（见 §10）。
- **R5（漏列）** 非对话配额消费点实际有 **6 处**，原方案只列 3 处。已补 `KnowledgeQueryExpander` / `ChunkEnhancer` / `DocumentRegionDescriber`（§5.4）。若按原清单执行，会残留 3 处旧「次数」语义，形成同一端口两套语义。
- **R6（签名缺失）** `IAiQuotaReserver` 现签名 `(userId, modelKey, dailyQuota)` 只支持次数且返回 `bool`；双维度后必须传 `AiQuotaLimit` + `inputTokens`，并返回携带「超限维度 / 剩余 / 来源」的结果对象，否则无法生成可操作文案。已在 §5.2、§7.2 补签名。
- **R7（结构变更被低估）** §7.2.4 称「现有归还—重投结构不变」不准确：现 `List<string> reserved` 只记 modelKey，双维度归还必须知道当次 `inputTokens`，需改为 `(ModelKey, InputTokens)`，降级重投两条路径都要适配。
- **R8（依赖未闭环）** resolver 实现放 `MudAdmin.Ai`，但需读 `sys_ai_quota` 与部门链。新增 `IAiQuotaStore`（Application 定义、Persistence.FreeSql 实现）+ 复用既有部门读取端口；禁止 `MudAdmin.Ai` 直连 FreeSql（`InfrastructureBoundaryTests` 白名单）。已在 §7.1 补端口与实现位置。
- **R9（计数键未定义）** token 计数必须与次数键分离（`ai:quota:t:{userId}:{modelKey}:{day}`），避免同键 `INCR`/`INCRBY` 混用语义。已补入 §5.2。
- **R10（数据权限落点存疑）** `ApplyDataPermissionAsync` 要求实体含 DeptId/UserId 列，而 `sys_ai_quota` 只有多态 `TargetId`，无法直接套标准谓词。改为：管理端列表按功能权限 + 目标归属校验（用户/部门存在性由用例保证），**不强套数据权限**；已在 §7.4 明确。
- **R11（DeptId 快照多入口）** 写 `sys_ai_usage` 有对话、非对话 recorder、子轮三条入口，统一在 `AiUsageEntry` 增 `DeptId`，避免遗漏造成看板部门维度缺口。

### 17.3 高级程序员视角

- **R12（重复样板）** 6 个非对话消费点各自复制「预扣-判定-归还」样板，属重复代码；D-3 删除方向正确，但删后应同步移除这些类的 `IAiQuotaReserver?` 构造注入与 `reserved` 局部变量，避免留死参与无用依赖。
- **R13（双入口）** `AiUsageRecorder` 与 `IAiUsageStore` 并存，`DeptId` 需在两处同步；recorder 提供默认值降低调用方负担。
- **R14（职责混合）** `AiQuotaReserver` 现同时是「计数存储」与「超限判定」；重构时抽出纯结果对象 `AiQuotaReserveResult`，便于单测与文案生成分离。
- **R15（测试冗余）** 每个 Retrieval 单测都验配额分支，删除时易漏；需全仓搜 `DailyQuota` / `TryReserveAsync` 引用兜底，确保零残留。

### 17.4 质量保障视角

- **R16（测试缺项）** 补三类：① resolver 缓存失效与多实例一致性；② token 误差边界度量（验收第 3 条要求可度量）；③ DeptId 快照与非对话链路照写 `sys_ai_usage`。已并入 §13。
- **R17（参数化）** 非对话链路「解除限额」测试需覆盖全部 6 处，而非仅 Rerank。
- **R18（前端门禁）** 需补契约夹具/边界检查/三语 i18n 键，原方案未列。
- **R19（对账口径）** 验收第 6 条「看板可对账」明确沿用 FR-7.5 父行聚合去重口径。

### 17.5 修订清单（已并入正文）

| 编号 | 修订 |
|---|---|
| R4 | §10 菜单/按钮 ID 改为核心段空位 `< 1761400000000020000` |
| R5 | §5.4 / §7.3 补全 6 处非对话消费点 |
| R6/R9/R14 | §5.2 / §7.2 补端口签名、token 计数键、结果对象 |
| R7 | §7.2 修正 `reserved` 结构与归还路径 |
| R8 | §7.1 补 `IAiQuotaStore` 端口与 Persistence 实现位置 |
| R10 | §7.4 明确数据权限策略（不强套标准谓词） |
| R11/R13 | §7.6 / §13 明确 DeptId 三入口一致 |
| R16/R17 | §13 补测试项 |

---

## 变更记录

- v1.1：四视角评审并修订（R4 菜单 ID 段纠错、R5 补全 6 处非对话消费点、R6~R11 端口/结构/权限/快照闭环、R12~R19 冗余与测试补齐）。
- v1.0：首版。固化三项决策（部门模式 A / token 维度 / 非对话不限额）；给出「只做 token」的评估结论（保留双维度）；完成额度模型、token 记账策略、数据模型、代码落点、门禁核对与里程碑规划。
