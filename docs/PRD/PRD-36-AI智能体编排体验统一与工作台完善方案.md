# PRD-36 · AI 智能体编排体验统一与工作台完善方案

> 版本：v1.1（定稿）　状态：已评审确认，待实施　日期：2026-12-25
> 角色：产品经理 + 系统架构师
> 关联基线：`docs/需求说明-05-AI.md`（FR-4 智能体、FR-9 模板）、`docs/需求说明-06-AI知识库.md`（FR-6 智能体融合）
> 承接：`docs/PRD/PRD-34-AI智能体编排与运行时能力完善方案.md` §12 前端设计、§19.1 表单驱动编辑器 MVP；复用 PRD-33 检索工具化成果
> 参考标杆：钉钉审批流 / 宜搭流程设计（交互拆解与取舍见 §3.6）；现有隐藏路由标签页先例为代码生成编辑页（`tool/gen-edit/index/:tableId`）
> 范围：管理端智能体的**编辑承载、产品模型、入口、编排编辑体验与运行闭环**；不重做图引擎、不重做节点组件、不改变 graph 运行协议
> 落地形态：分阶段演进（P0 闭环诊断 → P1 编辑标签页与去模式化 → P2 编排视图与配置接管 → P3 运行期收敛评审），旧数据不强制迁移
> v1.1 定稿变更：编辑承载由「全屏弹层」改为「主工作区标签页（隐藏菜单路由）」；向导仅用于新建/模板创建，编辑用自由分节 + 侧向导航；编排编辑作为标签页内的第二级视图（`?view=graph`）；新增钉钉流程设计参考拆解与细化。

---

## 0. 摘要（先读这里）

1. **问题不在"按钮放哪"，而在模式心智、编辑承载与闭环缺位**：图编排卡在配置弹窗的「编排设计」Tab 内，配置式与图式并列暴露且语义未收敛；画布与属性面板挤在弹窗内，无法承载图编辑；卡片与列表看不出谁在用编排；创建路径长却缺少引导；「配置了不生效」缺少可验收的闭环证据。
2. **产品决策：取消用户可见的「编排模式」，收敛为单一模型**——一个智能体只有一份配置，「编排」是编辑配置的深入层（能力），不是与配置并列的第二种模式。默认体验仍是表单，只有在需要确定性流程时才展开为图。
3. **承载决策：智能体编辑升格为主工作区标签页**（隐藏菜单路由 + 现有 `useTabs` 标签体系），编辑页内提供两级视图：`配置`（分节编辑）与`编排图`（图编辑）；不再使用弹窗，也不在弹层里嵌套弹层。
4. **创建引导：新建/模板创建走向导，编辑已有走自由分节**。向导强调"从空到可发布"的冷启动；编辑强调"高频局部修改"的效率，二者共用同一草稿表单与校验。完成向导不等于发布，发布仍是独立动作与权限。
5. **不新建运行引擎**：图引擎、编译器、发布体检、节点描述符、模板种子、事件/回放/评测均已在 PRD-34 落地，本方案全部复用；唯一新增后端能力是**配置 → 初始图的投影器**与**运行期配置接管矩阵对齐**。
6. **先修闭环再改体验**：P0 必须以可复现的验收用例定位并修掉「发布 → 运行 → 试聊 → 事件/回放」链路断点，否则承载与工作台做完仍然是"配置了不生效"。

---

## 1. 现状与问题（代码核查）

### 1.1 已具备的架构能力（可直接复用）

| 能力 | 位置 | 本方案用法 |
| --- | --- | --- |
| 编排 DTO 与 DSL 契约（节点/边/变量/布局） | `backend/framework/MudAdmin.Api.Contracts/Ai/AiOrchestrationContracts.cs`、`frontend/packages/contracts/src/ai/orchestration.ts` | 投影器产出的 DSL 直接沿用现有类型，不新增 DSL 结构 |
| 节点组件描述符注册表（17 类节点 + paramSchema） | `backend/modules/AiOrchestration/Core/Components/AiNodeComponentRegistry.cs` | 配置视图与编排视图的调色板、属性面板继续由后端下发驱动，不前端硬编码 |
| 后端唯一编译器与编译端点 | `AiWorkflowCompiler`；`POST /ai/orchestration/compile`、`GET /ai/orchestration/components` | 保存/发布/编排视图即时校验共用同一权威 |
| 发布体检 | `backend/framework/MudAdmin.Application/System/AiAgentPublish/OrchestrationPublishRule.cs` | graph 发布前校验图、节点模型与工具授权；本方案不改判定口径 |
| 图运行入口与节点端口 | `AiOrchestrationRunner`、`AiOrchestrationRunContextProvider`；`AiChatTurnService` 按快照 `OrchestrationMode` 分流 | 保持双运行链不动；只补会话层配置消费 |
| 模板种子与套用 | `AiAgentTemplateSeeds`（5 套 graph 模板）、`POST /ai/orchestration/templates/{key}/apply` | 投影与模板套用共用"服务端不落库返回预填"的交互范式；模板新建时作为向导弹窗的预填 |
| 运行/挂起/恢复端点 | `AiOrchestrationController`（runs / pending / resume / preempt / stop / state） | 编排视图试运行与对话时间线复用 |
| 前端编排编辑状态 | `frontend/admin/src/views/ai/agent/composables/use-workflow-editor.ts` | 抽为编排视图与概览共用，不复制第二份实现 |
| 评测与回放页 | `frontend/admin/src/views/ai/eval/*` | 图发布后的回归验收入口，不新增 |
| 试聊草稿 | `AiTurnPreparedInput.PreviewAgentVersionId` 与弹窗底部「试聊草稿」 | 编排视图的试运行复用同一通道 |
| **标签页编辑先例** | 代码生成编辑页：种子隐藏菜单 `tool/gen-edit/index/:tableId`（`InstallSeedData.cs` `GenEditMenu`，`Hidden: true`）、`router/component-views.ts` 登记、列表页 `router.push` 打开、编辑页 `useTabs().setTabTitle/closeCurrentTab`、路由由 `router/access.ts` 按后端菜单生成 | 智能体编辑页照搬该范式，新增一条隐藏菜单路由 |
| **草稿保存与并发** | `SysAiAgentCommands.cs`：草稿保存为更新同一草稿版本（`ResolveUpdateSourceAsync` / `UpdateDraft`），并带 `DraftVersion` 乐观并发（`MarkExpectedVersion`） | 支持标签页自动保存草稿，不产生版本洪水；多标签同时编辑可被乐观锁发现 |
| **未保存离开拦截先例** | 设计器页 `views/workflow/form/design.vue` 使用 `onBeforeRouteLeave` + `beforeunload`；`packages/stores/src/tabbar.ts` 的 `closeTab` 无关闭前钩子 | 标签页编辑页必须自带离开守卫 + 自动保存，不依赖标签栏关闭确认 |
| 动态路由与权限 | `router/access.ts` 读取后端菜单 `component/perms/hidden/i18nKey`；`componentViews` 白名单；菜单 i18n 与 `MenuI18nSeedArchitectureTests` 双向校验 | 隐藏菜单的 perms 复用 `ai:agent:edit`，不新增权限码 |

### 1.2 现有问题（与本方案直接相关）

| 编号 | 问题 | 证据 |
| --- | --- | --- |
| P-1 | **双模式并列暴露，且心智不对等**：配置式是表单，图式是画布，两者塞在同一弹窗的 5 个 Tab 里，用户需先做一次"模式决策"才能写配置 | `agent-draft-modal.vue` 的 `AgentOrchestrationTab.vue` 内含 `modeOptions` 单选与 `RadioGroup` |
| P-2 | **画布无承载空间**：图编辑（调色板 + 节点列表 + 属性面板）内嵌在弹窗 Tab 内，缺少连线可视化、全屏、试运行与节点执行反馈；`use-workflow-editor` 已是表单驱动 MVP（PRD-34 §19.1） | `AgentOrchestrationTab.vue`（约 389 行，双栏 grid）、`use-workflow-editor.ts` |
| P-3 | **编辑承载是弹窗**：智能体配置项多（5 组 + 交互 + 编排 + 发布），弹窗有遮罩与高度限制，不适合长时间编辑、对照与试运行；且现有未保存关闭拦截逻辑绑定在 `useVbenModal` 上 | `agent-draft-modal.vue` 的 `onBeforeClose`、`draftModalApi` |
| P-4 | **列表与卡片不可辨识**：`AiAgent` 视图与卡片不展示编排状态，操作区只有编辑配置/版本历史/发布/停用/删除，编排入口不可发现 | `ai-agent-card.vue`、`frontend/admin/src/api/ai/agent/model.d.ts` 的 `AiAgent` 无 `orchestrationMode` |
| P-5 | **配置消费不对称（「配置了不生效」的结构性来源）**：graph 分流只读取了 `workflow` 与 `knowledge`，而配置表单仍可编辑运行配置（模型/提示词/采样）、知识召回、技能与工具、运行预算；其中部分字段（提示词为 `promptKey` 引用、技能版本 `skillVersionIds`、采样参数、`retrievalMode/agenticDepth/strictNoHit/noHitReply`）在现有节点参数 schema 中无对应项 | `AiOrchestrationRunContextProvider.PrepareAsync`；`AiOrchestrationTab` 仍渲染配置 Tab；`AiNodeComponentRegistry` 中 Agent 节点仅含 `modelKey/systemInstruction/userTemplate/toolNames/subAgentIds/mcpServerIds/maxTurns/allowWriteTools/inputMap`，LLM 节点含采样参数但无工具循环 |
| P-6 | **模式切换语义悬空**：`OrchestrationMode` 随草稿保存、随发布快照冻结（`AiAgentConfigNormalizer` 拒绝 graph 无 workflow），但 UI 可随时切换且无迁移、无回退、无"已发布版本仍走旧图"的提示 | `agent-draft-config.ts` 的 `buildAgentConfig` 按 `form.orchestrationMode` 提交或置空 `workflow` |
| P-7 | **创建缺少引导**：新建智能体需要从零填 5 组配置才能达到可发布；没有步骤感，容易漏配模型/提示词直接点保存 | `agent-draft-config.ts` 默认值与 `agent-draft-rules.ts` 校验只在点保存时汇总 |
| P-8 | **闭环缺证据**：用户反馈「编排功能未生效」，但当前缺少"发布快照含 workflow → 运行命中 graph 分流 → 运行记录/事件落库 → 时间线可见"的端到端验收用例与界面呈现 | 现有单测/集成覆盖编译与运行局部，缺少该链路的可复现验收用例 |

### 1.3 「未生效」诊断清单（P0 必须逐项给出结论）

以下任一项断链都会表现为"选了 DAG 但没生效"，P0 需在一次性 SQLite 环境下用集成用例固化（`Category=Component`）：

1. 草稿保存后快照 JSON 是否真的包含 `orchestrationMode: "graph"` 与非空 `workflow`（检查 `AiAgentConfigCodec`/Normalizer/前端 `buildAgentConfig`）；
2. 发布快照是否冻结了同一份 `workflow`，`OrchestrationPublishRule` 通过后版本号/快照 ID 是否被运行侧读到；
3. `Ai:Orchestration:Enabled` 是否开启（`AiOrchestrationRunner` 中关闭时直接回落）；关闭时的用户提示是否缺失；
4. 试聊草稿（`PreviewAgentVersionId`）与正式会话是否都命中 graph 分流（`AiChatTurnService` → `TryDispatchStreamAsync`）；
5. graph 运行是否落库（`sys_ai_workflow_run`、检查点、执行事件），对话侧能否看到节点阶段帧与运行时间线；
6. 节点参数与配置表单字段的一致性（P-5 的未映射字段是否被静默忽略）。

---

## 2. 目标与非目标

### 2.1 目标

- 用户界面**不再出现「编排模式」选择**；新建/编辑智能体的默认路径只有一个：填写配置。
- 智能体编辑**升格为主工作区标签页**，可长时间编辑、可切走再回来、可与列表/其他智能体并行对照；创建有向导，编辑有分节导航。
- 编排成为**可进入、可预览、可回退**的编辑层：在编辑标签页内切到「编排图」视图，一键生成初始图、编辑图、试运行、发布、移除编排均有明确语义。
- 卡片/列表能一眼识别编排态；入口在卡片与列表都能直达编辑页对应视图。
- graph 模式下哪些配置生效、哪些由图接管、未映射项如何提示**有唯一口径**，并由测试守护。
- 发布 → 试聊 → 运行时间线 → 回放/评测形成可验证闭环；「未生效」有复现用例与界面证据。
- 不破坏既有 config 模式行为，不改图执行协议，不新增持久化表。

### 2.2 非目标（本期不做）

- 不重写图执行器、不引入 VueFlow 画布（仍按 PRD-34 §12：表单驱动 MVP 为基线，画布交互另行评审；§3.6 已给出钉钉画布交互中可先以表单/列表等价实现的部分）。
- 不删除 config 运行链（`AiTurnEngine` 分流保留；运行期收敛见 P3 评审门槛）。
- 不新增导航菜单（仅新增 1 条 `Hidden: true` 的编辑页路由）；不做移动端编排编辑。
- 不新增节点类型；不修改 PRD-34 已定的检查点/恢复/提案确认语义。
- 不做自动数据迁移（旧智能体仍按 config 运行，仅在用户主动进入编排时投影）。
- 不做多人实时协作/在线协同编辑（钉钉审批有"多人可见/锁定"，本项目是单人编辑 + 乐观并发，不引入协同协议）。

---

## 3. 产品模型（核心决策）

### 3.1 单一模型：一个智能体，一套配置

```
智能体（资产）
 ├─ 基础信息 / 交互增强        ← 会话层，始终生效
 ├─ 默认配置（表单）           ← 模型、提示词、知识召回、技能与工具、运行预算（无编排图时生效）
 └─ 编排图（可选的能力层）     ← 在图运行期接管「默认配置」中被接管的字段
```

- 用户可见状态只有两种：**默认配置**（无图）与**已编排**（有图）。「模式」一词从用户界面消失。
- 数据上 `OrchestrationMode` 继续作为快照内部字段（缺省 `config`），`graph` 等价于"有图且发布快照冻结了图"；契约保持兼容，不新增模式值。
- 首次进入编排时由系统代为生成初始图（§3.4），用户不感知"切换模式"，只感知"展开为图"。

### 3.2 编辑承载：主工作区标签页 + 两级视图

```
智能体列表（标签页）
  └─ 新增 / 编辑智能体（工作区标签页，隐藏路由 /ai/agent-edit/index/:agentId）
       ├─ 顶部：标题（智能体名 / 必填校验摘要）、视图切换「配置 | 编排图」、保存草稿、试运行、发布、更多（版本历史 / 删除草稿 / 关闭）
       ├─ 配置视图（?view=config，默认）
       │    ├─ 新建态：向导（步骤条 + 当前步表单 + 上一步/下一步/保存草稿退出）
       │    └─ 编辑态：左侧分节导航 + 右侧当前分节表单（不限制顺序）
       └─ 编排图视图（?view=graph）
            ├─ 未编排：默认配置摘要 + 【进入编排】（投影生成初始图）
            └─ 已编排：三栏编排编辑（调色板/节点树 + 画布区 + 属性面板）+ 顶部工具栏（校验/试运行/保存/发布/移除编排图）
```

- 原有 5 个配置 Tab（基础信息 / 运行配置 / 知识召回 / 技能与工具 / 交互增强）保留为**配置视图的分节**，组件复用现有 `components/agent-draft/*`，交互控件不变。
- 两级视图由路由 query `view` 表达，刷新可复现；`step`（向导步骤）同样进 query，便于刷新恢复与排障。
- 标签页标题由 `setTabTitle` 动态设置为 `编辑智能体 · {name}`（新建态为 `新增智能体`），保存草稿后更新；关闭当前页用 `closeCurrentTab` 返回列表。
- 同一智能体重复打开时激活已有标签，不新开（按路由 fullPath 判断；新建态固定为 `new` 一个标签）。

### 3.3 状态与流转

| 当前状态 | 用户动作 | 结果 | 备注 |
| --- | --- | --- | --- |
| 无（列表点新增） | 打开新建标签页 | `/ai/agent-edit/index/new?view=wizard&step=1`（模板新建附 `templateKey`） | 未保存前不落库；关闭时提示未保存 |
| 新建（向导） | 逐步填写并保存草稿 | 首次保存得到草稿版本，`router.replace` 到 `/ai/agent-edit/index/{agentId}?view=wizard&step=N` | 保留同一标签页，不新开标签 |
| 新建（向导） | 跳过/直接保存草稿 | 允许，草稿态，校验问题留在分节/字段上 | 发布前必须过体检 |
| 新建（向导） | 点【完成】 | 保存草稿；引导去试运行或发布（不自动发布） | 发布仍是独立动作 |
| 默认配置（编辑） | 切到「编排图」→【进入编排】 | 自动保存草稿 → 投影生成初始图 → 写入草稿 → 进入图编辑 | 前端不生成图；已有图时不覆盖 |
| 已编排 | 编辑并保存草稿 | 自动/手动保存仅更新草稿；线上版本不变 | 草稿自动保存策略见 FR-B |
| 已编排 | 发布 | 自动保存草稿 → 发布体检（图编译 + 节点模型/工具授权）→ 通过后冻结快照 | 复用 `OrchestrationPublishRule` |
| 已编排（草稿） | 移除编排图 | 二次确认后清空草稿 `workflow`、`orchestrationMode=config`、保存草稿；线上已发布版本不受影响 | 界面提示"线上仍运行已发布版本" |
| 已编排（草稿） | 试运行 | 走草稿快照的 graph 分流，右侧/底部展示节点阶段与时间线 | 复用既有试聊通道 |
| 已发布 graph 版本 | 运行期 | `AiChatTurnService` 按快照分流到 graph；无图版本保持 config | 既有行为，补验收证据 |
| 列表/卡片 | 点【编辑配置】/【编排】 | 打开对应编辑标签页并激活到 `view=config` / `view=graph` | 已存在则激活并切换视图 |

### 3.4 配置 → 初始图投影规则（后端唯一实现）

进入编排时后端从**当前草稿版本**读取配置并解析，生成可编译的初始图（不落库，返回 DSL + 未映射项清单）；前端把结果写回草稿并走既有保存。

**投影前校验（硬前置）**：`modelKey` 非空、提示词可解析或已填写 `systemInstruction` 来源；否则返回可定位错误（字段级），不生成半成品图。

**节点生成规则**：

| DSL 节点 | 生成条件 | 参数来源 |
| --- | --- | --- |
| `Begin`（开始） | 恒生成 | 默认 `outputAs=text` |
| `Retrieval`（知识检索） | `knowledge.recallEnabled` 为真且 `knowledge.ids` 非空 | `knowledgeIds=ids`、`queryTemplate="{{sys.query}}"`、`topK`、`threshold`、`rerankModelKey` |
| `Agent`（智能体） | 恒生成，作为主节点（保留工具循环与子智能体能力，等价于 config 单 Agent 行为） | `modelKey`、`systemInstruction`=解析后的提示词内容（`promptKey` 在服务端按版本解析）、`toolNames`、`mcpServerIds`、`subAgentIds`、`maxTurns` 由运行预算派生或使用默认值 |
| `Message`（消息输出） | 恒生成，终态 | `template="{{<主节点>.content}}"`；存在检索节点时 `grounding=true` |

**边**：`Begin → Retrieval? → Agent → Message`（无检索时跳过 Retrieval），`sequential`。

**字段接管与未映射项（必须返回 `warnings` 并在界面展示）**：

| 配置字段 | 投影后处置 | 说明 |
| --- | --- | --- |
| `modelKey`、提示词内容 | 写入 Agent 节点 | 提示词解析失败时保留 warning 并回填原始提示词文本，不阻塞 |
| `parameters.*`（采样/推理） | 需要 Agent 节点参数对齐（见 FR-G/FR-G.3）；对齐前返回 warning | 现状 Agent 节点无采样参数，不允许静默丢弃 |
| `skills.toolNames / mcpServerIds`、`orchestration.subAgentIds` | 写入 Agent 节点 | `skills.skillVersionIds` 需节点能力对齐或运行上下文注入，未对齐前返回 warning |
| `knowledge.*` 中 `retrievalMode/agenticDepth/strictNoHit/noHitReply` | 无对应节点参数 | 返回 warning 并提示由检索节点参数/条件分支表达 |
| `orchestration.maxMessages/maxContextChars/maxReferenceDepth`、`governance.allowModelOverride` | 运行预算，**不进入节点**，继续在运行上下文按快照读取（FR-G.2） | 属会话级治理，禁止硬塞进 DSL 造成双源 |
| `basic.*`（开场白/推荐追问/记忆/命令/chatMode）、`visibleDomains`、`icon/name/status` | 会话层，始终生效，不投影 | 与图无关 |

### 3.5 配置接管矩阵（唯一口径，界面据此态化）

| 配置区域 | 默认配置（无图） | 已编排（有图） | 界面表现 |
| --- | --- | --- | --- |
| 基础信息（名称/图标/域/状态/agentKey） | 生效 | 生效 | 正常可编辑 |
| 交互增强（开场白/推荐追问/记忆/命令/chatMode/openQuestions） | 生效 | 开场白/推荐问题/命令/背景图由会话层读取生效；chatMode/自动推荐追问/记忆/模型覆盖仅 config 引擎消费，graph 下不生效（页签内提示，见 §11） | 正常可编辑 + 图模式下显示不生效字段提示 |
| 运行配置（模型/提示词/采样/模型覆盖） | 生效 | **由图节点接管**；表单改为只读并显示"已由编排图节点接管"与当前节点摘要 | 只读 + 提示 + 跳转编排图视图 |
| 知识召回（知识库/召回参数/未命中策略） | 生效 | **由检索节点接管**；只读并提示未映射项 | 只读 + 提示 |
| 技能与工具（工具/MCP/技能版本/子智能体） | 生效 | **由智能体节点接管**；只读并提示未映射项 | 只读 + 提示 |
| 运行预算（maxMessages/maxContextChars/maxReferenceDepth） | 生效 | 生效（运行上下文按快照读取） | 正常可编辑 |

> 接管矩阵是产品契约：若某字段两边都生效或两边都不生效，都必须在此表登记并由测试固化；禁止出现"表单可改但运行期不读"的静默项。

---

### 3.6 标杆参考：钉钉流程设计的交互拆解与本项目取舍

钉钉审批流/宜搭流程设计的核心体验是"列表 → 独立设计页签 → 顶部视图切换 → 三栏编辑 → 自动保存与显式发布 → 版本与预览"，与本次方向一致。逐项拆解如下：

| 钉钉交互 | 本质 | 本项目落点 | 取舍 |
| --- | --- | --- | --- |
| 独立设计页签（多标签并行打开多个流程） | 长时编辑有空间、不互相打断 | 编辑标签页 `/ai/agent-edit/index/:agentId`，每智能体一个标签 | **借鉴**（§4 FR-B） |
| 顶部「表单设计 / 流程设计」切换 | 配置与编排是两个层级，不是两种模式 | 编辑页顶部「配置 / 编排图」视图切换，`?view=` 持久化 | **借鉴**（§4 FR-D） |
| 左侧流程节点树/步骤导航 | 长内容可定位、可折叠 | 配置视图左侧分节导航 + 校验红点；编排视图左侧调色板 + 节点树 | **借鉴**（§4 FR-C/FR-E） |
| 中间画布（节点卡片、正交连线、缩放/缩略图） | 图的可视化编辑 | 本期保持表单驱动 MVP（调色板/节点列表/边列表/属性面板）；VueFlow 画布作为后续增强单独立项 | **部分借鉴**：交互模式对齐，画布实现不承诺 |
| 在节点/连线上「+」插入 | 插入节点不翻表单 | 编排视图节点卡片提供「+ 下游节点」快捷插入、边列表可改边类型；落点见 FR-E | **借鉴**（表单等价实现） |
| 右侧属性面板随选中节点切换，必填即时提示 | 属性驱动、错误就地可见 | 复用 `paramSchema` 动态表单 + 编译器问题按 `nodeId+field` 定位 | **借鉴** |
| 条件分支横排 + 默认分支 | 分支可读、优先级明确 | `Condition/Switch/Categorize/Scored` + `branch` 边；属性面板用分支列表管理顺序与默认分支 | **借鉴**（不改节点语义） |
| 草稿自动保存 + 显式发布，发布前校验定位 | 不丢编辑、发布可控 | 自动保存草稿（更新同一草稿版本）+ 发布体检；顶栏状态显示"已保存/未保存/保存中/冲突" | **借鉴** |
| 版本历史 / 查看旧版 / 回滚 | 可追溯、可恢复 | 复用既有版本历史与回滚；顶栏【更多 → 版本历史】打开既有弹窗 | **借鉴** |
| 试运行 / 预览（不发布也能验证） | 发布前闭环 | 试运行抽屉复用试聊草稿通道，展示节点阶段帧与时间线 | **借鉴** |
| 节点执行态高亮（运行/失败/已完成） | 运行可感知 | 试运行时间线高亮 + 既有运行记录/回放；本期不承诺画布内实时高亮 | **部分借鉴** |
| 发起人/审批人/抄送人等固定角色节点、加签/转交/代理、表单字段与流程强绑定 | 审批域特有 | 不采纳：本项目节点是模型/工具/知识/控制（DAG），不是审批角色；流程与配置解耦 | **不借鉴** |
| 钉钉的固定线性流程骨架 | 单线审批 | 不采纳：本项目是 DAG，支持并行、循环、子图 | **不借鉴** |
| 在线协同编辑/管理员锁定 | 多人协作 | 不采纳：单人编辑 + `DraftVersion` 乐观并发提示 | **不采纳** |

---

## 4. 功能需求（EARS）

### FR-A 去模式化（界面单轨）

- FR-A.1 系统**应**从管理端智能体编辑页与列表中移除「编排模式」单选及其文案；任何界面文案不再以"配置式/编排图模式"作为并列选项呈现。
- FR-A.2 系统**应**保留契约字段 `OrchestrationMode` 与 `Workflow` 的序列化与校验语义；新建保存默认配置时仍提交 `orchestrationMode=config`、`workflow=null`，字段为空时按 `config` 归一。
- FR-A.3 当 `OrchestrationMode` 未显式提交或为 `config` 时，运行期行为**应**与当前 config 链路逐字一致（既有回归用例零改动通过）。
- FR-A.4 当智能体草稿为 `graph` 但 `workflow` 为空、或发布快照图缺失时，保存/发布**应**被后端拒绝并给出可定位原因（移除编排图时前端同步置 `orchestrationMode=config` 并清空图）。
- FR-A.5 系统**应**在草稿与发布快照中保持"有图 ⇔ graph"的不变式；不允许出现 `graph` 且无图、或 `config` 且带图的持久化状态。

### FR-B 编辑工作区标签页

- FR-B.1 系统**应**将智能体新增/编辑从弹窗升格为管理端主工作区标签页：新增一条 `Hidden: true` 的隐藏菜单路由 `agent-edit/index/:agentId`（组件 `ai/agent/edit`，挂 `AiDirId` 下，权限复用 `ai:agent:edit`，不新增权限码），列表/卡片/模板入口通过 `router.push` 打开对应标签页。
- FR-B.2 系统**应**支持新建态与编辑态共用同一路由：新建打开 `agent-edit/index/new`，首次保存草稿得到智能体与草稿版本后 `router.replace` 为该 ID 的正式路径，不新开标签；模板新建附加 `templateKey` 由入口带入向导。
- FR-B.3 当同一智能体的编辑标签页已存在时，再次打开**应**激活已有标签并切换到目标视图，不重复创建标签；新建态 `new` 同样只保留一个标签。
- FR-B.4 编辑页**应**以路由 query 表达视图与步骤：`view=config|graph`（默认 `config`）、向导模式 `wizard=1` 与 `step=<序号>`；刷新或切回标签后可恢复到同一视图/步骤。
- FR-B.5 标签页标题**应**动态显示 `编辑智能体 · {名称}`（新建态 `新增智能体`），保存草稿/改名后同步更新；提供关闭当前标签并返回列表的操作。
- FR-B.6 系统**应**实现草稿自动保存：表单变更后防抖保存（约 1.5 秒，退避可配）、切换视图/标签前冲刷、发布/试运行/进入编排前强制保存最新草稿；保存走 `POST ai/agent/draft`（更新同一草稿版本），顶栏显示保存状态（已保存/保存中/未保存/失败/并发冲突）。
- FR-B.7 当自动保存遇到 `DraftVersion` 乐观并发冲突时，系统**应**停止自动保存并提示"该智能体已在其他标签或窗口被修改，请刷新或重新打开"，不静默覆盖他人修改。
- FR-B.8 系统**应**在离开编辑页时提供保护：脏数据时通过 `onBeforeRouteLeave` 拦截确认（页面级，不依赖标签栏关闭钩子）、注册 `beforeunload` 兜底；关闭当前标签走保存确认流程；关闭后台标签因自动保存为事实来源而不丢数据（关闭前允许少量防抖窗口丢失，按 FR-B.6 冲刷策略降低概率）。
- FR-B.9 编辑页**应**承载现有编辑能力：基础信息/运行配置/知识召回/技能与工具/交互增强/编排图，以及保存草稿、试运行、发布、版本历史（打开既有弹窗）、移除草稿/删除草稿；原弹窗入口（`agent-draft-modal.vue` 与 `draftModalApi`）从列表移除，避免双承载。
- FR-B.10 编辑标签页的权限与对象可见性**应**沿用既有智能体编辑规则（`ai:agent:edit` 及草稿可见域）；内置智能体允许编辑配置与图并显示内置提示，删除/资产操作保持现有禁止规则。
- FR-B.11 当编辑页保存/发布/删除成功时，列表标签页**应**在激活时刷新（`onActivated` 或等价机制），不展示过期数据。
- FR-B.12 编辑页**应**按路由缓存特性决定加载策略：不依赖 keepAlive 保存未落盘状态，以草稿接口为唯一事实来源；列表→编辑反复切换时不重复请求组件描述符等静态数据。

### FR-C 向导式新建与分节编辑

- FR-C.1 新建智能体（含从模板新建）**应**以向导呈现：步骤顺序为 基础信息 → 模型与提示词 → 知识与技能 → 交互增强 → 编排图（可选）→ 试运行与发布准备；步骤条显示当前位置与每步校验状态（有错标红）。
- FR-C.2 向导**应**允许任意步骤跳转、保存草稿退出、关闭标签后由草稿继续（不强制线性完成）；下一步前只做当前步的同步校验提示，不阻断跳转；发布前仍以完整校验与发布体检为准。
- FR-C.3 当从模板新建时，向导**应**展示模板预填内容与套用结果（含预填的图），并允许用户修改；套用后不再出现"模式选择"。
- FR-C.4 当编辑已有智能体（草稿/已发布）时，**应**使用自由分节模式：左侧分节导航显示各分节与校验状态，右侧展示当前分节表单；不启用向导，不限制填写顺序。
- FR-C.5 向导与分节**应**共用同一草稿表单、校验规则与保存流程；向导的【完成】仅保存草稿并给出下一步建议（去试运行/去发布），**不自动发布**；发布入口保持独立且受 `ai:agent:publish` 约束。
- FR-C.6 当配置不满足后续步骤前置（如未选模型）时，向导**应**在当前步就地提示并可继续浏览后续步骤，阻断只发生在保存失败或发布体检失败处，并给出可定位字段/节点。
- FR-C.7 向导步骤与编辑分节的切换**应**保留已填写内容与展开状态（同一表单实例，不在步骤间重建组件导致丢状态）。

### FR-D 编排视图与初始图投影

- FR-D.1 编辑页顶部**应**提供「配置 / 编排图」两级视图切换控件，切换写入 `?view=`；未编排时「编排图」视图展示默认配置摘要（模型、知识、工具、提示词来源）与【进入编排】，不展示空画布。
- FR-D.2 当用户点击【进入编排】时，系统**应**先强制保存最新草稿，再调用投影端点生成初始图；配置不满足投影前置（缺模型/提示词）时定位到配置视图对应字段并提示，不生成半成品图；已有图时**不覆盖**。
- FR-D.3 系统**应**提供后端投影能力：入参为智能体 ID（读取当前草稿版本配置与提示词解析），出参为 `AiWorkflowDsl` + `warnings[]`（字段、原因、建议动作）；端点 `POST /ai/agent/{id}/orchestration/project`，归 OpenAPI `resource` 组，权限复用 `ai:agent:edit`。
- FR-D.4 投影器**应**按 §3.4 规则生成初始图，且生成结果必须能通过 `POST /ai/orchestration/compile`（否则视为投影缺陷，返回错误而非放行）；投影器**应**幂等（同一草稿重复调用结果语义一致）。
- FR-D.5 前端**应**把投影结果写回草稿表单并立即保存（走既有草稿接口），然后进入图编辑；**不得**在前端复制节点生成规则或持有节点 schema 副本。
- FR-D.6 当存在未映射项时，系统**应**在编排视图顶部以可关闭的警示条展示（字段、原因、建议动作），并允许点击定位到对应配置字段或节点参数；未映射项不得静默丢失。
- FR-D.7 已编排时，编排视图**应**提供【移除编排图，恢复默认配置】：二次确认后清空 `workflow`、置 `orchestrationMode=config`、保存草稿并回到配置视图；界面提示"已发布版本不受影响，线上仍运行已发布版本"。
- FR-D.8 已编排时，配置视图**应**按 §3.5 接管矩阵将运行配置/知识召回/技能与工具置为只读，并显示"已由编排图节点接管"、节点摘要与跳转编排视图的入口；基础信息与交互增强保持可编辑。

### FR-E 编排视图编辑能力

- FR-E.1 编排视图（已编排）**应**为三栏布局：左栏为分类调色板（来自 `GET /ai/orchestration/components`，按 category 分组）+ 节点树（可点击定位、删除、显示校验状态）；中栏为画布区（本期为表单驱动 MVP：节点卡片列表/流程顺序与边列表，支持「+ 下游节点」快捷插入与边类型修改）；右栏为属性面板（节点基础信息、`paramSchema` 动态参数、分支/出边配置）。
- FR-E.2 编排视图**应**提供顶部工具栏：返回配置视图、校验（调 `POST /ai/orchestration/compile`）、试运行、保存草稿、发布（触发发布体检）、移除编排图；并显示编译状态与问题清单（`nodeId + field`，可点击定位节点与字段）。
- FR-E.3 编排视图**应**复用 `use-workflow-editor`（组件清单、节点增删、边维护、编译回显、变量选择）；所有变更写入同一 `form.workflow`，保存仍走既有草稿接口，不产生第二份状态。
- FR-E.4 编排视图**应**提供试运行入口（右侧或底部抽屉，可折叠），复用既有试聊草稿通道与运行时间线/节点阶段帧；试运行前强制保存最新草稿，草稿图不合法时优先展示编译问题。
- FR-E.5 编排视图**应**按 `frontend/scripts/component-budgets.json` 预算拆分组件（页面容器 + 调色板/节点树 + 画布/节点与边列表 + 属性面板 + 工具栏 + 试运行抽屉），新增文案走 vue-i18n 既有命名空间 `pages.ai.agent.*`。
- FR-E.6 编排视图**不应**提供模式单选、内嵌空画布或未编排时的空白编辑区；未编排时只展示摘要与进入入口。

### FR-F 卡片与列表

- FR-F.1 系统**应**在智能体列表视图（`SysAiAgentVo` 对应前端 `AiAgent`）补充编排态字段（`orchestrationMode`，可选补充 `workflowNodeCount` 摘要），用于卡片标签展示；字段缺失时按 `config` 处理。
- FR-F.2 卡片**应**显示编排标签：未编排显示"默认配置"，已编排显示"编排图"；已发布/草稿状态标签保持现状。
- FR-F.3 卡片【编辑配置】与列表操作列【编辑】**应**打开编辑标签页（`view=config`）；卡片操作区新增【编排】入口（权限 `ai:agent:edit`）：未编排时进入编辑标签页的编排视图（缺模型/提示词时在页内定位提示），已编排时直达编排视图；不替换也不压缩现有 5 个动作。
- FR-F.4 列表表格视图**应**在对应列展示编排态标签（或与状态列合并展示），不新增筛选之外的行为。

### FR-G 配置接管与运行对齐

- FR-G.1 系统**应**按 §3.5 接管矩阵决定字段是否可编辑；graph 草稿下被接管的配置区只读并展示接管提示与当前节点摘要，交互增强与基础信息保持可编辑。
- FR-G.2 系统**应**在运行上下文按快照继续读取运行预算（`orchestration.maxMessages/maxContextChars/maxReferenceDepth`）与治理字段（`governance.allowModelOverride`）；若当前 graph 链路未读取，P2 需补齐并加测试；`governance.allowModelOverride` 在图下的语义二选一并写入接管矩阵与界面提示（推荐：图模式下禁用覆盖并提示，理由：图节点模型是流程契约的一部分）。
- FR-G.3 系统**应**完成节点能力对齐：Agent 节点参数按需补充采样/推理参数（`temperature/topP/maxOutputTokens/reasoningEffort/reasoningOutput`）与 `skillVersionIds`（或在运行上下文按快照注入），使 §3.4 的字段投影不再产生"可编辑但不生效"项；新增参数须同步描述符 schema、编译器校验与契约基线。
- FR-G.4 系统**应**明确 `questionRecommend/memory/openScript/commands/chatMode` 在 graph 会话中的消费路径：由会话层继续消费的，需补验收用例证明生效；不支持的，界面明示不支持而非静默忽略。
- FR-G.5 系统**应**确保 graph 运行中的写动作、挂起、恢复、事件与回放行为保持不变，不因本方案引入第二套确认或计数口径。

### FR-H 运行闭环与可验证性

- FR-H.1 系统**应**提供一条离线可跑的端到端验收用例（`Category=Component`）：从默认配置投影初始图 → 保存草稿 → 发布体检 → 试聊/会话命中 graph 分流 → 运行记录与执行事件落库 → 时间线查询返回节点阶段。用例失败时输出断链阶段。
- FR-H.2 当 `Ai:Orchestration:Enabled=false` 且存在已发布 graph 智能体时，系统**应**在运行侧给出明确不可用提示（而非静默回落导致"配置不生效"的错觉），并在管理端智能体页面给出总闸关闭提示（可复用现有配置诊断）。
- FR-H.3 系统**应**在编排视图试运行与对话侧展示 graph 运行时间线（节点阶段、失败节点、挂起/恢复状态），复用既有 runs/pending/resume 端点与已有时间线组件。
- FR-H.4 系统**应**在发布体检失败时保持既有"节点 id + 字段"定位；编排视图与配置视图直接复用该结果，不做第二套校验。

### FR-I 模板与新建衔接

- FR-I.1 当用户从模板新建（`POST /ai/orchestration/templates/{key}/apply` 返回预填，含 graph 模板）时，系统**应**打开新建编辑标签页的向导并预填模板图与配置；模板套用**不应**再提供"模式选择"。
- FR-I.2 当模板套用后用户进入编排视图时，展示模板图与套用结果；移除编排图按 FR-D.7 处理（保留基础配置字段，清空图）。
- FR-I.3 系统**应**保持模板只读预览与种子来源不变，不新增前端模板资产。

### FR-J 审计、文案与门禁

- FR-J.1 投影端点为只读计算：需在 `OperLogDeclarationArchitectureTests` 白名单登记豁免（若规则强制写操作全量 `[OperLog]`），并显式声明权限；其余新增入口沿用现有 `[OperLog]` 声明。
- FR-J.2 系统**应**同步契约基线（新增投影 DTO、`SysAiAgentVo` 新增字段）并按 `contract-gate.ps1 -UpdateBaseline` 人工审查 diff；前端 `pnpm check:api-drift` 需通过。
- FR-J.3 系统**应**新增隐藏菜单种子（`InstallSeedData` 的 `AiDirId` 下，`Hidden: true`，`perms=ai:agent:edit`，`I18nKey=menu.ai.agentEdit`），并同步前端 zh-CN/en-US 语言包 `menu.json`，过 `MenuI18nSeedArchitectureTests` 与 SeedDiff/SeedSmoke；若为菜单附加 meta 选项，按既有 `menu.ext` 机制处理，不新增种子字段。
- FR-J.4 系统**应**保证无新增配置键（复用 `Ai:Orchestration:Enabled`）、无新增权限码（复用 `ai:agent:*`；隐藏菜单不引入新 code）、无新增字典、无硬编码节点清单与无硬编码业务枚举。
- FR-J.5 系统**应**保证新增/修改文案进入 `pages.ai.agent.*` 与 `menu.*` 对应语言包（zh-CN/en-US 双向同步）；注释符合仓库注释门禁。

---

## 5. 系统架构设计

### 5.1 后端落点与分层

| 变更 | 落点 | 理由与约束 |
| --- | --- | --- |
| 投影器 `AiWorkflowProjector` | `backend/framework/MudAdmin.Application/System/AiAsset/Projection/`（纯转换，入参草稿配置 + 提示词解析结果，出参 `AiWorkflowDsl` + warnings） | `modules/AiOrchestration` 不得引用 `MudAdmin.Application`/`MudAdmin.AI`，提示词与配置解析在 Application 层；Application 可直接用 Contracts 的 DSL 类型，不反向依赖模块 |
| 投影端点 | `POST ai/agent/{id}/orchestration/project` 落在 `hosts/MudAdmin.Api/Controllers/Ai/AiAgentController.cs`（OpenAPI `resource` 组） | 宿主控制器可调用 Application 投影服务；与既有 `POST ai/agent/draft` 同控制器，权限与 OperLog 归属一致 |
| 列表摘要字段 | 既有 `SysAiAgentVo`（`MudAdmin.Api.Contracts/Dtos/System/AiAssetDtos.cs`）增 `orchestrationMode`（可选 `workflowNodeCount`），读模型 `SysAiAgentQueryHandlers` 从草稿/发布快照摘要读取 | 仅读快照已有字段，不查模块表；若快照 JSON 未含则返回缺省 `config`，避免读模型反向依赖模块 |
| 运行上下文补读 | `AiOrchestrationRunContextProvider`（`MudAdmin.AI`）补读运行预算/治理字段；节点端口/参数透传按 FR-G.3 | 该适配器本就属于 `MudAdmin.AI`，不触碰模块边界；新增节点参数仅改 Contracts schema/描述符与编译器校验 |
| 节点参数对齐 | `AiNodeComponentRegistry`（Agent 节点补充采样/技能版本参数）+ `AiWorkflowCompiler` 参数校验 + `AiWorkflowRunner` 节点执行透传 | 描述符是唯一事实来源；新增参数须同步 `@mud/contracts/ai` 与契约基线；禁止前端私加字段 |
| 校验口径 | 复用 `OrchestrationPublishRule` 与 `POST /ai/orchestration/compile` | 不在 Application 复制节点编译规则 |
| 隐藏菜单种子 | `backend/framework/MudAdmin.Seeding/InstallSeedData.cs` 新增隐藏菜单（`AiDirId` 下、`Hidden: true`、`component=ai/agent/edit`、`perms=ai:agent:edit`、`I18nKey=menu.ai.agentEdit`），菜单路径 `agent-edit/index/:agentId` | 复用种子治理与 `GenEditMenu` 先例；无新增权限码；`SeedDiff`/`SeedSmoke` 复核 |
| 持久化 | **无新增表、无新增实体映射** | 草稿/版本/运行/事件表均已存在 |
| 配置与权限 | 复用 `Ai:Orchestration:Enabled`、`ai:agent:edit`/`publish` | 不新增配置键与权限码，避免 manifest/permissions 基线扩散 |

**边界检查**：投影器不识别节点运行时行为，只做字段映射与默认图装配；图的合法性仍以编排模块编译器为唯一权威。投影失败（缺模型/缺提示词）在 Application 校验并返回字段级错误，不进入模块。

### 5.2 前端落点与承载

| 变更 | 落点 | 说明 |
| --- | --- | --- |
| 隐藏菜单与路由 | 种子 `AiDirId` 下新增 `agent-edit/index/:agentId`（Hidden）；`router/component-views.ts` 增 `'ai/agent/edit.vue'` | 与代码生成编辑页同范式（`tool/gen-edit/index/:tableId`）；管理端路由由后端菜单驱动，隐藏菜单不进入侧栏 |
| 编辑页容器 | 新增 `views/ai/agent/edit/index.vue`：解析 `route.params.agentId`（`new` = 新建）与 query（`view`/`wizard`/`step`/`templateKey`）；provide 草稿上下文（复用 `AGENT_DRAFT_CONTEXT_KEY` 与现有 composables） | 直接复用 `agent-draft-modal.vue` 内的草稿初始化/保存/发布逻辑，抽出为可复用 composable（如 `use-agent-edit-page`），避免复制 |
| 配置视图 | 分节容器 + 复用 `components/agent-draft/*` 五个分节组件；新建态叠加向导步骤条（步骤与分节映射复用同一组件） | 不改分节内部表单语义；向导与编辑态仅外壳不同 |
| 编排视图 | 新增 `views/ai/agent/edit/orchestration/`：`OrchestrationView.vue`（容器）+ 调色板/节点树、画布区（节点与边列表）、属性面板、工具栏、试运行抽屉；复用 `use-workflow-editor` | 原 `AgentOrchestrationTab.vue` 的图编辑部分迁入并升级；移除 `RadioGroup` 与模式文案 |
| 顶部栏与状态 | 编辑页顶栏：标题（`setTabTitle` 动态）、视图切换、保存状态（已保存/保存中/未保存/失败/冲突）、保存草稿、试运行、发布、更多（版本历史/移除编排/删除草稿/关闭） | 发布/试聊按钮从弹窗底部迁移到顶栏；`useTabs().closeCurrentTab` 返回列表 |
| 自动保存与守卫 | `use-agent-autosave`：表单变更防抖保存、视图切换/发布/试运行前冲刷、`onBeforeRouteLeave` 脏数据拦截、`beforeunload` 兜底；乐观并发冲突提示 | 草稿保存更新同一版本并带 `DraftVersion`；关闭后台标签由自动保存兜底，不改动 `@mud/stores` 共享 tabbar |
| 列表/卡片 | `ai-agent-card.vue` 增编排标签与【编排】按钮；`index.vue` 操作改为打开编辑标签页（`router.push('/ai/agent-edit/index/:id?view=...')`），移除 `draftModalApi` 的新增/编辑调用；`onActivated` 刷新 | 保留卡片【版本历史】弹窗与删除/停用/发布快捷操作；表格视图透传 |
| 模板新建 | `index.vue`「从模板新建」改为打开新建标签页 `.../new?view=wizard&templateKey=...`，由向导调用 `aiAgentTemplateApply` 并预填 | 模板预览仍用既有只读预览 |
| API | `src/api/ai/agent` 或 `src/api/ai/orchestration` 增投影函数（仅走 `runtime.http`）；`model.d.ts` 增摘要字段 | 接口模块只做薄封装；静态端点需入 OpenAPI 基线（`check:api-drift`） |
| 组件预算 | 编辑页/编排视图拆分后单文件控制在默认预算（SFC 600 / `<script setup>` 250 / TS 350）内；大块内容按视图懒加载 | 运行 `pnpm check:component-budgets` |
| 测试迁移 | 现有 `agent-draft-modal.test.ts`（1300+ 行）拆分：草稿逻辑用例迁至 composable/编辑页测试，弹窗专属用例随组件删除；新增编辑页/向导/自动保存/标签路由用例 | 不与旧弹窗双轨并存，避免测试双写 |

**工具链约束**：编辑页请求仍走 `@mud/core` 的 `runtime.http`；共享包不新增 `import.meta.env`/应用别名；不复制任何节点 schema 到前端；所有按钮权限用 `v-access:code`。

### 5.3 运行期收敛（P3，仅评审不承诺）

本方案 P0~P2 保持 `AiChatTurnService` 双链。若后续要兑现"运行期单一模型"（PRD-34 §0.2.3 的最终形态），前置条件：

1. 图链已补齐 config 会话层能力验收：流式帧、思考、引用绑定、推荐追问、记忆、开场白、配额三段式、写提案、挂起续跑；
2. 既有 config 回归基线逐字通过（含延迟流式与用量口径）；
3. 在**发布时**将默认配置投影并冻结为单节点图（`OrchestrationMode=graph`），不要求用户显式进入编排；
4. 图链有稳定的编译/运行监控与失败降级策略，删除 `AiTurnEngine` 分流需单独立项与回滚预案。

P0~P2 不触碰上述内容，避免把体验改造与运行时重构捆绑。

### 5.4 关键流程

**流程 1：列表 → 新建向导**

1. 列表点【新增智能体】或【从模板新建】：`router.push('/ai/agent-edit/index/new?view=wizard&step=1[&templateKey=...]')`；已存在 `new` 标签则激活。
2. 编辑页初始化空草稿（或模板预填），渲染向导步骤条与当前步；步骤变化写 `?step=`。
3. 用户下一步/任意步骤跳转/随时保存草稿：首保存`POST ai/agent/draft` 得到 `agentId + draftVersionId`，`router.replace('/ai/agent-edit/index/{id}?view=wizard&step=N')`，更新标签标题。
4. 向导【完成】保存草稿并提示去试运行或发布；用户可继续留在编辑页或关闭标签返回列表。

**流程 2：列表/卡片 → 编辑标签页**

1. 点【编辑配置】→ `router.push('/ai/agent-edit/index/{id}?view=config')`；点【编排】→ `router.push('.../{id}?view=graph')`。
2. 编辑页加载智能体草稿（回填现有 `applyAgentConfig` 与关联引用）、渲染分节/编排视图。
3. 表单变更自动保存（防抖）；切视图/发布/试运行前冲刷；冲突时提示并停止自动保存。
4. 关闭当前标签：无脏数据直接 `closeCurrentTab`；有脏数据先提示保存/放弃；返回列表后列表 `onActivated` 刷新。

**流程 3：默认配置智能体首次进入编排**

1. 配置视图或编排视图点击【进入编排】→ 强制保存草稿。
2. 调 `POST ai/agent/{id}/orchestration/project`；后端读取草稿配置、解析提示词（版本化）、按 §3.4 生成 DSL + warnings。
3. 前端写回 `orchestrationMode='graph'`、`workflow=dsl`，保存草稿（自动/显式），切到 `?view=graph`；展示 warnings 与编译校验结果。
4. 用户在工作区内编辑、校验、试运行或发布；返回配置视图时被接管字段只读提示。

**流程 4：编排图视图编辑与发布**

1. 工具栏/属性面板/节点树的操作只写 `form.workflow`；自动保存草稿或手动保存。
2. 校验调 `POST /ai/orchestration/compile`，问题按节点/字段定位；试运行调试聊草稿通道并展示节点阶段与时间线。
3. 发布前强制保存草稿并触发发布体检；失败项回到编排视图定位；成功后版本冻结、列表标签刷新。

**流程 5：移除编排图**

1. 编排视图【移除编排图】→ 二次确认（说明只影响草稿、线上版本不变）。
2. 前端置 `workflow=null`、`orchestrationMode='config'` 并保存草稿；切回配置视图，字段恢复可编辑；若草稿曾发布 graph 版本，界面提示"线上仍运行已发布版本"。

**流程 6：模板新建**

1. 列表「从模板新建」打开 `new?view=wizard&templateKey=...`；向导首步展示模板预填并保存为草稿。
2. 保存后 replace 为带 ID 的向导/编辑路径；用户在向导中调整或切到编排视图查看模板图；不出现模式选择。

### 5.5 数据模型与契约（变更清单）

- **无新表、无新实体、无新事件类型**；复用 `sys_ai_agent`、`sys_ai_agent_version`（快照 JSON 内 `orchestrationMode`/`workflow`）、`sys_ai_workflow_run`、`sys_ai_workflow_checkpoint`、`sys_ai_execution_event`。
- 契约新增（同步 `docs/contracts/*.json` 与 `@mud/contracts/ai`，经 `contract-gate.ps1 -UpdateBaseline`）：
  - `AiWorkflowProjectionRequest`（可空，仅调试/未来扩展）、`AiWorkflowProjectionResult { workflow, warnings[] }`、`AiWorkflowProjectionWarning { field, message, suggestion }`；
  - `AiAgentVo`/`SysAiAgentVo` 增 `orchestrationMode`（与可选 `workflowNodeCount`）；
  - Agent 节点参数新增（FR-G.3）按新增参数同步 schema 与契约类（仅新增，不破坏既有 `Disallow` 反序列化；旧快照不含新参数按缺省处理）。
- 投影端点的 JSON 仅新增字段，不做破坏性变更；前端 `check:api-drift` 需同步基线。
- 种子新增：隐藏菜单 1 条（路径 `agent-edit/index/:agentId`，`Hidden: true`，`perms=ai:agent:edit`，`component=ai/agent/edit`，`I18nKey=menu.ai.agentEdit`），菜单文案同步 `menu.json`（zh-CN/en-US）。

### 5.6 门禁影响清单

| 门禁/基线 | 需同步内容 |
| --- | --- |
| `contract-gate.ps1` 基线 | 投影 DTO、`SysAiAgentVo` 摘要字段、Agent 节点新增参数 |
| `pnpm check:api-drift` | 新端点入 OpenAPI 基线；新增投影 API 薄封装 |
| `permissions.baseline.json` / `pnpm check:permissions` | 不新增权限码（复用 `ai:agent:*`；隐藏菜单 perms 引用既有 code） |
| `OperLogDeclarationArchitectureTests` | `project` 只读端点白名单登记与理由 |
| `SeedDiff` / `SeedSmoke` / `SeedDataArchitectureTests` | 新增隐藏菜单种子与语料；一次性库双遍同步幂等 |
| `MenuI18nSeedArchitectureTests` / `pnpm check:i18n` / `check:i18n-namespaces` | `menu.ai.agentEdit` 与 `pages.ai.agent.*` 新文案双向一致 |
| `pnpm check:component-budgets` | 编辑页/编排视图拆分后的文件与预算；删除 `AgentOrchestrationTab` 相关旧拆分/弹窗后复核 |
| `pnpm check:dup` / `check:boundaries` | 不跨应用/共享包复制编辑逻辑；不新增越界依赖 |
| `config.manifest.json` | 不新增键；若 FR-H.2 需要展示总闸状态，复用既有键 |
| `DirectoryLayoutArchitectureTests` / 仓库注释门禁 | 新目录落在允许的 `views/ai/agent/edit/**`；注释遵守 G-1~G-5 |
| 前端单测 | 迁移 `agent-draft-modal.test.ts`，新增编辑页/向导/自动保存/路由用例；`router/access.test.ts` 相关的 componentViews 断言更新（若用） |

### 5.7 关键文件落点清单（实施参考）

| 类型 | 文件 | 动作 |
| --- | --- | --- |
| 后端 | `framework/MudAdmin.Application/System/AiAsset/Projection/AiWorkflowProjector.cs` | 新增投影器 |
| 后端 | `hosts/MudAdmin.Api/Controllers/Ai/AiAgentController.cs` | 新增 `project` 端点 |
| 后端 | `framework/MudAdmin.Api.Contracts/Dtos/System/AiAssetDtos.cs` | `SysAiAgentVo` 增字段 |
| 后端 | `framework/MudAdmin.Persistence.FreeSql/ReadModels/System/AiGovernance/SysAiAgentQueryHandlers.cs` | 摘要读取 |
| 后端 | `framework/MudAdmin.Ai/Orchestration/AiOrchestrationRunContextProvider.cs` | 运行预算/治理补读（FR-G.2） |
| 后端 | `modules/AiOrchestration/Core/Components/AiNodeComponentRegistry.cs`、`Core/Compile/AiWorkflowCompiler*.cs`、`Core/Runtime/AiWorkflowRunner.cs` | Agent 节点参数对齐（FR-G.3） |
| 后端 | `framework/MudAdmin.Seeding/InstallSeedData.cs` | 隐藏菜单种子 |
| 前端 | `packages/foundation/src/i18n/langs/{zh-CN,en-US}/menu.json` | `menu.ai.agentEdit` |
| 前端 | `admin/src/router/component-views.ts` | 登记 `ai/agent/edit.vue` |
| 前端 | `admin/src/views/ai/agent/edit/index.vue` 及 `orchestration/*` | 新增编辑页与编排视图 |
| 前端 | `admin/src/views/ai/agent/composables/use-agent-edit-page.ts`、`use-agent-autosave.ts` | 从弹窗抽出可复用逻辑与自动保存 |
| 前端 | `admin/src/views/ai/agent/index.vue`、`ai-agent-card.vue` | 入口改 `router.push`、编排标签与按钮 |
| 前端 | `admin/src/views/ai/agent/agent-draft-modal.vue`、`components/agent-draft/AgentOrchestrationTab.vue`（及旧测试） | 删除/迁移（避免双承载）；分节组件保留复用 |
| 前端 | `admin/src/api/ai/agent/model.d.ts`、`api/ai/orchestration/index.ts` | 摘要字段与投影 API |
| 文档 | `docs/PRD/PRD-36-*.md` | 实施记录回填 |

---

## 6. 权限与安全

- 复用 `ai:agent:edit`（编辑页、投影、保存草稿、进入编排视图）、`ai:agent:publish`（发布体检）、`ai:agent:query`（详情读取）。
- 投影端点只读计算、不落库，但需防越权读取他人草稿：按既有智能体编辑权限与对象可见域（`visibleDomains`）校验，由 Application 侧复用现有查询路径。
- 隐藏菜单只控制页面访问入口，不替代接口鉴权；接口侧继续按既有 `ai:agent:*` 校验。
- 内置智能体允许编辑配置与图（符合现有规则），禁止删除；`isBuiltIn` 的只读提示与删除拦截保持现状。
- 不改变图运行期的工具授权、写动作提案、脱敏与配额口径；不新增出站能力。
- 模板套用、试运行均沿用现有会话与配额治理，不新增绕过路径。

---

## 7. 实施计划（按风险与价值排序）

| 阶段 | 内容 | 交付物 | 验收/门禁 |
| --- | --- | --- | --- |
| P0（修复闭环） | 按 §1.3 六项逐条定位并修复「发布 → 运行 → 试聊 → 时间线」断点；补齐 FR-H.1 端到端离线用例；补齐总闸关闭的显式提示（FR-H.2） | 断点修复、闭环用例、提示文案 | `gate.ps1` Fast 绿；用例可复现问题并转绿；记录断点结论到本文档实施记录 |
| P1（编辑标签页 + 去模式化 + 投影） | 隐藏菜单与编辑页容器（FR-B）；向导/分节（FR-C）；移除模式单选（FR-A）；投影器与端点（FR-D）；接管矩阵只读态（FR-D.8/FR-G.1）；列表摘要字段与卡片标签/入口（FR-F）；模板新建衔接（FR-I）；自动保存与离开守卫 | 后端投影 + 端点 + 种子 + 测试；前端编辑页/向导/概览、旧弹窗下线与测试迁移、契约基线更新 | ArchTests（模块边界）、ContractTests、SeedDiff/SeedSmoke、`gate.ps1`；`pnpm lint && typecheck && test:unit` |
| P2（编排视图升级 + 接管对齐） | 编排视图三栏与工具栏/试运行（FR-E）；warnings 展示与定位（FR-D.6）；FR-G.2 运行上下文对齐；FR-G.3 节点参数对齐；FR-G.4 会话层字段验证；FR-J 文案与门禁收口 | 编排视图组件拆分、试运行闭环、节点参数与契约同步、用例补齐 | `pnpm gate`（含体积/产物）；组件预算；i18n 门禁；图回归用例 |
| P3（运行期收敛，评审） | §5.3 的单一运行期收敛立项与可行性验证 | 独立 PRD 或评审记录 | 不纳入本期交付；需等价性回归基线通过 |

每阶段结束更新本文档 §11 实施记录（实际落点、偏差与未决项）。

---

## 8. 验收标准

- 管理端智能体的新增/编辑不再以弹窗呈现；点击新增/编辑/模板新建打开主工作区标签页；同一智能体重复打开不产生重复标签；标签标题正确显示智能体名称。
- 管理端新建/编辑智能体的任何界面均不存在"配置式（单智能体）/编排图（DAG）模式"单选；新建普通智能体保存后快照为 `config` 且 `workflow=null`，运行行为与改造前一致。
- 新建走向导：步骤条与校验状态可见，可任意步骤跳转、可随时保存草稿退出；首次保存后路由替换为带 ID 路径、不新开标签；【完成】不自动发布。
- 编辑已有走分节：不限制顺序；草稿自动保存有明确状态；发布/试运行/进入编排前最新草稿已保存；并发冲突有提示且不覆盖他人修改。
- 关闭当前标签/切换路由有未保存保护；关闭后台标签不产生"改了半天丢失"的体感（自动保存兜底）；返回列表时列表数据已刷新。
- 配置视图可切到编排图视图并保持 `?view=`；未编排时展示摘要与【进入编排】，已编排时展示三栏编排编辑与编译问题定位。
- 点【进入编排】在缺少模型或提示词时给出字段定位提示且不生成图；满足前置时生成可编译的初始图（含未映射项 warnings），重复点击不覆盖已有图。
- 编排视图可完成：加节点、改参数、连边、编译校验、保存草稿、试运行（看到节点阶段帧）、发布体检（看到节点 id + 字段定位）；重开编辑页不丢图。
- graph 草稿下，被接管的配置区只读且提示"已由编排节点接管"；交互增强与基础信息仍可编辑并生效；未映射项在编排视图可见，不存在"表单可改但运行期不读"的字段（由接管矩阵表与测试逐项对应）。
- 移除编排图后恢复默认配置态；已发布版本运行不受影响，界面有说明。
- 投影器、图编译、发布体检、运行分流、运行记录/事件与时间线形成离线端到端用例并全绿；`Ai:Orchestration:Enabled=false` 时有明确提示而非静默失效。
- 契约基线变更经人工审查；无新增权限码、配置键、种子字典；仅新增 1 条隐藏菜单种子且 Seed 相关门禁全绿；`./tools/gate.ps1` 与 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿，涉及构建与边界后 `pnpm gate` 全绿。

---

## 9. 风险与开放问题

| 编号 | 风险/问题 | 处置 |
| --- | --- | --- |
| R-1 | P-5 的部分字段只能通过新增节点参数对齐，可能牵动 DSL 契约、编译器参数校验与模板快照 | 作为 P2 独立提交；新增参数只增不改，旧快照缺省兼容；每项参数补编译校验与用例 |
| R-2 | 标签栏 `closeTab` 无关闭前钩子，关闭后台标签会直接移除缓存，可能丢失防抖窗口内的改动 | 以自动保存草稿为事实来源（防抖 1.5s + 关键动作前冲刷）；当前页关闭/路由离开用 `onBeforeRouteLeave` 拦截；不修改 `@mud/stores` 共享 tabbar（避免跨端影响） |
| R-3 | 弹窗升格为页面涉及测试迁移（`agent-draft-modal.test.ts` 1300+ 行）与旧入口清理，工作量可能被低估 | P1 单独立项排期；分节组件先复用，先建页面测试再删除弹窗测试；在实施记录登记实际工时 |
| R-4 | 自动保存可能造成频繁请求或并发冲突；草稿版本覆盖策略需与服务端一致 | 已确认保存是更新同一草稿版本并带 `DraftVersion` 乐观并发；前端防抖 + 失败退避 + 冲突停止保存并提示；补自动保存与非覆盖用例 |
| R-5 | 向导若强制线性完成会伤害编辑效率；若跳转随意又可能让用户漏配 | 向导仅服务新建/模板创建；允许跳转与保存草稿；发布体检做最终兜底；编辑态不启向导 |
| R-6 | `governance.allowModelOverride` 在图模式下的语义未定（覆盖哪个节点模型） | P2 内二选一并写入接管矩阵与界面提示（推荐：图模式下禁用覆盖并提示，理由：图节点模型是流程契约的一部分） |
| R-7 | graph 运行上下文对新读字段（运行预算/技能版本）的补齐可能改变现有 graph 行为 | 仅当快照字段存在时生效，默认值与原行为一致；加回归用例覆盖旧图快照 |
| R-8 | 「编排图」与模板套用的初始图重复（两个入口可能生成不同默认图） | 统一由同一个投影器生成默认图；模板是显式选择的预置图，二者不共用生成逻辑但都走同一编译器 |
| R-9 | P0 诊断若发现引擎层缺陷（如检查点/事件未落库），可能突破本方案范围 | 以缺陷单单独跟踪，本方案只负责体验与闭环；在实施记录登记缺口 |
| R-10 | 工作台表单驱动 MVP 的可用性仍弱于图形画布（钉钉画布交互只能以表单等价实现） | 本期通过三栏空间、分类调色板、「+ 下游节点」快捷插入、节点/边列表与即时校验改善；画布增强按 PRD-34 §12 结论另行评审（VueFlow 需 catalog/体积/边界门禁） |
| R-11 | 隐藏菜单需过种子与 i18n 双向校验，遗漏会导致启动/安装或 CI 失败 | 按 `GenEditMenu` 先例同步 `InstallSeedData`、`menu.json`（zh/en）、`component-views.ts`；本地跑 `SeedDiff`/`SeedSmoke` 与对应架构测试 |

---

## 10. 与既有文档的关系

- 本方案不修改 PRD-34 已定的图引擎、检查点、事件/回放与执行语义；仅承接其 §12「前端画布交互增强」与 §19.1「表单驱动编辑器 MVP」的后续体验问题。
- 若 P3 启动运行期收敛，需同步修订 PRD-34 §0.2（config 是 graph 退化特例的最终形态）与需求 05 FR-4 的编排模式表述；P0~P2 期间 `docs/需求说明-05-AI.md` 的既有口径不变。
- §3.5 接管矩阵与 FR-J 的门禁映射作为后续代码审查的验收清单，任何偏离须同时在本文档与对应 PRD 中登记。
- 升格为标签页后，PRD-36 早期版本中「全屏弹层承载工作台」的口径作废，以本文 §3.2/§5.2 为准。

---

## 11. 实施记录（待各阶段回填）

| 阶段 | 状态 | 实际落点/结论 | 偏差与遗留 |
| --- | --- | --- | --- |
| P0 | 基本完成 | 六项诊断结论：① 草稿经 `AiAgentConfigCodec.Parse/Normalize` 归一，本此补齐「有图 ⇔ graph」不变式（config 模式置空 `workflow`），草稿与发布快照顶层均携带 `orchestrationMode`/`workflow`；② 发布由 `AiAgentConfigCodec.Freeze` 冻结同一份 `workflow`，`OrchestrationPublishRule` 复用同一编译器；③ 总闸默认开启（`appsettings.Shared.json`），关闭时 `AiOrchestrationRunner.TryDispatch*` 显式抛 `AgentUnavailable` 不再静默回落，`AiWorkflowCompiler` 新增 `ORCHESTRATION_DISABLED` 问题使编排视图/发布体检直接可见；④ `AiOrchestrationRunContextProvider` 经 `AiAgentTurnResolver` 解析，草稿预览按 `PreviewAgentVersionId`、正式会话按已发布快照，两者均按 `OrchestrationMode` 分流；⑤ 运行/检查点/事件与时间线由既有 `AiWorkflowRunRecorder`、`IAiWorkflowRunStore` 与 `/ai/orchestration/runs` 承担，`AiOrchestrationResumeSQLiteTests` 已覆盖挂起落库与续跑时间线；⑥ Agent 节点新增采样/推理参数，投影器对未映射项输出 warnings（`prompt.version`/`skills.skillVersionIds`/`knowledge.*`），`skillVersionIds` 由快照与运行上下文注入 | FR-H.1 要求的「投影→保存→发布→试聊→时间线」单条离线端到端用例尚未补（现有用例分别覆盖编译、运行落库、挂起续跑与时间线）；FR-H.3 试运行复用既有草稿预览通道，编排视图未嵌入独立 runs 时间线；管理端总闸关闭提示通过编译问题与运行错误呈现，未新增独立能力诊断接口 |
| P1 | 完成 | 后端：新增 `AiWorkflowProjector`/`ProjectAiWorkflowCommand`、`POST /ai/agent/{id}/orchestration/project`（复用 `ai:agent:edit` + OperLog）、`SysAiAgentVo` 增 `orchestrationMode`/`workflowNodeCount`、`InstallSeedData` 新增隐藏菜单 `ai/agent/edit`（`Hidden: true`）、`AiAgentConfigNormalizer` 补齐不变式；前端：`edit/index/:agentId` 隐藏路由标签页（`fullPathKey: false` 同智能体单标签）、`edit/index.vue` 向导/分节与视图切换、`use-agent-edit-page`/`use-agent-autosave`（1.5s 防抖、冲突停写、离开守卫）、`orchestration-workspace.vue`（三栏、投影预检、warnings 定位、边/节点/属性编辑）、列表列与卡片标签/【编排】入口、旧 `agent-draft-modal.vue`、`AgentOrchestrationTab.vue` 与旧测试下线、预算清理；测试：新增 `AiWorkflowProjectionTests`、`agent-edit-page.test.ts`（33 例）、`agent-autosave.test.ts`（3 例）、`access.test.ts` 标签键用例，更新 `SeedPermissionCoverageTests`、`AiOrchestrationRunnerTests` | 契约基线（`openapi.baseline.json`/`permissions.baseline.json`）因本地无法执行 `dotnet test` 更新模式而手工同步，需在可构建环境复核；隐藏菜单可见子页断言按 `!menu.Hidden` 过滤；旧弹窗相关组件预算条目同步删除 |
| P2 | 部分完成 | 编排视图三栏/工具栏/试运行入口/warnings 定位完成；模板新建衔接（`applyTemplate` 对 graph 模板切 `view=graph`）完成；Agent 节点参数（`historyWindow/temperature/topP/maxOutputTokens/reasoningEffort/reasoningOutput`）与 `AgentNodeHandler` 透传完成；FR-G.4 明确 graph 不消费 `chatMode/自动推荐追问/记忆/模型覆盖`，交互增强页签在 graph 下显示提示文案（zh/en 同步），开场白/推荐问题/命令/背景图仍由会话层生效；FR-J 文案与门禁完成（中英文案同步、组件预算通过、无新增权限码/配置键/字典） | FR-G.2 运行预算（`maxMessages/maxContextChars/maxReferenceDepth`）与 `allowModelOverride` 在图运行链路的读取语义未落地，界面已提示模型覆盖不生效；FR-E.1 原「表单驱动 MVP」已按用户要求升级为可视化流程图设计器：基于 `workflow.layout`（不入语义哈希）自研 Vue+SVG 画布（节点拖拽、端口拉线、缩放平移、自动分层布局、小地图、下游快捷插入、边条件按门类型格式化、Loop/Parallel `parentId` 归属、撤销/重做与快捷键），拆分为画布/节点卡片/调色板与大纲/节点与连线属性/全局变量概览/工具栏/内嵌懒加载试运行抽屉共 10 余个独立组件，全部满足默认组件预算；原表单式连线列表已移除；前端整仓 `pnpm lint` 仍有其他无关文件既有错误，本次改动文件已清零；后端尚未完成一次成功编译与门禁运行；补充：FR-E.1 表单驱动 MVP 已按用户反馈升级为可视化流程图设计器（`orchestration/` 下画布/调色板/属性/概览/工具栏/懒加载试运行组件），支持节点拖拽、`workflow.layout` 坐标持久化、端口拉线、缩放平移、小地图、自动分层布局、撤销/重做、分支条件专用编辑器与内嵌试运行；原表单式连线列表已移除。 |
| P3 | 未开始（评审） |  |  |

- 编排体验迭代补充：P2 表单式编排 MVP 已升级为自研 Vue+SVG 可视化 DAG 设计器（分层自动布局、节点拖拽与端口拉线、分支条件可视化编辑、撤销/重做、画布内悬浮 Dock 与智能小地图、左栏折叠轨与右侧「属性 / 试运行」双 Tab 共存）；页头统一「试运行」主入口与内置标签提示，移除独立工具条、画布底部统计条及冗余校验/图例卡片，「移除编排图」收纳至页头更多菜单。
