# PRD-33 Agentic 检索与能力完善——实施与验收记录

## 1. 文档信息与总体结论

| 项 | 内容 |
| --- | --- |
| 需求文档 | `docs/PRD/PRD-33-AI智能体Agentic检索与能力完善方案.md`（v1.1，含 R-1~R-12 评审修订） |
| 实施范围 | P1 契约与配置 → P2 检索工具源 → P3 编排分支 → {P4 账本与引用, P5 收敛防护} → P6 可观测 → P7 前端三端 → P8 门禁与验收 |
| 约束口径 | 项目未发布，一步到位重构，无过渡方案 |
| 结论 | **P1–P8 全部完成，后端 Fast 门禁、契约门禁、前端全部门禁与全量单测通过，验收通过**；遗留事项仅为部署环境联调类（见 §7） |

验收口径以 PRD §11 与 §9-P8 为准：后端 `./tools/gate.ps1`（Fast）全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit`、`check:boundaries`、`check:dup` 全绿；附录 A 手测矩阵逐条具备验证路径。

---

## 2. 评审修订落实（R-1 ~ R-12）

PRD v1.1 的 12 条修订已全部落入实现与验收口径，处理摘要如下（详细论证见 PRD §0.5）：

| 编号 | 问题要点 | 落实方式 |
| --- | --- | --- |
| R-1 | 误判 MAF 不循环、预留内层循环 | 明确默认自动多轮工具循环，删除内层循环备选；P3 保留 `AiAgenticLoopSmokeTests` 自动化冒烟防版本升级回归 |
| R-2 | 命名大小写与前缀不统一 | 全文统一为 `backend/framework/MudAdmin.AI/**`，代码与文档一致 |
| R-3 | 新建 `Ai:Retrieval` 违反 G-2 且重复 | 复用 `Ai:Rag:AgenticRetrievalEnabled` / `AgenticMaxRounds`；深度预算为框架内部常量，未新增配置节与 manifest 条目 |
| R-4 | high=14 超过 MaxCallsPerTurn=8 | 档位改 low 4 / medium 6 / high 8，三重取 `min`，钳制时输出 Warning |
| R-5 | 全部复用 `IKnowledgeRetriever` 不成立 | 新增只读端口 `IAiKnowledgeDocumentReader`（契约在 Api.Contracts，实现在 AIKnowledge），对话框架仅依赖契约 |
| R-6 | 新增 `BindFromLedger` 分叉 | 复用 `AiCitationBinder.BindAsync`，仅扩展 `FinalizeAnswerAsync` 入参 |
| R-7 | 后端模板目录/端点与基线 05 冲突 | 删除后端模板端点与目录，模板仅作前端资产；本期未新增任何控制器 |
| R-8 | app 端无阶段条 | app 复用既有 `notice` 通道提供「检索中（第 N 轮）」轻量提示，验收按端拆分 |
| R-9 | 工具结果未脱敏即入模型 | 工具源内先经 `IAiContentMasker`，输出端 Finalizer 再兜底 |
| R-10 | 三个指标属重复计量 | 复用既有 `retrieval.*` / `ai.tool.*`，仅新增轮次计数 `retrieval.agentic.round.count` |
| R-11 | 「无改动」表述错误、体检重复 | 明确透传改动点；体检仅补 agentic 提示 |
| R-12 | 前端契约落点错误、`chat.ts` 弱类型 phase 与无轮次计数 | 落点改为 `frontend/admin/src/api/ai/agent/model.d.ts`；`packages/core/src/ai/chat.ts` 扩展 phase 文案与实时轮次计数 |

---

## 3. 分阶段交付物对照（PRD §9 / §12）

| 阶段 | 交付物（关键落点） | 状态 |
| --- | --- | --- |
| P1 契约与配置 | `AiAgentContracts.cs`（新字段 + `AiRetrievalModes`/`AiAgenticDepths` 常量）、`AiAgentConfigSchema.cs`、`AiAgentKnowledgeNormalizer.cs`、前端 `model.d.ts`；复用既有 `Ai:Rag:Agentic*`，未动 `config.manifest.json`/`appsettings.Shared.json` | ✅ |
| P2 检索工具源 | `RetrievalToolSource.cs`（第 12 个 `IAiToolSource` 实现）、`AiRetrievalToolNames.cs`、`IAiKnowledgeDocumentReader` 契约 + `AiKnowledgeDocumentReader.cs` 实现、结构化信封、授权键、命中收敛、工具源内脱敏 | ✅ |
| P3 编排分支 | `AiTurnPlanner`/`AiAgentTurnResolver` 分流（agentic 跳过预注入）、`AiKnowledgeAugmenter` 收敛为 prefetch 专用、`AiToolSourceContext`/`AiTurnToolsetRequest`/`AiTurnToolsetBuilder` 透传模式/深度、`AiAgenticLoopSmokeTests` | ✅ |
| P4 账本与引用 | `AiRetrievalLedger.cs`（稳定 `[ID:n]`）、`AiTurnAttemptScope` 扩展、`FinalizeAnswerAsync` 入参扩展、复用 `BindAsync` | ✅ |
| P5 收敛防护 | `GuardedAIFunction` 内层 LoopGuard/Watchdog、`AiAgenticBudget.cs` 三重收敛（含 `min` 钳制 Warning）、无命中/降级 | ✅ |
| P6 可观测 | 复用 `retrieval` Scene 与既有指标、新增轮次计数、`AiRetrievalTraceAggregator.cs` 轨迹扩展 | ✅ |
| P7 前端三端 | admin 配置控件（`AgentKnowledgeTab.vue` + `agent-draft-config.ts` + locales）、admin/home 阶段条、app 轻量提示、四套模板前端资产（`agent-templates.ts`）、`chat.ts`/chat-status-bar 契约扩展 | ✅ |
| P8 门禁与验收 | 后端 `gate.ps1` 与契约门禁、前端 check/typecheck/lint/test:gates/全量单测、本验收记录 | ✅ |

新增生产文件（相对改造前）：`AiAgenticBudget.cs`、`AiRetrievalLedger.cs`、`RetrievalToolSource.cs`、`AiRetrievalToolNames.cs`、`AiRetrievalTraceAggregator.cs`、`AiKnowledgeDocumentReader.cs`，以及前端 `agent-templates.ts`、`packages/contracts/src/ai/retrieval-tools.ts`。

---

## 4. 门禁与自动化证据

### 4.1 后端 Fast 门禁（`backend/tools/gate.ps1`，net10.0 单 TFM，构建 + 全测试 + Component 集成）

| 套件 | 结果 |
| --- | --- |
| 解决方案构建 | 15.8s，0 警告 0 错误 |
| ArchTests | 274 通过 |
| ContractTests | 177 通过 |
| MudAdmin.Modules.AiKnowledge.Tests | 784 通过 / 3 跳过 |
| MudAdmin.UnitTests | 3100 通过 / 2 跳过 |
| IntegrationTests（Fast, Component） | 612 通过 / 1 跳过 |
| Demo / DocumentLibrary / Workflow | 28 / 148 / 1061 通过 |
| 总耗时 | 273.5s，脚本输出「全部门禁通过。」 |

### 4.2 契约门禁（`contract-gate.ps1`）

ContractTests 177 + ArchTests 274 全绿，确认：契约字段扩展合法（schema 允许新增、禁止变更现有）；未新增 `Ai:Retrieval` 配置节与 manifest 条目；未新增控制器；DI 单描述符、JSON 口径、日志源生成等架构约束通过。

### 4.3 前端门禁

| 项 | 结果 |
| --- | --- |
| `pnpm check` / `test:gates` | 绿 |
| `pnpm typecheck` | 全 workspace Done |
| prettier | 干净 |
| eslint | 0 error（283 既有 warning，均为存量） |
| stylelint | 干净 |
| 全量单测 | 2881 通过（15 包：styles 7、contracts 6、selectors 17、markdown 61、foundation 164、documents 10、core 253、stores 23、ui 136、shell 38、workflow 349、ai 124、home 114、app 497、admin 1082） |

---

## 5. 附录 A 手测矩阵证据映射

14 条关键验收用例逐条给出「期望 → 验证方式 → 证据」。标注「需部署联调」者表示其端到端效果需在真实部署环境验证（原因见 §7），其余已由离线/集成自动化用例直接证明。

| # | 用例 | 期望 | 验证方式 | 证据 |
| --- | --- | --- | --- | --- |
| 1 | 模式互斥 | agentic 准备阶段无 `<knowledge_context>`，时间线出现检索工具调用 | 自动化（编排分流 + 工具挂载） | `RetrievalToolSourceTests.agentic模式_产出四个检索工具`；`AiTurnEngineTests` 工具调用阶段帧用例；`prefetch模式_不产出工具` |
| 2 | 部署总闸 | 总闸关闭按 prefetch 执行并记录降级原因 | 自动化（守卫）+ **需部署联调**（真实配置生效） | `RetrievalToolSourceTests.部署总闸关闭_不产出工具` |
| 3 | 多步检索 | 单帧 SSE 内多次 search_knowledge，命中收敛去重，回答带引用 | 自动化（冒烟 + 预算） | `AiAgenticLoopSmokeTests.单次流式调用_应完成两次工具往返后再收口作答`；`RetrievalToolSourceTests.不同问题可多次检索直至轮次预算耗尽` |
| 4 | 预算收敛 | 达上限后收口提示、仍有回答、无异常外漏 | 自动化 | `RetrievalToolSourceTests.精读累计字符达上限_后续检索被预算拦截`；`AiAgenticBudgetTests.次数或字符任一耗尽即停` |
| 5 | `min` 钳制 | 实际上限取三者最小，且输出 Warning | 自动化 | `AiAgenticBudgetTests.轮次被部署上限与工具调用上限取min钳制`；`被钳制时输出告警且记录期望与实际值` |
| 6 | 同参重复 | 第 2 次相同 query 被 LoopGuard 拦截并提示 | 自动化 | `RetrievalToolSourceTests.相同问题重复检索_第二次被LoopGuard拦截且不执行` |
| 7 | 命中未读 | 检索命中文档但未 read_chunk 时追加「建议读取」提示 | 自动化 | `RetrievalToolSourceTests.命中未精读_看门狗提示只出现一次` |
| 8 | 稳定编号 | 同一 chunk 多轮命中始终同一 `[ID:n]`，账本不重复 | 自动化 | `AiResponseFinalizerTests.agentic模式_用检索账本按编号重建injected交绑定层`；`AiCitationBinderTests.重复marker应按首次出现去重并保持同一编号` |
| 9 | 引用一致 | 正文 `[k]` 映射 `done.citations[k-1]`，越界删除 | 自动化 | `AiCitationBinderTests.越界或不存在的marker应直接删除`；`AiTurnEngineTests.流式引用改写_下发整体重写帧并携带过滤引用` |
| 10 | 无权限 | 越权片段剔除，不进入 citations | 自动化 | `AiCitationBinderTests.用户不可见的知识库引用应被过滤`、`停用知识库的引用应被过滤且marker删除`、`空正文语义占位块不应被绑定为引用`；`AiKnowledgeDocumentReaderTests.读分段应过滤空正文未就绪与无权限库` |
| 11 | 严格无命中 | 终帧返回 NoHitReply 并短路 | 自动化 | `AiTurnEngineTests.非流式agentic严格无命中_终帧短路为预设话术`、`流式agentic严格无命中_丢弃半句输出并下发纠正帧`；`AiKnowledgeAugmenterTests.严格无命中返回短路回复` |
| 12 | 脱敏 | 模型上下文与用户输出均为掩码后文本 | 自动化（输出端）+ **需部署联调**（端到端） | `AiResponseFinalizerTests.掩码在引用绑定之前执行`；工具源内脱敏由 `RetrievalToolSource` 经 `IAiContentMasker` 完成 |
| 13 | prefetch 回归 | 与改造前逐字一致 | 自动化 | `RetrievalToolSourceTests.prefetch模式_不产出工具`；`AiResponseFinalizerTests.prefetch模式_忽略检索账本仍用注入引用`；`AiKnowledgeAugmenterTests` prefetch 链路用例 |
| 14 | 模板套用 | 生成草稿含 agentic/high/检索工具；无后端模板端点调用 | 自动化（前端） | `agent-templates.test.ts` 四例（四套模板口径/查找/套用草稿/不触碰资产字段）；契约侧确认本期未新增控制器 |

---

## 6. 新增 / 修复的测试清单（本轮）

新增测试文件：`backend/tests/MudAdmin.UnitTests/Ai/Tools/RetrievalToolSourceTests.cs`、`Ai/Chat/AiAgenticBudgetTests.cs`、`Ai/Chat/AiAgenticLoopSmokeTests.cs`、`Ai/Automation/AiRetrievalTraceAggregatorTests.cs`、`MudAdmin.Modules.AiKnowledge.Tests/Retrieval/AiKnowledgeDocumentReaderTests.cs`（6 用例，含 FreeSql 链式 OrderBy 排序语义回归）、前端 `agent-knowledge-tab.test.ts`（4 例）、`agent-templates.test.ts`（4 例）。

修复的既有测试：`IndexAttachmentProcessorTests`、`MediaRefExtractorTests`（接口新增 ct 参数后前缀索引错位 `Args()[5]→Args()[4]`）；`AiResponseFinalizerTests`、`AiTurnEngineTests`、`AiTurnToolsetBuilderTests`、`SkillResourceToolSourceTests`、`SkillToolSourceTests`、`SchedulingAiToolServiceTests` 等随契约/编排签名同步更新。

覆盖矩阵：检索工具源（agentic 四工具/prefetch/总闸/快照裁剪/LoopGuard/看门狗/预算/打标）、三重预算与 min 钳制、严格无命中短路、两模式引用绑定、脱敏顺序、MAF 多轮循环冒烟、轮次计数与轨迹聚合、文档读取端口（列表过滤/上限/倒序、精读越权隔离、大纲排序/上限）、admin/app/home 前端交互与边界。

---

## 7. 遗留与限制

以下事项不在本轮离线验收范围内，需在部署/联调环境完成，不阻塞本体验收结论：

1. **SSE 真网关链路**：单帧内多次工具往返已有自动化冒烟（内存 sink），但真实流式网关的分帧时序需在部署环境手测。
2. **部署总闸真实生效**：`Ai:Rag:AgenticRetrievalEnabled=false` 的降级日志与行为需部署环境验证（单元守卫已通过）。
3. **权限/脱敏端到端**：工具源内脱敏与输出端兜底已分别验证；跨真实用户身份与真实模型上下文的端到端效果需部署联调。
4. **跳过用例**：RecallEvaluation 2、QdrantLive 1、PdfLayout 1、OcrSmoke 1、OssS3Endpoint 1（均依赖外部服务/重型环境，属 Full/Nightly）。
5. **未执行项**：Full/Nightly（E2E、覆盖率采集、双 TFM、GenCompileSmoke/SeedSmoke）本轮未运行；Fast 门禁不采集覆盖率。
6. **可观测消费端**：`retrieval.agentic.round.count` 已写入事件，看板/采集侧配置属运维动作，建议在部署后核对一次。

---

## 8. 验收结论

P1–P8 按 PRD §9 依赖顺序全部落地并通过门禁：后端 Fast 全绿（含新增 reader 直接单测后复跑），契约与架构门禁全绿，前端 check/typecheck/lint/boundaries/dup/全量单测（2881 例）全绿；附录 A 14 条关键用例均具备可复现的验证路径，其中 11 条已完全自动化覆盖，3 条端到端项列入部署联调清单。评审修订 R-1~R-12 全部落实，未发现遗留阻塞问题。

**验收结论：通过。** 遗留联调项（§7）建议在下一环境部署窗口执行并回填证据，不影响本次交付。
