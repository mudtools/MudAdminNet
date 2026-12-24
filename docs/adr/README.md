# MudAdmin.Net 2.0 后端架构决策记录（ADR）

本目录承载 2.0 后端架构重构的**决策记录（ADR）**、**目标架构总览**与**分阶段任务清单**。它是 2.0 重构的唯一架构基线，代码改动以本目录的决策为准；与 1.0 的 `backend/AGENTS.md` 冲突时，重构期对**已迁入 2.0 的代码**以本目录为准，并在对应阶段同步回写 `backend/AGENTS.md`（Phase 5 定稿回写）。未迁移的 1.0 代码继续受现行 `backend/AGENTS.md` 与既有门禁保护。

> 范围：仅后端（`backend/`）。前端形态与请求协议不变，不在本 ADR 范围内做前端改造。
>
> 修订说明：2026-12-24 按架构评审结论统一修订（8 个限界上下文、Contracts 契约程序集、L1 共享持久化引擎、事务/Outbox 顺序修正、EF Core 评估、分阶段不双写与全量测试方案）。
>
> **建议先读 [0000 系统整体架构总览](./0000-system-architecture-overview.md)**：它给出 As-Is 现状全景与 To-Be 目标全景（程序集地图、运行/部署视图、依赖规则矩阵、完整迁移映射），下方各分项 ADR 是对总览各专题的展开，总纲与专题细则口径一致。

## 一、为什么重构（1.0 诊断摘要）

1.0 是「RuoYi 系统管理底座 + 业务插件」的迁移式单体。CQRS 构件齐全，但**框架不纯、核心域不是模块、DDD 只落到"实体有方法"一层**。核心问题：

| 编号 | 缺陷 | 关键证据（口径见注） |
|---|---|---|
| D1 | 聚合边界失真 | 非测试代码中 **47 个**类声明实现 `IAggregateRoot`（排除 tests 目录的类声明精确口径），实体与聚合根近乎同义 |
| D2 | 领域事件缺席 | 300+ Handler 却仅约 13 个领域 `*Event`（概数），Outbox/Inbox 大量空转 |
| D3 | 核心域寄生框架 | `System` 域横跨 `Domain`/`Application`/`Api.Contracts`/`Persistence.FreeSql` 四大通用程序集 |
| D4 | 分层割裂 | Query record 定义在 Application、QueryHandler 在 `Persistence.FreeSql/ReadModels`（"方案 B"）；部分读实现又散在 Application 直用 FreeSql |
| D5 | 命名空间扁平 | 目录按域分，`namespace` 却全为 `MudAdmin.Application.System` |
| D6 | CQRS CRUD 化 | 约 571 请求 / 569 Handler（概数）多为"一表一套"；Command 与 Handler 同文件堆叠，`SysUserCommands.cs` 达 556 行 |
| D7 | 事务靠人肉标记 | 手写 `ITransactionalCommand`（约 300 个 Command record 中约 245 个标记、约 55 个未标记，概数），漏标即静默无事务；嵌套事务还存在内层回滚后外层假提交隐患（ADR-0002） |
| D8 | 契约层过载 | `Api.Contracts` 213 文件，混入 AI/Documents 业务 DTO 与各类端口，反向绑死各层 |
| D9 | Java 迁移痕迹 | BO/VO 命名、"源 insertUser/@Size" 注释 |
| D10 | 门禁固化为阻力 | 30+ ArchTests 精确守护 1.0 过渡态（如强制 QueryHandler 必须在 `ReadModels`） |
| D11 | 横切能力归属未定义 | 缓存/OCR/存储/调度/短信/邮件/推送/种子/安装散落，技术能力与业务域混杂 |
| D12 | 适配器反依赖业务层 | `Persistence.FreeSql`/`AI`/`Platform`/`Platform.Scheduling`/`Platform.Storage` 反向引用 `Application`/`Domain`；`Hosting` 绑死具体适配器（`Caching.Redis` 为例外，仅引用 `SharedKernel`/`Api.Contracts`） |
| D13 | AI 子系统边界混乱 | AI 横跨 8 处程序集 600+ 文件；`MudAdmin.AI` 混装运行时+应用+Provider，非单一适配器（见 ADR-0007） |

> 注：D1 的 47 为精确类声明计数；D2/D6/D7 中的 Handler、请求、Command 分布为评审期概数口径，迁移前以 Roslyn 符号统计脚本输出为准并登记台账。

## 二、2.0 目标形态（一句话）

**模块化单体 + 限界上下文四层（+Contracts/可选 Jobs）+ 纵向切片 + 共享基础设施层**：以 **8 个限界上下文**为强边界，每个上下文内 `Domain/Application/Infrastructure/Api/Contracts`（有业务定时任务再加 `Jobs`）五个/六个项目，业务用例按 `Features/{UseCase}/` 纵向切片；技术上分 **L0 抽象（BuildingBlocks，5 个项目）+ L1 共享适配器（SharedInfrastructure，13 个适配器项目，其中含共享持久化引擎 `Persistence.FreeSql`）+ L2 上下文 + L3 宿主与组合库（Hosts/Hosting/Install）**；FreeSql 只允许出现在各上下文 `Infrastructure` 与 L1 `Persistence.FreeSql`；写命令默认事务；门禁重写为守护目标边界。

## 三、ADR 索引

| 编号 | 标题 | 状态 |
|---|---|---|
| [0000](./0000-system-architecture-overview.md) | 系统整体架构总览（As-Is + To-Be + 迁移映射） | Accepted（评审修订版） |
| [0001](./0001-modular-monolith-context-layering.md) | 采用模块化单体 + 限界上下文四层 + 纵向切片 | Accepted（评审修订版） |
| [0002](./0002-cqrs-layering-and-transaction.md) | CQRS 分层规范与写命令默认事务装饰器 | Accepted（评审修订版） |
| [0003](./0003-contract-ownership-and-building-blocks.md) | 契约归属与 BuildingBlocks 边界 | Accepted（评审修订版） |
| [0004](./0004-persistence-freesql-isolation.md) | 持久化：FreeSql 隔离、共享持久化引擎与 EF Core 评估 | Accepted（评审修订版） |
| [0005](./0005-architecture-gates-rewrite.md) | 架构门禁重写策略与测试验证方案 | Accepted（评审修订版） |
| [0006](./0006-cross-cutting-and-platform-adapters.md) | 横切能力与平台适配器的归属与治理 | Accepted（评审修订版） |
| [0007](./0007-ai-subsystem-migration.md) | AI 组件迁移方案（AI 子系统上下文与共享适配器划分） | Accepted（评审修订版） |
| [phase-0-task-list](./phase-0-task-list.md) | Phase 0 可执行任务清单 | In Progress |

## 四、限界上下文总览（L2，共 8 个）

| 上下文 | 职责 | 主要来源（1.0） |
|---|---|---|
| `Identity` | 认证、用户、角色、权限、菜单、会话、客户端、社交登录，**以及部门/岗位/组织树**（Dept/Post 并入理由见 ADR-0001） | `Domain/System`（用户/角色/菜单/Dept/Post）、`Application/Auth`、`Application/System/Rbac`、`Client` |
| `Platform` | 字典、参数、编号、通知业务、日志、敏感词、代码生成（GenTable）、OSS 配置与文件元数据（`SysOssConfig`/`SysClientOss`）、定时任务与调度日志业务（`SysJob`/`SysJobLog`）及调度 AI 业务工具 | `Domain/System`（Dict/Config/BillRule/Notice/Log/SensitiveTerm/GenTable/Job/Oss）、`Application/System`、`Platform.Scheduling/Ai` |
| `Workflow` | 流程定义、实例、任务、表单、委托、触发器 | `modules/Workflow`（含其 `Ai/` 业务工具） |
| `Documents` | 文档业务：文档、分类、标签、授权、分享、回收站、上传队列、文档 AI 工具适配 | `modules/DocumentLibrary` + `DocumentToolSource` 等业务适配（不含 `MudAdmin.Documents` 技术项目） |
| `AiGovernance` | AI 治理：Agent/版本/引用、模型、Prompt、技能、MCP 配置、数据源、工具授权与工具动作提案状态机、配额策略/分配与配额解析预留内核、用量记录 | `Domain/AI` 治理类 + `Application/Ai` 治理/配额/工具授权命令 + `Application/System/Ai*` + `MudAdmin.AI/Quota` |
| `AiConversation` | AI 对话：会话/轮次/压缩、记忆、反馈、推荐、用户 AI 偏好（`UserPreference`）、上下文预算与用量估算 | `Domain/AI` 会话/记忆/偏好类 + `Application/Ai` 会话域命令 + `MudAdmin.AI/{Chat,Memory,Recommendation,Governance}` |
| `AiOrchestration` | AI 编排：DSL 引擎/节点、Eval、Replay、Checkpoint、AgentTemplate、自动运行 `AgentRun`（`SysAiAgentRun`）与 `AiAgentRunExecutor`、工具目录与调用运行时 | `modules/AiOrchestration` + `MudAdmin.AI/{Orchestration,Automation,Tools 运行时}` |
| `AiKnowledge` | 知识库、索引、检索同步查询、向量同步、分块、ACL | `modules/AIKnowledge` + `MudAdmin.AI/Retrieval` |

> 原评审稿中的独立 `Organization` 上下文已撤销，部门/岗位/组织树统一并入 `Identity`，避免 `AddSysUserCommand` 同事务依赖碎裂与 `SysUserProfile` 跨上下文联表。AI 四个上下文的详细拆分见 [ADR-0007](./0007-ai-subsystem-migration.md)。

## 四之二、共享平台适配器（L1，共 13 个，见 ADR-0006/0007）

| 适配器（L1，程序集前缀 `MudAdmin.SharedInfra.`） | 能力 | 来源（1.0） |
|---|---|---|
| `Persistence.FreeSql` | **唯一共享持久化引擎**：单根 `IFreeSql`、Scoped UoW 代理、`FreeSqlUnitOfWork`、Outbox/Inbox 实体与读写、DataScope/排序白名单扩展、映射聚合注册、Schema DDL、`FreeSqlSeedDataAccess` | `Persistence.FreeSql` 引擎部分 + `Seeding` 的 FreeSql 实现 |
| `Caching.Redis` | 缓存 / 原子 Lua 脚本 / 分布式锁 / 限流 | `Caching.Redis`（14 文件） |
| `Messaging` | 广播 Pub/Sub（`IBroadcastBus`）、SSE 会话管理（`IPushSessionManager`）、RabbitMQ 集成事件传输（`IIntegrationEventTransport`） | `Platform.Messaging`、`Scheduling.Broadcast`、`NullIntegrationEventTransport`、SSE 会话管理器 |
| `Storage` | 对象存储（本地/S3）实现 | `Platform.Storage`（OSS 业务配置与元数据归 Platform 上下文） |
| `DocumentProcessing` | 轻量文档技术能力：文本/PDF/Excel/打印抽取与生成、远程文件解析（`IRemoteFileParser`），**不含 OCR 原生依赖** | `MudAdmin.Documents` 轻量部分 + `AiRemoteFileParser` |
| `DocumentProcessing.Ocr` | OCR / 版面分析 / 表格模型与原生运行时（`Sdcb.SimdPaddleOCR` + 模型包），与轻量包物理隔离 | `MudAdmin.Documents` OCR 部分（9 个 `Models.*` 包等） |
| `Integration` | MQTT（`IIoTBrokerClient`）/ IP 归属地（`IIpRegionSearcher`） | `Platform.Integration` |
| `Notifications` | 纯发送器：短信 / 邮件 / 原生推送（业务通知消费者移至 Platform.Application） | `Platform.Notifications` 的 Sms/Email/Push |
| `Translation` | 翻译调度器 `TranslationService`（仅分发与缓存编排，不持 `IFreeSql`）；5 个 Provider 实现归各业务上下文 | `Platform.Serialization.Translation` 的调度部分 |
| `Scheduling.Quartz` | Quartz 调度引擎（多调度器/广播/心跳/清理引擎/`IJobScheduler`），不含 `SysJob` 业务 CRUD 与调度 AI 工具 | `Platform.Scheduling` 引擎部分 |
| `Ai.Providers` | OpenAI Chat/Embedding/Rerank、模型注册/探针、向量库客户端（Qdrant/PgVector/BuiltIn）、MCP 协议客户端与探针、Web 搜索 | `MudAdmin.AI/Models`、`Information`、`McpServerProbe` + `AIKnowledge` 向量库客户端实现 |
| `Ai.Tooling` | Token 计数、AI JSON 回复提取、代码沙箱、`GuardedAIFunction`、分布式 Embedding 缓存 | `MudAdmin.AI` 对应单文件（`Usage` 仅 `AiTokenCounter.cs`） |
| `Seeding` | 纯种子编排/校验/幂等引擎（零 `using FreeSql`，经 L0 `ISeedDataAccess` 落库） | `Seeding`（剔除 `FreeSqlSeedDataAccess`） |

> L3 组合侧另有：`MudAdmin.Hosting`（宿主共享组合库：配置自检、`AddMudAdminObservability`、Serilog、`MudAdminJsonOptions`，可引 L0+L1，禁止引 `Contexts.*`）与 `MudAdmin.Install`（安装向导包，归 L3，仅 Api 宿主与测试引用）。
>
> L1 硬规则：①只被 ≥2 上下文或宿主实际使用（共享持久化引擎属宿主与全部上下文基础设施的共同底座）；②只依赖 L0（外加必要技术 NuGet），**禁止引用任何 `Contexts.*` 与 `Hosts.*`，也禁止 L1 项目之间互相 `ProjectReference`**（跨 L1 协作经 L0 端口在 L3 组合）；③L2 任何层都**不得直接 `ProjectReference` L1**，L2 `Infrastructure` 只用 FreeSql NuGet + 注入的 `IFreeSql` + L0 端口；④无业务聚合语义（调度 `SysJob`、OSS 配置、翻译业务查询等业务数据访问归 L2 上下文）。

## 五、迁移阶段总览

| Phase | 目标 | 交付物与验收要点 |
|---|---|---|
| 0 | 定基与样板：`SharedKernel` 原地 `git mv` 保名迁移；新建其余 4 个 L0 骨架（仅立基础端口）；Identity 样板（含 `Contracts`，切片+读端口）；新 `MudAdmin.Architecture.Tests`（带负向自测与豁免棘轮）；独立测试组合根接真实 FreeSql UoW/Outbox 跑 SQLite Component 测试 | ADR-0000~0007 评审冻结；可构建、可运行时集成验证、可回滚；**不改动 1.0 生产宿主主装配，旧 ArchTests 不整体暂停**；打 `v2-phase0-start` |
| 1 | 纯技术基座与共享持久化引擎先行：`SharedKernel` 去业务；剥离 `Infrastructure.Abstractions` 的 FreeSql/Quartz/Tokenizers 包；建立 L1 `Persistence.FreeSql`（单根 IFreeSql/UoW/Outbox/Inbox/映射聚合）并**让 1.0 现有宿主切换运行全量回归**；完成 `FreeSqlUnitOfWork` rollback-only 修复 | 纯技术 L0；共享持久化引擎在 1.0 全量测试保护下落地；事务嵌套安全铺底 |
| 2 | 非 AI 上下文与 L1 适配器迁移（`git mv`）：System（含 Dept/Post）→ `Identity`/`Platform`；`Workflow`/`DocumentLibrary` → `Workflow`/`Documents`（含各模块 `Api/Core/Jobs` 与 46 个宿主控制器中对应部分）；**首次迁移当步完成** Query 读端口拆分、纵向切片、契约入 `Contracts`、Controller 迁入 `.Api`，不做二次搬家；建立其余 L1 适配器 | 非 AI 上下文四层+Contracts（+Jobs）就位并接入对应真实宿主；每步 Component 测试与受影响门禁改写同步完成 |
| 2.x（AI 专项） | 按 ADR-0007 七步拆 `AiGovernance`/`AiKnowledge`/`AiConversation`/`AiOrchestration` 四个 AI 上下文与 `Ai.Providers`/`Ai.Tooling`/`DocumentProcessing.Ocr` 收口 | 每步真实宿主切片构建 + DI `ValidateOnBuild` + Component 测试绿 |
| 3 | CQRS 与事务收尾：清除残留 `ITransactionalCommand` 标记接口与旧管道行为；清零未登记的 `INonTransactionalCommand`；清理过渡桥接代码、空壳目录与 `Api.Contracts` 残余 | 默认事务与读端口模式全面唯一化（Query 上移主体已在 Phase 2/2.x 完成） |
| 4 | 领域增强：以 47 个 `IAggregateRoot` 实现类为基线复核聚合边界；强类型 ID/值对象映射与 Schema 快照零非预期 Diff；业务领域事件补齐且每个事件有消费者 | 富领域模型 + 实体映射/Seed Diff 报告 |
| 5 | 宿主能力装配矩阵收口（`Deployment:Profile` × 上下文 × L1 `AddXxx()`）+ 门禁豁免清零并删除豁免机制本身 + 全量回归 + 回写根/`backend` `AGENTS.md` | 可交付 2.0：`gate.ps1`（Fast/Coverage/Full）、`contract-gate.ps1`、前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿 |

每个 Phase 独立可构建、独立验证、可经 git 标签/分支回滚。重构窗口纪律：禁止新旧两套同名类型长期并行双写；缺陷修复若触及已迁出文件，必须在同一提交同步落 2.0 对应位置并跑对应测试（或冻结非缺陷需求窗口），并记迁移台账。
