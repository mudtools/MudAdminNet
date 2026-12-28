# AI 知识库方案 Phase 5——高阶能力对齐验收记录

## 1. 文档信息与总体结论

本记录对应《AI知识库-Bug修复与功能完善方案》FR-KB-10「Agentic 检索与知识编译对齐验收（不重复设计）」，按 PRD-35 既定方案对现网代码做对齐核验，不新增平行设计。核验日期 2026-12-26；2026-12-27 复验发现 9 项实现/文档偏差并全部修复、补测（见第 8 节）；同日补齐三条高阶能力的专用端到端用例，据其结果二次复验再修复 2 项（E1/E2），累计 11 项（见第 8/9 节）。方式为静态代码取证 + 定向用例执行 + 现有评测制品读取。

总体结论：三条验收对象（Agentic 多轮预算与权限不变式、Compile 产物可见性与引用回库、Claim Filter 护栏与计量）的机制与测试证据均齐备，判定**机制验收通过**；但「以评测集中多跳样本的命中率与引用准确率作为收益闸门」目前只有离线代理向量下的基线数字，缺少真实模型/真实图谱运行的收益实测，因此三项高阶能力的默认开关维持**关闭姿态**（`AgenticRetrievalEnabled=false`、`ClaimFilterEnabled=false`、`Compile:GraphEnabled=false`、`Compile:OntologyEnabled=false`；`Compile:Enabled/WikiSummaryEnabled=true` 维持现状）。待真实评测达标后再评估是否默认开启。

## 2. 验收口径与命名勘误

FR-KB-10 正文列举的工具名 `search_bm25_chunks` / `search_semantic_chunks` / `list_chunks` / `navigate_structure` 在当前代码中**不存在**。实际工具契约见 `backend/framework/MudAdmin.Api.Contracts/Ai/AiRetrievalToolNames.cs`：`search_knowledge`、`read_chunk`、`list_documents`、`grep_chunks`、`search_metadata`、`navigate_tree`、`graph_explore`、`traverse_ontology`。逐条能力等价关系为：BM25 关键词通道并入 `search_knowledge`/`grep_chunks`（`AiKnowledgeKeywordSearch` 统一打分）；语义检索即 `search_knowledge` 的向量通道；`list_chunks` 由 `read_chunk`/`list_documents` 承担；结构导航由 `navigate_tree`（`KnowledgeStructureReader`）承担。验收按实际工具逐项核对，不因命名漂移否定能力。

后续对齐口径勘误（2026-12-28）：工具契约、预算与模型护栏已按新一轮对齐基线升级，本文第 3.1/3.2 节与第 6 节保留历史验收快照，当前生效口径以 `docs/需求说明-05-AI.md` FR-14/FR-15 与 `docs/需求说明-06-AI知识库.md` FR-15~FR-18 为准：① `AgenticMaxRounds` 已删除，改按 `Ai:Rag:Agentic:DepthBudgets` 五维档位与全局硬上限；② `read_chunk` 已改为 `anchorChunkIds` + `numberNeighbors` 窗口读取（默认 Claim-first，端口 `ReadChunksWindowAsync`）；③ 工具新增 `intent` 与证据账本 `seen` 内容哈希去重；④ 判官熔断按模型键隔离于单例注册表、头部 `KeepTopN` 豁免与批次独立降级；⑤ 模型循环已具备独立模型步数软收口（FICC 内层护栏）与终答合成兜底，第 6 节「模型循环没有独立于工具预算的迭代硬上限」不再是当前限制。

## 3. 分项核验

### 3.1 Agentic 多轮预算与权限不变式

配置与裁决：`AgenticRetrievalEnabled` 默认 `false`、`AgenticMaxRounds` 默认 `3`（有效区间 1~10，启动期由 `MudAdmin.Hosting/Configuration/Consistency/Rules/AiKnowledgeRetrievalConfigRules.cs` 强制）；`appsettings.Shared.json` 与 `config.manifest.json` 均已登记。模式裁决在 `MudAdmin.AI/Chat/Turns/AiAgentTurnResolver.cs`：部署总闸优先，关闭时降级 prefetch。

预算强制：`AiAgenticBudget.Create` 将深度档位轮次与 `Ai:Rag:AgenticMaxRounds`、`Ai:Tools:MaxCallsPerTurn` 取 min（被钳制写告警），并叠加单轮墙钟与字符上限；每次 `search_knowledge` 入口先查同参重复调用护栏，再查轮次/字符/墙钟耗尽（`RetrievalToolSource.cs`）；精读、列举、全文定位、元数据筛选各自在调用前校验字符预算（2026-12-27 复验为 `list_documents` 补齐前置校验）；执行端另有 `ToolGuardMiddleware` 统一拦截自动运行闸门与单轮工具预算。

权限不变式：工具闭包在构建时捕获智能体绑定的 `knowledgeIds`，所有轮次共用同一绑定集合；每次检索仍会经 `AiKnowledgeRetrievalPipeline` → `RetrievalTargetPreparer.PrepareAsync` 重新执行 `ApplyVisibilityAsync(ReadBit)` 并与绑定集合取交集（每轮重新过滤，非缓存）；工具入参中的可选 `knowledgeId` 由 `RetrievalToolSupport.ResolveBoundKnowledge` 拒绝绑定外标识；复验前 `read_chunk`/`navigate_tree` 仅按用户可见性裁决、未收敛到当轮绑定集合，现已在只读端口与结构查询注入 `allowedKnowledgeIds`（空绑定一律拒绝），由工具源透传绑定集合。结论：**不存在跨轮扩大权限面的路径**。

测试证据（`dotnet test tests/MudAdmin.UnitTests -f net10.0`，过滤器见命令记录）：`AiAgenticBudgetTests`、`AiRetrievalLedgerTests`、`RetrievalToolSourceTests`、`GraphToolSourceTests`、`AiClaimFilterTests`、`AiAgenticLoopSmokeTests` 合计 **64 通过 / 0 失败**；`AiTurnEngineTests` **25 通过 / 0 失败**。`RetrievalToolSourceTests` 覆盖「不同问题可多次检索直至轮次预算耗尽」「精读累计字符达上限被拦截」「墙钟超限被拦截」「相同问题第二次被 LoopGuard 拦截且不执行」；`GraphToolSourceTests` 覆盖「绑定库外的知识库标识导航拒绝且不触达读取端口」「图谱遍历超过 2 跳按 2 跳收敛」。

### 3.2 Compile 产物可见性与引用回库

开关与归属：`Ai:Rag:Compile:Enabled`、`WikiSummaryEnabled` 默认 `true`，`GraphEnabled`、`OntologyEnabled` 默认 `false`（库级可覆盖，变更触发整库强制重编；复验后两个开关只经编译设置端点写入并在变化时 `force` 重编，通用知识库更新显式拒绝夹带这两个字段，不再出现「静默清除覆盖 / 改了不重编」）；`appsettings.Shared.json` 与 `config.manifest.json` 已登记，编译摘要把两个图谱开关纳入 digest，命中即复用产物。

产物可见性：`KnowledgeStructureReader` 先校验库启用且 `CanAccessAsync(ReadBit)`，否则 `forbidden`/`not_compiled`；`KnowledgeGraphReader` 用 `EnsureAsync(ReadBit)` 裁决库，并在读取库行后先判 `Status == Enabled`（复验补齐，停用库统一返回 `not_compiled`），证据片段加载使用 `GetVisibilityPredicateAsync(ReadBit)` 过滤（不可见库、隐藏父行、未就绪文档、空正文块均被剔除），越权剔除计入 `ScopeViolationCount` 指标，只计数不外泄。

引用回库：`AiCitationBinder.ResolveVisiblePositionsAsync` 以三表 join 校验「chunk 非空 + 库可见 + 文档 Ready + 库 Enabled」，越界或不可见的 `[ID:n]` marker 直接删除、合法引用改写为正式标记；历史会话复核走 `AiCitationAccessChecker` 同口径。

测试证据（`dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests -f net10.0`）：`AiKnowledgeCompileExecutorTests`、`AiKnowledgeCompileTests`、`AiCitationBinderTests`、`KnowledgeGraphReaderScopeTests`、`KnowledgeStructureReaderTests` 合计 **43 通过 / 0 失败**，覆盖 digest 复用、抢占 busy、`parse_empty` 分类、编译指标、Wiki 开关关闭不调用端口、「越界或不存在的 marker 应直接删除」「用户不可见的知识库引用应被过滤」「停用知识库的引用应被过滤且 marker 删除」「空正文语义占位块不应被绑定为引用」等。

### 3.3 Claim Filter 护栏与计量

门控与参数：全局 `ClaimFilterEnabled=false`、档位默认 `Warning`、阈值 `0.5`、回落系数 `0.8`、下限 `0.2`、**删除比例护栏 `ClaimMaxRemovalRatio=0.3`**、单次超时 `30s`；阈值/下限/删除比例/回落系数/超时/档位在启动期一致性校验（复验补齐，越界即拒绝启动）；库级经 `IAiKnowledgeClaimFilterScope`（任一绑定库显式开启）生效，框架侧先查总开关再查库级作用域。

护栏行为：`ApplyThreshold` 按系数循环放宽阈值，只要删除比例回到 30% 以内即收敛；触及下限仍超限则整答案回退为「根据资料无法确认」并标注 `removal_guard`（Strict 档）；Warning 档默认不改写原文，仅产出无证据断言提示。失败语义：模型缺失/超时/输出不可解析一律返回原答案并记 `model_missing`/`timeout`/`parse_failed`，不抛业务异常。

用量计量：判定调用按 `AiUsageScenes.ClaimReview` 写 `sys_ai_usage`（`AiUsageRecorder`），成功路径携带结构化调用的真实 `InputTokens`/`OutputTokens`（复验修复，原记 0/0），写失败只告警、不占对话配额；Warning 提示改在句级归因与引用绑定之后再追加，避免提示文案被挂上引用（复验修复）。当前没有 Claim 专用 meter 计数器，成本以 usage 行归因。

测试证据：`AiClaimFilterTests` **13 通过 / 0 失败**（含「删除比例超限应收敛阈值而不是大面积误删」「回落后仍超限应整答案回退」「Warning 档默认不改写原文并给出无证据提示」「判定应按 ClaimReview 场景记账」）；`AiResponseFinalizer` 的串联行为由 `AiTurnEngineTests` 覆盖。

## 4. 收益闸门与默认姿态

多跳样本对照（当前默认姿态，图谱/Agentic 均未开启；由 `tools/recall-eval.ps1` 产出、落盘 `backend/artifacts/recall/current-multihop.json`）：可答样本 10 条，Recall@1 = 0.9、Recall@3 = 1.0、Recall@5 = 1.0，MRR = 0.95，引用准确率 = 0.28，误挂率 = 0。该语料使用确定性代理向量，引用准确率绝对值不可与真实 embedding 部署直接比较，仅作为「未开启高阶能力」的对照基线与后续同口径 diff 使用。

图谱收益闸门：`AiEvalService.RunGraphBenefitAsync` 复用的双闸（`Ai:Replay:Enabled` + `Ai:Replay:GraphBenefit:Enabled`）、CAS 防重复提交与三项阈值（多跳占比 ≥0.2、答案质量增益 ≥0.1、图谱侧引用准确率 ≥0.6）均已在 `AiGraphBenefitEvalTests`（**6 通过 / 0 失败**）中验证机制正确；但《PRD-35-图谱召回收益评测留档》当前只有口径与示例 JSON，没有真实运行产出的样本量、时间或成本数字，故不满足「实测达标」条件。

Agentic 增益与构建成本：多轮增益依赖真实模型轨迹（工具调用序列与收口质量），编译成本依赖真实 LLM 的 `Scene=compile` 用量行，两者均无法在离线评测链中产生可信数字；机制上分别有轮次/字符/墙钟预算与 `sys_ai_usage` 归因支撑。

姿态结论：三项维持默认关闭；不因「机制已就绪」而默认放开。若后续真实评测达标，应先更新 PRD-35 留档的实测结论，再由产品决定默认值，避免无证据默认启用。

## 5. 门禁与自动化证据

本轮定向执行（均为 net10.0、xUnit 串行）：UnitTests Agentic/Claim 相关 64 通过、AiTurnEngineTests 25 通过、AIKnowledge 编译/引用/导航 43 通过、AiOrchestration 图谱收益闸门 6 通过；`tools/recall-eval.ps1`（含 `-Perf`）exit 0。交付前 `backend/tools/gate.ps1 -Profile Full` 已执行并全绿（2026-12-26，合计约 811s）：9 个测试工程 0 失败——UnitTests 3454 通过 / 2 跳过、Workflow 1086 通过、IntegrationTests 696 通过 / 9 跳过、AiKnowledge 975 通过 / 5 跳过、AiOrchestration 222 通过、ContractTests 183 通过、DocumentLibrary 148 通过、Demo 30 通过、ArchTests 315 通过；跨套件合并行覆盖 68.2%，`coverage-thresholds.json` 全部达标；GenCompileSmoke 代码生成物双 TFM 编译 0 警告 0 错误。

复验门禁（2026-12-27，Fast）：`backend/tools/gate.ps1` 全绿（合计约 270s）——UnitTests 3474 通过 / 2 跳过、Workflow 1086 通过、IntegrationTests 667 通过 / 1 跳过、AiKnowledge 985 通过 / 5 跳过、AiOrchestration 222 通过、ContractTests 183 通过、DocumentLibrary 148 通过、Demo 30 通过、ArchTests 315 通过；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿（lint 0 error；admin 1230 单测通过）。

专用端到端门禁（2026-12-27，SQLite + 本机 Redis）：三条高阶能力补齐专用 E2E 用例（见第 9 节）后，`Category=E2E` 套件 net10.0 / net11.0 双 TFM 各 33 通过 / 8 跳过（跳过项为显式 `Skip.If` 的环境依赖）；新用例双 TFM 各 4 通过。修复 E1/E2 后重跑 `backend/tools/gate.ps1` 全绿（合计约 351.5s），数字与上一段一致。

## 6. 遗留与限制

一是命名漂移：FR-KB-10 正文工具名与实现不一致（见第 2 节），建议后续 PRD 修订时同步为实际工具名，避免验收歧义。二是模型循环没有独立于工具预算的迭代硬上限，依赖工具层拦截后模型收口（沿用 PRD-33 LoopGuard 口径）；若产品要求更强约束，应另立需求而非在本方案内扩大。三是 Claim Filter 无专用 meter，只有 usage 行；PRD-35 FR-H.1 的指标清单未完全落地，需要在后续可观测专项补齐。四是收益实测（多跳真实命中率、Agentic 增益、构建成本）需接入真实模型与部署后由人工发起 `RunGraphBenefitAsync` 并归档报告，本记录不代替该动作。

## 7. 验收结论

FR-KB-10 三项机制验收通过；复验发现的 11 项实现/文档偏差已全部修复并补测（第 8 节），三条高阶能力另有专用端到端用例贯穿登录态到持久化（第 9 节），机制证据与命名口径同步更新；收益闸门数字不足，默认开关维持关闭。按方案「未达标保持默认关闭」的口径，本阶段结论为**有条件通过**：能力可验证、默认不放量，待真实评测达标后再评估默认姿态。

## 8. 复验发现与修复（2026-12-27）

复验以第 3 节机制声明为基线逐条取证，发现 11 项与实现/文档不符的偏差（A1–D1 为静态取证与定向用例发现，E1/E2 由新增专用端到端用例直接暴露），全部修复并补定向用例；机制结论与默认姿态不变。

| 编号 | 发现 | 修复 | 回归证据 |
|---|---|---|---|
| A1 | Agentic 模式下 `read_chunk`/`navigate_tree` 仅按用户可见性读取，未收敛到智能体当轮绑定集合，绑定外但用户可读的库/文档可被工具直读 | 只读端口新增 `allowedKnowledgeIds` 过滤（空绑定一律拒绝）；结构查询新增 `AllowedKnowledgeIds` 并在解析出归属库后二次校验；`RetrievalToolSource`/`GraphToolSource` 透传绑定集合 | `AiKnowledgeDocumentReaderTests.读分段应按当轮绑定集合过滤且空绑定一律拒绝`、`RetrievalToolSourceTests`（精读透传绑定集合）、`KnowledgeStructureReaderTests`（归属库不在绑定集合返回 forbidden）、`GraphToolSourceTests`（导航查询携带绑定集合） |
| A2 | `list_documents` 未在调用前校验字符预算，与第 3.1 节「各自校验」不符 | `ListDocumentsAsync` 在同参护栏后、执行前检查 `TotalChars >= MaxRetrievedChars`，越限返回 `retrieval_budget_exhausted` 且不触达列表端口 | `RetrievalToolSourceTests`（字符预算耗尽时 list 返回 blocked） |
| B1 | 通用知识库更新会把 `GraphEnabled/OntologyEnabled` 静默置空（清除库级覆盖）且不触发重编 | `ApplySettings` 不再写这两个开关；新增 `ApplyCompileSettings` 供创建初始化；通用更新显式拒绝夹带字段；编译设置端点保存成功后才 `force` 重编 | `AiKnowledgeRetrievalSettingDomainTests`（通用更新不得变更 / 编译入口应变更）、`AiKnowledgeCommandTests`（拒绝夹带、不静默清除、force 重编） |
| B2 | 编译设置端点忽略 `UpdateAsync` 返回 false，版本冲突仍继续重编 | 保存失败抛 `ConcurrencyConflictException`，不再触发重编 | `AiKnowledgeCommandTests`（并发冲突拒绝且不重编） |
| B3 | 图谱/本体读取未校验库 `Enabled`，停用库仍可透出产物 | `KnowledgeGraphReader` 在读取库行后先判 `Status == Enabled`，否则返回 `not_compiled`（“知识库不可用”） | `KnowledgeGraphReaderScopeTests.停用库的图谱与本体产物不得透出` |
| C1 | Claim Filter 成功计量固定记 0/0 token，成本归因失真 | 成功路径改用结构化调用的真实 `InputTokens`/`OutputTokens` | `AiClaimFilterTests.成功判定应按结构化调用真实用量记账` |
| C2 | Warning 提示在句级归因/引用绑定之前追加，提示文案可能被挂上引用 | 警告改在归因与绑定之后统一追加，且只取 `result.Answer` 的提示 | `AiResponseFinalizerTests.Warning提示应在句级归因与引用绑定之后追加` |
| C3 | Claim 阈值/下限/删除比例/回落系数/超时/档位与 Navigate 护栏缺启动期校验 | `AiKnowledgeRetrievalConfigRules` 补齐取值域与「下限 ≤ 阈值」交叉校验 | 新增 `AiKnowledgeRetrievalConfigRulesTests`（越界拒绝、边界放行） |
| D1 | 前端只按「正在调用「展示名」」识别检索轮次，5 个导航类固定阶段文案不计入「检索中（第 N 轮）」 | `@mud/contracts` 新增 `AI_RETRIEVAL_TOOL_PHASE_TEXTS`，`chat.ts` 识别集合同时命中文案原文与展示名 | `use-ai-chat.test.ts.导航类固定阶段文案应计入检索轮次` |
| E1 | `AiKnowledgeStore.UpdateAsync` 的可写列清单漏 `GraphEnabled`/`OntologyEnabled`：编译设置端点响应回显新开关，库中仍是旧值，响应与持久化不一致 | 两个开关补入 Set 清单（该清单本就是「新增库级字段唯一同步点」） | `AI-KB-E2E-CP01`（PUT 后回库断言开关与版本） |
| E2 | 编译设置端点仅在开关变化时执行 CAS，陈旧表单在「提交内容与当前值恰好相同」时静默 200，绕过乐观锁语义 | 与其他编辑主链一致：无条件按客户端提交版本 CAS 落库，失败抛 `ConcurrencyConflictException`；开关有变化才 force 重编 | `AI-KB-E2E-CP01`（陈旧版本期望 601）；`AiKnowledgeCommandTests` 并发冲突用例保持通过 |

另同步测试注释中的旧工具名（`get_document_outline` 由 `navigate_tree` 承担），需求基线与 PRD 设计口径不变；收益实测缺口与默认关闭姿态不变。

## 9. 专用端到端用例（2026-12-27）

三条高阶能力此前只有单测/集成证据，缺少贯穿「登录态 → 控制器 → 编排 → 领域 → 持久化」的专用端到端用例，现补齐 4 条（xUnit Trait `Category=E2E`、`Requires=Redis`，临时 SQLite 库 + 本机 Redis 会话，脚本化模型客户端回放工具调用与判定报文）：

| 用例 | 覆盖点 |
|---|---|
| `AI-KB-E2E-AG01` Agentic 检索 | 绑定期权（无 ReadBit 的库不得进入绑定集合）；发布快照的工具白名单是运行期唯一挂载依据（未声明即整轮无工具）；可见性交集（仅授权库文档可见、绑定外分段 `not_found`）；低档字符预算耗尽后第三次检索被信封拦截；回答标注 `[ID:n]` 时引用只回填真正读到且被引用的可见分段（主键对外为字符串） |
| `AI-KB-E2E-CP01` 知识编译 | 编译设置读写且开关真实落库；陈旧版本被乐观锁拒绝（601）且不改动库；开关变化触发整库强制重编入队；图谱摘要统计口径；无查询权限读取摘要 403 |
| `AI-KB-E2E-CF01` 声明过滤 Warning | 无证据句提示追加在句级归因与引用绑定之后；引用不被提示污染；核验按 `ClaimReview` 场景记账且 token 非 0 |
| `AI-KB-E2E-CF02` 声明过滤 Strict | 低置信句改写为「根据资料无法确认」，高置信句保留 |

执行结果见第 5 节「专用端到端门禁」：新用例 net10.0 / net11.0 双 TFM 各 4 通过，`Category=E2E` 全套件双 TFM 各 33 通过 / 8 跳过。E1/E2 两项修复均由 CP01 直接暴露并回归。
