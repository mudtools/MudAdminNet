# PRD-09 · AI 知识库详情与分段抽屉缺陷修复及体验完善

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.0（评审后定稿）** |
| 编制角色 | 产品经理 + 前端工程师（联合视角） |
| 编制日期 | 2026-12-06 |
| 适用代码 | `frontend/admin/src/views/system/ai-knowledge/knowledge-detail-drawer.vue`、`knowledge-chunks-drawer.vue`、`index.vue`、`data.tsx`；`frontend/admin/src/api/ai/knowledge/*`；`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json` |
| 上游依据 | **PRD-07 v2.0《AI 知识库缺陷修复与库内问答能力完善》（已实施）**、《需求说明 06 · AI 知识库》 |
| 文档定位 | 知识库「详情抽屉 + 分段抽屉」的前端缺陷修复与体验完善方案（含 PRD-07 前端遗留项收尾） |
| 不在本文 | 知识库治理本体（CRUD/索引/授权体系）重构；库内问答/作用域的检索与后端能力（PRD-07 已交付）；移动端 |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-06 | 首版：基于两抽屉页面复审，承接 PRD-07 前端遗留（DK-05/DK-10/双页签），新增 12 项前端缺陷与体验项处置 + 单元测试补测方案 | 产品/前端 |
| v1.1 | 2026-12-06 | **全量实施 FIX-01~FIX-15 并复核**：补充 FIX-02 引用定位 `ai:knowledge:read` 守卫、召回测试异常提示（新增 `previewFailed`）；单测扩至 16 例；门禁全绿（见 §11） | 前端 |

> **行号说明**：文中 `file:line` 为评审时源码快照，实施以符号（函数/常量名）为准。

---

## 0. 先读：与 PRD-07 v2.0 的承接关系

PRD-07 v2.0 已于 2026-12-05 交付，其 §15.1 将 `admin`（详情抽屉「召回测试 / 问答自验」双页签）列为前端落点，§15.3 记录后端 `AiKnowledgeController.Preview` 权限码已改为 `ai:knowledge:query`。**本轮前端复审发现：PRD-07 的"后端已落地"与"前端实际代码"之间存在两处回填缺口，另有若干 PRD-07 未纳入的前端体验缺陷。**

| 本文项 | 与 PRD-07 关系 | 处置定位 |
|---|---|---|
| FIX-01 召回权限码 read→query | **PRD-07 DK-10 前端侧未同步**（后端已改、前端仍用 read） | 收尾修复 |
| FIX-02 引用→分段定位 | **PRD-07 DK-05/FR-3.4 前端侧未消费 `chunkId`**（后端已支持） | 收尾修复 |
| FIX-03 向量同步配色 | PRD-07 未涉及 | 新增缺陷 |
| FIX-04~FIX-12 | PRD-07 未涉及（分页一项 PRD-07 §4 DK-04 明确管理端不在本期） | 新增体验/健壮性 |

**结论：本文不重复 PRD-07 的后端与库内问答设计，只做前端收尾与体验完善，原则是"零后端改动、复用已就绪能力"。**

---

## 1. 背景与复核方法

### 1.1 触发输入
以产品经理 + 前端工程师双视角，对 `knowledge-detail-drawer.vue`（960px 主抽屉）与 `knowledge-chunks-drawer.vue`（900px 嵌套抽屉）做功能梳理，验证逻辑链条完整性、交互心智、排版与测试覆盖。

### 1.2 代码事实盘点（评审证据）

| # | 事实 | 证据 |
|---|---|---|
| E1 | 召回测试页签可见性用 `ai:knowledge:read`，而后端 preview 要求 `ai:knowledge:query` | `knowledge-detail-drawer.vue:92-94,827-831`；`AiKnowledgeController.cs:43`；`SeedPermissionCoverageTests.cs:156-189` 明确二者解耦 |
| E2 | 引用点击只取 `documentId`，丢弃 `chunkId`；`AiChatCitation` 含 `chunkId`；chunks 接口支持 `chunkId` 精确过滤 | `.vue:197-207`；`packages/contracts/src/ai/index.ts:21-31`；`AiKnowledgeQueryHandlers.cs:212`；Controller `:166` |
| E3 | 向量同步状态复用 `statusColor()`，`Synced` 落到 `default→gold`（警告黄） | `.vue:717-729,295-310` |
| E4 | 顶部失败/同步中 Alert 取 `props.knowledge.*`，5 秒轮询只刷表格不刷计数 | `.vue:360-418,599-619` |
| E5 | 上传串行队列 `while` 退出与 `uploadPumpRunning=false` 之间存在入队丢失竞态 | `.vue:452-493` |
| E6 | `load()` 中 `references` 抛错会中断加载且未捕获（仅 documents 有内部 catch） | `.vue:396-408` |
| E7 | `limits` 获取失败时前端类型/大小校验整体放行 | `.vue:399,420-440` |
| E8 | 文档列表全量加载不分页 | `.vue:360-374,682-689`；`AiKnowledgeController.cs:115-119` |
| E9 | 分段过滤无结果时显示"该文档暂无分段"（文案误导） | `knowledge-chunks-drawer.vue:251` |
| E10 | 文件大小在 fileName 单元格与独立列重复展示 | `.vue:257-261,700` |
| E11 | 授权摘要只读，编辑入口在列表页，路径割裂 | `.vue:967-984` |
| E12 | `views/system/ai-knowledge` 目录下无任何组件测试 | `__tests__` 不存在（同模块 `views/ai/agent` 等有先例） |

### 1.3 复核方法
逐条打开代码核对，并确认是否已有等价能力（避免把"已实现"登记为缺陷）；分级口径沿用 PRD-07：P0 阻断主流程或造成用户误解，P1 明显体验/性能缺陷，P2 可观察项。

---

## 2. 问题清单与分级

| 编号 | 等级 | 问题 | 影响 |
|---|---|---|---|
| **FIX-01** | P0 | 召回测试权限码 read↔query 错配 | 有 read 无 query 的用户看到页签但点击 403；有 query 无 read 的用户看不到召回测试 |
| **FIX-02** | P0 | 引用点击不定位到 chunkId，"看出处"闭环断裂 | 用户核验命中片段需人工翻页查找，自验价值打折 |
| **FIX-03** | P0 | 向量同步状态 `Synced` 显示为警告黄 | 成功的文档被误判为异常，误导排障 |
| **FIX-04** | P1 | 轮询不刷新顶部 Alert 计数 | 表格已就绪但顶部仍提示失败，状态自相矛盾 |
| **FIX-05** | P1 | 上传队列停止/入队竞态 | 极端时序下新选文件可能漏传 |
| **FIX-06** | P1 | 分段过滤无结果误显示"暂无分段" | 误导用户以为文档没切出分段 |
| **FIX-07** | P1 | 文件大小重复展示、列宽挤压 | 信息冗余、fileName 多行被截断 |
| **FIX-08** | P1 | `load()` references 抛错中断加载 | 局部接口失败拖垮整页数据装配 |
| **FIX-09** | P1 | `limits` 失败时前端校验整体失效 | 用户上传后才被后端拒绝 |
| **FIX-10** | P1 | 文档列表全量加载不分页 | 文档多时表格过长、性能与可用性下降 |
| **FIX-11** | P2 | "分段"按钮文案不清晰 | 不易理解动作含义 |
| **FIX-12** | P2 | `slice(prefixText.length)` 空值不健壮 | prefixText 为空值时报错风险 |
| **FIX-13** | P2 | 授权摘要只读、编辑入口割裂 | 需退回列表改授权，路径反直觉 |
| **FIX-14** | P2 | 重复上传无去重提示 / 成功记录不清理 / 空态无引导 | 产生重复文档与重复向量 |
| **FIX-15** | P1 | 两抽屉缺单元测试 | 核心交互无回归保护 |

---

## 3. 目标与非目标

### 3.1 目标
| 目标 | 可衡量口径 |
|---|---|
| 权限与后端一致 | 召回测试页签仅凭 `ai:knowledge:query` 展示；修复后不再出现"能看到却 403"的入口 |
| 出处可核验 | 点击召回/问答引用，打开分段抽屉并定位/高亮命中分段（≤1 次交互） |
| 状态可辨 | 向量同步四种状态颜色语义正确（成功绿/进行蓝/失败红/待定灰金） |
| 状态自洽 | 轮询期间表格与顶部计数同源、实时一致 |
| 健壮可回归 | 核心纯逻辑（权限/状态映射/上传队列/轮询/分页）有单元测试，`pnpm test:unit` 全绿 |
| 零后端改动 | 本方案所有改动落在 admin 前端与 i18n 资源，后端不新增端点/字段 |

### 3.2 非目标
- 不改造后端 documents 接口为服务端分页（PRD-07 §4 DK-04 明确管理端不在本期），FIX-10 只做前端本地分页/虚拟滚动。
- 不重构授权编辑流程，仅在详情页增加入口复用既有 `KnowledgeGrantsModal`。
- 不引入前端埋点 SDK、不做灰度开关（项目未发布）。

---

## 4. 总体方案

### 4.1 设计原则
1. **前端为主、零后端改动**：所有后端能力（preview 权限已改 query、chunks 支持 chunkId、documents 返回全量）已在 PRD-07 就绪，本次只消费。
2. **纯逻辑下沉**：把状态映射、计数派生、格式化为纯函数抽到 `ai-knowledge/helpers.ts`，组件只做渲染，便于低成本纯单测（解决 FIX-15 的 mock 成本）。
3. **状态单一来源**：文档相关计数以 `documents` 列表派生（可轮询刷新），不再依赖父组件快照，保证 FIX-04 自洽。

### 4.2 修正后的权限矩阵（关键前置）

| 能力 | 功能权限码 | 资源位 | 后端接口 | 说明 |
|---|---|---|---|---|
| 文档列表 | `ai:knowledge:document:list` | QueryBit(canQuery) | `GET {id}/documents` | 不变 |
| 上传/重索引/删除 | `document:upload/reprocess/remove` | EditBit(canEditDocuments) | 对应写接口 | 不变 |
| **召回测试** | **`ai:knowledge:query`** | **ReadBit(canRead)** | `POST /preview` | **FIX-01 修正**（原误用 read） |
| 分段查看/下载 | `ai:knowledge:read` | ReadBit(canRead) | `GET {id}/documents/{did}/chunks`、`/content` | 不变（后端用 read） |
| 问答自验 | `ai:chat:use` | ReadBit(canRead) + 库启用 | `/ai/chat/stream` | 不变 |
| 授权摘要 | `ai:knowledge:permission:set` | ManageBit(canManage) | `GET {id}/grants` | 不变 |

> 要点：新增独立 `canPreview`，**不改动 `canRead`**（分段/下载仍依赖 read），避免误伤。

### 4.3 交付里程碑

| 批次 | 内容 | 目标 |
|---|---|---|
| B1（P0） | FIX-01、FIX-02、FIX-03 | 修复主流程硬伤 |
| B2（P1） | FIX-04、FIX-05、FIX-06、FIX-07、FIX-08、FIX-09、FIX-10、FIX-15 | 状态自洽与健壮性 |
| B3（P2） | FIX-11、FIX-12、FIX-13、FIX-14 | 体验打磨 |

---

## 5. 详细修复方案

### 5.1 P0

#### FIX-01 召回测试权限码 read→query
- **根因**：详情页 `canRead = hasAccessByCodes(['ai:knowledge:read']) && canRead` 复用于召回测试页签（`v-if="canRead"`），而 preview 后端要求 `ai:knowledge:query`。
- **改法**：
  1. `knowledge-detail-drawer.vue` 新增：
     ```ts
     const canPreview = computed(
       () => hasAccessByCodes(['ai:knowledge:query']) && props.knowledge.canRead,
     );
     ```
  2. 召回测试 `<TabPane v-if="canRead">` → `v-if="canPreview"`；`Tabs` 外层 `v-if="canRead || canChat"` → `v-if="canPreview || canChat"`。
  3. `verifyTab` 初始兜底 `.vue:566-567`：`canRead.value ? 'preview' : 'chat'` → `canPreview.value ? 'preview' : 'chat'`。
  4. 保持 `runPreview` 不变（接口调用本身无需改）。
- **验收**：Given 用户有 `ai:knowledge:query`+ReadBit 无 `read`，When 打开详情，Then 显示召回测试页签且可正常召回；Given 仅有 `read` 无 `query`，Then 不显示召回测试页签（不再出现点击 403）。

#### FIX-02 引用→分段定位闭环
- **根因**：`panelPlatform.openCitationSource` 只取 `documentId` 调 `openChunks(target)`，丢弃 `chunkId`；chunks 抽屉无定位入参。
- **方案（推荐 B：上下文定位 + 高亮；备选 A：精确单条，见附录 B D1）**：
  1. `knowledge-detail-drawer.vue`：`openChunks(document, chunkId?)` 增加可选 `chunkId`；`panelPlatform.openCitationSource` 透传 `citation.chunkId`；新增 `chunksFocusId = ref<ID | null>`，打开时赋值、关闭清零，传给子抽屉。
  2. `api/ai/knowledge/index.ts`：`aiKnowledgeChunks` 的 params 类型由 `PageQuery & { keyword?: string }` 扩展为 `PageQuery & { keyword?: string; chunkId?: ID }`。
  3. `knowledge-chunks-drawer.vue`：新增 prop `focusChunkId?: ID | null`。定位逻辑（推荐 B）：
     - 打开且 `focusChunkId` 存在时：先以 `{ chunkId: focusChunkId, pageSize: 1 }` 取目标分段，拿到其 `chunkNo`；
     - 由 `chunkNo` 与页大小估算 `pageNum = Math.ceil(chunkNo / pageSize)`（前提：`chunkNo` 从 1 连续，已在后端 `OrderBy(a=>a.ChunkNo)` 保证），加载该页并**高亮 `focusChunkId` 对应行**（`row-class-name` 加背景），滚动至视口；
     - 顶部提示"已定位到引用分段"，并提供"查看全文/清除定位"切换（清除后恢复普通列表）。
     - 备选 A 最小实现：直接 `{ chunkId, pageSize: 1 }` 只展示命中段 + "查看上下文"按钮回到全量。
- **验收**：Given 问答自验产生引用，When 点该引用，Then 分段抽屉打开并高亮命中分段（含上下文）；Given 无 `read` 权限，Then 引用仅展示片段不提供定位（对齐 PRD-07 FR-2.3）。

#### FIX-03 向量同步状态配色
- **根因**：`vectorSyncStatus` 复用 `statusColor()`，其 `switch` 只认 `Failed/Processing/Ready`，`Synced→default(gold)`、`Syncing→default(gold)`。
- **改法**：`helpers.ts` 新增 `vectorSyncColor(status)`：`Failed→'red'`、`Synced→'green'`、`Syncing→'blue'`、`Pending→'gold'`；模板 `.vue:717-729` 两处 Tag 颜色由 `statusColor(record.vectorSyncStatus)` 改为 `vectorSyncColor(record.vectorSyncStatus)`。
- **验收**：Given 文档向量同步为 `Synced`，Then 标签为绿色；`Syncing` 蓝色；`Failed` 红色；`Pending` 金色。

### 5.2 P1

#### FIX-04 轮询与顶部计数同源
- **改法**：在 `helpers.ts` 提供派生计数（口径与 `AiKnowledgeVo` 对齐）：
  ```ts
  export function countFailed(docs: AiKnowledgeDocument[]) { return docs.filter(d => d.status === 'Failed').length; }
  export function countSyncing(docs: AiKnowledgeDocument[]) {
    return docs.filter(d => d.status === 'Pending' || d.status === 'Processing'
      || d.vectorSyncStatus === 'Pending' || d.vectorSyncStatus === 'Syncing').length;
  }
  ```
  详情页用 `computed` 基于 `documents` 派生，`canListDocuments=false` 时回退 `props.knowledge.*`。模板顶部 Alert 改用派生计数。
- **注意**：派生口径须与后端 `AiKnowledgeVo` 计数定义一致（`failedDocumentCount/syncingDocumentCount/readyDocumentCount`），实施前对照 `AiKnowledgeQueryHandlers` 确认，避免轮询时数值跳变。此项列入附录 B D2 复核。
- **验收**：Given 文档索引完成由 Processing→Ready，When 5 秒轮询刷新，Then 顶部"同步中/失败"计数与表格同步消失，无需手动刷新。

#### FIX-05 上传队列竞态
- **改法**：`pumpUploads` 收尾兜底重扫 + 幂等保护。示意：
  ```ts
  async function pumpUploads() {
    if (uploadPumpRunning) return;
    uploadPumpRunning = true;
    uploading.value = true;
    try {
      while (pendingUploads.length > 0) { /* 逐个上传，逻辑不变 */ }
    } finally {
      uploadPumpRunning = false;
      uploading.value = false;
      if (pendingUploads.length > 0) void pumpUploads(); // 兜底：finally 后新入队
    }
  }
  ```
  并保证 `handleUpload` 只在 push 后调用 `pumpUploads`（幂等），杜绝"退出判定后、标志复位前"的入队丢失。
- **验收**：Given 上传大文件进行中，When 再选择一个文件，Then 两文件均被上传，无遗漏（单测模拟消费中入队）。

#### FIX-06 分段空态文案
- **改法**：`knowledge-chunks-drawer.vue:251` 空态按 `keyword` 区分：`keyword.trim()` 非空 → `noChunksMatch`（"没有匹配该关键词的分段"）；否则 → `noChunks`（"该文档暂无分段"）。新增 i18n key `noChunksMatch`。
- **验收**：Given 输入不存在关键词查询，Then 显示"没有匹配该关键词的分段"；Given 关键词为空且无分段，Then 显示"该文档暂无分段"。

#### FIX-07 文件大小去重与列布局
- **改法**：移除 `fileName` 单元格内的 `formatSize`（`.vue:700`，保留代次与 lastError），保留独立"大小"列；将省出的纵向空间用于 `fileName` 多行展示；微调列宽（`columnFile` 自适应、`columnSize` 保持 100）。
- **验收**：文件大小仅出现一处；fileName 不再被多行内容挤压截断。

#### FIX-08 `load()` 错误隔离
- **改法**：将 `load()` 内各子请求各自 `try/catch`（references/limits/grants 已有 grants 的 catch），references 失败时置空并记录到 `error`/局部告警，不中断其余数据装配；`watch` 内 `await load()` 包一层 `try/catch` 兜底，避免未捕获 rejection。
- **验收**：Given references 接口异常，Then 文档与授权摘要仍正常展示，仅引用区块提示加载失败。

#### FIX-09 limits 失败降级提示
- **改法**：`limits` 获取失败时，`beforeUpload` 不再无条件放行，而是"跳过前端预校验但保留后端兜底"，并在上传区显示轻提示"未能获取上传限制，将由服务端校验"；`accept` 为空时给出提示。或重试一次 `aiKnowledgeLimits`。
- **验收**：Given limits 获取失败，Then 上传区有明确提示，上传仍受后端校验约束。

#### FIX-10 文档列表本地分页
- **改法**：详情页 `Table` 的 `:pagination="false"` 改为本地分页（`pagination = { pageSize: 20, showSizeChanger: true, showTotal }`），数据源仍为全量 `documents`；或启用 antd Table `virtual` 虚拟滚动（文档量极大时）。仅前端，零后端改动。
- **验收**：Given 文档 200 篇，Then 表格分页展示、滚动流畅，不再一次性铺满。

#### FIX-15 单元测试
- 见第 6 节专项方案。

### 5.3 P2

#### FIX-11 "分段"按钮文案
- 操作按钮文案由 `columnChunk`（"分段"）改为新增 `viewChunks`（"查看分段"）；列标题保持 `columnChunk`。

#### FIX-12 `slice` 空值健壮
- `const prefix = record.prefixText ?? ''; record.content.slice(prefix.length)`，避免 prefixText 为空值时报错。

#### FIX-13 授权编辑入口
- 详情页授权摘要区新增"管理授权"按钮（`v-if="canSetPermission"`），点击 `emit('edit-grants', knowledge)`；`index.vue` 监听后调用 `grantsModalApi.setData({ record: selected }).open()`（复用既有 `KnowledgeGrantsModal`）。注意抽屉叠加层级。
- 可选：若评估叠加体验不佳，降级为"前往列表管理授权"文字链。此项列入附录 B D3。

#### FIX-14 上传体验
- 重复上传软提示：上传前比对 `documents` 中同名同大小文档，命中则 `Modal.confirm`"已存在同名文件，是否继续"。
- 成功记录自动清理：`pumpUploads` 成功后移除成功的 `uploadResults` 项，仅保留失败项供重试（可加"成功 N 项已移出"提示）。
- 空态引导：文档为空时用带上传按钮的 `Empty` 引导，替代默认空表格。

---

## 6. 测试方案（FIX-15）

### 6.1 纯逻辑下沉（前置）
新建 `frontend/admin/src/views/system/ai-knowledge/helpers.ts`，抽出并单测：
`statusText`、`statusColor`、`vectorSyncText`、`vectorSyncColor`、`formatSize`、`countFailed`、`countSyncing`、`countReady`、`canPreview` 判定辅助。组件仅调用，纯函数可直接单测，规避重组件 mock 成本。

### 6.2 组件测试用例清单
文件：`views/system/ai-knowledge/__tests__/knowledge-detail-drawer.test.ts`、`knowledge-chunks-drawer.test.ts`。范式沿用 `views/ai/agent/__tests__/agent-draft-modal.test.ts`（`@vue/test-utils` + `vi.mock` 模拟 `@/api/ai/knowledge`、`@mud/ai/views`、`@mud/ui/locales`、`@/components/resource-grant` 等）。

| 用例 | 断言 |
|---|---|
| T1 召回页签权限 | 仅 `query`+ReadBit 显示页签；仅 `read` 不显示 |
| T2 状态→文案→颜色 | `statusText/statusColor/vectorSyncText/vectorSyncColor` 全分支（含 Synced=green） |
| T3 上传串行 | 多文件顺序上传；部分失败保留可重试；成功后刷新与计数更新 |
| T4 上传竞态 | 消费中 push 新文件，最终全部上传（覆盖 FIX-05） |
| T5 轮询启停 | `hasActiveDocuments` 为真启动、为假停止；轮询后派生计数变化 |
| T6 召回 runPreview | 空输入 warning；成功渲染；无结果空态；异常降级 |
| T7 chunks 分页/搜索 | `@change` 翻页、搜索/重置、关键词空态文案区分 |
| T8 chunks 定位 | 传 `focusChunkId` 时高亮对应行/页码正确（覆盖 FIX-02） |

### 6.3 手工回归
双页签切换、上传（含超限/非法类型/重复）、引用点击定位、文档分页、授权入口、停用库只读、无权限降级。

---

## 7. i18n 文案增补清单

两种语言（`zh-CN` / `en-US` 的 `pages/system/aiKnowledge.json`）同步新增：

| key | zh-CN 建议 | 用途 |
|---|---|---|
| `viewChunks` | 查看分段 | FIX-11 |
| `noChunksMatch` | 没有匹配该关键词的分段 | FIX-06 |
| `locateChunkHint` | 已定位到引用分段 | FIX-02 |
| `viewChunkContext` | 查看上下文 | FIX-02 |
| `clearLocate` | 清除定位 | FIX-02 |
| `manageGrantsAction` | 管理授权 | FIX-13 |
| `duplicateUploadTip` | 已存在同名文件，是否仍要上传？ | FIX-14 |
| `limitsUnavailable` | 未能获取上传限制，将由服务端校验 | FIX-09 |

> 遵循 `pnpm check:api-drift`/i18n 一致性门禁；两语言 key 必须对齐。

---

## 8. 门禁与验证命令

本方案**零后端改动**，仅前端门禁（若实施中意外触碰后端，再补跑后端全部套件）：

```powershell
# 在 frontend/ 下
pnpm typecheck        # vue-tsc 全包类型检查
pnpm test:unit        # 含新增两组件测试
pnpm --dir admin test:unit src/views/system/ai-knowledge/__tests__/knowledge-detail-drawer.test.ts
pnpm lint             # prettier + eslint + stylelint
pnpm check:boundaries # 若改动共享包（i18n 在 foundation，需确认边界）
```

验收需附：typecheck 0 error、test:unit 全绿、lint 0 error、两组件用例通过截图或输出。

---

## 9. 风险、取舍与回滚

| 编号 | 风险 | 等级 | 应对 |
|---|---|---|---|
| RK-01 | 派生计数口径与后端 `AiKnowledgeVo` 不一致导致数值跳变 | 中 | 实施前对照 QueryHandler 确认口径（D2）；单测固定样例 |
| RK-02 | chunk 定位依赖 `chunkNo` 连续；若后端序号不连续则页码估算偏差 | 中 | 优先用后端 `chunkId` 精确定位；兜底"仅看该段"；单测覆盖 |
| RK-03 | 上传竞态兜底重扫若实现不当可能并发双消费 | 中 | 幂等 `uploadPumpRunning` + 单测 T4 |
| RK-04 | 授权模态叠在抽屉上层级/关闭联动问题 | 低 | 复用现有 Modal，验证遮罩与关闭；不佳则降级文字链（D3） |
| RK-05 | 本地分页与轮询刷新同时发生导致页码越界 | 低 | 轮询刷新后保留当前页、越界回退首页 |

**回滚**：全部为前端改动，回退提交即可；无配置开关、无数据迁移。

---

## 10. 验收清单

- [x] FIX-01 召回页签权限与后端 `ai:knowledge:query` 一致，无"可点击即 403"
- [x] FIX-02 引用点击定位/高亮命中分段，闭环可核验（含 `ai:knowledge:read` 守卫）
- [x] FIX-03 向量同步四态配色语义正确
- [x] FIX-04 轮询期间顶部计数与表格同步
- [x] FIX-05 上传竞态无漏传（含单测）
- [x] FIX-06~FIX-14 逐项验收通过
- [x] FIX-15 两组件关键用例覆盖，`pnpm test:unit` 全绿（ai-knowledge 16 例）
- [x] `pnpm typecheck` / 改动文件 `pnpm lint` 0 error
- [x] i18n 中英两语言 key 对齐、无遗漏（i18n.test 4 例通过）

---

## 附录 A · 文件级改造清单

| 文件 | 改动 |
|---|---|
| `views/system/ai-knowledge/knowledge-detail-drawer.vue` | 新增 `canPreview`；页签/verifyTab 改用 canPreview；`openChunks`/`openCitationSource` 透传 `chunkId`；顶部 Alert 用派生计数；`load()` 错误隔离；`pumpUploads` 竞态兜底；Table 本地分页；授权"管理授权"入口；上传去重/成功清理/空态引导；文案与配色引用 helpers |
| `views/system/ai-knowledge/knowledge-chunks-drawer.vue` | 新增 `focusChunkId` prop 与定位/高亮；空态文案区分；`slice` 空值健壮 |
| `views/system/ai-knowledge/helpers.ts`（新增） | `statusText/statusColor/vectorSyncText/vectorSyncColor/formatSize/countFailed/countSyncing/countReady` |
| `views/system/ai-knowledge/__tests__/knowledge-detail-drawer.test.ts`（新增） | T1~T6，含引用定位透传与读权限守卫（5 例） |
| `views/system/ai-knowledge/__tests__/knowledge-chunks-drawer.test.ts`（新增） | T7~T8 |
| `api/ai/knowledge/index.ts` | `aiKnowledgeChunks` params 增加 `chunkId?: ID` |
| `views/system/ai-knowledge/index.vue` | 监听 `edit-grants` 打开 grants 模态（FIX-13） |
| `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/system/aiKnowledge.json` | 第 7 节新增 key（双语对齐） |

## 附录 B · 待产品确认决策点

| 编号 | 决策 | 推荐 |
|---|---|---|
| D1 | FIX-02 定位形态：A 精确单条 / **B 上下文定位+高亮** | 推荐 B（与"核验出处"心智一致）；A 作为最小实现备选 |
| D2 | FIX-04 派生计数口径是否与后端 `AiKnowledgeVo` 完全一致 | 实施前对照 QueryHandler 复核，必要时以 props 为主、documents 为辅 |
| D3 | FIX-13 授权入口：抽屉内叠加模态 / 文字链跳列表 | 先做模态，体验不佳降级文字链 |
| D4 | FIX-10 文档列表：本地分页 / 虚拟滚动 | 文档量常态 ≤200 用分页，超大用虚拟滚动 |

---

## 11. 实施记录与复核（v1.1）

> 已完成 **FIX-01~FIX-15 全量实施**，并在交付前对「文档—代码—前后端契约—测试」做了一轮一致性复核，修复复核新发现的问题（§11.3）。后端**零改动**，复用 PRD-07 已就绪能力。

### 11.1 交付清单

| 文件 | 实施内容 |
|---|---|
| `views/system/ai-knowledge/helpers.ts`（新增） | 状态文案/颜色、向量同步颜色（`Synced` 绿）、计数派生（与后端同口径）、`formatSize` |
| `knowledge-detail-drawer.vue` | FIX-01 `canPreview`(query+ReadBit)；FIX-02 `openChunks/openCitationSource` 透传 `chunkId` + 读权限守卫；FIX-03 向量配色；FIX-04 派生计数；FIX-05 上传竞态兜底；FIX-07 去重大小；FIX-08 `load` 错误隔离；FIX-09 限制降级提示；FIX-10 本地分页；FIX-11 文案；FIX-13 `editGrants` 入口；FIX-14 上传去重/成功清理/空态引导；R-2 召回异常提示 |
| `knowledge-chunks-drawer.vue` | FIX-02 `focusChunkId` 定位+高亮（chunkNo 估页 + 兜底单条）；FIX-06 空态文案区分；FIX-12 `slice` 空值健壮 |
| `index.vue` | FIX-13 监听 `editGrants` 复用 `KnowledgeGrantsModal` |
| `api/ai/knowledge/index.ts` | `aiKnowledgeChunks` params 增 `chunkId?: ID` |
| `i18n zh-CN / en-US` | 新增 10 个 key 双语对齐 |
| `__tests__/{helpers,knowledge-chunks-drawer,knowledge-detail-drawer}.test.ts`（新增） | T1~T8 + 计数口径 + 引用定位透传/守卫，共 16 例 |

### 11.2 门禁与验证结果

| 命令 | 结果 |
|---|---|
| `pnpm --dir admin typecheck` | ✅ 0 error |
| `pnpm --dir admin test:unit`（全量） | ✅ 79 文件 / 460 例通过（含新增 16 例） |
| `pnpm --dir packages/foundation test:unit src/i18n` | ✅ 4 例通过（中英键一致） |
| ESLint（改动文件） | ✅ 0 error |
| Prettier（改动文件） | ✅ clean |
| `pnpm check:boundaries` | ✅ exit 0 |

### 11.3 复审补充修复（本轮新发现）

| 编号 | 问题 | 修复 |
|---|---|---|
| **R-1** | `openCitationSource` 未校验 `ai:knowledge:read`：用户具备 `ai:chat:use` + 资源 ReadBit 但无读权限功能码时，问答可用但点引用会调 `chunks` 接口触发 403 | 打开分段前增加 `canRead` 守卫，无读权限时只保留片段展示（对齐 PRD-07 FR-2.3） |
| **R-2** | `runPreview` 缺异常处理，召回失败静默 | 增加 `catch` → `message.error`，新增 `previewFailed` 文案（中英） |

### 11.4 决策落地

| 决策 | 落地 |
|---|---|
| D1 | 采用 B：`chunkId` 精确定位取 chunkNo → 估算上下文页 → 高亮；估算失败兜底单条 + "清除定位" |
| D2 | 计数口径已对照 `AiKnowledgeQueryHandlers`：`Failed = status/向量 Failed`、`Syncing = status Pending/Processing 或向量 Pending/Syncing`、`Ready = status Ready` |
| D3 | 抽屉内「管理授权」按钮 `emit('editGrants')`，列表页复用 `KnowledgeGrantsModal` |
| D4 | 文档列表本地分页（pageSize 20、可切换页大小）；后端 documents 仍返回全量（PRD-07 DK-04 管理端不在本期） |

### 11.5 遗留与说明

- 引用定位依赖 `chunkNo` 连续性假设，非连续时自动兜底为单条展示。
- 文档列表为本地分页；若单库文档量常态超过 200，建议后续改虚拟滚动或服务端分页（不在本期）。

---

## 附录 C · 合规声明

> 本方案为产品设计与前端技术方案参考，具体实施请结合公司合规与法务要求确认。