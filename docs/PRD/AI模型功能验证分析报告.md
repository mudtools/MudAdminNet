# AI 模型功能验证分析报告

- 验证对象：`frontend/admin/src/views/ai/model/`（列表页、编辑抽屉、模板套用面板）及其后端链路 `/ai/model/*`
- 验证方式：代码级静态走查（前端 6 个视图文件 + 3 个共享组合式函数 + 主题/请求运行时；后端控制器、查询处理器、命令处理器、DTO）、git 历史比对、现有单元测试基线复跑
- 报告日期：2026-12-15
- 结论口径：**已确证**（代码级证据充分、可直接定性）、**高度可疑**（存在明确的不一致或实现缺陷，现象需真机确认）、**待复现**（静态无法判定，需运行环境）

---

## 一、结论摘要

### 1.1 对用户反馈的三个问题的直接回答

| 用户反馈 | 定性 | 一句话结论 |
| --- | --- | --- |
| 1. 编辑页面修改了模型信息，主页面的模型面板不会更新信息 | **待复现**（链路静态核对通过）+ 存在 3 个可导致完全相同现象的确证缺陷 | 「保存 → 通知列表刷新」的接线是完整且可追踪的，未发现断点；但保存失败的兜底处理（异常静默、校验失败无提示）会让用户误以为已保存成功，从而表现出「改了没变」。详见 4.2 |
| 2. 模型套用页面在暗色模式下显示有问题 | **部分确证** | 面板上用于「修复暗色语义色」的 `css-var-root` 类在仓库中**没有任何样式定义**，属于无效修复；同时面板位置/宽度为硬编码（`right:682px`、`width:400px`），与抽屉尺寸强耦合，窗口变窄或抽屉自适应时会错位/挤压，这是最可疑的视觉根因。详见 4.3 |
| 3. 模型套用与模型编辑页面信息联动有问题，没有按套用选择数据修改模型编辑页面信息 | **已确证** | 编辑抽屉打开时 `loadPresets()` 未 `await` 就读取 `presets.value`，导致「空态引导一键接入」路径的自动套用**首次必然失效**、二次打开才生效（现象不稳定、极易漏检）。面板内手动套用逻辑本身正确。详见 4.1 |

### 1.2 缺陷分级一览

| 级别 | 编号 | 描述 | 位置 |
| --- | --- | --- | --- |
| P0 | A1 | 预设目录异步加载未完成即读取，带 `presetKey` 打开抽屉时不自动套用 | `ai-model-drawer.vue:594`、`:614`、`:628` |
| P1 | B1 | 保存流程的 `catch` 只写 `console.error`：表单校验失败无任何用户提示 | `ai-model-drawer.vue:645`、`:660-661` |
| P1 | B2 | `css-var-root` 类无样式定义，注释声称的变量作用域修复未实际生效 | `ai-model-preset-panel.vue:214` |
| P1 | B3 | 套用面板硬编码定位/宽度，与抽屉 680 宽强耦合，窄屏错位 | `ai-model-preset-panel.vue:215-220` |
| P2 | C1 | 套用模板时若该供应商预设未配置 `baseUrl`，会把用户已填端点清空 | `provider-presets.ts:266` |
| P2 | C2 | 双视图模式不持久化，刷新/重进页面后被重置为卡片视图 | `use-dual-view-list.ts:104` |
| P2 | C3 | 附加统计查询失败被静默吞掉，「缺少对话模型」提示可能长期不显示 | `index.vue:84-95`、`:169-181` |
| P2 | C4 | 面板在预设目录未加载完成时打开，选中态不会自动回填，需用户手动重选 | `ai-model-preset-panel.vue:175-185` |

> 说明：编号仅为本报告内的引用标识，不与任何工单/里程碑关联。

---

## 二、验证范围与方法

### 2.1 覆盖的文件

前端：

- `frontend/admin/src/views/ai/model/index.vue`（列表页，505 行）
- `frontend/admin/src/views/ai/model/ai-model-drawer.vue`（编辑抽屉 + 预设面板宿主，1115 行）
- `frontend/admin/src/views/ai/model/ai-model-preset-panel.vue`（套用面板，427 行）
- `frontend/admin/src/views/ai/model/ai-model-card.vue`、`ai-model-search.vue`、`ai-model-empty.vue`、`data.tsx`、`test-result.ts`
- `frontend/admin/src/views/ai/model/model.ts`、`provider-presets.ts`
- `frontend/admin/src/api/ai/model/index.ts`
- `frontend/packages/ui/src/ui/grid/use-dual-view-list.ts`、`use-table-query.ts`
- `frontend/packages/ui/src/ui/popup/drawer/use-drawer.ts`、`drawer-api.ts`
- `frontend/packages/ui/src/ui/business/search-form/search-form.vue`
- `frontend/packages/styles/src/design/theme.css`、`packages/ui/src/ui/theme/theme.ts`、`theme-provider.vue`
- `frontend/packages/core/src/runtime/http.ts`

后端：

- `backend/hosts/MudAdmin.Api/Controllers/Ai/AiModelController.cs`
- `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysAiModelQueryHandlers.cs`
- `backend/framework/MudAdmin.Application/System/SysAiModelCommands.cs`
- `backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysAiModelDtos.cs`

### 2.2 方法与其局限

- **静态走查**：逐段核对事件链、异步时序、响应式数据流与前后端字段映射。
- **git 历史**：对暗色模式相关修复提交（`b625ea24`）做了引入点与实际样式的比对。
- **单测基线**：`pnpm --dir admin test:unit src/views/ai/model` 复跑，2 个测试文件 / 35 个用例全部通过（`model.test.ts` 10 个、`provider-presets.test.ts` 25 个），可作为改动后的回归基线。
- **局限（如实说明）**：本地后端（5000 端口）此前未启动，数据库处于「首次安装向导」状态（连接串未配置），本轮验证**未能做端到端真机复现**。因此涉及运行时表现的结论一律标注为「待复现」，本报告不对其做定性。

---

## 三、功能与链路梳理

### 3.1 前端结构与职责

| 模块 | 职责 |
| --- | --- |
| `index.vue` | 双视图列表（卡片 / 表格）容器；筛选、增删改、设默认、连通性测试、缺失对话模型提示、用量看板跳转 |
| `ai-model-search.vue` | 外部搜索表单（关键词由公共组件默认注入，另有模型类型、状态两个下拉） |
| `ai-model-drawer.vue` | 新增/编辑表单抽屉；打开时加载详情或按 `presetKey` 自动套用；承载预设面板的开关 |
| `ai-model-preset-panel.vue` | 模板套用浮层（Teleport 到 body），浏览/预览/套用三态分离 |
| `model.ts` | 表单默认值、按用途归一化、字段校验、本地点判断 |
| `provider-presets.ts` | 供应商展示元数据、后端预设行聚合、套用算法（保护用户手改值） |

### 3.2 关键状态流

1. **视图与取数**：`useDualViewList` 维护 `viewMode`，`refresh()` 按视图分流——表格调用页面传入的 `table.refresh()`（最终走 vxe `commitProxy('query')`），卡片调用 `loadCards()`（走 `fetch` → `aiModelList` 分页）。搜索条件两个视图共用（卡片经 `buildQuery`，表格经 `resolveQueryFormValues` 以搜索表单为真相源）。
2. **抽屉数据入口**：父组件 `drawerApi.setData({ id })` 或 `setData({ presetKey, presetType })` 后 `open()`；子组件经 `useVbenDrawer` 的 connectedComponent 机制取 `drawerApi.getData()`。
3. **预设数据**：唯一真源为后端 `GET /ai/model/presets`；前端 `groupProviderPresets` 聚合成「供应商 → 用途模型」结构，套用由 `applyProviderPreset` 计算差量并写回表单。

### 3.3 后端接口

| 端点 | 权限码 | 说明 |
| --- | --- | --- |
| `GET /ai/model/list` | `ai:model:list` | 分页，支持 `keyword`（modelKey/displayName/modelName/provider 模糊）与 `SysAiModelQueryBo` 精确筛选 |
| `GET /ai/model/presets` | `ai:model:list` | 模板目录，可按 `modelType` 过滤 |
| `GET /ai/model/{id}` | `ai:model:list` | 详情，密钥只回掩码 |
| `POST /ai/model` | `ai:model:add` | 新增（同事务清零其它默认项） |
| `PUT /ai/model` | `ai:model:edit` | 全量修改（apiKey 留空 = 保持原值） |
| `PUT /ai/model/changeStatus` | `ai:model:edit` | 启停（默认模型不可停用） |
| `PUT /ai/model/setDefault` | `ai:model:edit` | 设默认 |
| `POST /ai/model/test` | `ai:model:edit` | 连通性测试（限流 20 次/分） |
| `DELETE /ai/model/{ids}` | `ai:model:remove` | 批量删除（默认模型不可删） |

写命令均实现了 `ITransactionalCommand`（`SysAiModelCommands.cs:13/16/19/22/25`），降级链校验（存在/启用/同类型/防环）在用例层完成，符合分层约束。

---

## 四、用户反馈逐条核对

### 4.1 问题三：模型套用与编辑页面联动失效（已确证，P0）

**现象拆解**：「模型套用」有两条入口，必须分开看：

- 入口一：模板面板内手动选择供应商/模型后点「套用」→ `handlePanelApply` → `applyPreset`。**该路径逻辑正确**（`provider-presets.ts:257-311` 的差量算法 + 既有 25 个单测覆盖）。
- 入口二：**不带 presetKey 的"一键接入"引导**（空态三个按钮、顶部「添加对话模型」提示按钮）→ 父组件 `setData({ presetKey, presetType })` → 抽屉打开后自动套用该用途第一个模板。**该路径首次打开必然失效**，这正是用户感知到的「没有按套用选择数据修改编辑页面信息」。

**代码级证据（时序缺陷）**：

```ts
// ai-model-drawer.vue
const presets = ref<ProviderPreset[]>([]);          // 293 行：初值为空数组
...
const presetReady = loadPresets();                   // 594 行：发起异步，未 await
if (isUpdate.value && id) {
  const detail = await aiModelInfo(id);
  ...
} else {
  formData.value = getDefaultValues();
  const preset = presets.value.find(                 // 614 行：此刻 presets 仍是 []
    (item) => item.key === incomingPreset,
  );
  const model = presetModelsOfType(preset, incomingType ?? 'Chat')[0]
    ?? preset?.models[0];
  if (preset && model) { ... applyPreset(...) }      // 620 行：永不进入
}
await presetReady;                                   // 628 行：等待发生在判断之后
```

`loadPresets()` 内部要先 `await aiModelPresets()` 才给 `presets.value` 赋值（`:297-310`）。因此第 614 行的 `find` 一定读到空数组，`preset` 恒为 `undefined`。

**触发路径**：

- `index.vue:210-213` `handleAddWithPreset(presetKey, presetType)`
- `index.vue:384`（缺少对话模型横幅）、`index.vue:406/477`（卡片/表格空态 `@preset`）
- `ai-model-empty.vue:41/48/55` 三个引导按钮分别传 `deepseek/Chat`、`qwen/Embedding`、`siliconflow/Rerank`

**为何现象时好时坏**：`presets` 是抽屉组件内的驻留状态，第一次打开失败后目录已经缓存；**第二次及以后打开**同一抽屉时 `find` 就能命中，自动套用恢复正常。这解释了「偶发/不稳定、重开一次又好了」的表象，也是该缺陷容易漏检的原因。

**附带影响**：模板面板自身也受同一时序影响——若在目录加载完成前打开面板（面板打开只置 `presetPanelOpen=true`），`syncSelection()` 会在空数组上跑一遍，之后目录到达也不会自动回填选中项（见 C4）。

**修复建议（最小改动）**：把「按 presetKey 自动套用」的判断移到 `await presetReady` 之后；或在 `loadPresets` 成功后回填一次。示例：

```ts
const presetReady = loadPresets();
if (isUpdate.value && id) {
  // ... 详情分支不变
} else {
  formData.value = getDefaultValues();
}
await presetReady;                                   // 先确保目录就绪
if (!isUpdate.value) {
  const { presetKey: incomingPreset, presetType: incomingType } =
    drawerApi.getData() as { presetKey?: string; presetType?: AiModelType };
  const preset = presets.value.find((item) => item.key === incomingPreset);
  const model =
    presetModelsOfType(preset, incomingType ?? 'Chat')[0] ?? preset?.models[0];
  if (preset && model) {
    formData.value = normalizeAiModelFormValues(
      { ...formData.value, modelType: model.modelType },
      model.modelType,
    );
    applyPreset(preset, model, true);
  }
}
await loadFallbackOptions(formData.value.modelKey);
await markInitialized();
```

### 4.2 问题一：编辑后主面板不更新（链路核对通过，另有 3 个可致同现象的缺陷）

#### 4.2.1 刷新链路逐环核对：完整，未发现断点

```
ai-model-drawer.vue:658  emit('reload')
  → index.vue:502        <AiModelDrawer @reload="() => refresh()" />
    → use-dual-view-list.ts:144-150  refresh() 按视图分流
       ├─ table 分支 → index.vue:189 table.refresh = () => query()
       │    → use-table-query.ts:68-72 commitProxy('query', {...搜索表单值})
       │      → index.vue:74-101 proxyConfig.ajax.query → aiModelList
       └─ card  分支 → use-dual-view-list.ts:119-142 loadCards()
            → index.vue:169-181 fetch → aiModelList → cardRows 整体替换
```

已排除的常见嫌疑：

- **请求缓存**：运行时统一 `cacheFor: null`（`http.ts:340`），列表 GET 不会被 alova 缓存。
- **卡片快照**：`ai-model-card.vue` 所有展示字段均由 `computed` 读 `props.record`，无本地副本，`cardRows` 替换即渲染新数据。
- **事件透传断裂**：connectedComponent 模式下 `h(connectedComponent, {...props, ...attrs})` 会把 `onReload` 透传给子组件（`use-drawer.ts:60-65`），子组件显式声明了 `reload` 事件（`ai-model-drawer.vue:68`），emit 可达。
- **保存成功的反馈**：`aiModelUpdate` 走 `putWithMsg`，带成功提示（`http.ts:454-456`），正常情况下用户能感知保存成功。

#### 4.2.2 会造成完全相同现象的确证缺陷

**B1（P1）表单校验失败无任何提示，抽屉表现为「点了保存没反应」。**
`handleConfirm` 的校验失败与接口失败共用一个静默 `catch`：

```ts
// ai-model-drawer.vue:642-665
try {
  drawerApi.lock(true);
  await formInstance.value?.validate();     // 645 行：校验不通过会抛错
  ...
  await (isUpdate.value ? aiModelUpdate(data) : aiModelAdd(data));
  resetInitialized();
  emit('reload');
  drawerApi.close();
} catch (error) {
  console.error(error);                     // 660-661：只写控制台，无 message
} finally {
  drawerApi.lock(false);                    // 按钮恢复可用，抽屉保持打开
}
```

校验不通过时：抽屉不关闭、列表自然不刷新、页面无任何提示（控制台除外）。用户视角就是「编辑页面修改了模型信息，主面板不更新」，与反馈完全吻合。常见触发：`baseUrl` 非法（`formRules.baseUrl`）、必填项清空、Embedding 未填维度、采样参数越界等。
注：接口返回的业务错误码通常会由请求层统一弹提示（`http.ts:220-244` 的 `notify`），因此**静默问题主要集中在 `validate()` 抛错这条路径**；但把两类异常合并处理、连日志级别都不区分，本身也是缺陷。

**B1 附带问题**：`needsApiKeyConfirm` 用户取消时 `return`（`:648-650`），此时 `emit('reload')` 不会发生——行为正确，但同样无提示。

**B2（P1）`css-var-root` 无效类**（详见 4.3），与「编辑页」无直接关系，但属于同一批「看似修了实则没修」的问题，一并列出。

**B3（P1）套用面板硬编码定位**（详见 4.3）。

#### 4.2.3 需要运行时确认的候选（不做定性，仅给出复现方法）

1. **表格视图 + `keepSource: true`**：vxe 在保存后立即 `commitProxy('query')` 时是否出现旧行数据残留（`keepSource` 会保留编辑态，代理重载理论上覆盖）。
2. **卡片视图跨页**：在第 N 页编辑某条后，`loadCards()` 复用 `cardPage.pageNum`，若保存后该行被筛选条件排除（如改了类型），当前页可能变成空页而非回退（`loadCards` 的空页回退仅在 `pageNum > 1` 时触发）。
3. **附加查询失败时的表现**：列表接口成功、附加的「是否存在启用 Chat 模型」查询失败被 `.catch(() => null)` 吞掉（`index.vue:90`），不影响主列表，但会让顶部提示状态陈旧（见 C3）。

**建议的复现步骤（供测试同学执行）**：

1. 记录编辑前某模型的 displayName 与状态；
2. 卡片视图：编辑该模型，修改展示名 → 保存 → 观察抽屉是否关闭、是否出现成功提示、卡片是否更新；
3. 表格视图：重复步骤 2，并额外观察切换筛选后是否恢复；
4. 构造校验失败：清空「上游模型名」→ 保存 → 观察是否有任何提示（预期：无，缺陷 B1）；
5. 断网或填错端点构造接口失败：保存 → 观察提示与列表表现；
6. 在卡片第 2 页编辑一条，保存后立刻切回第 1 页再切回，确认数据一致性。

### 4.3 问题二：套用页面暗色模式显示问题（部分确证）

#### 4.3.1 已确证：声称的修复没有实际生效

```html
<!-- ai-model-preset-panel.vue:211-214 -->
<!-- Teleport 到 body 后脱离了 antd 变量作用域，需补 css-var-root 才能解析
     bg-card / text-muted-foreground 等语义色 -->
<aside v-if="open" class="css-var-root bg-card text-card-foreground border-border ...">
```

`css-var-root` 在整个仓库中**只出现在这一处，没有任何 CSS/SCSS 定义**（全仓检索仅命中该文件）。该提交（`b625ea24`「修复预设面板脱离 antd 变量作用域导致语义色失效」）添加了一个**空类**，注释描述的修复效果并不存在。

同时，从主题链路看，「Teleport 到 body 导致语义色失效」这一前提本身存疑：

- 语义色映射定义在 `:root`（`theme.css` 的 `@theme inline`，如 `--color-card: var(--ant-color-bg-container)`，第 48 行）；
- antd 的 `--ant-*` 变量由 `ConfigProvider` 以 `cssVar: { key: 'ant' }` 输出到全局（`theme.ts:41`，且 `hashed: false` 保证变量名稳定），Teleport 到 `body` 仍在 `html/:root` 之下，继承链不受影响；
- 项目里大量 Teleport 到 body 的组件（弹窗、消息、下拉）均以同样的语义色类正常工作。

结论：**若暗色下确实异常，根因不是变量作用域，需要重新定位**；而当前代码把「未验证的前提」写成了既成事实，属于文档性缺陷，会误导后续维护者。

#### 4.3.2 高度可疑：面板定位/尺寸为硬编码

```html
<!-- ai-model-preset-panel.vue:215-220 -->
style="
  right: 682px;
  z-index: 2020;
  width: 400px;
  max-width: calc(100vw - 680px);
"
```

- 面板是**视口定位**（`position: fixed` 隐含在 `fixed` 类中），右侧偏移 682px 精确等于「抽屉 680 + 2px 边框」，**强依赖抽屉恒为 680 宽且贴右**；
- 抽屉侧仅有 `<BasicDrawer :size="680">` 一处声明，若后续支持宽度调整、或窗口不足以容纳 680（多数桌面分辨率下 antd/vben 抽屉会自适应收窄），面板将与抽屉**错位或重叠**，在暗色遮罩对比下尤为显眼；
- `max-width: calc(100vw - 680px)` 在视口宽度小于约 1080px 时会把 400px 的面板压到很窄（例如 1024px 视口仅剩 344px），内容截断；
- 面板 `z-index: 2020` 与主题层 `zIndexPopupBase: 2000` 的耦合依赖注释约定（面板内 `Select` 弹层 2050 > 面板 2020 > 抽屉 2000），一旦全局层级调整或抽屉 `zIndex` 变更，层级关系会静默破坏。

#### 4.3.3 需要真机确认的现象清单

由于无法本地复现，以下表现需测试同学在暗色模式下确认（用以锁定根因）：

1. 面板背景与文字颜色是否与主题一致（预期：`bg-card` 应为深色容器底、`text-muted-foreground` 应为次级灰）；
2. 面板与抽屉之间是否错位/露出缝隙或互相遮挡；
3. 面板内 `Segmented`、`Select`、`Tag` 的颜色与对比度；
4. 面板内 `Select` 的下拉弹层是否被面板裁切或落到面板之下；
5. 亮色模式下同样位置是否正常（用于区分「暗色专属」还是「布局通病」）。

---

## 五、其它发现的缺陷与风险

### C1（P2）套用会清空用户已填端点

`provider-presets.ts:266`：

```ts
const next: Partial<AiModel> = {
  ...current,
  baseUrl: preset.baseUrl ?? '',   // 模板未配置端点时，把已有端点清空
  ...
};
```

设计意图是「不覆盖用户已手改的 `modelKey` / `displayName`」，但对 `baseUrl` / `modelName` 采取强制覆盖。当后端某供应商预设行未填 `baseUrl`（该字段允许为空，`groupProviderPresets:195` 仅在非空时合并），套用时会把用户已填端点清掉，且面板预览区只展示空值、无警示。建议：`preset.baseUrl` 为空时保留原值，并在面板提示「该模板未提供端点，请手工填写」。

### C2（P2）视图模式不持久化

`use-dual-view-list.ts:104`：`const viewMode = ref<DualViewMode>('card');` —— 无偏好读取。用户切到表格视图后刷新页面或离开再回来，会被重置为卡片。属跨页面状态断层（是否为全局约定需与其它列表页比对后再定级，本报告仅记录）。

### C3（P2）附加统计查询静默失败导致提示状态陈旧

`index.vue:84-95` 与 `:169-181`：主列表请求之外，还并行发起一次「是否存在启用的 Chat 模型」轻量查询，失败时 `.catch(() => null)` / 空 catch。后果：

- `hasEnabledChatModel` 初始值为 `true`（`:54`），查询失败时保持 `true`，**顶部的「缺少对话模型」引导可能在该出现时不出现**；
- `totalCount` 在卡片与表格两条链路上分别赋值，空态判断依赖它，行为正确但来源分散，容易在后续维护中产生不一致。

建议：附加查询失败时至少回落为一次显式日志，或在 UI 上区分「未知」与「确实缺失」。

### C4（P2）面板选中态不随目录到达回填

`ai-model-preset-panel.vue:175-185`：打开面板时执行 `syncSelection()`，但此刻目录可能尚未返回（与 A1 同源）。目录到达后 `providerOptions` / `modelOptions` 会更新，但 `presetKey` / `presetModelName` 仍为空，用户需手动选择。建议把 `syncSelection()` 挂到 `props.presets` 的 watch 上（首次非空时执行一次）。

### C5（观察项，不单列缺陷）

- `handleChangeStatus` 中用户取消停用确认后调用 `refresh()`（`index.vue:279`）：多一次请求，无害但多余。
- 列表页对「默认模型」的前端禁用作法（删除/停用/取消默认）与后端校验一致，前后端双重防护，无问题。
- 权限码前后端一致（`ai:model:list/add/edit/remove`），无越权缺口。
- 密钥纪律良好：接口只回 `apiKeyMasked` / `hasApiKey`，操作日志排除 `apiKey` 参数。
- OpenAPI 分组按路由前缀自动裁剪，`/ai` 归属 resource 组，无需逐控制器标注。

---

## 六、前后端逻辑链条完整性评估

| 环节 | 结论 | 依据 |
| --- | --- | --- |
| 前端 API 定义 ↔ 后端路由/动词/参数 | 完整 | `api/ai/model/index.ts` 与 `AiModelController` 逐端点一致；列表 `keyword` 为后端显式声明的独立查询参数 |
| 列表筛选 ↔ 后端查询 | 完整 | `keyword` 覆盖 modelKey/displayName/modelName/provider（`SysAiModelQueryHandlers.cs:24-28`）；类型/状态精确匹配 |
| 表单字段 ↔ Bo 字段 | 完整 | `createAiModelFormValues` 字段与 `SysAiModelBo` 一一对应；apiKey 留空语义一致（编辑=保持，新增=允许空） |
| 用途归一化 ↔ 后端校验 | 完整 | 前端 `normalizeAiModelFormValues` 与 `validateAiModelFormValues` 的约束（维度仅 Embedding、采样范围、降级链 ≤3）与后端一致 |
| 模板目录 ↔ 后端预设表 | 完整（时序缺陷除外） | 唯一真源 `GET /ai/model/presets`，前端只做聚合与展示元数据 |
| 写操作事务 | 完整 | 全部写命令实现 `ITransactionalCommand`；默认项互斥、类型切换转移默认身份均在同一用例内 |
| 降级链校验 | 完整 | 存在/启用/同类型/防环逐项查库，错误信息可定位 |
| 列表刷新链路 | 完整（有缺陷 B1 干扰感知） | 见 4.2.1 逐环核对 |
| 保存失败的用户反馈 | **不完整** | 校验失败静默（B1）；接口失败通常有全局提示 |
| 编辑后主面板更新 | 完整 | 事件链与响应式数据流均可追溯 |
| 套用联动 | **不完整（A1）** | 自动套用路径时序错误 |
| 暗色主题适配 | **不完整（B2/B3）** | 无效类 + 硬编码布局 |

---

## 七、待运行时复核清单

以下项目静态分析无法定论，建议在具备完整环境（后端 + MySQL + Redis）时按顺序验证，并保留截图：

1. 暗色模式下套用面板的背景/文字/边框/弹层层级，以及与抽屉的相对位置（对应 4.3.3 的五项清单）。
2. 亮色模式下同一面板的位置与观感，用于区分「暗色专属」与「布局通病」。
3. 问题一的 6 步复现（见 4.2.3），重点区分「保存成功但列表未刷新」「保存失败但无提示」两类现象。
4. 卡片视图第 2 页编辑后保存，分页与空页回退行为。
5. 首次打开新增抽屉（网络较慢时）确认模板面板为空选项的持续时间，验证 C4。

---

## 八、修复建议与优先级

| 优先级 | 事项 | 建议动作 |
| --- | --- | --- |
| P0 | A1 预设自动套用时序 | 将套用判断移到 `await presetReady` 之后；补一个针对「空态引导打开即自动填充」的组件级回归测试（当前 35 个用例全部集中在纯函数，组件时序零覆盖，是缺陷长期存在的直接原因） |
| P1 | B1 校验失败静默 | `catch` 中区分校验异常与接口异常：校验失败保留 antd 表单自身的字段红字即可，但应保证抽屉不误关、不误报成功；接口异常交给统一提示，同时避免 `console.error` 作为唯一出口 |
| P1 | B2 无效的 `css-var-root` | 删除该类与误导性注释；若暗色确有异常，按 4.3.3 清单重新定位真实根因（不要保留未验证的"修复"） |
| P1 | B3 硬编码布局 | 改为相对抽屉的定位方案（例如由抽屉容器提供锚点 / CSS 变量传递抽屉宽度 / 面板放入抽屉同级容器），并去掉 `max-width` 中对 680 的硬编码 |
| P2 | C1 端点被清空 | `baseUrl` 为空时保留原值并提示 |
| P2 | C2 视图模式持久化 | 明确是否需要记住用户选择；若需要，接入统一偏好存储，否则保持现状但关闭该疑点 |
| P2 | C3 统计失败静默 | 失败时记录日志或区分「未知」状态 |
| P2 | C4 面板选中态回填 | `presets` 首次非空时执行一次 `syncSelection()` |

---

## 九、修复记录（2026-12-15 本轮实施）

| 编号 | 修复内容 | 落点 |
| --- | --- | --- |
| A1 | 自动套用判断移到 `await presetReady` 之后，空态引导首次打开抽屉即生效 | `ai-model-drawer.vue`（onOpenChange） |
| B1 | 校验失败单独分流：字段红字之外补一条整体提示，且不再静默 return | `ai-model-drawer.vue`（handleConfirm） |
| B2 | 删除无定义的 `css-var-root` 与误导注释，改为准确说明语义色来自 `:root` 的 `--ant-*` | `ai-model-preset-panel.vue` |
| B3 | 面板定位改为测量式：新增纯函数 `preset-panel-placement.ts`（贴抽屉左缘，空间不足降级浮层），组件内按 `.ant-drawer-content-wrapper` 实测 + ResizeObserver/resize 跟随，移除硬编码 `right:682px/width:400px` | `ai-model-preset-panel.vue`、`preset-panel-placement.ts`（新增） |
| C1 | `baseUrl` 为空时保留用户已填值；面板在模板缺端点时显示警告块 | `provider-presets.ts`（applyProviderPreset）、`ai-model-preset-panel.vue` |
| C2 | `useDualViewList` 支持可选 `persistKey`（`mud:view-mode:*`），模型页启用；初始为表格视图时不再预取卡片数据 | `use-dual-view-list.ts`、`index.vue` |
| C3 | `hasEnabledChatModel` 改三态（null=未知），仅在确实缺失时提示 | `index.vue` |
| C4 | `watch(props.presets)` 目录到达后补一次选中回填 | `ai-model-preset-panel.vue` |

配套改动：新增文案 `pages.ai.model.formValidateFailed` / `presetNoEndpointHint`（zh-CN 与 en-US 同步）；新增单测 3 组（套用保留端点、视图持久化与首屏策略、面板定位纯函数）。

验证结果（本地）：

- `pnpm typecheck` 全绿；
- 分端单测全量通过：admin 788、ui 124、foundation 156（含 i18n 键集合一致）、home 112、app 361；
- 本次改动文件的 prettier / eslint / stylelint 均通过。

遗留说明：

- 本报告 §七「待运行时复核清单」中的真机项仍未复现验证（本地数据库未初始化，无法登录跑通端到端）；上述修复均以代码链路与单测佐证；
- 前端 `pnpm lint` 全量执行时，prettier 会对既有文件 `frontend/admin/src/views/ai-knowledge/library/index.vue` 报错；已核对该文件在 HEAD 版本即不符合当前 prettier（非本次引入），故未纳入本轮改动范围。

---

## 十、附录：证据索引

| 主题 | 文件与行号 |
| --- | --- |
| 预设目录异步时序缺陷 | `frontend/admin/src/views/ai/model/ai-model-drawer.vue:293, 297-310, 594, 614, 620-628` |
| 保存与校验异常静默 | `frontend/admin/src/views/ai/model/ai-model-drawer.vue:642-665` |
| 列表刷新链路 | `frontend/admin/src/views/ai/model/index.vue:502`；`frontend/packages/ui/src/ui/grid/use-dual-view-list.ts:119-150`；`frontend/packages/ui/src/ui/grid/use-table-query.ts:68-72` |
| 事件透传机制 | `frontend/packages/ui/src/ui/popup/drawer/use-drawer.ts:36-75`；`frontend/admin/src/views/ai/model/ai-model-drawer.vue:68` |
| 空态引导传参 | `frontend/admin/src/views/ai/model/ai-model-empty.vue:41, 48, 55`；`index.vue:209-213, 384` |
| 暗色语义色链路 | `frontend/packages/styles/src/design/theme.css:48`（`--color-card`）；`frontend/packages/ui/src/ui/theme/theme.ts:41`（cssVar key）；`theme-provider.vue:50-52` |
| 无效 `css-var-root` | `frontend/admin/src/views/ai/model/ai-model-preset-panel.vue:211-214`（全仓仅此一处出现，无样式定义）；引入提交 `b625ea24` |
| 面板硬编码定位 | `ai-model-preset-panel.vue:215-220` |
| 套用算法与端点覆盖 | `frontend/admin/src/views/ai/model/provider-presets.ts:257-311`（尤其 `:266`） |
| 视图模式不持久化 | `frontend/packages/ui/src/ui/grid/use-dual-view-list.ts:104` |
| 附加查询静默失败 | `index.vue:54, 84-95, 169-181` |
| 请求缓存与成功提示 | `frontend/packages/core/src/runtime/http.ts:340, 450-462` |
| 后端列表查询 | `backend/hosts/MudAdmin.Api/Controllers/Ai/AiModelController.cs:31-37`；`SysAiModelQueryHandlers.cs:16-40` |
| 后端写命令与事务 | `backend/framework/MudAdmin.Application/System/SysAiModelCommands.cs:13, 16, 19, 22, 25, 44-77, 80-161` |
| 单测基线 | `pnpm --dir admin test:unit src/views/ai/model` → 2 文件 / 35 用例通过（2026-12-15 复跑） |
