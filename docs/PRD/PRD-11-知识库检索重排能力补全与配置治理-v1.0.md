# PRD-11 · AI 知识库检索重排能力补全与配置治理

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.1（已评审，评审结论与修正已合入）** |
| 编制角色 | 产品经理 + 系统架构师（联合视角） |
| 编制日期 | 2026-12-07（v1.1 评审修订于同日合入） |
| 适用代码 | `backend/modules/MudAdmin.Modules.AiKnowledge/**`（Domain / Application / Controllers / Dtos）；`backend/framework/MudAdmin.Application/System/AiAgentPublishValidator.cs`；`backend/tests/MudAdmin.Modules.AiKnowledge.Tests/**`；`frontend/admin/src/views/system/ai-knowledge/**`；`frontend/admin/src/api/ai/knowledge/*`；`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json` |
| 上游依据 | 《需求说明 06 · AI 知识库》（FR-3.3 / FR-3.8 / FR-3.10）、《需求说明 05 · AI》（FR-5.11 / FR-5.12）、PRD-07 v1.0 §5.2、PRD-AI模型模板类型化改造 v1.0 |
| 文档定位 | 知识库检索链路「重排（Rerank）」能力的缺陷修复与功能补全：补齐库内问答与召回测试的重排使用缺口，明确重排配置的层级归属与治理口径 |
| 不在本文 | 知识库 CRUD / 索引 / 授权体系重构；检索管线本体（召回 / RRF / 后处理）改造；Embedding 模型管理与三端消费；移动端专项 |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：基于「知识库是否需要重排模型」评审结论，沉淀 2 项 P0 缺口修复、3 项 P1 完善与 1 项 P2 引导项，附层级归属决策记录 | 产品/架构 |
| v1.1 | 2026-12-07 | 四维评审（产品/架构/开发/QA）结论合入：撤回 I-4 后端隐式默认、rerank-models 权限改 any-of、补工作台 VO/实体映射等缺口、修正映射文件归属、新增 trace 文案缺陷修复（FIX-02b）与测试修订 | 产品/架构/开发/QA |

> **行号说明**：文中 `file:line` 为评审时源码快照，实施以符号（函数/常量名）为准。

---

## 0. 先读：评审结论与本文的边界

对「当前知识库只选择向量模型，是否需要添加重排序模型」的评审结论是：**不在知识库表单新增与向量模型并列的必填重排选择；重排配置的权威位置保持在智能体侧（能力已完整落地）。** 但评审同时确认了两处真实缺口与三处治理欠账，本文只处置这些确认项：

| # | 评审确认的事实 | 处置 |
|---|---|---|
| F1 | 重排链路已端到端可用：`IRerankClient` 端口 + 本地 ONNX / 远程 `/rerank` 路由（`RerankClientRouter.cs`），检索器在向量+关键词 RRF 融合后重排、失败降级融合原序（`AiKnowledgeRetriever.cs:200-227,439-473`），全局开关在 `Ai:Rag`（`AiOptions.cs:377-381`） | 不动 |
| F2 | 重排的权威配置在智能体：`AiAgentKnowledgeConfig.RerankModelKey`（`AiAgentContracts.cs:47-54`），管理端「知识」页签已有只筛 Rerank 类型的下拉（`agent-draft-modal.vue:1377-1390`） | 不动（见不变量 §4.2） |
| F3 | **库内问答永远用不上重排**：`AiKnowledgeScopeResolver` 用 `DefaultRecall = new()`，`RerankModelKey` 恒为 null（`AiKnowledgeScopeResolver.cs:21-22`） | FIX-01（P0） |
| F4 | **召回测试后端支持、前端无入口**：预览契约含 `rerankModelKey`（`AiKnowledgeDtos.cs:53`、`frontend/admin/src/api/ai/knowledge/model.d.ts:153`），检索器已消费（`AiKnowledgeRetriever.cs:53-54`），但 `verify-panel.vue:97-103` 的 `runPreview` 从不传该参数，页面无任何重排 UI——FR-3.8「输入重排模型」用户侧未兑现 | FIX-02（P0） |
| F5 | **口径冲突**：FR-3.8 规定召回测试「不写用量」，但远程重排调用会计入用户模型每日配额（`RerankQuotaTests.cs:28` 证实 `OpenAiRerankClient` 预留/释放配额） | FIX-03（P1） |
| F6 | **无收益证据**：离线评测基线以 `RerankModelKey: null` 运行（`RecallEvaluationTests.cs:151`），重排的相对收益从未被度量，「是否推荐启用」缺乏数据支撑 | FIX-05（P1） |
| F7 | **引导缺失**：发布体检对「开启召回但未配重排」无提示（`AiAgentPublishValidator.cs` 全文无 Rerank 检查）；用户无从得知何时应该启用重排 | FIX-04 / FIX-06（P1/P2） |

**明确不做**（决策记录，后续评审勿重开）：

1. 知识库表单新增与向量模型并列的必填重排项——重排是查询期排序策略，不是索引属性，必填会给出错误的信号。
2. 知识库级重排配置影响智能体检索路径——多库绑定时优先级无法定义（见 §4.2 不变量）。
3. 逐库重排后再融合——等于在融合前排序，破坏跨库可比性，且把一次调用放大成 N 次。
4. 对话端点开放客户端可调检索参数——PRD-07 §5.2 已明确删除该能力（收益低、审计面大），不重开。
5. 记忆模块复用 `IRerankClient`——AI能力完善方案 R4 已否决（TopN=3 规模下延迟/成本不划算）。

### 0.1 多维评审结论（v1.1 合入）

评审基于仓库快照（`E:\Temp\MudAdminNet`，2026-12-06 master）逐文件复核了 F1~F7 与全部改造点。四维结论如下：

| 视角 | 确认 | 发现与修正（已合入本文） |
|---|---|---|
| 产品 | 问题真实：F3（库内问答恒 null 重排）、F4（召回测试无入口）、F5（配额口径冲突）均在代码中可复现；「不新增必填重排项、权威配置留在智能体」的定位成立 | ① I-4 的「不传参时按所选知识库默认」改为**仅显式入参**：召回测试是调试工具，隐式默认会让 A/B 归因失真，且多库预览取「第一个可见库」缺乏产品依据；库级默认由**前端**初始化下拉即可（§4.2 I-4 已改写）。② 补 `AiKnowledgeWorkspaceVo` 贯通：工作台详情页不返回列表 VO，暗测面板拿不到库级默认值（§5.1/§5.2 已补）。③ `publishRerankWarning` i18n key 删除：发布体检 issue 文案由后端中文常量返回、前端原样展示，前端补词条会成为死代码（§7 已删除）。 |
| 架构 | 前后端链路可闭环：预览契约已含 `rerankModelKey`，检索器已消费；智能体侧配置完整。新端点与既有 `embedding-models` 同构，模块边界正确 | ① 附录 A 原写「`Dtos/AiKnowledgeMapping.cs` 同步映射」有误：知识库 VO 组装在 `GetAiKnowledgePageQueryHandler.DecorateAsync`（该文件只有文档映射），已更正并补 `Persistence/AiKnowledgeEntityMappings.cs` 列注册。② rerank-models 主消费方是召回测试（`ai:knowledge:query`），但表单编辑者只有 `ai:knowledge:list` 时同样需要选项；`RequirePermission` 默认 Any 模式，改为 any-of 双码（D-2 已修订）。③ OpenAPI 契约门禁**允许新增**端点/属性，baseline 刷新是保持基线新鲜的推荐动作而非通过前提（T8 已改写）。④ 发布体检新增 Warning 不需要新依赖：Validator 已持有 `draft.Knowledge`（含 `Ids` 与 `RerankModelKey`）。 |
| 开发 | 无功能重复：通用 `ai/model/list`（`ai:model:list`）服务智能体配置者；知识库模块内视图需要自己的模型列表端点，与 `embedding-models` 先例一致，不能跨权限复用 | ① 不新增通用化抽象、不修改既有 `AiKnowledgeEmbeddingModelOption`（加 dimension 可空会污染契约），新增独立 `AiKnowledgeRerankModelOption`（无 dimension）。② 保存期校验复用与 `EnsureAiEmbeddingModelAsync` 对称的 `EnsureAiRerankModelAsync`；`UpdateAsync` 的 `needReindex` 判定**不包含**重排字段（重排是查询期策略）。③ **新增 FIX-02b（P1，实施级缺陷）**：`AiKnowledgeRetriever` 的 rerank trace note 在「显式选了模型但部署开关 `RerankEnabled=false`」时仍报「未配置重排模型」，误导排障；需区分「未配置 / 总开关关闭」两种 note。 |
| QA | 测试方案可落地；T1~T4、T7、T9~T11 均可在现有测试骨架（NSubstitute + SQLite + vitest）内实现 | ① T5 原表述不可直接测（Agent 路径不经过本模块读取库字段）：改为「结构不变量 + 检索器单测证明库实体字段不是检索读取点」。② 新增 T12（trace note 文案）。③ 前端 i18n 有 `pnpm check:i18n` 硬编码扫描，新文案必须走词条。④ 评测报告生成物不入库（`.gitignore`），避免每次调参产生脏 diff。 |

---

## 1. 背景与复核方法

### 1.1 触发输入

以产品经理 + 系统架构师双视角，围绕「知识库当前只选 Embedding 模型，是否需要重排模型」对检索链路（`AiKnowledgeRetriever`）、配置面（智能体 / 知识库 / 部署三层）、召回测试与库内问答两条自验路径、发布体检与离线评测做全链路核查。

### 1.2 分级口径

沿用 PRD-07：**P0** 功能缺口（已声明的需求未兑现或某路径能力缺失）；**P1** 治理/口径问题（不阻断主流程但造成误导或欠账）；**P2** 可观察改进项。

---

## 2. 问题清单与分级

| 编号 | 等级 | 问题 | 影响 |
|---|---|---|---|
| **FIX-01** | P0 | 库内问答（`AiChatScopeKinds.Knowledge`）检索配置恒为 `DefaultRecall`，`RerankModelKey` 恒 null，重排在库内问答路径结构性不可用 | 库所有者无法用重排改善「就本库提问」的答案质量；与智能体问答形成体验落差 |
| **FIX-02** | P0 | 召回测试端点支持 `rerankModelKey`（FR-3.8）但前端无入口，且知识库模块没有 Rerank 模型列表端点（只有 `embedding-models`） | FR-3.8 需求未兑现；库所有者无法在配置智能体前 A/B 验证重排收益 |
| **FIX-02b** | P1 | `AiKnowledgeRetriever` 的 rerank trace note 不区分「未配置重排模型」与「部署总开关关闭」：显式选了模型但 `Ai:Rag:RerankEnabled=false` 时仍显示「未配置重排模型，按融合顺序截断」 | 排障误导：用户会去知识库/智能体里找一个其实已配置的字段 |
| **FIX-03** | P1 | 召回测试启用重排会真实调用远程 `/rerank` 并计入用户每日配额，与 FR-3.8「不写用量」口径冲突，UI 也无任何提示 | 用户在不知情下消耗配额；文档口径与实现矛盾 |
| **FIX-04** | P1 | 发布体检对「召回开启 + 未配重排 + 绑定多库」无非阻断提示 | 多库检索场景下重排收益最明显，但配置者得不到引导 |
| **FIX-05** | P1 | 离线召回评测未覆盖重排维度，基线以 null rerank 运行 | 「是否推荐启用重排」缺数据支撑，FIX-04 的提示条件无法校准 |
| **FIX-06** | P2 | 知识库/召回测试侧无重排引导文案；模型管理空态只有一句「可按需接入」 | 新用户不知道重排解决什么问题、何时该配 |

---

## 3. 目标与非目标

### 3.1 目标

| 目标 | 可衡量口径 |
|---|---|
| 库内问答可用重排 | 知识库配置重排模型后，「就本库提问」链路按库配置执行重排；模型不可用时降级融合原序并记 Warning（复用既有降级） |
| 召回测试可对比 | 召回测试面板可选择重排模型（含「不启用」），trace 中 rerank 阶段可见（`AddStage("rerank")` 已存在） |
| 口径一致 | FR-3.8 文档修订与 UI 配额提示同步交付，不再出现「说好不计费却计费」 |
| 层级归属清晰 | 重排配置的读取路径唯一且有文档化的不变量（§4.2）；智能体检索行为零变化 |
| 可回归 | 新增/修改行为有后端单测 + 前端单测覆盖；ArchTests / ContractTests 全绿 |
| 零数据迁移风险 | 新增列可空、旧数据 null = 不启用；无种子数据、无新配置键（方案 A） |

### 3.2 非目标

- 不改检索管线本体（召回 / RRF / 去重 / MMR / 预算 / Lost-in-the-Middle 顺序不动）。
- 不给对话端点新增客户端可调参数（PRD-07 §5.2 决策沿用）。
- 不做知识库表单必填重排项；新增字段为**可选**且语义限定（§5.1）。
- 不实现重排结果缓存（收益依赖查询分布，本期无数据支撑）。

---

## 4. 总体方案

### 4.1 设计原则

1. **权威唯一**：重排配置按「请求参数 > 智能体快照 > 知识库（仅库内问答）」三层读取，每条链路只读一层，不做跨层合并。
2. **复用降级语义**：所有新路径复用 `AiKnowledgeRetriever.RerankAsync` 既有降级（模型缺失 / 类型不符 / 调用失败 → 融合原序 + Warning + `RerankFallbackCount` 指标），不新增降级分支。
3. **零重建索引**：重排模型变更不触发重建索引、不影响 `AiKnowledgeVectorTarget`——这是它与 Embedding 模型字段的本质区别，表单交互与文案都要体现。
4. **前端消费优先**：召回测试后端能力已就绪，前端只做消费；后端最小新增为一个 Rerank 模型列表端点与 KB 字段贯通。

### 4.2 重排配置层级模型（关键前置）

| 层级 | 配置位置 | 生效链路 | 优先级 |
|---|---|---|---|
| 请求层 | 召回测试入参 `rerankModelKey` | 仅 `POST /preview` | 最高（仅调试） |
| 智能体层 | `AiAgentKnowledgeConfig.RerankModelKey`（发布快照冻结） | 智能体对话检索（`AiChatScopeKinds.Agent`） | 该链路唯一权威 |
| 知识库层 | **新增** `AiKnowledge.RerankModelKey`（可空） | **仅** 库内问答（`AiChatScopeKinds.Knowledge`）+ 召回测试默认值 | 该链路唯一权威 |
| 部署层 | `Ai:Rag:RerankEnabled` / `RerankCandidateLimit` / `OnnxRerank*` | 所有链路 | 总开关与护栏（AND 语义，不变） |

**不变量（实施与后续评审必须遵守）：**

- I-1 智能体检索路径（`IKnowledgeRetriever.RetrieveAsync` 的 Agent 作用域调用）**绝不**读取 `AiKnowledge.RerankModelKey`；读取点只有 `AiKnowledgeScopeResolver`（库内问答）与召回测试前端默认值初始化。
- I-2 `AiKnowledgeScopeResolver` 是库内问答重排配置的**唯一**后端读取点；`DefaultRecall` 从静态常量改为按库解析。
- I-3 `Ai:Rag:RerankEnabled=false` 时所有层级一律忽略重排模型（现有门禁逻辑不动，`AiKnowledgeRetriever.cs:200`）。
- I-4 召回测试入参 `rerankModelKey` **只做显式覆盖**：不传 = 不启用；后端不从库级配置隐式兜底（调试工具不做隐式默认，A/B 归因才清晰）。「默认跟随库配置」只是前端下拉的初值行为（单库工作台场景），用户可清空或改选；多库预览必须显式传参（当前管理端不提供多库预览入口）。

### 4.3 交付里程碑

| 批次 | 内容 | 目标 |
|---|---|---|
| B1（P0） | FIX-01（KB 重排字段 + ScopeResolver 贯通）、FIX-02（召回测试重排入口 + rerank-models 端点）、FIX-02b（trace 文案） | 补齐两条自验路径的重排能力 |
| B2（P1） | FIX-03（配额口径修订 + UI 提示）、FIX-04（发布体检 Warning）、FIX-05（离线评测扩展） | 治理欠账清零 |
| B3（P2） | FIX-06（引导文案） | 体验打磨 |

---

## 5. 详细方案

### 5.1 FIX-01（P0）库内问答重排贯通

**根因**：`AiKnowledgeScopeResolver.ResolveAsync` 返回的 `AiChatScope.Config` 使用静态 `DefaultRecall`，`RerankModelKey` 恒 null（`AiKnowledgeScopeResolver.cs:21-22,38`）。

**改法**：

1. **Domain**：`AiKnowledge` 新增可空属性 `RerankModelKey`（长度上限复用 `MaxModelKeyLength = 100`），新增领域方法：

   ```csharp
   /// <summary>设置库级重排模型（null = 清除，库内问答与召回测试默认不再启用重排）。
   /// 重排是查询期策略：变更不触发重建索引、不影响向量目标。</summary>
   public void ChangeRerankModel(string? rerankModelKey)
   {
       if (rerankModelKey is { Length: > MaxModelKeyLength })
       {
           throw new DomainException($"重排模型标识不能超过 {MaxModelKeyLength} 个字符");
       }
       RerankModelKey = string.IsNullOrWhiteSpace(rerankModelKey) ? null : rerankModelKey.Trim();
   }
   ```

2. **校验口径**：保存期在应用层校验「模型存在、类型为 Rerank、已启用」，与知识库 Embedding 字段的既有校验同处（新增 `EnsureAiRerankModelAsync`，与 `EnsureAiEmbeddingModelAsync` 对称；不要求 Dimension）；检索期仍复用既有降级，不做二次强校验。对齐智能体侧「只校验格式、检索期裁决」与库侧「保存期校验」的差异是有意的：库级字段面向库所有者即时操作，保存失败比运行期静默降级更符合预期。
3. **命令与契约**：`AiKnowledgeCommands` 的 Create/Update 载荷与 `AiKnowledgeDtos`（Vo / Bo / UpdateBo / **WorkspaceVo**）增补 `rerankModelKey`；`ReadModels/AiKnowledgeQueryHandlers.cs` 的 `DecorateAsync` 与 `GetAiKnowledgeWorkspaceQueryHandler` 同步映射（`Dtos/AiKnowledgeMapping.cs` 只负责文档映射，不涉及本字段——v1.1 更正）。`Persistence/AiKnowledgeEntityMappings.cs` 注册列 `rerank_model_key`（可空，位置 16）。Update 走既有乐观并发（`version`）路径，无需新端点；**重排字段变化不参与 `needReindex` 判定**。
4. **ScopeResolver**：`DefaultRecall` 静态常量改为实例方法解析——`RecallEnabled/TopK/Threshold/StrictNoHit/NoHitReply` 维持现有默认不变，仅 `RerankModelKey` 取 `knowledge.RerankModelKey`：
   - 作用域解析不查模型可用性（模型停用/删除交给检索器降级），保持 `ResolveAsync` 单次读库的成本不变；
   - `IsDegraded`（库停用）语义不变。
5. **前端**：
   - `knowledge-form-modal.vue` 在分块设置区上方新增可选「重排模型」下拉，选项来自 FIX-02 的 `rerank-models` 端点（与 Embedding 选项并行拉取，`Promise.allSettled` 互不阻断）；文案明确「仅作用于本库问答与召回测试默认，智能体对话以智能体配置为准；变更无需重建索引」；
   - `api/ai/knowledge/model.d.ts` 的 `AiKnowledge` / `AiKnowledgePayload` / `AiKnowledgeUpdatePayload` / `AiKnowledgeWorkspace` 增补可空字段；
   - 提交载荷传 `rerankModelKey: value || null`，清空即关闭；重排变化不触发「重建索引」确认弹窗。

**验收**：
- Given 知识库配置了启用的 Rerank 模型，When 用户在库内问答提问，Then trace/日志显示 rerank 阶段生效；
- Given 配置的模型被停用，When 提问，Then 按融合原序回答（不报错、记 Warning）；
- Given 字段为空，Then 行为与现状逐位一致（回归护栏：`retrieve-baseline` 语义不变）；
- Given 智能体绑定该库，Then 智能体检索完全不受该字段影响（I-1，单测断言）。

### 5.2 FIX-02（P0）召回测试重排入口

**根因**：预览契约已含 `rerankModelKey`（`AiKnowledgeDtos.cs:53`）且检索器已消费，但知识库模块无 Rerank 模型列表端点，`verify-panel.vue:97-103` 不传该参数、无 UI。

**改法**：

1. **后端新端点**：`GET ai/knowledge/rerank-models`，仿 `GetAiKnowledgeEmbeddingModelsQueryHandler`（`AiKnowledgeQueryHandlers.cs:151-161`）新增 `GetAiKnowledgeRerankModelsQuery` + Handler，按 `AiModelTypes.Rerank` 过滤，返回独立契约 `AiKnowledgeRerankModelOption { modelKey, displayName, enabled }`（重排无 dimension，不复用 Embedding 选项类型）。权限码：`[RequirePermission("ai:knowledge:query", "ai:knowledge:list")]`（默认 Any 语义）——召回测试主消费方只有 query，表单编辑者通常只有 list，双码 any-of 覆盖两类角色（D-2 已修订）。
2. **前端 verify-panel**：召回测试参数区（TopK / 阈值旁）新增「重排模型」下拉：
   - 默认值 = 当前库的 `rerankModelKey`（通过 `AiKnowledgeWorkspaceVo` 新增字段随工作台摘要返回；v1.1 补齐，原方案误以为列表 VO 在详情页可用）；
   - 支持清空（= 不启用）与手工改选；选中已停用模型时保留占位并标注「已停用」（对齐 `agent-draft-modal.vue` 的不可用占位范式）；
   - `runPreview` 载荷带 `rerankModelKey: value || undefined`；
   - 开启「召回过程」时 rerank 阶段 tag 已由后端 `AddStage("rerank", ...)` 返回（含 note），前端无需新增解析。
3. **懒加载**：下拉选项在面板首次可用时拉取一次；失败静默降级为「不启用」占位 + 轻提示，不阻断召回测试主流程。表单弹窗同样并行拉取、失败仅提示不影响保存（重排字段留空）。
4. **FIX-02b（P1）trace 文案**：`AiKnowledgeRetriever` 的 `trace.AddStage("rerank", ...)` 按三种状态给 note：未配置模型 → 「未配置重排模型，按融合顺序截断」；显式配置但部署开关关闭 → 「重排总开关已关闭，按融合顺序截断」；调用降级 → 维持静默（Warning 日志 + `RerankFallbackCount` 指标）。

**验收**：
- Given 同一查询分别以「不启用 / 模型 A」运行，Then 两次结果的 rerank 阶段 tag 与耗时差可见，排序差异可对照；
- Given 用户无模型列表权限（端点 403），Then 下拉降级为「不启用」占位且召回测试可用；
- Given `IncludeTrace=false`，Then 响应体与现网逐位一致（既有契约护栏不变）。

### 5.3 FIX-03（P1）配额口径修订与提示

**根因**：远程重排计入用户模型每日配额（`RerankQuotaTests.cs:28-37`：预留、失败释放、匿名/零配额跳过），而 FR-3.8 写明召回测试「不写用量」。

**改法**：

1. **文档修订**（随代码同批交付）：《需求说明 06》FR-3.8 规则改为「不调用大模型、不写会话、不产生引用；**重排调用按所选模型计用量与配额**」，验收项同步；§「建议指标」的重排降级率口径不变。
2. **UI 提示**：召回测试重排下拉旁加 tooltip：「重排调用将计入所选模型的每日配额；部署启用本地 ONNX 且选择本地重排模型（`Ai:Rag:OnnxRerankModelKey`）时不消耗配额」。本地 ONNX 命中由 `RerankClientRouter.ShouldUseLocal` 决定，前端无需判断。
3. **不做**：不为召回测试开配额旁路——绕过 `IAiQuotaReserver` 会引入滥用面且增加 `IRerankClient` 实现分支，成本大于收益。

**验收**：Given 每日配额 100 的用户在召回测试选远程重排模型跑一次，Then 用量记录 +1（与现有 `OpenAiRerankClient` 行为一致）；UI 有提示文案（中英）。

### 5.4 FIX-04（P1）发布体检非阻断提示

**根因**：`AiAgentPublishValidator` 已有知识库健康检查（`ValidateKnowledgeAsync`），但对重排零检查；多库绑定是重排收益最高的场景，配置者得不到任何引导。

**改法**：

1. `ValidateKnowledgeAsync` 增加一条 **Warning** 级（`AiAgentPublishIssueLevels.Warning`，前端二次确认后可继续，机制已存在）issue：`knowledge_rerank_suggested`——触发条件见决策点 D-3（推荐：召回开启 + `RerankModelKey` 为空 + 绑定知识库数 ≥ 2）。实现上 `ValidateKnowledgeAsync` 需要接收 `AiAgentKnowledgeConfig`（现在只接收 ids；`draft.Knowledge` 已含 `Ids` 与 `RerankModelKey`，无新增依赖）。文案：「已绑定 N 个知识库但未配置重排模型；多库融合场景建议配置重排以提升排序质量（可选）」。
2. 发布命令与体检端点共用同一 Validator（既有设计），自动同时生效；前端发布确认弹窗对 Warning 的二次确认交互复用现有实现，仅新增 issue 文案。
3. **不做 Blocking**：重排是优化项而非正确性项，缺失有合法降级，阻断违反 FR-3.3「未配置均降级」的语义。

**验收**：Given 绑定 2 个启用知识库且未配重排，Then 发布体检返回 Warning，可确认后继续发布；Given 已配重排或仅绑定 1 库，Then 无该 issue。

### 5.5 FIX-05（P1）离线评测扩展重排维度

**根因**：`RecallEvaluationTests` 基线以 `RerankModelKey: null` 运行（`RecallEvaluationTests.cs:151`），重排收益从未被度量。

**改法**：

1. 评测仍非门禁（`MUDADMIN_RECALL_EVAL=1` 才运行），新增第二组运行：同一评测集分别以 null / rerank-proxy 跑，输出两组 Recall@1/@3/@5、MRR 对照报告，**不进门禁断言**（proxy 与真实模型不等价，进门禁会误导调参）。
2. rerank-proxy 设计（确定性、不引真实模型）：按「查询与候选的二元组重叠计数 + 位置惩罚」打分的 stub `IRerankClient`——它模拟交叉编码器「逐对精细匹配」相对 bi-encoder 哈希向量的区分度增益，衡量的是**重排在既有管线中的相对增益上界**，不是线上绝对收益。
3. 报告写入 `Fixtures/rerank-eval-report.json`（生成物，加入 `.gitignore`，不入库），作为 FIX-04 提示阈值与运营建议的数据依据。

**验收**：`MUDADMIN_RECALL_EVAL=1 dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests --filter RecallEvaluationTests` 输出两组指标对照；门禁模式（不设环境变量）行为不变。

### 5.6 FIX-06（P2）引导文案

| 位置 | 文案要点 |
|---|---|
| 召回测试模式提示（`modeHint`） | 「可尝试选择重排模型对比排序质量」 |
| 知识库表单重排字段 tooltip | 「重排用于在混合检索融合后精排候选；仅作用于本库问答与召回测试默认」 |
| 模型管理空态（已有） | 维持「可按需接入」口径，不动 |

i18n key 清单见 §7。

---

## 6. 测试方案

### 6.1 后端（`MudAdmin.Modules.AiKnowledge.Tests` + 既有套件）

| 用例 | 断言 |
|---|---|
| T1 ScopeResolver | 库配置重排模型 → `AiChatScope.Config.RerankModelKey` 等于库值；未配置 → null；库停用 → `IsDegraded` 且配置仍返回（降级语义不变） |
| T2 Domain | `ChangeRerankModel`：null/空串归一为 null；超长抛 `DomainException`；值 trim；变更不改变 `Version` 之外任何索引相关字段 |
| T3 命令校验 | 保存时模型不存在 / 类型非 Rerank / 已停用 → 校验失败文案；合法值通过；仅改重排不触发 `UpdateAsync(reindex=true)` |
| T4 检索贯通 | 库内问答链路传入库级模型 → `RerankAsync` 被调用（stub）；模型不可用 → 降级融合原序（复用既有 `AiKnowledgeRetrievalSqliteTests` 范式） |
| T5 不变量 I-1 | 检索器只消费 `AiKnowledgeRetrievalRequest.Config.RerankModelKey`：以「库实体已配重排、请求 Config 为 null」调用检索，断言不触发 `RerankAsync`——证明库字段不是检索读取点（Agent 路径结构上不读库字段） |
| T6 发布体检 | 绑定 ≥2 库未配重排 → Warning；已配 / 单库 / 关闭召回 → 无 issue |
| T7 评测 | proxy rerank 组输出对照报告（仅 `MUDADMIN_RECALL_EVAL=1`），断言两组指标均已计算且报告落盘 |
| T8 契约 | 新端点/新属性属「允许新增」，`MudAdmin.ContractTests` 全绿；推荐以 `MUDADMIN_CONTRACT_UPDATE=1` 刷新 baseline 并审查 diff |
| T12 trace 文案 | 配置了重排 + `RerankEnabled=false` → rerank 阶段 note 为「重排总开关已关闭」；未配置 → 「未配置重排模型」 |

### 6.2 前端

| 用例 | 断言 |
|---|---|
| T9 verify-panel | rerank 下拉默认值 = 库配置（workspace 字段）；清空后 payload 不含 `rerankModelKey`；选项加载失败降级不阻断 |
| T10 form-modal | 重排字段提交载荷正确；清空传 null；仅改重排不触发「重建索引」确认（与 Embedding 换模型的行为区分） |
| T11 发布确认 | Warning issue 文案展示 + 二次确认可继续（前端为通用 issue 渲染，复用现有交互，无需新增组件） |

### 6.3 手工回归

- 库内问答：配/不配/配了已停用模型三种状态下的回答与 trace；
- 召回测试：A/B 对比、耗时差、配额提示；
- 智能体问答回归：确认库级字段零影响；
- `Ai:Rag:RerankEnabled=false` 时全链路忽略重排（部署层门禁）。

---

## 7. i18n 文案增补清单

`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json` 双语同步：

| key | zh-CN 建议 | 用途 |
|---|---|---|
| `rerankFieldLabel` | 重排模型（库内问答） | FIX-01 表单字段 |
| `rerankFieldExtra` | 仅作用于本库问答与召回测试默认；智能体对话以智能体配置为准；变更无需重建索引 | FIX-01 tooltip |
| `rerankFieldPlaceholder` | 不启用库内问答重排 | FIX-01 |
| `previewRerankLabel` | 重排模型 | FIX-02 召回测试下拉 |
| `previewRerankPlaceholder` | 不启用重排 | FIX-02 |
| `previewRerankQuotaHint` | 重排调用将计入所选模型每日配额；部署启用本地 ONNX 且选择本地重排模型时不消耗配额 | FIX-03 |
| `rerankModelsLoadFailed` | 重排模型列表获取失败，已降级为不启用 | FIX-02（表单与召回测试共用） |

说明（v1.1 修订）：
- 删除原 `publishRerankWarning`：发布体检 issue 文案由后端中文常量返回、前端原样展示，添加前端词条会成为死代码。
- 原 `previewRerankLoadFailed` 与表单侧需求合并为 `rerankModelsLoadFailed`，避免两处近似文案漂移。
- 沿用既有 key：`modelDisabled`、`dimension`、`confirmChange` 等，不重复新增。

---

## 8. 数据、配置与种子影响

| 项 | 影响 |
|---|---|
| 数据库 | `ai_knowledge` 新增可空列 `rerank_model_key`，由 FreeSql `UseAutoSyncStructure(true)` 按实体映射自动同步（列注册在 `AiKnowledgeEntityMappings.cs`），**无手工 DDL、无数据迁移**；旧行 null = 行为不变 |
| 配置键 | **无新增**（方案 A 不引入部署键）：`config.manifest.json` 双向门禁不受影响；若评审改选方案 B（决策点 D-1 备选），须同步登记 `Ai:Rag` 新键及消费方 |
| 种子数据 | 无新增菜单/字典/参数（复用知识库现有页面与权限码），`SeedDataArchitectureTests` / `SeedDiff` 不受影响 |
| 菜单权限 | 复用 `ai:knowledge:query` / `ai:knowledge:list` 既有权限码，不新增 access_path |

---

## 9. 门禁与验证命令

```powershell
# 后端（backend/ 下）
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests          # OpenAPI baseline + 黄金报文更新后必须全绿
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests
# 离线集成测试（沿用 AGENTS.md 既有 filter）
# 评测（可选）：
$env:MUDADMIN_RECALL_EVAL=1; dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests --filter RecallEvaluationTests

# 前端（frontend/ 下）
pnpm typecheck
pnpm --dir admin test:unit src/views/system/ai-knowledge/__tests__/verify-panel.test.ts
pnpm --dir admin test:unit src/views/system/ai-knowledge/__tests__/knowledge-form-modal.test.ts
pnpm lint
pnpm check:boundaries
```

---

## 10. 风险、取舍与回滚

| 编号 | 风险 | 等级 | 应对 |
|---|---|---|---|
| RK-01 | 库级重排字段被误解为影响智能体检索 | 中 | 表单文案 + I-1 单测（T5）+ 本文档 §4.2 三重固定 |
| RK-02 | 召回测试重排调用消耗配额引发投诉 | 中 | FIX-03 UI 提示 + 文档口径先行修订；本地 ONNX 作为零成本替代 |
| RK-03 | rerank-models 端点权限码选择不当导致某角色下拉不可用 | 低 | 决策点 D-2 明确；加载失败降级为「不启用」不阻断 |
| RK-04 | 发布体检 Warning 过度打扰（大量单库智能体也提示） | 低 | 触发条件限定「绑定 ≥2 库」（D-3），单库不打扰 |
| RK-05 | 评测 proxy 被误读为线上收益 | 低 | 报告标注「相对增益上界」；不进门禁断言（FIX-05） |
| RK-06 | 契约变更遗漏 baseline 更新导致 ContractTests 红 | 低 | T8 明确纳入 B1 交付；OpenAPI baseline diff 属预期变更 |

**回滚**：新列可空，回退代码即可；无配置开关、无种子变更、无数据迁移。库级字段清空即关闭该库重排，无需回滚数据库。

---

## 11. 验收清单

- [ ] FIX-01 库内问答按库配置执行重排；模型不可用降级融合原序；智能体检索零影响（I-1 有单测）
- [ ] FIX-02 召回测试可选择重排模型并 A/B 对比；trace rerank 阶段可见；权限受限时优雅降级；工作台摘要返回库级默认值
- [ ] FIX-02b trace note 区分「未配置」与「总开关关闭」
- [ ] FIX-03 FR-3.8 文档口径修订与 UI 配额提示同步交付
- [ ] FIX-04 发布体检在「召回开启 + 未配重排 + 绑定 ≥2 库」时返回 Warning，可确认继续
- [ ] FIX-05 离线评测输出 null / rerank-proxy 两组对照指标；门禁模式行为不变
- [ ] FIX-06 引导文案中英双语对齐
- [ ] 后端全部套件（ArchTests / ContractTests / UnitTests / Modules.AiKnowledge.Tests / 离线 IntegrationTests）全绿
- [ ] 前端 `typecheck` / `lint` / `test:unit` / `check:boundaries` 全绿
- [ ] `config.manifest.json` 与种子数据零变更（或如改选方案 B 已同步登记）

---

## 附录 A · 文件级改造清单

| 文件 | 改动 |
|---|---|
| `backend/modules/MudAdmin.Modules.AiKnowledge/Domain/AiKnowledge.cs` | 新增 `RerankModelKey` 属性 + `ChangeRerankModel` |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Persistence/AiKnowledgeEntityMappings.cs` | 注册可空列 `rerank_model_key`（v1.1 补充） |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Application/AiKnowledgeScopeResolver.cs` | `DefaultRecall` 改为按库解析 `RerankModelKey` |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Application/AiKnowledgeCommands.cs` / `AiKnowledgeValidators.cs` | 载荷增补字段；`EnsureAiRerankModelAsync` 保存期校验（存在 / Rerank 类型 / 启用） |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Application/AiKnowledgeQueries.cs` / `ReadModels/AiKnowledgeQueryHandlers.cs` | 新增 `GetAiKnowledgeRerankModelsQuery` + Handler；`DecorateAsync` 与工作台摘要映射重排字段 |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Application/AiKnowledgeRetriever.cs` | FIX-02b：rerank trace note 区分未配置 / 总开关关闭 |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Controllers/AiKnowledgeController.cs` | 新增 `GET rerank-models` 端点（query/list any-of） |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Dtos/AiKnowledgeDtos.cs` | Vo / Bo / UpdateBo / WorkspaceVo 增补 `rerankModelKey`；新增 `AiKnowledgeRerankModelOption`（不含 `AiKnowledgeMapping.cs`，v1.1 更正） |
| `backend/framework/MudAdmin.Application/System/AiAgentPublishValidator.cs` | `knowledge_rerank_suggested` Warning |
| `backend/tests/MudAdmin.Modules.AiKnowledge.Tests/*` | T1~T5、T7、T12 新增用例；评测扩展 |
| `backend/tests/MudAdmin.UnitTests/AiAgentVersionTests.cs` | T6 发布体检用例 |
| `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` | （推荐）新端点与新字段 diff 刷新 |
| `frontend/admin/src/api/ai/knowledge/model.d.ts` / `index.ts` | 类型（含 Workspace）与 `rerank-models` API 封装 |
| `frontend/admin/src/views/system/ai-knowledge/knowledge-form-modal.vue` | 可选重排字段（含「无需重建索引」提示） |
| `frontend/admin/src/views/system/ai-knowledge/components/verify-panel.vue` | 重排下拉 + 配额提示 + 降级占位 |
| `frontend/admin/src/views/system/ai-knowledge/documents.vue` | 向 verify-panel 传递工作台返回的库级重排默认值（v1.1 补充） |
| `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json` | §7 key 双语对齐 |
| `docs/需求说明-06-AI知识库.md` | FR-3.8 口径修订；FR-1.1/FR-3.3 增补库内问答重排描述 |

## 附录 B · 待评审决策点

| 编号 | 决策 | 推荐 |
|---|---|---|
| D-1 | 库内问答重排配置位置：**A 知识库可选字段（仅库内问答 + 召回测试默认）** / B 部署级默认键 `Ai:Rag:ScopeChatRerankModelKey`（需登记 config.manifest + ConfigConsistencyValidator） / C `AiDialog` 前端传参 | **A**：与「知识库级分块覆盖」既有范式一致，库所有者自治；B 把决策权上移部署层，库所有者不可控；C 违背 PRD-07 §5.2「对话端点不开客户端可调检索参数」决策，否决 |
| D-2 | `rerank-models` 端点权限码：`ai:knowledge:list`（镜像 embedding-models 先例）/ `ai:knowledge:query`（召回测试最小权限）/ **两者 any-of** | **any-of**（v1.1 修订）：召回测试主消费方只有 query；表单编辑者通常只有 list。`RequirePermission` 默认 Any 模式，双码一次覆盖两类角色，避免任一场景下拉整体 403 |
| D-3 | 发布体检 Warning 触发条件：绑定 ≥2 库 / 就绪文档总数 ≥N / 无条件提示 | **绑定 ≥2 库**：数据现成（`GetKnowledgeIdsAsync` 已有）、成本为零、与「多库融合收益最高」的产品判断一致；文档数阈值需新查询且校准依赖 FIX-05 数据 |
| D-4 | rerank-proxy 评分函数形态（二元组重叠 + 位置惩罚的具体权重） | 实施时以「null 组指标不被 proxy 扰动、proxy 组 Recall@1 有可观测增益」为校准目标，报告中注明 proxy 局限 |

## 附录 C · 合规声明

> 本方案为产品设计与系统架构参考，具体实施请结合公司合规与法务要求确认。
