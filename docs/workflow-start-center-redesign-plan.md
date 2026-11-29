# 发起流程中心：缺陷修复与钉钉式改造方案（评审修订版）

> 关联文档：`workflow-start-permission-plan.md`（发起范围与发起中心基线）、`workflow-form-process-integration-plan.md`（精确版本与 `expectedRevision`）、`workflow-module-remediation-plan.md`（工作流缺陷台账）。
> 本文增量于上述三份：以钉钉「发起审批」页为参照重构发起中心，并修复评审发现的链路断点。
> 前置约束：项目未发布，无历史数据兼容负担，允许一次性调整表结构、DTO 与前端组件树。
> **本版为四方评审后的修订版**：保留原方案中成立的部分，修正 7 处与现状不符或次优的结论，删除 5 项非必要范围，并补充 10 项原方案遗漏的缺陷。

---

## 0. 评审结论摘要

1. **主链路判断成立**：列表 → 发起范围过滤 → 表单详情 → 在线发起/业务表单跳转 → 实例启动 → 申请任务完成 → 单据投影，七段齐备；发起范围在列表、详情、启动三处一致校验（`WorkflowStartableFormResolver`、`GetStartableDefinitionFormQueryHandler`、`WorkflowInstanceStarter`），不存在越权发起口子。
2. **阻断缺陷成立但修复口径不完整**：前端确实从未提交 `expectedRevision`（`FlowFormCommands.cs:500-508` 必填）。但原方案让前端提交**列表**里的 `designRevision`，而详情返回的表单内容可能对应另一个修订号；列表与详情不同步时，会出现「用新修订号提交旧表单内容」的窗口。**正确做法是详情响应携带其所加载表单对应的修订号（以 `FlowFormVo.StartContext` 可选字段返回，避免破坏契约），提交使用详情返回值**（新增 A3）。
3. **产品方向成立，但范围需收敛**：搜索 + 统计 + 分类 Tab + 卡片网格 + 抽屉表单是合理的钉钉式形态；原方案中的「收藏」「`start_sort` 置顶」「虚拟滚动」「`task/summary` 新端点」均缺少必要性证据，且「收藏」与 `workflow-start-permission-plan.md` §2.3「不实现流程收藏」直接冲突，本版删除。
4. **存在 7 处与现状冲突的技术判断**（详见 §2）：
   - `StartableDefinitionVo` 已有 `Category`（流程分类 id），原方案再增 `FlowCategoryId` 会形成双字段；
   - 流程分类名已有 `[Translation(CategoryIdToName)]` 机制，原方案的手工批量查名是重复实现；
   - 分类树端点要求 `workflow:form:list`，发起人通常没有该权限，不能作为 Tab 数据源；
   - `icon` 存 iconify 名与「不新增 iconify 依赖」自相矛盾；
   - `core/idempotency.ts` 的幂等键只覆盖任务动作，且 `[RepeatSubmit]` 默认忽略 `Idempotency-Key`；
   - `task/summary` 混合 3 个权限码，单端点无法用特性表达部分授权；
   - 「分类 Tab = 流程分类一级节点」会把种子中的 `假勤管理` 归并到根节点 `OA审批`，实际只有一个 Tab。
5. **实施顺序**：阶段 A（阻断修复 + 详情契约）→ 阶段 B（后端展示元数据与分类口径）→ 阶段 C（前端重构 + 复用抽取）→ 阶段 D（服务端使用统计、流程预览）。

---

## 1. 现状基线（已复核）

### 1.1 调用链

| 层 | 位置 | 现状（复核结论） |
|---|---|---|
| 薄壳 | `frontend/admin/src/views/workflow/start/index.vue`、`frontend/home/src/router/access.ts` | 管理端与业务端复用同一 `FlowStartCenter`，成立 |
| 视图 | `frontend/packages/workflow/src/views/start/FlowStartCenter.vue`（691 行） | 布局、草稿、常用/最近、提交全部集中在一个文件，成立 |
| 表单渲染 | `views/start/FormRender.vue` + `form-runtime.ts` + `form-controls/*` | 白名单渲染、字段权限、公式、上传、动态加载 `@form-create`，成立 |
| 能力适配 | `admin/src/api/workflow/resolver.ts`、`home/src/api/workflow/index.ts` | `list / loadOnlineForm / startOnline` 三方法；`startOnline` 返回 `unknown`，成功态拿不到实例号 |
| 类型契约 | `packages/workflow/src/core/runtime-types.ts:156-178` | 缺 `designRevision`、`formVersionId`、分类名与展示元数据 |
| 后端读 | `GET /workflow/form/startable`、`GET /workflow/form/startable/{definitionId}` | `FlowFormQueryHandlers.cs:168-290` + `WorkflowStartableFormResolver.cs:14-56` |
| 后端写 | `POST /workflow/form/start` | `FlowFormCommands.cs:430-497` + `WorkflowFormStartService` |
| 引擎 | `WorkflowInstanceStarter.StartCoreAsync` | 范围校验、重复实例、绑定一致性、内置变量、开始监听器，成立 |

### 1.2 已经做对、重构中必须保留的能力

- 并发切换守卫：`chooseToken` 保证详情回包晚到时不会覆盖用户最新选择。
- 权限收回自愈：`refreshAfterAccessFailure` 在 401/403/601 时刷新列表并移除失效选择（401/403 语义正确；601 混杂并发冲突，需在阶段 C 拆分，见 B15）。
- 提交失败不清草稿；上传未完成先 `waitForUploads`；校验通过后再比对选择是否变化。
- 导航失败不误报「发起失败」（当前先报成功再跳转；阶段 C 改为抽屉内成功态）。
- 共享包零 `@/`、零 `import.meta.env`；表单渲染器唯一入口，服务端二次校验字段权限与表单内附件归属。

### 1.3 原方案与现状不一致的点

| 原方案表述 | 实际现状 | 处理 |
|---|---|---|
| "`StartableDefinitionVo` 补 `FlowCategoryId/FlowCategoryName`" | DTO 已有 `Category`（流程分类 id 字符串，`FlowFormDtos.cs:180-181`） | 复用 `Category`，只补 `CategoryName` |
| "按 `flow_category` 批量取分类名（一次查询）" | 已有 `[Translation(WorkflowConstants.CategoryIdToName, Mapper = nameof(Category))]`（`FlowDefinitionDtos.cs:30-32`），响应过滤器统一回填 | 直接标注 `[Translation]`，不手写查名 |
| "分类 Tab 直接拉 `GET /workflow/form/category/tree`（无权限）" | 该端点要求 `workflow:form:list`（`FlowFormController.cs:41-43`），纯发起人通常没有 | 不请求分类树；Tab 直接用列表返回的 `categoryName`（按服务端顺序分组） |
| "分类 Tab 为流程分类一级节点" | 种子 `OA审批(100) → 假勤管理(101) → 请假(103)`，演示定义绑定的是 `101 假勤管理` | Tab 取定义绑定的分类本身，不做祖级归并 |
| "`flow_definition.icon` 存 iconify 名" | 共享包只依赖 `@antdv-next/icons`，无 iconify 渲染器 | 存受控图标键，前端映射到 `@antdv-next/icons` |
| "前端用 `core/idempotency.ts` 生成幂等键" | `createTaskIdempotencyKey` 只接受 `approve/claim/reject/transfer`；`RepeatSubmitAttribute.UseIdempotencyKey` 默认 `false`，中间件直接忽略 `Idempotency-Key` | 不引入无效幂等键，依赖提交锁 + 服务端 `[RepeatSubmit]` |
| "新增 `GET /workflow/task/summary`" | 四个计数分属 `workflow:task:list` 与 `workflow:instance:currentList` 两个权限码 | 不新增端点，前端按权限并行复用现有分页端点 |
| "阶段 D 收藏（`flow_favorite`）" | 基线文档明确「不实现流程收藏」 | 删除 |

---

## 2. 四方评审意见

### 2.1 产品经理视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 问题是否存在 | 成立 | 在线表单流程不可发起（A1）是硬阻断；分组错位、业务表单在管理端点击后报错、草稿静默恢复、成功后强制跳待办均可在现有代码复现 |
| 方案是否可行 | 可行 | 卡片 + 抽屉符合发起场景；复用现有表单渲染器与发起范围模型，不引入第二套发起链路 |
| 方案是否必要 | 整体必要，局部不必要 | 搜索/分类/卡片/抽屉/抄送/附件必要；「收藏」「置顶排序」「最近」「虚拟滚动」「全局统计端点」不必要 |
| 业务逻辑完整性 | 有 5 处缺口 | ① 详情修订号未闭环；② 草稿跨版本恢复无判定；③ 权限收回与并发冲突共用 601；④ 抄送人选择对纯发起人 403；⑤ 成功态拿不到实例号 |
| 与既有业务能力关系 | 应复用而非新增 | 「常用」复用使用记录（服务端化后跨端）；「待处理/已处理/我发起的/抄送我的」复用现有分页总数；分类复用流程分类 |
| 结论 | 按本版收敛后实施 | 删除 5 项非目标，补齐 5 处业务闭环 |

**产品决策（本版锁定）**

1. **只保留「常用」区块，删除「最近」**：最近流程的价值已被「常用」的 `lastStartAt` 次序覆盖，两个区块会造成卡片重复与视觉噪声。
2. **Tab 口径 = 流程定义绑定的流程分类**，不向上归并；管理员希望合并展示时，应把流程绑定到目标分类。原因为种子数据把 `demo_leave` 绑定在 `假勤管理`，若按根节点归并则只剩 `OA审批` 一个 Tab。
3. **业务表单卡片直接跳转，不打开抽屉**；路由未注册时卡片禁用并提示，避免「点击后必然失败」。
4. **成功后停留抽屉**，提供「再发起一条」，并在宿主支持时提供「查看待办」；不强制跳转。
5. **不做收藏**：常用 + 搜索已覆盖高频入口；收藏需要权限、表、跨端同步与运营后台，收益不足。
6. **不做运营置顶（`start_sort`）**：分类内按流程名稳定排序；需要突出时用「常用」自然排序，避免新增设计器字段与维护成本。

### 2.2 系统架构师视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 前后端链路完整性 | 基本完整，但 4 处断点 | 详情无修订号、成功结果无类型、抄送人员目录权限不匹配、修订冲突无稳定错误码 |
| 架构合理性 | 合理 | 沿用 `WorkflowProvider` 注入 API；后端沿用 Query Handler + 读模型；不跨模块直写 |
| 与现有架构冲突 | 7 处需修正 | 双分类字段、重复翻译、分类树权限、iconify 依赖、幂等键语义、混合权限端点、一级分类归并 |
| 跨端边界 | 1 处冲突 | 发起中心硬编码 `/task/taskWaiting`，与 admin 产物「不得包含业务端路由」门禁冲突（B18） |
| 分层与门禁 | 可控 | 新查询处理器放 `ReadModels`，文件 <600 行；新增字段/详情包装 DTO；`ContractTests` 需更新基线 |
| 安全性 | 有 2 个缺口 | 抄送目录权限不匹配（过窄导致 403）；流程级附件 `fileId` 未做归属校验 |
| 结论 | 按 §5 契约修正后实施 | 详情通过 `FlowFormVo.StartContext` 返回修订号/版本/字段权限；分类复用 `Category + [Translation]`；预览复用 `FlowPreviewList` |

### 2.3 高级程序员视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 与现有功能重复 | 存在 4 处 | 分类名翻译、表单/流程分类字段、工作台常用流程卡片、审批弹窗的附件与抄送逻辑 |
| 冗余代码风险 | 中 | 原方案 11 个前端文件对 691 行组件属于过度拆分；建议 6 个视图组件 + 3 个 composable |
| 可复用资产 | 多 | `WorkflowUserPicker`、`WorkflowActionDialog` 的上传/抄送状态、`FlowPreviewList`、`parseDefinition`、`resolveBusinessFormRoute`、`FlowCategoryProjection` |
| 建议 | 先抽取再重构 | 阶段 C 先抽 `WorkflowAttachmentCopy.vue` 与 `core/start-presentation.ts`，再改页面，避免两份实现 |

**明确的复用/抽取清单**

| 现有实现 | 复用方式 |
|---|---|
| `views/task/WorkflowUserPicker.vue` | 直接复用为抄送人选择器 |
| `views/task/WorkflowActionDialog.vue:59-60, 169-234, 337-379` | 抽取 `views/task/WorkflowAttachmentCopy.vue`（附件上传 + 抄送人 + 列表标签），弹窗与发起抽屉共用 |
| `views/preview/FlowPreviewList.vue` + `core/model/parse.ts` | 发起前预览直接复用，后端返回脱敏 `DefJson` |
| `core/business-form.ts:98-127` | 卡片禁用判定复用 `resolveBusinessFormRoute`，不再新增路由校验 |
| `ReadModels/FlowCategoryQueryHandlers.cs:20-33` | 复用 `FlowCategoryProjection.Build` 的分类排序快照；分类名走 `[Translation]`，不使用其 `LoadNameMapAsync` |
| `home/src/views/dashboard/index.vue:68-84, 237+` | 复用新的 `StartFlowCard.vue` 渲染「常用流程」，避免两套卡片 |
| `flow-start-center.test.ts` | 保留竞态、权限自愈、草稿隔离用例，改写提交断言 |

### 2.4 质量保障视角

| 评审项 | 结论 | 说明 |
|---|---|---|
| 是否有测试方案 | 有，但不完整 | 原 §8 覆盖主路径，缺详情修订号、修订冲突错误码分流、草稿失效、抄送权限、附件归属、home 复用、合同基线 |
| 单测可测性 | 良好 | 拆分 composable 与 `start-presentation` 后可纯逻辑单测 |
| 门禁 | 明确 | 后端六套 + 前端 `check:boundaries/lint/typecheck/test:unit`；本版新增 `ContractTests` 基线审查要求 |
| 手工验收 | 必要 | 无 E2E 框架，抽屉/响应式/双端需浏览器验收 |

---

## 3. 缺陷台账（复核后）

分级口径：**P0** = 功能不可用或数据正确性受损；**P1** = 逻辑漏洞或关键能力缺失；**P2** = 体验与工程债。
「来源」列：`原` = 原方案已列，`新` = 本次评审新增。

### 3.1 P0（阻断）

| # | 缺陷 | 证据 | 影响 | 修复口径 | 来源 |
|---|---|---|---|---|---|
| A1 | 在线发起缺 `expectedRevision` | 后端必填：`Application/Forms/FlowFormCommands.cs:500-508`；前端提交体仅三字段：`FlowStartCenter.vue:476-480` | 在线表单流程 100% 无法发起 | 前端类型补 `expectedRevision` 并提交详情返回的修订号 | 原 |
| A2 | 前端类型丢了后端已返回字段 | 后端 `Dtos/FlowFormDtos.cs:195-215` 返回 `DesignRevision`、`FormVersionId`；前端 `runtime-types.ts:156-178` 未声明 | A1 无类型可用；测试把错误契约固化（`flow-start-center.test.ts:160-167`） | 补齐 `designRevision`、`formVersionId` 与展示字段 | 原 |
| A3 | 详情响应不带修订号，提交只能借用列表值 | `GetStartableDefinitionFormQueryHandler` 返回 `FlowFormVo`（`FlowFormQueryHandlers.cs:243-290`），不含 `DesignRevision`/`FieldPermissions` | 列表与详情不同步时，可能用新修订号提交旧表单内容，产生与设计不一致的实例 | **不改变详情响应类型**：`FlowFormVo` 增加可选 `StartContext`（修订号 + 精确版本 + 字段权限），详情处理器填充，提交使用该值；新增字段可空，契约门禁只做新增 | 新 |

### 3.2 P1（逻辑漏洞与能力缺失）

| # | 缺陷 | 证据 | 影响 | 修复口径 | 来源 |
|---|---|---|---|---|---|
| B1 | 分组口径用「表单分类」，业务表单恒落「未分类」 | `FlowStartCenter.vue:90-106` 取 `formCategoryName`；业务表单无表单分类 | 业务表单流程无法归类，与钉钉按业务分类分组不一致 | 改按**流程分类**：阶段 B 基于既有 `Category` 新增 `CategoryName`（`[Translation]` 回填）；阶段 C 前端切换完成后删除 `FormCategoryId/FormCategoryName` | 原（口径修正） |
| B2 | 分组顺序不确定 | `groups` 仅把「未分类」置底，其余按 Map 插入序（=定义更新时间） | 分类顺序漂移 | 服务端按分类四级排序 → 流程名 → 定义 id 稳定排序，未分类置底 | 原（去掉 `start_sort`） |
| B3 | 后端支持抄送人与流程附件，前端从未采集 | `Dtos/FlowFormDtos.cs:232-236`（`FileId`、`FlowCopyList`） | 发起时不能指定抄送、不能挂流程附件 | 抽屉内加「抄送人」与「流程附件」，复用既有上传端点与人员选择器 | 原 |
| B4 | 未选中时右侧空白 | `FlowStartCenter.vue:616-687` | 与既有设计文档「右侧未选中：流程说明与空态」不符 | 不设右侧常驻区；未打开抽屉时主区为全宽卡片网格 | 原 |
| B5 | 进入页面自动选中上次/首条并立即加载表单 | `FlowStartCenter.vue:374-380`（`LAST_KEY`） | 落地页语义错位；业务表单落地只有「打开业务表单」按钮 | 去掉自动选中；选中态只由用户点击或 `?definitionId=` 驱动 | 原 |
| B6 | 业务表单路由未注册时仍可点选 | `FlowStartCenter.vue:502-525` | 可预期失败后置 | 卡片进入禁用态 + 提示；复用 `resolveBusinessFormRoute` | 原 |
| B7 | 无发起前流程预览 | 预览能力锁在设计器/实例（`views/preview/*`、`GetFlowChartQueryHandler`），无面向发起人的只读端点 | 发起决策信息不足 | 新增 `GET /workflow/form/startable/{definitionId}/preview`，返回**脱敏 `DefJson`**，前端复用 `parseDefinition + FlowPreviewList`（阶段 D） | 原（实现方式修正） |
| B8 | 草稿静默恢复 | `FlowStartCenter.vue:205-226`、`414-418` | 误用旧数据提交 | 打开抽屉时若存在草稿，弹「发现草稿（时间）」三选；**草稿记录 `formVersionId`，失配才提示旧版本**；`designRevision` 仅记录不拦截 | 原（补充失效判定） |
| B9 | 深链不随点击回写 | `watch(requestedDefinitionId)` 只单向读取 | 选中态不可分享、刷新回退 | 打开/关闭在线表单抽屉时 `router.replace` 同步 `definitionId`；业务表单深链不自动跳转 | 原 |
| B10 | 常用/最近固定 Top3 且纯本地 | `core/start-history.ts`、`FlowStartCenter.vue:124-145` | 换设备/换端失效 | 阶段 D 服务端按当前用户聚合 90 天发起次数与最近时间；本地记录仅作提交后的乐观更新 | 原（索引修正） |
| B11 | 搜索维度不足 | `FlowStartCenter.vue:108-118` | 流程多时检索低效 | 支持流程名/表单名/流程编码/分类名，忽略大小写与首尾空格；命中高亮用文本分段，不用 `v-html` | 原 |
| B12 | 提交成功后强制跳待办 | `FlowStartCenter.vue:493-499` | 与批量发起心智不符 | 抽屉内成功态（实例号 + 标题）+「再发起一条」/「查看待办」（宿主支持时）；需先把 `startOnline` 返回类型化 | 原（补充返回值） |
| B13 | 抄送人目录接口对纯发起人 403 | `/workflow/designer/user-options` 仅要求 `workflow:task:list`（`FlowDesignerController.cs:62-70`） | 只有 `workflow:task:start` 的用户无法选择抄送人 | 该端点权限改为 `workflow:task:list` / `workflow:task:start` / `workflow:task:edit` 任一 | 新 |
| B14 | 流程级附件 `fileId` 未校验归属 | `StartOnlineFormFlowCommandHandler` 直接把 `body.FileId` 传给 `CompleteAsync`（`FlowFormCommands.cs:480-487`）；`WorkflowFormAttachmentGuard` 只校验表单 upload 字段 | 可引用他人 ossId 作为流程附件 | `WorkflowFormAttachmentGuard` 增加 `fileId`（逗号分隔 ossId）存在性与上传人校验，发起前调用 | 新 |
| B15 | 601 同时表示「流程失效/权限收回」与「修订号冲突」 | `FlowDefinitionRevision.Ensure` 抛 `ConcurrencyConflictException` → 601（`DesignerCommands.cs:172-178`）；前端 `refreshAfterAccessFailure` 把 601 一律当权限收回（`FlowStartCenter.vue:277-282`） | 并发冲突时刷新列表并可能清理选择；表单校验失败的 601 也会触发列表刷新 | 新增 `WorkflowRevisionConflictException : ConcurrencyConflictException` 并设置稳定 `ErrorCode=WORKFLOW_REVISION_CONFLICT`（保持 601 与现有异常断言兼容）；前端按 `errorCode` 分流 | 新 |
| B16 | 图标契约自相矛盾 | 原方案 §3.3 用 iconify 名，§6.1 又声明不引入 iconify | 设计器可选值与前端渲染能力不一致 | `icon` 存受控键（前端白名单 + 服务端格式校验），PC 映射 `@antdv-next/icons`，APP 映射内置字形，未知键回退 `general` | 新 |
| B17 | 成功态无法展示实例号 | `WorkflowStartApi.startOnline` 签名返回 `unknown`（`views/api.ts:117`）；resolver 内部虽声明了 `WorkflowStartResponse`（`resolver.ts:43-46`），但被接口类型丢弃 | 无法实现「实例号 + 标题」成功态 | 新增 `WorkflowOnlineStartResult { instanceId; taskId? }`，适配器把 `processInstanceId` 转字符串后返回 | 新 |
| B18 | 共享发起中心硬编码业务端路由，管理端产物含 `/task/taskWaiting` | `FlowStartCenter.vue:493-499` 直接 `router.push('/task/taskWaiting')`；`scripts/check-artifacts.mjs:24-28` 明确禁止 admin 产物出现该字面量；admin 也未注册该路由；统计入口若照此实现会重复该问题 | 管理端发起成功后跳转失败；`pnpm gate` 的 `check:artifacts` 会红 | 删除硬编码；`WorkflowViewContext` 提供可选 `openTaskList(kind)`；admin 不注入（统计只读、成功态隐藏「查看待办」），home 注入真实路由 | 新 |

### 3.3 P2（工程与体验）

| # | 问题 | 修复口径 | 来源 |
|---|---|---|---|
| C1 | `flow_definition` 无 icon/color/description 字段 | 新增三列 + 映射 + 设计器面板 + `DefJson` 往返；**不新增 `start_sort`** | 原（收敛） |
| C2 | 列表一次性全量返回 | 流程规模 <200 前不分页；卡片分组使用 `content-visibility: auto`；**不引入虚拟滚动** | 原（收敛） |
| C3 | 只有整页 `Spin` | 骨架屏 + 局部错误重试 | 原 |
| C4 | 发起只依赖服务端 `[RepeatSubmit]` | `[RepeatSubmit]` 默认按「用户 + 方法 + 路径 + 请求体哈希」5 秒防重（`RepeatSubmitAttribute.cs:11-18`），**不读取 `Idempotency-Key`**；且 `UseIdempotencyKey=true` 的语义是「带 header 时跳过本属性」，当前没有业务回执，开启反而失去防重。本版不新增无效幂等键，靠前端 `submitting` 锁 + 该窗口兜底，并声明 5 秒后重试仍可能产生第二个实例的风险 | 原（结论修正） |
| C5 | 快捷统计需要 4 次分页请求 | 复用现有 `pageByTaskWait/pageByTaskFinish/pageByTaskCopy/pageByCurrent`，`pageSize=1` 取 `total`，按 `hasAccess` 并行且 `Promise.allSettled`；**不新增 `task/summary`** | 原（结论修正） |
| C6 | 工作台「常用流程」与发起中心两套卡片/排序 | 复用 `StartFlowCard.vue`；排序函数只保留一份（扩展 `core/start-history.ts`）；工作台只传 `compact` | 新 |
| C7 | 审批弹窗已有附件/抄送实现，发起抽屉再写一份会重复 | 抽取 `WorkflowAttachmentCopy.vue`，两处共用 | 新 |
| C8 | 文档目标形态同时出现「常用」与「最近」 | 删除「最近」，只保留「常用」 | 新 |

---

## 4. 目标产品形态

### 4.1 页面结构

```
┌─────────────────────────────────────────────────────────────────────┐
│ [🔍 搜索流程 / 表单]                   待处理 3 · 已处理 · 我发起的 · 抄送我的 │
├─────────────────────────────────────────────────────────────────────┤
│ 全部 | 假勤管理 | 人事管理 | 行政 | 项目管理 | …（超出折叠「更多」）              │
├─────────────────────────────────────────────────────────────────────┤
│ 常用流程                                                    （最多 8 张） │
│  ┌─────────┐ ┌─────────┐ ┌─────────┐ ┌─────────┐                    │
│  │ [🟦]请假 │ │ [🟧]报销 │ │ [🟩]用印 │ │ [🟪]采购 │                    │
│  └─────────┘ └─────────┘ └─────────┘ └─────────┘                    │
│                                                                     │
│ 假勤管理  ⌄                                              （分组可折叠） │
│  ┌─────────┐ ┌─────────┐ ┌─────────┐                                │
│  │ [🟦]出差 │ │ [🟦]加班 │ │ [🟦]补卡 │                                │
│  └─────────┘ └─────────┘ └─────────┘                                │
└─────────────────────────────────────────────────────────────────────┘
        点击在线表单卡片 → 右侧抽屉（桌面 560px，<768px 全屏）
        ┌────────────────────────────────────┐
        │ 请假流程  v3  [在线表单]       [流程预览] │
        ├────────────────────────────────────┤
        │ * 流程标题  [请假流程 - 2026-11-29]    │
        │   动态表单（FormRender + 字段权限）      │
        │   抄送人   [选择]                      │
        │   流程附件 [上传]                      │
        ├────────────────────────────────────┤
        │            [发起] [清空]               │
        └────────────────────────────────────┘
```

### 4.2 交互规则

| 场景 | 规则 |
|---|---|
| 首屏 | 不自动打开任何抽屉；只渲染统计、分类与卡片，避免无意义表单加载 |
| 卡片点击（在线表单） | 打开抽屉 → 拉取详情（含修订号/字段权限）→ 草稿判定 → 渲染表单 |
| 卡片点击（业务表单） | `resolveBusinessFormRoute` 命中则直接跳转；未命中则卡片禁用并提示「该流程需在业务页面发起，当前地址不可用」 |
| 深链 `?definitionId=`（在线表单） | 列表加载后自动打开对应抽屉；流程不存在时提示且不打开 |
| 深链 `?definitionId=`（业务表单） | 不自动跳转；卡片展示提示，由用户点击后跳转，避免落地即离开页面 |
| 搜索 | 本地即时过滤（流程数 <200，不做防抖）；命中「流程名 / 表单名 / 流程编码 / 分类名」；结果按原分组展示并高亮；无结果回显关键词 + 清空 |
| 快捷统计 | 按 `hasAccess` 显示对应徽标；宿主提供 `openTaskList` 时可点击跳转，否则只读（admin 不注入业务端路由） |
| 分类 Tab | 「全部」= 常用区块 + 各分类分组；分类 Tab = 仅该分类；搜索时忽略 Tab，按结果分组；顺序按服务端返回顺序；不单独请求分类树。不设「常用」独立 Tab（与常用区块重复） |
| 草稿 | 打开抽屉发现草稿时三选：继续填写 / 重新填写 / 删除；草稿记录表单精确版本，`formVersionId` 失配时标注「旧版本表单」；仅 `designRevision` 变化不拦截（流程元数据变更不一定影响表单结构） |
| 抽屉关闭 | 有未保存内容时确认「内容将保存为本地草稿」；同步清理 URL `definitionId` |
| 提交成功 | 抽屉切成功态（实例号 + 标题），提供「再发起一条」（重新拉详情拿最新修订号并重置）；「查看待办」仅在宿主提供 `openTaskList` 时显示（admin 默认不提供，避免跨端路由与产物门禁）；不强制跳转 |
| 提交冲突（`WORKFLOW_REVISION_CONFLICT`） | 刷新列表、重载详情、保留当前输入，提示「流程已更新，请确认后重新提交」 |
| 提交校验失败（普通 601） | 只展示错误，不刷新列表、不清草稿 |
| 权限收回（401/403） | 关闭抽屉、移除卡片、顶部提示「该流程发起权限已变更」 |
| 空态 | 无流程：引导联系管理员配置流程与发起范围；搜索无结果：关键词 + 清空；分类为空：该分类暂无可发起流程 |
| 移动端（H5 响应式） | 卡片单列；抽屉全屏；抄送人与附件保持可用 |

### 4.3 视觉规范

- 卡片：圆角 12、边框 1px、hover 抬升 2px + 主色描边；图标块 40×40、圆角 10。
- 图标来源优先级：`flow_definition.icon`（受控键）→ 分类散列键 → 流程名首字。
- **图标键白名单**（`core/start-presentation.ts` 唯一定义）：`calendar`、`leave`、`travel`、`overtime`、`expense`、`purchase`、`seal`、`contract`、`general`。PC 映射到 `@antdv-next/icons`，APP 映射到内置字形；未知键回退 `general`。
- 颜色来源优先级：`flow_definition.color` → 按分类 id 稳定散列到 8 色板（同一分类恒同色）。
- 卡片文案：主标题 = 流程名（单行省略），副标题 = `表单类型 · 分类名`（业务表单追加「业务页面」角标）；`description` 作为 tooltip 或第二行说明。
- 禁用态：降低透明度 + `not-allowed` + tooltip；仍可用键盘聚焦读取提示。

---

## 5. 契约与数据模型

### 5.1 前端类型（`packages/workflow/src/core/runtime-types.ts`）

```ts
export interface StartableDefinition {
  definitionId: string;
  flowCode?: null | string;
  flowName?: null | string;
  version?: null | string;
  /** 流程分类 id（既有字段，字符串雪花）；分组/Tab 的真源 */
  category?: null | string;
  /** 流程分类名称，由后端 [Translation] 回填 */
  categoryName?: null | string;
  /** 0=在线表单，1=业务表单 */
  formType: number;
  formId?: null | string;
  formName?: null | string;
  /** 在线表单的精确版本 id；业务表单为 "0" */
  formVersionId?: null | string;
  formPath?: null | string;
  /** 展示元数据（阶段 B） */
  icon?: null | string;
  color?: null | string;
  description?: null | string;
  /** 仅诊断用途；提交必须使用详情返回的 designRevision */
  designRevision?: null | string;
  /** 阶段 D：近 90 天发起次数与最近发起时间 */
  usageCount?: number;
  lastStartAt?: null | string;
  fieldPermissions?: null | Record<string, string> | string;
}

/** 发起上下文：与详情表单内容同源；非发起场景为 null（JSON 忽略 null，不影响既有响应） */
export interface StartableFormContext {
  designRevision: string;
  formVersionId: string;
  fieldPermissions?: null | Record<string, string> | string;
}

export interface FlowFormVo {
  // …既有字段保持不变
  startContext?: null | StartableFormContext;
}

export interface WorkflowOnlineStartRequest {
  definitionId: string;
  /** 必填：来自详情的 form.startContext.designRevision，不是列表 */
  expectedRevision: string;
  businessTitle?: string;
  formData?: Record<string, unknown>;
  fileId?: string;
  flowCopyList?: { userId: string; userName?: string }[];
}

export interface WorkflowOnlineStartResult {
  instanceId: string;
  taskId?: string;
}
```

`WorkflowStartApi` 调整（`loadOnlineForm` 仍返回 `WorkflowExecutionForm`，其 `form` 携带 `startContext`）：

```ts
export interface WorkflowStartApi {
  list(): Promise<StartableDefinition[]>;
  loadOnlineForm(definitionId: string): Promise<null | WorkflowExecutionForm>;
  startOnline(data: WorkflowOnlineStartRequest): Promise<WorkflowOnlineStartResult>;
  /** 阶段 D */
  preview(definitionId: string): Promise<DefJson>;
}
```

> 雪花 id 一律字符串：`definitionId`、`formId`、`formVersionId`、`category` 不得用 `number`（现有 resolver 已做 `toId`，保持不变）。
> 上面的类型定义为**阶段 C 完成后**的最终形态。`formCategoryId/formCategoryName` 在阶段 B 先保留（保证 B 独立可合并），阶段 C 前端三端切换完成后与后端字段一并删除。

### 5.2 后端 DTO

`Dtos/FlowFormDtos.cs`：

| DTO | 变更 |
|---|---|
| `StartableDefinitionVo` | 新增 `CategoryName`（`[Translation(CategoryIdToName, Mapper = nameof(Category))]`）、`Icon`、`Color`、`Description`（阶段 B）；`UsageCount`（**用 `int`，避免 long→string 影响前端排序**）、`LastStartAt`（阶段 D）；`FormCategoryId/FormCategoryName` 在阶段 C 末删除；**不新增 `FlowCategoryId`** |
| `StartableFormContextVo`（新） | `string DesignRevision`、`long FormVersionId`、`Dictionary<string,string>? FieldPermissions` |
| `FlowFormVo` | 新增可空 `StartableFormContextVo? StartContext`；仅发起详情填充，表单库接口保持 null（序列化忽略 null，既有黄金报文不变） |
| `OnlineFormStartBo` | 不变（`ExpectedRevision`/`FileId`/`FlowCopyList` 已具备） |

`GetStartableDefinitionFormQuery` 的返回类型**保持不变**（`IQuery<FlowFormVo>`），避免契约门禁出现破坏性变更。

### 5.3 表结构（`flow_definition`，CodeFirst 自动同步）

| 列 | 类型 | 说明 |
|---|---|---|
| `icon` | varchar(40) null | 受控图标键（前端白名单见 4.3），非 iconify 名 |
| `color` | varchar(7) null | `#RRGGBB` |
| `description` | varchar(500) null | 发起页卡片说明 |

**不新增 `start_sort`**。同步改动：`Domain/FlowDefinition.cs`、`Persistence/WorkflowEntityMappings.cs`（`Map<FlowDefinition>` 现有位置 1-18，新增字段用 19-21）、`Application/Definitions/FlowDefinitionJson.cs`（`DefJson` 往返）、设计器 `panels/FlowPropertiesPanel.vue` 新增「发起页展示」分组、`FlowDefinitionValidators.cs` 新增 `SaveDesignerDefinitionCommandValidator`（icon 格式/长度、color 正则、description 长度）。图标**白名单只在前端维护**，服务端只校验格式；未知键由前端回退 `general`，避免前后端两份白名单漂移。

**索引**：`flow_instance` 增加 `idx_flow_instance_creator_time (create_by, create_time)`（阶段 D 使用；现有索引只有 `definition_id/business_id/parent_instance_id`，见 `WorkflowEntityMappings.cs:282-284`）。

### 5.4 权限

| 能力 | 权限 |
|---|---|
| 列表/详情/发起/预览 | `workflow:task:start` |
| 抄送人目录（`/workflow/designer/user-options`） | 由「仅 `workflow:task:list`」改为 `workflow:task:list` / `workflow:task:start` / `workflow:task:edit` 任一 |
| 快捷统计 | 前端按 `hasAccess` 分别控制：待处理/已处理/抄送 → `workflow:task:list`；我发起的 → `workflow:instance:currentList` |
| 流程附件上传 | `/workflow/form/upload` 仅登录（现状），不新增权限 |

不新增权限码，因此 `permissions.baseline.json` 只需因 `user-options` 权限组合变化更新。

### 5.5 端点

| 端点 | 阶段 | 权限 | 变更 |
|---|---|---|---|
| `GET /workflow/form/startable` | B/D | `workflow:task:start` | 追加 `categoryName/icon/color/description`；D 追加 `usageCount/lastStartAt` |
| `GET /workflow/form/startable/{definitionId}` | A | `workflow:task:start` + 发起范围 | 响应类型保持 `FlowFormVo`，新增可选 `startContext`（修订号、精确版本、字段权限） |
| `POST /workflow/form/start` | A | `workflow:task:start` | 不变（`expectedRevision` 仍必填） |
| `GET /workflow/form/startable/{definitionId}/preview` | D | `workflow:task:start` + `EnsureCanStartAsync` | 新增，返回脱敏 `DefJson`；`[OperLog]` + `[ClientAccess("admin,biz","pc")]` |
| `GET /workflow/task/summary` | — | — | **不新增**；复用现有分页端点 |
| `GET /workflow/designer/user-options` | B | 三选一 | 扩展权限组合 |

---

## 6. 后端实施清单

| # | 文件 | 阶段 | 改动 |
|---|---|---|---|
| 1 | `Dtos/FlowFormDtos.cs` | A/B/C/D | 新增 `StartableFormContextVo` 与 `FlowFormVo.StartContext`（A）；`StartableDefinitionVo` 增 `CategoryName/Icon/Color/Description`（B）与 `UsageCount/LastStartAt`（D）；C 末删除 `FormCategoryId/FormCategoryName` |
| 2 | `Application/Forms/FlowFormQueries.cs` | A | 返回类型保持 `FlowFormVo`；仅修正「当前发布版本」的注释（实际为绑定精确版本） |
| 3 | `ReadModels/FlowFormQueryHandlers.cs` | A/B | 详情处理器填充 `StartContext`（复用 `WorkflowStartableFormResolver.ResolveStartForm`，修订号 `InvariantCulture`）；列表处理器补分类名（Translation）、展示字段、稳定排序；**不手写分类名查询** |
| 4 | `ReadModels/FlowFormQueryHandlers.cs`（D） | D | 聚合 `usageCount/lastStartAt`（注入 `ICurrentUser`/`TimeProvider`，一次 GROUP BY） |
| 5 | `ReadModels/WorkflowStartableFormResolver.cs` | — | **不改**；仍以申请节点绑定为真源，也不承载排序 |
| 6 | `Domain/FlowDefinition.cs` + `Persistence/WorkflowEntityMappings.cs` | B | 新增 `Icon/Color/Description` 三列及映射；`flow_instance` 加 creator/time 索引（D） |
| 7 | `Application/Definitions/FlowDefinitionJson.cs` | B | `DefJson` 增三字段，保存/复制/导入往返一致 |
| 8 | `Application/Definitions/FlowDefinitionValidators.cs` | B | 新增 `SaveDesignerDefinitionCommandValidator`，校验元数据（icon/color/description）；不新增 `start_sort` |
| 9 | `Controllers/FlowFormController.cs`、`Application/Forms/FlowFormQueries.cs` | D | 新增 `GetStartablePreviewQuery` 与 `GET startable/{definitionId:long}/preview`（脱敏 `DefJson`） |
| 10 | `ReadModels/GetStartablePreviewQueryHandler.cs`（新） | D | 复用 `FlowDefinitionJson.FromEntities` + `EnsureCanStartAsync`，清空 `Ext`/监听器/表单绑定/审计字段后返回 |
| 11 | `Application/Forms/WorkflowFormAttachmentGuard.cs` | B | 新增流程附件校验：逗号拆分 `fileId`、校验 ossId 存在且上传人为当前用户（复用 `ICurrentUser` 与既有附件归属查询） |
| 12 | `Application/Forms/FlowFormCommands.cs` | B | `StartOnlineFormFlowCommandHandler` 在 `CompleteAsync` 前调用附件归属校验 |
| 13 | `Controllers/FlowDesignerController.cs` | B | `UserOptions` 权限扩展为三选一 |
| 14 | `ReadModels/FlowCategoryQueryHandlers.cs` | B | 复用 `FlowCategoryProjection.Build` 的四级排序（Ancestors/ParentId/OrderNum/CategoryId）生成分类顺序索引；一次查询，禁止 N+1 |
| 15 | `SharedKernel/Exceptions/ErrorCodes.cs`、`WorkflowRevisionConflictException.cs`（新）、`DesignerCommands.cs` | B | 新增 `WorkflowRevisionConflict = "WORKFLOW_REVISION_CONFLICT"`；新增 `WorkflowRevisionConflictException : ConcurrencyConflictException` 并设置 `ErrorCode`；`FlowDefinitionRevision.Ensure` 改抛该子类（现有 `ConcurrencyConflictException` 断言仍成立） |

**不改的部分**：`POST /workflow/form/start` 的 `expectedRevision` 必填语义、发起范围三处校验、在线表单准备管线（字段权限/公式/取号/附件/校验）、单据投影、引擎推进。

---

## 7. 前端实施清单

### 7.1 组件树（`frontend/packages/workflow/src/views/start/`）

| 文件 | 职责 | 规模控制 |
|---|---|---|
| `FlowStartCenter.vue` | 编排：加载、搜索、选中、URL 同步、抽屉开关、失败分流 | ≤220 行 |
| `components/StartFlowToolbar.vue` | 搜索框、快捷统计、分类 Tab +「更多」 | 纯展示，≤180 行 |
| `components/StartFlowGrid.vue` | 常用 + 分类分组、折叠、响应式网格、空分组 | 纯展示，≤160 行 |
| `components/StartFlowCard.vue` | 图标块、标题、副标题、角标、禁用态、键盘可达 | 纯展示，≤100 行 |
| `components/StartFormDrawer.vue` | 抽屉：标题、FormRender、抄送、附件、按钮组、成功态 | 组合现有能力，≤260 行 |
| `components/StartDraftPrompt.vue` | 发现草稿三选弹层（含旧版本提示） | 纯展示，≤80 行 |
| `components/StartFlowPreview.vue` | 阶段 D：拉取脱敏 `DefJson` + `parseDefinition` + `FlowPreviewList`（传 `api.form.resolveHandlers` 回显办理人名称） | 纯展示，≤90 行 |
| `composables/use-start-catalog.ts` | 加载、搜索、分组、常用、禁用判定 | 纯逻辑，可单测 |
| `composables/use-start-draft.ts` | 草稿读写、脏标记、表单版本失配判定 | 纯逻辑 |
| `composables/use-start-submit.ts` | 提交锁、上传等待、校验、提交、成功态 | 纯逻辑 |
| `../../core/start-presentation.ts`（新） | 图标键白名单/字形、颜色散列、搜索匹配分段 | 纯函数，PC/APP 共用 |

**共用抽取**：`views/task/WorkflowAttachmentCopy.vue`（附件上传 + 抄送人 + 已选标签），`WorkflowActionDialog.vue` 与 `StartFormDrawer.vue` 共用；`StartFlowCard.vue` 从 `views/index.ts` 导出，同时供 `home/src/views/dashboard/index.vue` 使用。

约束：共享包禁止 `@/` 与 `import.meta.env`；图标只使用已声明的 `@antdv-next/icons`（不新增 iconify）；`@form-create` 保持动态加载；抽屉优先用 `antdv-next` 的 `Drawer`，若共享包未导出该类型则用 `Modal` 右侧定位实现同等交互（提交前先确认类型导出）。抽取的 `WorkflowAttachmentCopy`/`WorkflowUserPicker` 必须保持叶子化，不反向依赖任务页面或任务路由，避免把业务端 chunk 带入 admin 产物。

### 7.2 关键逻辑迁移

| 原逻辑 | 新归属 | 说明 |
|---|---|---|
| `groups` / `filteredItems` / `frequentItems` / `recentItems` | `use-start-catalog` | 分类来源改为 `categoryName`；删除 `recentItems`；排序以服务端顺序为基线 |
| `localStorage` 草稿（`DRAFT_PREFIX`） | `use-start-draft` | 键结构不变（`namespace:start:draft:{definitionId}:{formId}`）；新增 `formVersionId`（失配判定）与 `designRevision`（仅记录） |
| `LAST_KEY` 自动选中 | **删除** | 选中态只由用户点击或 URL 决定 |
| URL `definitionId` 同步 | `FlowStartCenter` | `router.replace` 合并现有 query（不覆盖菜单等其他参数）；打开/关闭/浏览器前进后退都保持一致 |
| 成功态「查看待办」/统计跳转 | `WorkflowViewContext` 新增可选 `openTaskList?: (kind: 'waiting' \| 'finished' \| 'copy' \| 'started') => void` | admin 不注入（统计只读、成功态隐藏按钮）；home 注入真实路由；共享包不出现业务端字面量 |
| `submit()` | `use-start-submit` | 用详情 `designRevision`；接入 `fileId`/`flowCopyList`；成功态替代强制跳转 |
| `refreshAfterAccessFailure` | `FlowStartCenter` | 详情加载：401/403/601 刷新列表（流程可能已下线）；提交：401/403 收回并关闭，`WORKFLOW_REVISION_CONFLICT` 刷新列表+详情并保留输入，其他 601 只提示 |
| 错误码常量 | `core/task-actions.ts` | 新增 `WORKFLOW_REVISION_CONFLICT = 'WORKFLOW_REVISION_CONFLICT'` 并从 `@mud/workflow/core` 导出；前端不硬编码字符串 |
| 使用记录 | `core/start-history.ts` + 服务端 | 本地记录保留为提交后的乐观更新；阶段 D 以服务端为准 |

### 7.3 三端适配

| 端 | 改动 |
|---|---|
| admin | `resolver.ts` 的 `loadOnlineForm` 保留 `form.startContext`；`startOnline` 返回 `WorkflowOnlineStartResult`；`app.vue` 的 `WorkflowProvider` **不注入** `openTaskList`（成功态隐藏「查看待办」） |
| home | `api/workflow/index.ts` 同上；`app.vue` 注入 `openTaskList(kind)`（waiting→`/task/taskWaiting`，finished→`/task/taskFinish`，copy→`/task/taskCopyList`，started→`/task/myDocument`，以实际路由为准）；工作台「常用流程」改用 `StartFlowCard`；`categoryName` 替换 `formCategoryName` |
| app | `views/start/StartListView.vue` 按 `categoryName` 分组、展示图标/颜色；在线表单仍提示「请在电脑端发起」；不改契约 |

`views/WorkflowProvider.vue` 增加可选 `openTaskList` prop 并透传到 `WorkflowViewContext`；两端 `app.vue` 按上表注入或不注入。

### 7.4 明确删掉的旧实现

- `groups` 基于 `formCategoryName` 的分组；
- `LAST_KEY` 读取与自动 `choose()`；
- 右侧「未选中空白卡片」；
- 「最近」区块与 `recentItems` 计算；
- 业务表单「点击后再报地址无效」的路径；
- 硬编码 `/task/taskWaiting` 的成功跳转（改由宿主 `openTaskList` 注入）；
- 显式「存草稿」按钮（自动保存已覆盖，避免重复入口）。

---

## 8. 分阶段实施任务

> 每个阶段独立可合并、独立可回滚；阶段 A 不依赖 B/C/D。门禁命令在 `backend/` 与 `frontend/` 下分别执行。

### 阶段 A：阻断修复与详情契约

| 任务 | 文件 | 内容 | 验收 |
|---|---|---|---|
| A-1 | `Dtos/FlowFormDtos.cs` | 新增 `StartableFormContextVo`；`FlowFormVo` 增加可空 `StartContext`（既有响应不变） | DTO 含 `DesignRevision/FormVersionId/FieldPermissions`；表单库响应仍无该字段 |
| A-2 | `Application/Forms/FlowFormQueries.cs`、`ReadModels/FlowFormQueryHandlers.cs` | 详情处理器填充 `StartContext`；复用 `WorkflowStartableFormResolver.ResolveStartForm` 取字段权限；修订号用 `InvariantCulture`；修正 `FlowFormQueries.cs:36` 与处理器注释中「当前发布版本」的旧表述（实际是绑定的精确版本） | 详情回包含 `startContext`；越权仍 403；控制器返回类型不变 |
| A-3 | `runtime-types.ts`、`views/api.ts` | 补类型：`StartableFormContext`、`FlowFormVo.startContext`、`WorkflowOnlineStartRequest.expectedRevision`、`WorkflowOnlineStartResult`；`StartableDefinition` 增新字段，`formCategory*` 暂留到阶段 C | `typecheck` 通过 |
| A-4 | `admin/src/api/workflow/resolver.ts`、`home/src/api/workflow/index.ts` | `loadOnlineForm` 保留 `form.startContext`；`startOnline` 返回 `WorkflowOnlineStartResult` | 适配器单测覆盖字段映射 |
| A-5 | `FlowStartCenter.vue` | 提交使用 `form.form?.startContext?.designRevision`；字段权限优先取 `startContext.fieldPermissions`，回退列表值；缺失修订号则阻止提交；成功后仅提示并关闭抽屉，**移除 `/task/taskWaiting` 硬编码跳转**（成功态在阶段 C 完善） | 在线发起端到端成功；admin 产物不含业务端路由 |
| A-6 | `flow-start-center.test.ts`、`home/src/api/workflow/index.test.ts`、后端 SQLite 用例 | 修正错误契约断言；新增「无修订号不提交」「修订号来自详情」「成功后不导航」用例 | 用例全绿 |

**门禁**

```powershell
cd backend
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests          # 仅允许新增可空字段
# 若门禁要求登记新增属性/端点，再执行并逐条审查 diff：
# ./tools/contract-gate.ps1 -UpdateBaseline
dotnet test tests/MudAdmin.Modules.Workflow.Tests

cd ../frontend
pnpm --dir packages/workflow test:unit
pnpm --dir home test:unit
pnpm typecheck
pnpm build:admin
pnpm check:artifacts
```

### 阶段 B：后端展示元数据与分类口径

| 任务 | 文件 | 内容 | 验收 |
|---|---|---|---|
| B-1 | `FlowDefinition.cs`、`WorkflowEntityMappings.cs` | 新增 `icon/color/description` 三列（现有位置到 18，新列用 19-21） | 启动自动同步成功 |
| B-2 | `FlowDefinitionJson.cs`、`FlowDefinitionValidators.cs` | DefJson 往返 + 新增 `SaveDesignerDefinitionCommandValidator` 元数据校验（图标格式/长度、颜色正则、说明长度；白名单只在前端） | 导入/导出/复制往返一致；非法格式 601；未知键回退 `general` |
| B-3 | `FlowPropertiesPanel.vue` | 新增「发起页展示」分组：图标下拉（白名单）、颜色选择、说明 | 保存后设计器回显 |
| B-4 | `FlowFormDtos.cs`、`FlowFormQueryHandlers.cs` | `StartableDefinitionVo` 增 `CategoryName/Icon/Color/Description`（保留表单分类字段及其查询，保证 B 独立可合并）；稳定排序（分类四级排序 → 流程名 → 定义 id，未分类置底） | 列表顺序稳定；业务表单落在流程分类下；旧 UI 不受影响 |
| B-5 | `FlowDesignerController.cs` | `user-options` 权限三选一 | 仅有 `workflow:task:start` 的用户可选抄送人 |
| B-6 | `WorkflowFormAttachmentGuard.cs`、`FlowFormCommands.cs` | `fileId` 归属校验 | 伪造 ossId 返回 601；本人附件通过 |
| B-7 | 测试 | 排序/分类/校验/权限/附件归属用例 | 工作流测试全绿 |
| B-8 | `ErrorCodes.cs`、`WorkflowRevisionConflictException.cs`（新）、`DesignerCommands.cs` | 新增 `WORKFLOW_REVISION_CONFLICT` 与 `ConcurrencyConflictException` 子类；修订号冲突携带 `errorCode` 返回 | 响应体含 `errorCode`；现有异常类型断言不变；其他 601 不受影响 |

**门禁**：同阶段 A（Contract 基线需再次审查）；`dotnet test tests/MudAdmin.ContractTests`。

### 阶段 C：前端重构

| 任务 | 文件 | 内容 | 验收 |
|---|---|---|---|
| C-1 | `core/start-presentation.ts` + 测试 | 图标键/字形、颜色散列、搜索匹配分段 | 纯函数用例覆盖 |
| C-2 | `views/task/WorkflowAttachmentCopy.vue`、`WorkflowActionDialog.vue` | 抽取附件 + 抄送；弹窗改为复用 | 审批弹窗行为不回退 |
| C-3 | `FlowStartCenter.vue` + 新组件/composables + `WorkflowViewContext.openTaskList` | 卡片网格、分类 Tab、抽屉、草稿弹层、URL 同步、成功态、业务表单禁用；移除硬编码业务端路由 | §4.2 全交互；admin 产物无 `/task/taskWaiting` |
| C-4 | `FlowStartCenter.vue`、`core/task-actions.ts` | 失败分流：401/403、`WORKFLOW_REVISION_CONFLICT`、普通 601 三类分开处理；错误码常量化 | 冲突保留输入并提示；校验失败不刷新；权限收回关闭抽屉 |
| C-5 | `home/src/views/dashboard/index.vue` | 复用 `StartFlowCard`；`categoryName` 替换 | 工作台卡片与发起中心一致 |
| C-6 | `app/src/views/start/StartListView.vue` | 分组 + 图标/颜色（core 字形）；副标题改用 `categoryName` | APP 列表正常 |
| C-7 | `FlowFormDtos.cs`、`runtime-types.ts`、`FlowFormQueryHandlers.cs`、`FlowFormController.cs` 注释、测试夹具 | 三端切换完成后删除 `FormCategoryId/FormCategoryName`（无其他消费方）及仅为其服务的 `FlowFormCategory` 全表查询；修正 `category/tree` 注释中「发起页分组」的旧描述 | `rg formCategory` 无残留；列表少一次无关查询；注释与实现一致 |
| C-8 | 前端测试 | §9.1 全部用例 | `test:unit` 全绿 |

**门禁**

```powershell
pnpm check:boundaries
pnpm lint
pnpm typecheck
pnpm test:unit
pnpm build:admin
pnpm check:artifacts

# C-7 删除后端字段后补跑
cd ../backend
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
```

### 阶段 D：增强

| 任务 | 文件 | 内容 | 验收 |
|---|---|---|---|
| D-1 | `FlowFormDtos.cs`、`FlowFormQueryHandlers.cs`、`WorkflowEntityMappings.cs`、工作台排序 | 服务端 90 天使用统计（`GROUP BY definition_id` 的 `COUNT(*)` 与 `MAX(create_time)`，`create_by = 当前用户`）+ `(create_by, create_time)` 索引；工作台与发起中心共用排序函数，删除不再使用的本地排序 | 常用排序跨端一致；列表 SQL 不放大 |
| D-2 | `FlowFormController.cs`、`FlowFormQueries.cs`、`GetStartablePreviewQueryHandler.cs`、`views/api.ts`、`admin/resolver.ts`、`home/api/workflow/index.ts`、`StartFlowPreview.vue` | 预览端点 + 脱敏 `DefJson` + 复用 `FlowPreviewList`；两端适配器补 `preview` | 只读、不产生实例/待办/事件；无权限 403 |
| D-3 | 文档/测试 | 记录「流程数 ≥200 再评估分页」的阈值 | 无新增分页端点 |

**门禁**：阶段 C 全部 + `dotnet test tests/MudAdmin.Modules.Workflow.Tests`；`ContractTests` 只允许新增（preview 路径）；如门禁要求登记再更新基线。

---

## 9. 测试矩阵

### 9.1 前端（`views/start/__tests__/` + `core/__tests__/`）

| 用例 | 断言 |
|---|---|
| 列表按流程分类分组、未分类置底 | 分组标题顺序；业务表单落在其流程分类下；顺序不受请求返回次序影响 |
| 卡片禁用态 | `resolveBusinessFormRoute` 未命中的卡片 `disabled` 且带提示 |
| 搜索 | 命中流程名/表单名/编码/分类名；忽略大小写与空格；无结果空态；清空恢复；高亮不注入 HTML |
| 常用 | 阶段 C 用本地记录（提交后乐观更新），阶段 D 改按 `usageCount` → `lastStartAt`；最多 8 张；无「最近」区块 |
| 抽屉打开 | 详情只拉取一次；`?definitionId=` 同步；关闭清理 |
| 深链直达 | 在线表单自动打开；业务表单不自动跳转；流程不存在时提示且不打开 |
| 草稿 | 三选分支；`formVersionId` 失配提示；仅 `designRevision` 变化不提示；关闭抽屉保存；清空 |
| 提交 | 携带详情 `expectedRevision`、`businessTitle`、`formData`、`fileId`、`flowCopyList`；修订号缺失不提交；上传未完成不提交；校验失败不提交 |
| 提交失败 | 保留抽屉与草稿；403 刷新列表并关闭；`errorCode=WORKFLOW_REVISION_CONFLICT` 刷新列表+详情并保留输入；普通 601 只提示、不刷新 |
| 提交成功 | 展示实例号与标题；不强制跳转；「再发起一条」重新拉详情、重置表单并清草稿；无 `openTaskList` 时隐藏「查看待办」，有则回调跳转 |
| 切换竞态 | 快速点击两张卡片，只有最后一次详情生效 |
| 统计 | 按 `hasAccess` 显隐；无 `openTaskList` 时只读、不触发路由；单接口失败不影响列表 |
| 纯函数 | 图标键回退、颜色散列稳定、搜索分段 |
| 审批弹窗回归 | 抽取 `WorkflowAttachmentCopy` 后，附加上传/移除、抄送增删、`fileId`/`flowCopyList` 载荷与改造前一致 |

### 9.2 后端（`tests/MudAdmin.Modules.Workflow.Tests`）

| 用例 | 断言 |
|---|---|
| 详情契约 | 表单内容不变，`form.startContext` 含精确版本、修订号、字段权限；越权不读取表单；表单库接口 `startContext` 为空 |
| 列表排序 | 分类四级排序优先，其次流程名/定义 id；未分类置底 |
| 分类映射 | `Category` 有值 → `CategoryName` 回填；空/失效 → 未分类；不改授权结果 |
| 修订号 | 详情返回的修订号可用于发起；过期修订号拒绝（601 + `WORKFLOW_REVISION_CONFLICT`）且不创建实例 |
| 图标/颜色/说明 | 合法值往返；非法格式/颜色/长度拒绝；未知图标键前端回退 `general` |
| 抄送人目录 | 仅有 `workflow:task:start` 的用户也可访问；无任一相关权限时 403 |
| 附件归属 | 他人 ossId 被拒绝；本人通过；历史附件不误判 |
| 预览（D） | 只读、不产生实例/待办/事件；无权限 403；返回体不含 `ext`/监听器 |
| 统计（D） | `usageCount/lastStartAt` 与实例数据一致；无实例返回 0/null |

### 9.3 契约与架构

- `ContractTests`：`FlowFormVo` 新增可空 `startContext`、startable 新字段、preview 端点、`user-options` 权限组合；均为新增，`-UpdateBaseline` 仅在门禁要求登记时使用，并逐条审查 diff。
- 管线集成测试：`[Translation]` 在响应过滤器生效，断言 `/workflow/form/startable` 实际回填 `categoryName`（Handler 单测不经过过滤器，不能替代）。
- `ArchTests`：文件行数、命名、分层、模块引用面；`frontend/scripts/check-api-drift.mjs` 确认新端点已登记。
- 产物门禁：`pnpm build:admin && pnpm check:artifacts` 必须通过，确认 admin 产物不含 `/task/taskWaiting` 等业务端字面量（B18）。
- 前端 `check:boundaries`：新组件不得引入 `@/`、`import.meta.env` 或 PC 专属包到 APP。

### 9.4 手工验收（双端）

- 管理端 `/task/start`、业务端 `/task/start`：分类 Tab、卡片网格、抽屉表单、抄送、附件、成功态、深链刷新一致。
- 管理端与业务端分别验收业务表单卡片：已注册业务域路由的一侧可直接跳转，未注册的一侧为禁用态（不出现「点击后必然失败」）。
- 移动 H5：卡片单列、抽屉全屏；在线表单提示「请在电脑端发起」。
- APP：列表分组与图标正常，业务表单仅在已适配路由时跳转。

---

## 10. 验收清单

1. 在线表单流程端到端可发起，实例出现在「我发起的」，首个待办出现在办理人待办列表，单据数据可在「表单数据」查看。
2. 详情加载后列表再变更：提交返回 `WORKFLOW_REVISION_CONFLICT`，提示「流程已更新」，保留输入并重载详情；不产生重复实例。
3. 首屏不加载任何在线表单，也不请求分类树/详情；请求仅为「可发起列表」+ 按权限的统计（`Promise.allSettled`，失败不影响列表）。
4. 卡片分组稳定、顺序不随刷新变化；业务表单不再全部落「未分类」；Tab 显示定义绑定的分类（如 `假勤管理`），不归并到 `OA审批`。
5. 抽屉内可完成「标题 → 表单 → 抄送 → 附件 → 发起」，成功后停留并可连续发起。
6. 深链 `?definitionId=` 双向同步；刷新、分享均可还原选中流程；业务表单深链不自动跳转。
7. 权限收回或流程下线后，卡片即时消失并给出明确提示；并发冲突与权限收回提示可区分。
8. 抄送人、流程附件对仅有 `workflow:task:start` 的用户可用；伪造附件被拒绝。
9. 门禁全绿：后端 ArchTests / ContractTests（基线已审查）/ UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests；前端 `check:boundaries` / `lint` / `typecheck` / `test:unit` / `build:admin` + `check:artifacts`。

---

## 11. 非目标、风险与决策记录

### 11.1 非目标

- 不做流程市场、流程门户、收藏、跨端收藏同步的运营后台（与基线文档一致）。
- 不在 APP 引入 PC 表单渲染器。
- 不改造审批推进、办理人解析、字段权限运行时序。
- 不做发起页分页接口；流程规模达到 200 再评估。
- 不新增 `task/summary` 聚合端点；不引入虚拟滚动。
- 不做运营置顶排序（`start_sort`）。

### 11.2 风险与对策

| 风险 | 对策 |
|---|---|
| 契约门禁被破坏性变更卡住 | 详情采用 `FlowFormVo.StartContext` 可选字段，不改变响应类型；契约门禁只应出现新增，若要求登记再审查 diff 更新基线 |
| 组件拆分触发后端 `WorkflowStructureArchitectureTests`（单文件 ≤600 行） | 新增查询处理器独立成文件；前端每个文件 ≤300 行 |
| 共享包越界依赖 | 仅用 `@antdv-next/icons`、`antdv-next`、`@mud/workflow/core`；`pnpm check:boundaries` 必跑 |
| 抽屉内表单渲染抖动 | 保持 `@form-create` 动态加载；首次打开才 `rebuild()`；切换卡片复用实例 |
| 新字段影响设计器保存 | `EnsureEditable` + `DesignRevision` 机制不变；DefJson 往返用例覆盖三字段 |
| 分类排序查询放大 | 一次加载分类快照；禁止在循环内查询 |
| 5 秒后重复提交产生第二个实例 | 前端提交锁 + `[RepeatSubmit]` 窗口；在文档与验收中声明，不承诺强幂等 |
| 预览泄露设计细节 | 返回脱敏 `DefJson`（清空 `ext`/监听器/表单绑定/审计字段），只读且校验发起范围 |

### 11.3 决策记录

| 决策 | 结论 | 理由 |
|---|---|---|
| 分类字段 | 复用 `Category`，只加 `CategoryName` | 避免双字段与迁移成本；既有 `[Translation]` 已成熟 |
| 分类 Tab 层级 | 用定义绑定分类本身，不归并祖级 | 种子演示定义绑定 `假勤管理`，归并后失去业务含义 |
| 图标存储 | 受控键，不存 iconify 名 | 共享包无 iconify 渲染器；前端白名单 + 服务端格式校验 + 未知键回退，避免两处白名单漂移 |
| 排序 | 分类四级排序 + 流程名 + 定义 id | 稳定、可解释；不引入运营置顶字段 |
| 幂等 | 不新增无效幂等键 | `RepeatSubmit` 默认忽略 `Idempotency-Key`；强幂等需业务回执，超出本次范围 |
| 统计 | 复用现有分页端点 | 避免混合权限的新端点与重复计数 SQL |
| 预览载荷 | 脱敏 `DefJson` | 直接复用 `parseDefinition + FlowPreviewList`，不新建第二套预览模型 |

---

## 12. 变更记录

| 版本 | 日期 | 说明 |
|---|---|---|
| v1 | 2026-11-29 | 原方案：缺陷台账 + 钉钉式改造 + 四阶段实施 |
| v2 | 2026-11-29 | 四方评审修订：新增 A3（详情修订号闭环）、B13（抄送目录权限）、B14（附件归属）、B15（`WORKFLOW_REVISION_CONFLICT` 分流）、B16（图标契约）、B17（成功结果类型）、B18（跨端路由硬编码/产物门禁）；修正分类字段/翻译复用/分类树权限/Tab 层级/幂等/统计/预览口径；删除收藏、`start_sort`、虚拟滚动、`task/summary`、「最近」；补充复用抽取与测试矩阵 |
| v3 | 2026-11-29 | 按本方案完成 A-D 全部代码实施，见第 13 节实施记录与门禁结果 |

---

## 13. 实施记录（v3，2026-11-29）

> 项目未发布，本次按「一步到位」实施，不保留兼容字段与旧交互。

### 13.1 后端落地

| 项 | 落地位置 | 说明 |
|---|---|---|
| 发起上下文 | `Dtos/FlowFormDtos.cs`（`FlowFormVo.StartContext` + `StartableFormContextVo`）、`ReadModels/FlowFormQueryHandlers.cs` | 详情返回 `designRevision/formVersionId/fieldPermissions`，与表单内容同源；未新增响应 DTO |
| 列表展示元数据 | `StartableDefinitionVo`、`FlowDefinition` 实体、`WorkflowEntityMappings`（`icon/color/description`，Position 19-21）、`DefJson` 往返 | 图标只校验 `^[a-z][a-z0-9-]*$`，颜色 `#RRGGBB`，说明 ≤500；未知图标由前端回退 `general` |
| 分类口径 | `StartableDefinitionVo.Category + [Translation] CategoryName`；`FlowFormQueryHandlers` 一次加载 `FlowCategoryProjection` 快照排序 | Tab/分组用定义分类；`FormCategoryId/FormCategoryName` 与其查询已删除（C-7） |
| 常用统计 | `StartableDefinitionVo.UsageCount/LastStartAt`；`flow_instance(create_by, create_time)` 索引（`idx_flow_instance_creator_time`） | 90 天窗口一次 `GROUP BY`，当前用户维度；未引入 `task/summary` |
| 修订冲突错误码 | `ErrorCodes.WorkflowRevisionConflict`；`ConcurrencyConflictException` 新增受保护构造；`Application/WorkflowRevisionConflictException`；`FlowDefinitionRevision.Ensure` | 仍为 601，但带 `WORKFLOW_REVISION_CONFLICT`；设计器保存与发起提交共用 |
| 抄送目录权限 | `FlowDesignerController.UserOptions` 权限改为 `workflow:task:list / workflow:task:start / workflow:task:edit` 任一 | 仅 `workflow:task:start` 的发起人可选抄送人 |
| 流程附件归属 | `WorkflowFormAttachmentGuard.ValidateAttachmentsAsync`；`StartOnlineFormFlowCommandHandler`、`ExecuteFlowFormCommandHandler` 提交前调用 | 逗号分隔 ossId 去重、存在性 + 上传人校验（超管跳过）；非法标识拒绝 |
| 发起前预览 | `GetStartableFlowPreviewQuery` + `ReadModels/GetStartablePreviewQueryHandler` + `GET /workflow/form/startable/{definitionId}/preview` | 只读脱敏 `DefJson`（清空 ext/监听器/表单绑定/审计字段，跳转条件也不下发），校验发布状态与发起范围，不产生实例 |

### 13.2 前端落地

| 项 | 落地位置 | 说明 |
|---|---|---|
| 类型闭环 | `contracts/workflow.ts`（`StartableFormContext`）、`core/runtime-types.ts`（列表新字段、`WorkflowOnlineStartResult`）、`views/api.ts`（`startOnline` 类型化 + `preview`）、admin/home 适配器 | `startOnline` 校验响应缺少实例号即抛错，并统一返回 `{instanceId, taskId?}` |
| 发起中心拆分 | `views/start/FlowStartCenter.vue`（编排）+ `components/StartFlowToolbar/StartFlowGrid/StartFlowCard/StartFormDrawer/StartDraftPrompt/StartFlowPreview` + `composables/use-start-catalog|use-start-draft|use-start-submit` | 首屏只请求列表；卡片点击才加载详情；组件均 ≤300 行 |
| 修订号闭环 | `use-start-submit.expectedRevisionOf` + `StartFormDrawer.submit` | 只用详情 `startContext.designRevision`；缺失即阻断并提示刷新 |
| 成功态 | `StartFormDrawer` 的 `Result` | 展示实例号；「查看待办」仅在宿主注入 `openTaskList` 时出现；不再 push 任何任务路由 |
| 失败分流 | `classifyStartFailure` + `FlowStartCenter.loadDetail/onAccessFailed/onRevisionConflict` | 401/403 → 关闭抽屉并刷新列表；`WORKFLOW_REVISION_CONFLICT` → 保留输入 + 重载列表与详情；普通错误仅提示 |
| 搜索/分组/Tab | `core/start-presentation.ts` + `use-start-catalog.ts` | 名称/表单名/编码/分类名匹配、命中分段高亮（不用 `v-html`）、分类 Tab 超 8 个折叠、未分类置底 |
| 草稿 | `use-start-draft.ts` | 按定义 + 表单隔离；三选（继续/重新/删除）；仅 `formVersionId` 失配时标注旧版本 |
| 附件/抄送复用 | `views/task/WorkflowAttachmentCopy.vue`，`WorkflowActionDialog` 与发起抽屉共用 | 目录端口可选；上传中禁止提交；流程附件 `fileId` 进入提交载荷 |
| 深链 | `FlowStartCenter` 的 `?definitionId=` 双向同步 | 在线表单自动打开；业务表单只提示、不自动跳转 |
| 跨端路由 | `WorkflowViewContext.openTaskList`、`WorkflowProvider` prop、`home/src/app.vue` 注入 | 共享包零路由字面量，`check-artifacts` 不再因 `/task/taskWaiting` 失败 |
| 设计器展示配置 | `FlowPropertiesPanel.vue`（图标下拉/主题色/说明）+ `core/model/{types,parse,serialize}.ts` + 契约 `DefJson` | 图标下拉取 `START_ICON_KEYS` 白名单；颜色前端即时校验 `#RRGGBB`；三字段随保存往返，`serialize.test.ts` 覆盖 |
| 工作台/APP | `home/src/views/dashboard/index.vue` 复用 `StartFlowCard` + 统一排序；`app/.../StartListView.vue` 按分类分组 | 工作台保留固定前 6 条（`includeUnused`）；APP 去掉表单分类字段 |
| 删除项 | 收藏、`start_sort`、虚拟滚动、`task/summary`、「最近」区块、表单分类字段与查询 | `rg formCategory` 仅剩历史文档 |

### 13.3 与方案的差异（实施期决策）

1. 事件名统一 camelCase（`revisionConflict` / `accessFailed` / `statClick` / `selectTab` / `validationError`），模板监听仍可写 kebab。
2. `WorkflowAttachmentCopy` 以 `defineExpose` 暴露 `fileId()/flowCopyList()/isUploading()`，避免父组件重复维护一份附件状态。
3. 预览在方案要求外额外清空 `skipCondition`（分支表达式属设计细节），保留 `permissionFlag` 以便办理人回显。
4. `WorkflowRevisionConflictException` 放在 `Application` 命名空间（`Domain` 下会被「领域实体必须显式映射」架构测试误判）。
5. 本地使用记录仍写入（`recordWorkflowStartUsage`），仅作为服务端统计缺失时的兜底，不参与「最近」区块（已删除）。

### 13.4 门禁结果

| 门禁 | 结果 |
|---|---|
| `dotnet build MudAdmin.slnx` | 通过（0 error） |
| `MudAdmin.ArchTests` | 84/84 通过 |
| `MudAdmin.ContractTests` | 119/119 通过（OpenAPI 与权限目录基线已按新增/删除项重生成并审查） |
| `MudAdmin.UnitTests` | 1345/1345 通过 |
| `MudAdmin.Modules.Demo.Tests` | 27/27 通过 |
| `MudAdmin.Modules.Workflow.Tests` | 996/996 通过（含新增附件归属用例） |
| 离线 `MudAdmin.IntegrationTests` 过滤集 | 281/281 通过 |
| `pnpm lint` / `typecheck` | 通过（0 error，仅既有 warning） |
| `pnpm test:unit` | 全 workspace 通过（workflow 256、admin 336、home 100、app 91 等） |
| `pnpm build:admin` / `build:biz` / `build:app:h5` | 通过；`check:api-drift` 323 端点全部命中基线 |
| `check-artifacts` | admin/biz/app-h5 通过；app-native 因未注入 HTTPS API 地址未构建（与本次改动无关） |

### 13.5 残留与后续

- 手工双端验收（9.4）需在真实环境执行：分类 Tab 名称、图标、成功态与深链刷新。
- 强幂等未纳入（保持 `[RepeatSubmit]` 5 秒窗口），如需跨窗口幂等另立方案。

### 13.6 端到端实测记录（PostgreSQL + 浏览器）

环境：PostgreSQL 17（库 `mud_admin_plus`）+ 本地 Redis；Api 以 Development 启动（`ApiDecrypt` 保持开启，仅把 `Auth__CaptchaEnabled` 置 false 以便自动化登录）；管理端 `pnpm dev:admin`（5666）。数据为安装向导写入的种子（含演示流程「请假流程」）。

| 验收项 | 结果 | 证据 |
|---|---|---|
| 管理端登录（admin/admin123） | PASS | 浏览器登录后进入 `/analytics`，侧边栏与用户信息正常 |
| 设计器页面与「流程属性」面板 | PASS | `/workflow/design/index?definitionId=…` 正常加载画布与节点面板；右侧含流程名称/编码/分类/发起页图标（下拉）/主题色/说明（多行）六项 |
| 三字段保存往返 | PASS（修复后） | `POST /workflow/designer/save-json` 后 `flow_definition.icon/color/description` 落库，`query-def` 回读一致 |
| 修订号递增 | PASS（修复后） | 保存返回 revision 与库内 `design_revision` 一致，连续保存逐次 +1 |
| 过期修订拒绝 | PASS | 旧 revision 保存返回 `code=601` + `errorCode=WORKFLOW_REVISION_CONFLICT`，不落库 |
| 发布使用保存返回的 revision | PASS（修复后） | `PUT /workflow/definition/publish/{id}` 一次成功，`is_publish=1` |
| 可发起列表展示元数据 | PASS | `GET /workflow/form/startable` 返回 `categoryName=假勤管理`、`icon/color/description`、`usageCount`，未分类置底逻辑由单测覆盖 |
| 发起前预览脱敏 | PASS | `GET /workflow/form/startable/{id}/preview` 响应不含 `ext`/`listenerType`/`listenerPath` |
| 业务表单发起拦截 | 符合设计 | `POST /workflow/form/start` 返回 601「该流程绑定的是业务表单，请使用业务页面发起」 |
| 在线表单端到端发起 | 未覆盖 | 环境内无已发布的在线表单流程（表单库仅有失效表单），本轮未验证 |

**实测中发现并修复的缺陷（已复跑 Workflow.Tests 996/996、ArchTests 84/84）**

1. `FlowDefinitionRepository.UpdateAsync` 的部分列 SET 列表漏了 `icon/color/description`：新增保存能写入，但设计器再次保存时三字段被忽略，`flow_definition` 始终为空 → 保存往返断链。已补齐三个 `Set`。
2. `SaveDesignerDefinitionCommandHandler` 返回 `Revision = definition.DesignRevision + 1`，而仓储已自增过一次 → 返回值比库内大 1（库 6 返回 7）。前端 `MimicDesigner` 会把该值写回 `document.designRevision` 并作为发布/再次保存的 `expectedRevision`，导致紧接着的发布必报 601。已改为返回实体当前 `DesignRevision`。

**待确认（未改代码）**

- 种子流程节点 `ext` 使用 `[{code,value}]` 数组格式，而设计器保存后归一为 `{"BusinessFormDescriptor":"…"}` 对象格式；浏览器内从种子复制的流程曾出现「业务表单描述符缺少有效属性 [schemaVersion]」提示，需确认前端对两种格式的兼容是否完整。
- 可发起中心的 Tab/卡片/抽屉/成功态仅完成接口侧验证，页面级手工验收（§9.4）仍需补齐。

