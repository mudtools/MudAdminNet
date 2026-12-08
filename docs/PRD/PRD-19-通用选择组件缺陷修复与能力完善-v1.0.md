# 通用选择组件缺陷修复与能力完善方案

| 项目     | 内容                                                                                                                                                                                                                                                                                                                          |
| -------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 文档版本 | v1.1（2026-12-08，含四维评审结论与修订）                                                                                                                                                                                                                                                                                      |
| 文档角色 | 产品经理 / 系统架构师 / 前端工程师 / 质量保障                                                                                                                                                                                                                                                                                 |
| 分析范围 | 管理端（admin）、业务工作台（home）、移动端（app）的“选人 / 选文档 / 选知识库 / 选办理人”选择场景                                                                                                                                                                                                                             |
| 前置依据 | `docs/PRD/PRD-18-业务应用功能验证与前后端链路分析-v1.0.md`、代码逐文件复核（见 §2）、`AGENTS.md` 与 `backend/AGENTS.md` 的边界约束                                                                                                                                                                                            |
| 结论     | **方向正确，但 v1.0 存在 2 处必须纠正的结构性问题与 9 处口径缺失，已在本版就地修订：①UI 适配层由「3 弹窗 + 3 字段 + 触发器」收敛为「1 通用弹窗 + 1 通用字段 + 3 个数据源」；②补齐 v1.0 漏掉的 4 个既有调用点与 1 处自相矛盾的权限判定。** 内核仍新增 `@mud/selectors`，PC 弹窗下沉 `@mud/ui/business`，移动端独立 Vant 适配。 |

---

## 一、背景与目标

### 1.1 背景

上一轮已把“用户选择 / 文档选择”从下拉框改为弹窗，并抽成通用组件：

| 组件         | 位置                                                                      | 当前能力                                                       |
| ------------ | ------------------------------------------------------------------------- | -------------------------------------------------------------- |
| 用户选择弹窗 | `frontend/admin/src/components/user-select/user-select-modal.vue`         | 部门树 + 关键词 + 状态 + 分页 + 跨页保留 + 单选/多选           |
| 文档选择弹窗 | `frontend/admin/src/components/document-select/document-select-modal.vue` | 分类 + 关键词 + 状态 + 分页 + 跨页选择 + 上限 + 知识库导入状态 |
| 用户字段     | `frontend/admin/src/components/user-select/user-picker-field.vue`         | 单选，点击唤起弹窗                                             |
| 文档字段     | `frontend/admin/src/components/document-select/document-picker-field.vue` | 单选，点击唤起弹窗                                             |
| 触发器       | `frontend/admin/src/components/entity-picker/picker-trigger.vue`          | 只读 Input + 清除/搜索图标                                     |
| 部门树       | `frontend/admin/src/components/dept-tree/dept-tree.vue`                   | 供用户弹窗、用户页、岗位页复用                                 |

但这套实现仍停留在“admin 内部组件”阶段，存在三类结构性问题：

1. **字段只能回显对象，不能回显 ID**：表单从后端/URL 拿到的是 ID，字段组件没有水合能力，显示原始 ID。
2. **能力只覆盖“单选 + 列表”**：多选字段、预填选中项、知识库选择、无权限降级都缺口。
3. **不能跨端**：弹窗直接依赖 admin API 与 admin 组件目录，home/app 无法复用；而 app 又被边界规则禁止依赖 `@mud/ui` 与 antdv-next。

### 1.2 目标

| 目标         | 衡量口径                                                          |
| ------------ | ----------------------------------------------------------------- |
| 选择能力统一 | 所有“选人/选文档/选知识库/选办理人”场景使用同一套内核与交互规范   |
| 数据回显正确 | 只给 ID 也能显示名称；停用用户、归档文档、历史审计数据均可回显    |
| 三端可用     | admin / home 共用 PC 弹窗；app 使用移动端适配，不引入 antdv       |
| 权限安全     | 数据源按端注入，权限不足时降级为精确 ID 输入，不出现 403 空白弹窗 |
| 可测试       | 内核纯逻辑单测 + 三端组件测试 + 既有门禁全绿                      |

### 1.3 范围与非目标

**范围内**

- 用户选择：单选/多选、部门过滤、状态、关键词、已选面板、跨页、上限、排除/限定 ID、按 ID 回显。
- 文档选择：单选/多选、分类/状态/关键词、知识库导入状态、预填、按 ID 回显。
- 知识库选择（新增）：单选/多选、关键词、状态、按 ID 回显。
- 工作流办理人选择：admin/home 运行期表单改为弹窗分页选择；app 改为分页 Sheet。
- 权限降级、i18n、测试与门禁。

**非目标**

- 不把 antdv-next 弹窗搬进 app；app 只复用无头内核。
- 不改变工作流任务动作的安全模型：app `TaskActionPanel` 的目标用户仍由服务端 `targets` 投影，客户端不自行猜测办理权限。
- 不做角色/岗位通用选择器（现有 `roleOptionSelect` / `postSelect` 已满足）。
- 不做离线全量缓存；选择器只缓存本次会话内的已选对象与水合结果。
- 不兼容旧组件 API：旧组件删除，调用点一次性改完。

---

## 二、多维方案评审结论（v1.1 新增）

> 评审方法：对 v1.0 §2 的 16 条缺陷逐条回到源码复核（含行号），再按四个视角评估方案本身。下表“结论”列的 **成立 / 部分成立 / 不成立** 均以当前主干代码为依据。

### 2.1 产品经理视角

**（1）问题真实性复核**

| 编号       | 复核结论                   | 证据（复核行号）                                                                                                                                                                      |
| ---------- | -------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| SEL-BUG-01 | 成立                       | `user-picker-field.vue:76` `selected?.nickName \|\| value`；`document-picker-field.vue:73` 同构                                                                                       |
| SEL-BUG-02 | 成立                       | 两个字段 `value?: string` 单值，emit `string \| undefined`                                                                                                                            |
| SEL-BUG-03 | 成立                       | `document-select-modal.vue:28-57` props 无 `initialKeys`/`initialItems`，`watch(props.open)` 在 `323-341` 直接 `resetSelection()`                                                     |
| SEL-BUG-04 | 成立                       | `user-select-modal.vue:387` 引用 `pages.workflow.components.common.query`                                                                                                             |
| SEL-BUG-05 | 成立                       | `user-select-modal.vue:61-70` `statusOptions` 是 setup 期常量，`t()` 只执行一次                                                                                                       |
| SEL-BUG-06 | 成立                       | `document-select-modal.vue:228-251` `load()` 无序号，`@change` 连点会乱序覆盖                                                                                                         |
| SEL-BUG-07 | 成立                       | `user-select-modal.vue:212-235` `resetState()` 仅接受 `User[]`                                                                                                                        |
| SEL-BUG-08 | 成立                       | `ResourceGrantEditor.vue:175-187`、`app-modal.vue:206-216`、`scope-editor.vue:115-126` 均 `pageSize: 20` 远程搜索下拉                                                                 |
| SEL-BUG-09 | 成立                       | `AutomationActionEditor.vue:271-279` 裸 `Input`，占位文案即“逗号分隔”                                                                                                                 |
| SEL-BUG-10 | **部分成立（描述需修正）** | `handler-select.vue:79-101` 实际**已有** `requestSeq` 防竞态，`103-116` **已有** `resolveHandlers` 名称水合；真正缺陷是“只取首页 20 条、丢弃 `total` 与 `treeSelections`、无已选面板” |
| SEL-BUG-11 | 成立                       | `start-form-options.ts:63-80` 固定 `pageNum:1, pageSize:20`，无触底加载                                                                                                               |
| SEL-BUG-12 | 成立                       | 全仓检索确认：仅 `access-log-search.vue:17-18` 做了权限判断，其余入口直接渲染                                                                                                         |
| SEL-BUG-13 | 成立（低价值）             | `document-select-modal.vue:337` 每次 open 调 `loadCategories()`；分类树变化频率极低，缓存收益有限                                                                                     |
| SEL-BUG-14 | 成立                       | `document-share-modal.vue:59-64,91-124,165-183` 自建 `Map` 选择 + 私有列定义                                                                                                          |
| SEL-BUG-15 | 成立                       | `user-select-modal.vue:118-135` 表格仅一列“用户”，无部门/手机号列（手机号挤在同一列小字）                                                                                             |
| SEL-BUG-16 | 成立                       | `allowUserIds` 走 `userIds` 参数（`168-170`），但 `DeptTree` 仍完整展示                                                                                                               |

**（2）方案必要性 / 最优解判断**

- **必要**：SEL-BUG-01/03/09 是“用户看得见的数据错误”，必须修；SEL-BUG-08/10/11 是“大组织下选不到人”，属能力缺失。二者都需要改结构，不是加个 props 能收口的。
- **方向最优**：把“选择”拆成「无头内核（状态机）+ 端侧适配（UI）+ 数据源（API）」是可跨端复用的唯一可行切法；`@mud/ui` 不能进 app 这条硬约束决定了内核必须独立成包，因此 ADR-1 成立。

**（3）v1.0 的产品口径问题（已修订）**

1. **优先级失真**：v1.0 把 6 个场景全标 P0。按“用户能否完成主流程”重新校准：
   - 真 P0（数据错误 / 主流程不可用）：SEL-BUG-01、SEL-BUG-02、SEL-BUG-03、SEL-BUG-07、SEL-BUG-09。
   - P1（明显体验退化，仅在 >20 人的组织出现）：SEL-BUG-08、SEL-BUG-10、SEL-BUG-11、SEL-BUG-12。
   - P2：SEL-BUG-13、SEL-BUG-14、SEL-BUG-15、SEL-BUG-16。
     修订后 §5 实施顺序按此校准，不按 v1.0 的“场景优先级”排。
2. **场景盘点漏项（v1.0 的实质缺陷）**：v1.0 §2.3 未登记以下 4 个**已在用** `user-select-modal.vue` 的调用点，而 §5 阶段 6 又要求删除该组件——直接照做会导致构建失败：
   - `admin/src/views/workflow/components/actions/flow-actions.vue:26,296-298,320-322,341-343`（委托 / 转办 / 加签 / 减签，4 个入口共用 1 个组件引用）
   - `admin/src/views/workflow/components/copy-component.vue:33,92`（抄送人）
   - `admin/src/views/workflow/components/flow-interfere-modal.vue:14`
   - `admin/src/views/workflow/delegate/delegate-modal.vue:24`
     已补入 §2.3 与 §5。
3. **文档内部自相矛盾**：§4.8 要求“降级由数据源的 `available()` 统一实现，不允许各页面自行判断权限码”，但 §2.3 把 `access-log` 标为“已完成，作为降级范式保留”。`access-log-search.vue:17-18` 恰恰是页面级 `hasAccessByCodes` 判断。修订：`access-log` 一并改为数据源 `available()`，页面只读 `field.isAvailable`。
4. **回显口径含糊**：v1.0 §4.7 写“停用用户需不传 `status` 或用全量状态查询”，属二选一未定。修订为硬规则：**水合（resolve）请求一律不携带 `status`**；列表查询才受 `status` 过滤。`/document/list` 的 `status` 为空即全量，文档侧天然满足。
5. **验收缺“不可自动化项”标注**：AC-05/AC-06（弹窗浏览、触底加载、键盘不遮挡）项目无 e2e，无法自动验证。修订 §6 拆成“组件测试可覆盖”与“人工冒烟清单”两张表。

### 2.2 系统架构师视角

**（1）前后端闭环核对**

| 链路          | v1.0 假设                                              | 复核结果                                                                                                                                                             |
| ------------- | ------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 用户列表/水合 | `/system/user/list` 已支持 `userIds`、`excludeUserIds` | 成立：`SysUserQueryHandlers.cs:41-44,354-357` 支持；`userIds` 为逗号串                                                                                               |
| 文档水合      | 需给 `DocumentListQuery` 加 `ids`                      | 成立：`DocumentPageQuery`（`DocumentDtos.cs:278-286`）无 `Ids`                                                                                                       |
| 知识库水合    | 需给 `/ai/knowledge/list` 加 `ids`                     | 成立：`AiKnowledgeController.cs:86-88` 仅 `name/status/keyword`                                                                                                      |
| 工作流办理人  | 后端已返回分页 + 部门树，前端丢弃                      | 成立：`HandlerSelectVo`（`DesignerDtos.cs:75-82`）已含 `HandlerAuths`（`Total`+`Rows`）与 `TreeSelections`；`api-resolver.ts:53-55,392-406` 只取 `handlerAuths.rows` |
| 办理人权限    | 登录 + `ClientAccess`，不要求 `system:user:list`       | 成立：`FlowDesignerController.cs:77` `[ClientAccess("admin,biz","pc,app")]`                                                                                          |

**（2）v1.0 架构问题（已修订）**

1. **UI 适配层过度拆分（主要冗余源）**：v1.0 §4.3 规划了 `user-select-dialog` / `document-select-dialog` / `knowledge-select-dialog` + 3 个 `*PickerField` + `selector-trigger` 共 7 个出口。用户/文档/知识库在交互上完全同构（分组树 + 关键词 + 状态 + 分页 + 已选面板 + 上限），差异仅在“列定义”和“行是否可选”。三份弹窗必然退化成三份互相漂移的拷贝，与“统一选择能力”的目标相反。
   **修订**：出口收敛为 **`SelectorDialog`（1 个）+ `SelectorField`（1 个）+ `selector-sources`（各端数据源工厂）**。实体差异通过 `source`（映射/水合/分组）+ `columnDefs`（列）+ `isRowSelectable`（可选性）+ `labels`（词条）注入。新增“选岗位/选角色”只需再多一个数据源。
2. **`selector-trigger` 不应作为公共出口**：它只被字段组件使用，单独导出会触发 `check-boundaries --strict-exports` 的“仅单端引用”告警，也让调用方有机会绕过字段的水合逻辑。修订：`SelectorTrigger` 降为 `@mud/ui` 内部实现，不导出。
3. **缓存职责重叠**：v1.0 的 `useSelectorQuery`、`useSelectorSelection`、`useSelectorHydration` 三处都提到“缓存”，实现时必然分裂成三份失效策略。修订：**只保留一个 item 缓存**，位于内核的 `createSelectorStore`；query 只管分页与竞态、selection 只存 key 集合 + 引用 store 里的 item、hydration 只负责“缺什么补什么”。
4. **`resolve` 不应可选**：v1.0 `SelectorSource.resolve?` 是可选方法，但 AC-01 要求“只有 ID 也能显示名称”。可选会让实现方（尤其 app）漏掉水合而不自知。修订：`resolve` 必填；确实无此能力的数据源（如只能按关键字模糊查的接口）必须显式声明 `capabilities: { resolve: false }`，此时字段渲染为“ID + 不可解析提示”，由类型强制开发者做选择。
5. **运行时降级缺失**：v1.0 只设计了静态 `available()`。真实场景里“有菜单权限但接口 403”（数据范围收窄、模块被裁剪）才会炸出空白弹窗。修订：`search`/`resolve` 抛权限类错误时，内核置 `sourceState = 'degraded'` 并持久到本次会话，字段立即退化为 ID 输入，不再反复请求。
6. **后端 `ids` 参数的连带影响未写明**：`DocumentPageQuery` 同时被 `document/list`、`document/export`、`document/permission/list`、`document/recycle/list` 复用，加字段会同时扩大 4 个端点的 OpenAPI 表面（基线文件 3 处 `parameters` 需同步）。修订为显式风险项并给出决策：**接受**（语义是纯过滤，且回收站/权限页加 `ids` 也合理），同时在基线中一次性补齐。
7. **工作流契约改造的下游被低估**：`searchHandlers` 返回类型从 `WorkflowHandlerInfo[]` 改为分页对象后，影响面是 **3 处**而非 v1.0 写的 1 处：
   - `packages/workflow/src/core/api-resolver.ts:158,392-406`（实现）
   - `admin/src/views/workflow/components/form-controls/__tests__/form-controls.test.ts:70-71`（测试替身注入 `searchHandlers: handlerResult`）
   - `app/src/api/client.ts:357-371` + `app/src/services/start-form-options.ts:63-80`（移动端镜像）
     已补入 §5 阶段 3/4。
8. **共享包依赖声明**：`@mud/ui` 必须显式声明 `@mud/selectors`（`check-boundaries` 对“依赖未声明”直接失败），且 `@mud/selectors` 不得进入 `pcPackages`（否则 app 引用即报错）。`@mud/selectors` 只允许依赖 `vue`，不得依赖 `@mud/contracts`（避免把 HTTP/契约层拖进内核，内核只认结构类型）。
9. **i18n 命名空间**：v1.0 对 app 留了“若复用则加入 app，否则另建”的二选一。修订为确定方案：`admin`/`home`/`app` 三个命名空间**统一加载 `pages/components`**，三端共用同一份选择器词条（与 `@mud/foundation` 作为“三端唯一文案来源”的既有约定一致），不新增 `pages/app/selectors.json`。

### 2.3 前端工程师视角（重复与冗余排查）

**（1）现有重复实现盘点（5 份同构代码）**

| #   | 位置                                                                                     | 与通用能力重叠部分                   |
| --- | ---------------------------------------------------------------------------------------- | ------------------------------------ |
| 1   | `admin/components/user-select/user-select-modal.vue`                                     | 分页/筛选/已选面板/上限/vxe 勾选回填 |
| 2   | `admin/components/document-select/document-select-modal.vue`                             | 分页/筛选/已选 Map/上限/antdv 行选择 |
| 3   | `admin/views/document/list/document-share-modal.vue:59-64,91-124,165-183`                | 第三份“分页 + 跨页已选 Map”          |
| 4   | `packages/workflow/.../handler-select.vue`                                               | 第四份“远程搜索 + 防竞态 + 水合”     |
| 5   | `app/views/start/components/StartFormOptionField.vue` + `services/start-form-options.ts` | 第五份“搜索 + 水合 + 标签缓存”       |

统一后应只剩 **1 份 PC（`SelectorDialog` + `SelectorField`）+ 1 份移动（`SelectorSheet`）**，其余全部删除。

**（2）v1.0 自身的冗余点（已修订）**

- 3 个 `*SelectDialog` + 3 个 `*PickerField` + 独立的 `selector-trigger` → 收敛为 1+1（理由见 §2.2-1/2）。
- 保留 `document-select/helpers.ts` 的 `pickImportableDocuments`（纯函数、已单测），符合 ADR-4；但 v1.0 未说明它在新契约中的落点，修订为：由 admin 文档数据源以 `isRowSelectable` 回调注入，函数本身留在 admin 领域侧不动。

**（3）实现层面必须钉住的技术选型（v1.0 未写）**

- **选择器表格统一用 antdv `Table`，不引入 `vxe-table`**：`vxe` 只被 admin 使用，若 `@mud/ui/business` 的选择器依赖 vxe，会把它带进 home 首包。现有 `vxe` 的 `reserve` 勾选缓存语义本来就要被内核 key 集合取代（v1.0 §4.2 已论证），换成裸 Table 零损失。
- **弹窗用 antdv `Modal` 受控 `open`，不用 `useVbenModal`**：`useVbenModal` 的 `connectedComponent` 模式依赖全局 ModalProvider 挂载，跨包（`@mud/ui` → home）复用会引入额外装配耦合；受控 `Modal` 与现有 `document-select-modal.vue` 一致，迁移成本最低。
- **`handler-select.vue` 已有的 `requestSeq` 与 `ensureLabels` 不得重写**：改为委托内核后删除本地实现，但要保留“已选不在当前页”的行为等价性（由内核 hydration 承担）。

### 2.4 质量保障视角（测试方案可落地性）

v1.0 §6 只写了“单测新增：内核、三端组件、办理人分页”，粒度不足，无法据此判断覆盖率。修订为三层：

**（1）内核单测（纯函数/组合式，不依赖 DOM）** —— 必须覆盖以下 10 个用例：

| 用例         | 断言                                                             |
| ------------ | ---------------------------------------------------------------- |
| 竞态丢弃     | 连续 `search` 两次，第一次后返回不覆盖第二次结果                 |
| 关键词防抖   | 300ms 内连续输入只发一次请求                                     |
| 跨页保留     | 翻页后 `selectedKeys` 不变，`items` 仍可取到非当前页对象         |
| 上限         | 达上限后 `toggle` 新 key 返回 false 且不发提示风暴（只提示一次） |
| 单选取代     | 单选模式下第二次 `toggle` 替换而非累加                           |
| 水合分批     | 250 个 key 按 100 分批、并发 ≤ 4                                 |
| 水合去重     | 同一 key 并发请求只发一次                                        |
| 水合失败降级 | `resolve` 抛错后该 key 标记 `unresolved`，字段仍可渲染           |
| 缓存命中     | 二次水合同 key 不再请求                                          |
| 权限降级     | `search` 抛 403 → `sourceState=degraded`，后续不再请求           |

**（2）组件测试（`@vue/test-utils` + happy-dom）**：

- `SelectorDialog`：`initialKeys` 打开即选中；未选项在达上限后 `disabled`；单选未选时确认禁用；分组树点击触发 `groupId` 查询；已选面板移除后当前页勾选解除。
- `SelectorField`：仅给 `value`（ID）时先渲染 ID → 水合后渲染名称；`resolve` 抛错时保持 ID + 提示；`available()===false` 时渲染为 Input 并 emit 原始字符串；`multiple` 时标签逐个可删。
- `handler-select-source.ts` / `handler-select.vue`（v1.1 起运行期不再有页签，用户/部门由表单规则固定）：分页查询透传 `groupId`、跨页保留已选、用户纯 id 与部门 `dept:<id>` 值原样提交。
- app `StartFormOptionField`（handler 分支）：触底加载追加而非替换；已选不在当前页仍显示名称。

**（3）人工冒烟清单（无法自动化，交付前逐条点）**：见 §6.3。

---

## 三、现状核查与缺陷清单（已按评审修订）

### 3.1 组件契约现状

**用户弹窗（`user-select-modal.vue`）**

- props：`allowUserIds`、`defaultStatus`（默认 `'0'`，空串=全部）、`modalTitle`、`mode`。
- emits：`cancel`、`finish(User[])`。
- 内部：`selectedUsers` 为唯一数据源，`vxe` 勾选由它派生；`resetState()` 只接受 `User[]` 预填。

**文档弹窗（`document-select-modal.vue`）**

- props：`open`、`knowledgeId`、`defaultStatus`、`maxSelect`、`mode`、`showImportState`、`title`、`okText`、`beforeSubmit`、`submitHandler`。
- emits：`update:open`、`finish(DocumentItem[])`。
- 内部：`selectedRowKeys` + `selectedMap`；无 `selectedIds` 预填；请求无序列号防竞态。

**字段（`user-picker-field.vue` / `document-picker-field.vue`）**

- 只接收 `value: string`，选中对象只存在于组件内 `selected` ref；
- 显示逻辑为 `selected?.nickName || value` / `selected?.name || value`；
- `value` 变化且与选中对象不一致时直接清空 `selected`。

### 3.2 缺陷清单

> 级别定义：P0=数据错误或主流程不可用；P1=明显体验/一致性风险；P2=优化项。级别已按 §2.1 校准。

| 编号       | 级别 | 位置（已复核）                                                                                                                    | 问题                                                                       | 影响                                          | 修复口径                                                                 |
| ---------- | ---- | --------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------- | --------------------------------------------- | ------------------------------------------------------------------------ |
| SEL-BUG-01 | P0   | `user-picker-field.vue:76`、`document-picker-field.vue:73`                                                                        | 只有 ID 时显示原始 ID，且无法水合                                          | 编辑回显、URL 参数、后端回填全部显示 `123456` | 字段接入按 ID 水合（批量 resolve + 会话缓存）；解析失败才显示 ID         |
| SEL-BUG-02 | P0   | 同两个字段组件                                                                                                                    | 用户/文档字段仅支持单选                                                    | 授权主体、用户范围、消息接收人等需要多选      | 字段统一支持 `single / multiple`，值为 `string \| string[]`              |
| SEL-BUG-03 | P0   | `document-select-modal.vue:28-57,323-341`                                                                                         | 无 `initialKeys`/`initialItems`，open 即清空                               | 重新打开/编辑场景丢失选择                     | 打开时按 key 回填并保留跨页                                              |
| SEL-BUG-07 | P0   | `user-select-modal.vue:212-235`                                                                                                   | `resetState()` 只接受 `User[]`                                             | 只有用户 ID 时打开弹窗为空                    | 打开时按 key 水合；水合失败显示占位并允许重选                            |
| SEL-BUG-09 | P0   | `AutomationActionEditor.vue:271-279`                                                                                              | 消息接收人是“接收人 id，逗号分隔”原始输入                                  | 无法校验、无法回显、极易填错                  | 替换为多选用户字段，提交时序列化为 IDs                                   |
| SEL-BUG-04 | P1   | `user-select-modal.vue:387`                                                                                                       | “查询”按钮引用 `pages.workflow.components.common.query`                    | 未注册工作流命名空间的端显示原始 key          | 改为 `pages.common.query`，通用组件禁止引用业务命名空间                  |
| SEL-BUG-05 | P1   | `user-select-modal.vue:61-70`                                                                                                     | `statusOptions` 在 setup 时用 `t()` 固定                                   | 切换语言后状态选项不更新                      | 改为 `computed`                                                          |
| SEL-BUG-06 | P1   | `document-select-modal.vue:228-251`                                                                                               | `load()` 无请求序列号                                                      | 快速翻页/搜索时旧响应覆盖新响应               | 内核统一做 sequence guard，过期响应丢弃                                  |
| SEL-BUG-08 | P1   | `ResourceGrantEditor.vue:175-187`、`app-modal.vue:206-216`、`scope-editor.vue:115-126`                                            | 远程下拉只取 20 条、无分页、无部门浏览                                     | 大组织下选不到人                              | 全部替换为通用字段                                                       |
| SEL-BUG-10 | P1   | `handler-select.vue:79-101`（已有防竞态与水合）                                                                                   | 只取首页 20 条，丢弃 `total` 与 `treeSelections`，无已选面板               | home 发起流程选人困难                         | 弹窗化：分页 + 部门树 + 已选面板；**保留既有防竞态与水合语义**           |
| SEL-BUG-11 | P1   | `start-form-options.ts:63-80`、`StartFormOptionField.vue`                                                                         | 移动端办理人只搜 20 条、无分页                                             | 移动端大组织选不到人                          | 分页 Sheet + 触底加载                                                    |
| SEL-BUG-12 | P1   | `access-log-search.vue:17-18` 及其他入口                                                                                          | 页面自行判权限；无权限时弹窗直接 403                                       | 审计、低权限角色不可用                        | 统一降级：由数据源 `available()` + 运行时 403 探测决定，页面不再判权限码 |
| SEL-BUG-13 | P2   | `document-select-modal.vue:337`                                                                                                   | 每次 open 重新拉分类树                                                     | 重复请求                                      | 会话级缓存 + 手动刷新                                                    |
| SEL-BUG-14 | P2   | `document-share-modal.vue:59-64,91-124,165-183`                                                                                   | 自建候选文档表格，与通用文档选择器重复                                     | 交互不一致、维护双份                          | 改为通用文档字段                                                         |
| SEL-BUG-15 | P2   | `user-select-modal.vue:118-135`                                                                                                   | 表格无部门列，重名用户难区分                                               | 误选                                          | 增加部门辅助信息                                                         |
| SEL-BUG-16 | P2   | `user-select-modal.vue:168-170` 与 `DeptTree` 共存                                                                                | 限定 `allowUserIds` 时树仍展示范围外部门                                   | 选了也无结果                                  | 限定模式下隐藏部门树                                                     |
| SEL-BUG-17 | P0   | `flow-actions.vue:26,296-298,320-322,341-343`、`copy-component.vue:33,92`、`flow-interfere-modal.vue:14`、`delegate-modal.vue:24` | **v1.0 漏登记**：4 个文件 7 个入口仍 `connectedComponent: userSelectModal` | 删除旧组件时构建失败；或被迫保留过渡层        | 一并迁移为 `SelectorDialog`，`raw` 还原 `User`                           |

### 3.3 高优先级场景盘点

| 场景                                   | 端           | 当前位置                                                               | 现状                                 | 目标组件                                              | 优先级 |
| -------------------------------------- | ------------ | ---------------------------------------------------------------------- | ------------------------------------ | ----------------------------------------------------- | ------ |
| 业务应用负责人                         | admin        | `app-modal.vue:206-216`                                                | 远程下拉 20 条                       | `SelectorField(single, user)`                         | P1     |
| 业务应用用户范围                       | admin        | `scope-editor.vue:115-126`                                             | 远程下拉 20 条                       | `SelectorField(multiple, user)`                       | P1     |
| 自动化动作消息接收人                   | admin        | `AutomationActionEditor.vue:271-279`                                   | 逗号分隔 ID 输入                     | `SelectorField(multiple, user)`                       | P0     |
| 文档权限 / 工作流发起范围 / 知识库授权 | admin        | `ResourceGrantEditor.vue:175-187` + 4 个入口                           | 用户远程下拉 20 条；部门全树拍平下拉 | `SelectorField(multiple, user)` + 授权行              | P1     |
| 工作流动作（委托/转办/加签/减签）      | admin        | `flow-actions.vue` 4 入口                                              | 旧用户弹窗                           | `SelectorDialog(user)`                                | P1     |
| 抄送人 / 流程干预 / 流程委托           | admin        | `copy-component.vue`、`flow-interfere-modal.vue`、`delegate-modal.vue` | 旧用户弹窗                           | `SelectorDialog(user)`                                | P1     |
| 工作流发起表单办理人                   | admin / home | `packages/workflow/.../handler-select.vue`                             | 20 条下拉、无分页/树                 | `SelectorField(handler)`                              | P1     |
| 移动端发起表单办理人                   | app          | `StartFormOptionField.vue`                                             | 搜索 20 条、无分页                   | `SelectorSheet(handler)`                              | P1     |
| Agent 知识库绑定                       | admin        | `agent-draft-modal.vue:1396-1409`                                      | 知识库远程多选下拉                   | `SelectorField(multiple, knowledge)`                  | P1     |
| 文档导入知识库                         | admin        | `ai-knowledge/components/document-picker-modal.vue`                    | 已用文档弹窗（含导入态）             | 接 `SelectorDialog(document)`，行禁用由数据源标记驱动 | P1     |
| 文档分享自选文档                       | admin        | `document-share-modal.vue`                                             | 自建候选表格                         | `SelectorField(multiple, document)`                   | P2     |
| 部门负责人                             | admin        | `dept-modal.vue:105-116`                                               | 本部门用户下拉                       | `SelectorField(single, user)`                         | P2     |
| 访问日志文档/用户筛选                  | admin        | `access-log-search.vue`                                                | 页面判权限 + 弹窗 + 精确 ID 兜底     | 改为 `SelectorField` 自带降级                         | P2     |

> 明确不改：工作流设计器 `HandlerSelectModal`（设计期专用，依赖设计器 API）、角色分配成员抽屉、用户角色/岗位选择、`TaskActionPanel` 目标用户（服务端投影）。

---

## 四、产品需求

### 4.1 交互规范（三端统一）

1. **触发器**：只读输入框 + 右侧搜索图标；有值时显示名称，悬停显示完整信息；清除按钮不打开弹窗。
2. **弹窗左侧**：分组树（部门/分类）+ 关键词 + 状态；支持“全部”与清空。数据源无分组能力时自动隐藏左栏并让列表占满。
3. **弹窗右侧**：候选列表分页；多选模式显示已选面板（可单个移除、清空、显示上限）。
4. **跨页**：翻页、搜索、切换分组不清空已选；已选对象按 key 去重。
5. **单选**：选中即替换；未选中时“确定”禁用。
6. **多选上限**：达到上限后未选项禁用，已选项仍可取消；达到上限给出一次轻提示。
7. **回显**：字段先显示缓存/会话名称；未命中时异步水合；水合失败显示 ID + “无法加载名称”提示，不阻断提交。
8. **降级**：数据源不可用（无权限 `available()===false`，或查询返回权限错误）时，字段退化为精确 ID 输入，并通过 tooltip 说明原因。
9. **移动端**：底部 Sheet、搜索框固定、触底加载、已选计数、确认条固定在底部；不使用 PC 表格。

### 4.2 能力矩阵

| 能力          | 用户     | 文档          | 知识库   | 工作流办理人                    |
| ------------- | -------- | ------------- | -------- | ------------------------------- |
| 单选 / 多选   | 需要     | 需要          | 需要     | 由字段 `multiple` 决定          |
| 分组树        | 部门     | 文档分类      | 无       | 部门（服务端 `treeSelections`） |
| 关键词 / 状态 | 需要     | 需要          | 需要     | 关键词 + 类型页签               |
| 跨页选择      | 需要     | 需要          | 需要     | 需要                            |
| 上限          | 需要     | 需要          | 需要     | 不需要                          |
| 预填（keys）  | 需要     | 需要          | 需要     | 需要                            |
| 按 ID 回显    | 需要     | 需要          | 需要     | 需要（`handler-feedback`）      |
| 附加状态      | 停用标签 | 导入状态/归档 | 停用标签 | 用户/部门类型                   |
| 权限降级      | ID 输入  | ID 输入       | ID 输入  | 接口不可用时只读展示            |

### 4.3 验收场景（产品口径）

1. 编辑业务应用，负责人字段仅从后端拿到 `userId`，打开页面即显示姓名；清空后可重新选择。
2. 文档权限页一次性选择 30 个用户，跨 3 页选择不丢失；保存后重新打开，30 个用户全部回显。
3. 自动化动作消息接收人不再出现逗号分隔输入；多选 10 人后保存，重新打开可逐个移除。
4. 知识库导入：已入库文档、无编辑权限文档不可选；未发布文档选择时二次确认；批量导入失败保持弹窗并展示后端错误。
5. home 发起请假流程，办理人字段打开弹窗可按部门浏览、翻页、搜索；已选人员跨页保留。
6. app 发起流程，办理人 Sheet 可触底加载更多；已选人员不在当前页时仍显示姓名。
7. 审计员只有访问日志权限：文档/用户筛选自动降级为精确 ID 输入，不出现 403 弹窗。
8. 切换中英文后，三个端的选择器文案全部正确。
9. 委托/转办/加签/减签/抄送/流程干预流程中，选人弹窗与业务应用负责人弹窗完全一致（同一组件）。

---

## 五、架构方案

### 5.1 总体分层

```text
┌────────────────────────────────────────────────────────────────┐
│ 应用层（按端注入数据源 + 权限降级策略）                         │
│  admin/src/components/selectors/sources/{user,document,knowledge}│
│  home/src/components/selectors/sources/{user,document}          │
│  app/src/services/start-form-options.ts（handler 数据源）        │
├────────────────────────────────────────────────────────────────┤
│ UI 适配层                                                      │
│  PC：@mud/ui/business/selector                                  │
│      SelectorDialog / SelectorField / SelectorTrigger(内部)     │
│  Workflow：handler-select.vue（薄封装 SelectorField）           │
│  Mobile：app/src/components/SelectorSheet.vue（Vant Sheet）      │
├────────────────────────────────────────────────────────────────┤
│ 无头内核：@mud/selectors（仅依赖 vue）                          │
│  createSelectorStore：分页/竞态/选择/水合/缓存 单一状态源        │
├────────────────────────────────────────────────────────────────┤
│ 数据源实现（各端注入）                                         │
│  admin：userList / documentList / aiKnowledgeList              │
│  home：document API + workflow handler API                     │
│  app：mobile handler API                                       │
└────────────────────────────────────────────────────────────────┘
```

**为什么新增 `@mud/selectors`**

- `@mud/ui` 是 PC UI 包，app 被 `check:boundaries` 明确禁止依赖，且 `packages/ui` 不能读 `import.meta.env`、不能使用 `@/`。
- `@mud/core` 承担运行时 HTTP/会话/平台错误，不应塞入业务选择状态机；`packages/workflow/src/core` 被门禁限制只能依赖 `contracts`/`foundation`，也不能承载。
- 新包只依赖 `vue`（不依赖 `@mud/contracts`，避免把 HTTP 契约拖进纯状态机），可被三端同时依赖；共享包禁止硬编码 `/system`、`/document` 等业务路由，正好由各端数据源承担。

### 5.2 `@mud/selectors` 契约（按评审修订）

```ts
export interface SelectorItem {
  key: string;
  label: string;
  description?: string; // 账号、编码、手机号、部门等辅助信息
  status?: string; // 原始状态值，UI 决定如何着色
  disabled?: boolean; // 数据源侧判定不可选（如已归档）
  raw?: unknown; // 原始行，提交时还原业务对象
}

export interface SelectorGroup {
  key: string;
  label: string;
  children?: SelectorGroup[];
}

export interface SelectorQuery {
  keyword?: string;
  groupId?: string;
  /** 状态过滤；水合（resolve）不使用该字段，保证停用/归档对象可回显 */
  status?: string;
  pageNum: number;
  pageSize: number;
}

export interface SelectorPage<T extends SelectorItem = SelectorItem> {
  rows: T[];
  total: number;
}

export interface SelectorSource<T extends SelectorItem = SelectorItem> {
  /** 稳定标识，用作会话缓存的命名空间（同一实体的多个实例共享缓存） */
  id: string;
  /** 分页查询；必须支持 groupId/status/keyword 同时存在 */
  search(query: SelectorQuery): Promise<SelectorPage<T>>;
  /**
   * 按 key 批量水合。必填：`capabilities.resolve === false` 时允许抛
   * SelectorUnsupportedError，UI 据此渲染“不可解析”而不是静默显示 ID。
   */
  resolve(keys: string[]): Promise<T[]>;
  /** 分组树；返回 undefined 表示无分组能力，UI 隐藏左栏 */
  groups?(): Promise<SelectorGroup[] | undefined>;
  /** 是否可用（权限/环境）；false 时字段降级为 ID 输入 */
  available?(): boolean;
  capabilities?: { resolve?: boolean; group?: boolean };
}
```

**内核只暴露两个入口**：

| API                                                                                | 职责                                                                                                                                                                                                                                                                                                                          |
| ---------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `createSelectorStore(source, options)`                                             | 唯一状态源：`rows/total/pageNum/loading/error/sequence`、`selectedKeys/items`、`keyword/groupId/status`、`search/reset/toggle/setSelected/clear/resolveMissing`、`sourceState`（`ready`/`degraded`）。关键词 300ms 防抖、请求序号丢弃过期响应、水合按 100 分批并发 ≤4 且按 key 去重、item 缓存挂在 `source.id` 上跨实例共享。 |
| `createSelectorSources()` / `provideSelectorSources()` / `useSelectorSource(name)` | 应用级注入 `user/document/knowledge/handler` 数据源；组件可 props 覆盖。                                                                                                                                                                                                                                                      |

> 与 v1.0 的差异：取消 `useSelectorQuery` / `useSelectorSelection` / `useSelectorHydration` 三个分散 composable，改为单一 store。原因见 §2.2-3：三处缓存必然漂移；单 store 也让“翻页后已选项仍在”“水合结果直接进已选面板”这类跨职责行为无需事件同步。

**跨页选择**：状态不依赖表格组件的勾选缓存，统一由内核按 key 维护；表格只负责“当前页回填”。

### 5.3 PC 适配层（`@mud/ui/business/selector`）

**仅 3 个文件、2 个公共出口**：

| 出口             | 说明                                                                                                                                                                                                                                                                                                                                                                        |
| ---------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `SelectorDialog` | props：`open`、`source`、`mode`、`maxSelect`、`initialKeys`、`defaultStatus`、`allowKeys`、`excludeKeys`、`defaultGroupId`、`columns`、`labels`、`statusOptions`、`isRowSelectable`、`beforeSubmit`、`submitHandler`、`title`、`okText`；emits：`update:open`、`finish(SelectorItem[])`。插槽：`row`（自定义行渲染，默认 `label + description`）、`row-extra`（行尾标签）。 |
| `SelectorField`  | props：`value`（`string \| string[] \| undefined`）、`source`、`multiple`、`maxSelect`、`disabled`、`placeholder`、`labels`、`allowKeys`、`defaultStatus`；emits：`update:value`。内部完成水合、弹窗、降级（`available()===false` 或运行时 403 → 渲染 antdv `Input`）。`defineExpose({ isAvailable })` 供页面读取（不再要求页面自己算权限码）。                             |

`SelectorTrigger` 为 `SelectorField` 内部组件，**不进 barrel 导出**。

关键实现约束：

- 弹窗与字段只做“展示 + 选择”，**不 import 任何 API**；数据源由 props 或注入提供。
- 表格用 antdv `Table`（不用 vxe，理由见 §2.3）。
- 文档“导入状态”属于知识库业务规则，不写进通用弹窗：调用方通过 `isRowSelectable(item)` 注入；`pickImportableDocuments` 留在 admin 领域侧。
- 分组树由 `source.groups()` 提供，弹窗仅渲染。
- i18n 只使用 `pages.components.*`；通用组件禁止引用 `pages.workflow.*` 等业务命名空间。

### 5.4 工作流办理人（admin / home）

- 交互层直接复用 `@mud/ui/business/selector` 的 `SelectorField`（触发器 + 弹窗 + 水合 + 降级），**不新建** `handler-select-dialog.vue`；新增 `frontend/packages/workflow/src/views/start/form-controls/handler-select-source.ts` 把表单规则属性翻译成通用数据源，并重写 `handler-select.vue` 为薄封装。
- 数据源：运行期 `formApi`（`/workflow/designer/handler-result`、`/workflow/designer/handler-feedback`），普通用户即可用，不要求 `system:user:list`。
- 能力：按 `groupId`（服务端 `treeSelections`）浏览、关键词、分页、已选面板、已选名称回显；`handlerType`（用户/部门）由表单规则固定，**不做页签切换**（两者存储语义不同：用户纯 id、部门 `dept:<id>`，混选会污染值语义）。
- 接口调整：`WorkflowFormApi.searchHandlers` 由 `Promise<WorkflowHandlerInfo[]>` 改为 `Promise<WorkflowHandlerPage>`（`{ rows, total, groups }`）。必须同步修改的 3 处下游（评审补充）：
  1. `packages/workflow/src/core/api-resolver.ts`（含 `treeSelections` → 分组节点映射、行 `groupName`）
  2. `admin/src/views/workflow/components/form-controls/__tests__/form-controls.test.ts`（测试替身改为分页形状并断言数据源行为）
  3. `app/src/api/client.ts` + `app/src/services/start-form-options.ts`
- i18n 贯通：form-create 每张表单都会 `createApp()` 新建独立 Vue 应用，宿主 i18n 不会自动进入；`WorkflowProvider` 接收宿主的 `i18n`，经 `loadFormRuntime(..., i18n)` 在该独立应用内幂等注册（`WeakSet` 去重），否则 `useI18n()` 抛未安装。
- 设计器 `HandlerSelectModal` 保持不变，避免设计期与运行期权限语义混淆。

### 5.5 home 端

- 在 `packages/foundation/src/i18n/namespaces.json` 的 `home` 下注册 `pages/components`，共享弹窗文案直接可用。
- home 注入自己的数据源：
  - `document`：复用 `@mud/documents/api`（home 文档浏览器已经在用 `document:list`）。
  - `user`：使用工作流 handler 数据源（home 用户通常没有 `system:user:list`）。
  - `knowledge`：home 无知识库入口，不注册；字段自动降级。
- home 发起流程直接受益于 `handler-select` 升级，无需新增页面。
- home 不复制 admin 的 `components` 目录；通用弹窗全部来自 `@mud/ui/business/selector`。

### 5.6 app 端

- 新增 `frontend/app/src/components/SelectorSheet.vue`：
  - 基于 `@mud/selectors` 的 store + `MudSheet` + `MudSearchBar`；
  - 支持搜索、多选、已选计数、水合；依赖内核新增的 `append` / `hasMore` 做触底加载（不支持 `IntersectionObserver` 时退回「加载更多」按钮）；
  - 不引入 antdv、不依赖 `@mud/ui`。
- 改造 `StartFormOptionField.vue` 的 `handler` 分支：由“搜索一次 20 条”改为 `SelectorSheet`；字典/静态选项分支保持不变。
- `services/start-form-options.ts` 的 `handlerLabelCache` **删除**：名称回显统一交给内核 `hydrateSelectorItems` / `source.resolve`（按 `source.id + key` 缓存），字段层不再自持第二份命中缓存。
- app handler 数据源具备分组树能力（`groups()`，与 PC 同口径），但 Sheet 本期不渲染部门树页签，仅触底加载；后续如需分组筛选再加 UI。
- `TaskActionPanel.vue` 目标用户**不改**：服务端 `targets` 已是安全投影。
- app 不依赖 `@mud/ui`、antdv-next、`@mud/workflow/views`；只新增 `@mud/selectors`。
- 无“选择文档”入口，本期不交付 `document-select-sheet.vue`（契约已具备，出现场景再补）。

### 5.7 数据源与后端改动

| 数据源       | 查询接口                                                                          | 水合接口                                  | 权限                                        | 说明                                        |
| ------------ | --------------------------------------------------------------------------------- | ----------------------------------------- | ------------------------------------------- | ------------------------------------------- |
| admin 用户   | `GET /system/user/list`（`deptId`/`keyword`/`status`/`userIds`/`excludeUserIds`） | 同左，`userIds` 逗号串，**不传 status**   | `system:user:list`                          | 停用用户靠“水合不带 status”回显             |
| admin 部门树 | `GET /system/dept/...`                                                            | —                                         | `system:dept:list`                          | 失败时隐藏树，不阻塞选人                    |
| admin 文档   | `GET /document/list`                                                              | 新增 `Ids` 过滤                           | `document:list`                             | 分类树 `document/category/tree`             |
| admin 知识库 | `GET /ai/knowledge/list`                                                          | 新增 `ids` 过滤                           | `ai:knowledge:list`                         | 无分组树                                    |
| 工作流办理人 | `GET /workflow/designer/handler-result`                                           | `GET /workflow/designer/handler-feedback` | 登录 + `ClientAccess("admin,biz","pc,app")` | 已返回分页 + `treeSelections`，仅需前端映射 |
| app 办理人   | 同工作流                                                                          | 同工作流                                  | 同工作流                                    | 移动端 client 解析 total/tree               |

**后端最小改动**

1. `DocumentPageQuery` 增加 `IReadOnlyList<long> Ids`（`DocumentDtos.cs`），在 `GetDocumentPageQueryHandler` 中于 ACL 与可见性过滤之后追加 `WhereIf(Ids.Count > 0, a => Ids.Contains(a.Id))`，供水合精确回显（导出/权限/回收站列表不消费该参数）。**连带影响**：`document/list` 等端点的 OpenAPI 参数表会多出可选 `query:Ids`；因契约为「允许新增、禁止变更」，`openapi.baseline.json` 无需重写（OpenAPI 子集门禁 65 全绿）。
2. `GET /ai/knowledge/list` 增加 `ids` 查询参数，`GetAiKnowledgePageQuery` 透传到 handler 做 `.WhereIf(query.Ids is { Count: > 0 }, a => query.Ids.Contains(a.Id))`。
3. 用户不新增接口：`/system/user/list` 已支持 `userIds`。
4. 以上变更需同步 `MudAdmin.ContractTests` 的 OpenAPI 基线与（如涉及）黄金报文。

### 5.8 权限矩阵与降级

| 选择器         | 所需权限                                                   | 不足时的行为                                               |
| -------------- | ---------------------------------------------------------- | ---------------------------------------------------------- |
| 管理端用户选择 | `system:user:list`（部门树 `system:dept:list`）            | 字段显示精确 ID 输入；`available()=false` 时不渲染弹窗入口 |
| 工作流办理人   | 登录 + `ClientAccess`（handler 接口）                      | 只读展示已选名称；不可重新选择                             |
| 文档选择       | `document:list`（分类树同权限或 `document:category:list`） | 精确 ID 输入                                               |
| 知识库选择     | `ai:knowledge:list`                                        | 精确 ID 输入                                               |
| app 用户选择   | 移动端客户端放行 + handler 接口                            | 只读展示；不提供跨权限查询                                 |

降级由数据源的 `available()`（静态）+ 内核的运行时 403 探测（动态）统一实现，**页面不允许再直接判断权限码**（`access-log-search.vue` 一并整改）。

### 5.9 i18n 与文案

- 通用文案统一在 `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/components/`：
  - 保留 `userSelect.json`、`documentSelect.json`（复用于字段标签）；
  - 新增 `selector.json`（分组/查询/重置/已选/上限/无法加载名称/降级提示）、`knowledgeSelect.json`。
- `namespaces.json`：`admin` 已有 `pages/components`；**新增到 `home` 与 `app`**（三端共用同一份词条，不另建 `pages/app/selectors.json`）。
- 删除通用组件中对 `pages.workflow.*` 的引用；`check-i18n` 与 `check-i18n-namespaces` 必须全绿。

### 5.10 边界规则

- `@mud/selectors` 属于共享包：禁止 `import.meta.env`、禁止 `@/`、禁止硬编码 `/system|/document|/workflow` 路由字面量与角色码；`check:boundaries` 直接覆盖。**依赖仅允许 `vue`**。
- 不把 `@mud/selectors` 加入 `pcPackages`，app 允许依赖。
- `@mud/ui` 必须在 `package.json` 显式声明 `@mud/selectors`（依赖未声明会被门禁拒绝）。
- `@mud/ui/business/selector` 不得 import `@mud/documents/api` 或 admin 类型；只依赖 `@mud/selectors` 与 antdv-next。

---

## 六、实施计划

> 原则：先修数据正确性，再统一 UI，再接入场景，最后清理旧实现。每一步可独立合并，中间不保留兼容层。

### 阶段 0：内核与契约（P0 基础）

1. 新建 `frontend/packages/selectors`：
   - `src/types.ts`、`src/store.ts`、`src/cache.ts`、`src/injection.ts`、`src/index.ts`。
   - 单测覆盖 §2.4(1) 的 10 个用例。
2. `@mud/ui`、`admin`、`home`、`app` 的 `package.json` 增加 `@mud/selectors` 依赖；`@mud/ui` 另需在 `exports` 增加 `./business/selector`。
3. 定义 `WorkflowHandlerPage` 契约（`{ rows, total, groups }`），改造 workflow core。

### 阶段 1：PC 通用弹窗与字段（P0）

4. `@mud/ui/business/selector`：`selector-dialog.vue`、`selector-field.vue`、`selector-trigger.vue`、`index.ts`、`types.ts`；组件测试覆盖 §2.4(2)。
5. admin 数据源：`admin/src/components/selectors/sources/{user,document,knowledge}.ts` + `index.ts`（含 `available()` 与映射）。
6. i18n 新增 `selector.json` / `knowledgeSelect.json`（zh-CN + en-US）。

### 阶段 2：admin 调用点迁移（P0/P1）

7. `app-modal.vue`（负责人，单选）、`scope-editor.vue`（用户范围，多选）。
8. `AutomationActionEditor.vue`（消息接收人，多选，提交序列化逗号串以保持后端契约不变）。
9. `ResourceGrantEditor.vue`（授权主体用户改为多选字段，一次追加多行）。
10. `agent-draft-modal.vue`（知识库多选）、`document-picker-modal.vue`（文档 + `isRowSelectable`）。
11. `flow-actions.vue`（4 入口）、`copy-component.vue`、`flow-interfere-modal.vue`、`delegate-modal.vue` 迁移为 `SelectorDialog`。
12. `document-share-modal.vue` 自建表格改为文档多选字段（P2）、`dept-modal.vue` 部门负责人（P2）、`access-log-search.vue` 去掉页面级权限判断。
13. 删除 `admin/src/components/user-select`、`components/document-select`（`helpers.ts` 迁到 admin 领域目录）、`components/entity-picker`。

### 阶段 3：工作流办理人（P1）

14. 重写 `handler-select.vue` 为 `SelectorField` 薄封装，新增 `handler-select-source.ts`（search/groups/resolve + 分组缓存），替换原下拉；保留表单值语义（用户纯 ID，部门 `dept:<id>`）；新增数据源单测（透传、缓存、降级）。
15. 修正 3 处下游：workflow core 实现、admin form-controls 测试替身、app client/services。
16. home 注册 `pages/components` 命名空间；不新增 home 专属数据源模块（直接复用 workflow 包内数据源与 `handler-result` 接口）。
17. i18n 贯通：`WorkflowProvider`/`WorkflowViewContext` 增加 `i18n` 透传，`loadFormRuntime` 在独立表单应用内幂等注册宿主 i18n。

### 阶段 4：app 移动端（P1）

18. 新增 `SelectorSheet.vue`（内核 `append`/`hasMore` + 触底加载 + 水合）；`StartFormOptionField` handler 分支改为 Sheet，删除 `handlerLabelCache`。
19. app handler 数据源解析 `total` 与分组树（`groups()` 可用但 Sheet 暂不渲染树 UI）；失败重试与空态；补字段层接入测试。

### 阶段 5：后端与契约（P0）

20. `DocumentPageQuery.Ids` + handler 过滤；`/ai/knowledge/list` 的 `ids`。
21. 更新 `openapi.baseline.json` 与相关契约测试。

### 阶段 6：清理与门禁

22. 全局检索确认旧组件/旧下拉零引用（`rg "user-select-modal|document-select-modal|entity-picker|接收人 id，逗号分隔"`）。
23. 全量门禁（见 §7.2）。

---

## 七、验收标准

### 7.1 功能验收

| 编号  | 验收项         | 通过标准                                                                  | 验证方式            |
| ----- | -------------- | ------------------------------------------------------------------------- | ------------------- |
| AC-01 | 字段按 ID 回显 | 仅有 ID 时显示名称；水合失败显示 ID + 提示                                | 组件测试 + 人工     |
| AC-02 | 多选与跨页     | 30 个用户跨 3 页选择、翻页/搜索不丢失；保存后重开完整回显                 | 内核单测 + 组件测试 |
| AC-03 | 文档预填       | `initialKeys` 打开即选中；已选行可取消；上限生效                          | 组件测试            |
| AC-04 | 知识库导入     | 已入库/无编辑权限不可选；未发布二次确认；失败保持弹窗并透传后端中文错误   | 人工冒烟            |
| AC-05 | 工作流办理人   | 弹窗可按部门浏览、分页、搜索、跨页保留、名称回显                          | 组件测试 + 人工     |
| AC-06 | app 办理人     | Sheet 触底加载更多；已选不在当前页仍显示名称                              | 组件测试 + 人工     |
| AC-07 | 权限降级       | 低权限账号看到 ID 输入而非 403 弹窗                                       | 组件测试 + 人工     |
| AC-08 | 国际化         | 中英文切换后按钮、状态、空态、上限提示全部正确                            | 人工 + `check-i18n` |
| AC-09 | 清理完成       | `rg "user-select-modal\|document-select-modal\|entity-picker"` 无业务引用 | 命令                |
| AC-10 | 一致性         | 委托/转办/加签/减签/抄送/干预与业务应用使用同一 `SelectorDialog`          | 代码评审            |

### 7.2 工程门禁

- 后端：`dotnet test tests/MudAdmin.ArchTests`、`ContractTests`、`UnitTests`、`Modules.Demo.Tests`、`Modules.Workflow.Tests`、离线 `IntegrationTests` 全绿。
- 前端：`pnpm lint`、`pnpm typecheck`、`pnpm test:unit`、`pnpm check:boundaries`、`node scripts/check-duplicates.mjs`、`node scripts/check-i18n.mjs`、`node scripts/check-i18n-namespaces.mjs` 全绿。
- 新增单测：`@mud/selectors` 内核 10 例、`SelectorDialog`/`SelectorField` 组件测试（含分组树点击触发 groupId）、`handler-select-source` 分页/分组/水合、app `SelectorSheet` 触底加载追加。

### 7.3 人工冒烟清单（无 e2e，交付前逐条点）

1. 管理端：授权管理页 → 添加“用户”行 → 弹窗翻到第 3 页选人 → 已选面板计数正确 → 保存 → 重新打开编辑，已选完整回显（含停用用户）。
2. 管理端：自动化动作 → 消息接收人 → 多选 10 人 → 保存 → 重开逐个移除。
3. 管理端：工作流待办 → 委托 → 选人弹窗与业务应用负责人弹窗交互一致。
4. home：发起请假 → 办理人字段 → 按部门筛选 + 翻页 + 搜索 → 已选跨页保留。
5. app：发起请假 → 办理人 Sheet → 滚动触底加载第 2 页 → 选中后关闭 → 输入框显示姓名；再打开已选项仍选中。
6. 低权限账号（仅 `document:list`）：访问日志页用户筛选显示为输入框，无 403。

---

## 八、风险与应对

| 风险                        | 影响                             | 应对                                                                                     |
| --------------------------- | -------------------------------- | ---------------------------------------------------------------------------------------- |
| 弹窗体积进入首包            | admin/home 首包变大              | 弹窗为普通同步组件（非路由分包），但已去掉 vxe 依赖；字段只引用 trigger 与水合逻辑       |
| 后端 `ids` 过滤涉及 ACL     | 越权或漏数据                     | 复用现有列表查询与数据范围（`ApplyVisibilityAsync` 之后再叠加 `Ids` 过滤）；契约测试覆盖 |
| 工作流 handler 返回结构变更 | admin/home/app 三处同步          | 先改 core 契约与测试替身，再改 UI；app client 同步                                       |
| 部门树数据源不一致          | 工作流部门树与系统部门树语义不同 | 分组树由数据源提供，UI 不做假设；工作流使用服务端 `treeSelections`                       |
| 水合请求风暴                | 多字段同时水合打满接口           | 内核按 key 去重、分批（100）、并发上限 4；`source.id` 维度会话缓存                       |
| 低权限账号体验退化          | 只能输入 ID                      | 安全降级；提示中说明“无查询权限，请粘贴 ID”                                              |
| 旧组件删除遗漏引用          | 构建失败                         | 阶段 2 末与阶段 6 两次全局检索；`typecheck` 兜底；已补登记 4 个遗漏调用点                |
| `runDemo`/契约基线未同步    | ContractTests 红                 | 阶段 5 与后端改动同批更新基线                                                            |

---

## 九、关键决策记录（ADR）

| 决策                                                      | 结论                  | 理由                                                                              |
| --------------------------------------------------------- | --------------------- | --------------------------------------------------------------------------------- |
| ADR-1 无头内核独立成包                                    | 新增 `@mud/selectors` | app 不能依赖 `@mud/ui`；`@mud/core` 与 `workflow/core` 职责不匹配；内核可独立测试 |
| ADR-2 PC 弹窗放 `@mud/ui/business`                        | 是                    | home 与 admin 同为 antdv 技术栈；避免 admin/home 双份实现                         |
| ADR-3 不兼容旧组件 API                                    | 是                    | 项目未发布；保留兼容层只会扩大维护面                                              |
| ADR-4 文档导入状态用回调注入                              | 是                    | 知识库业务规则不应下沉到通用弹窗                                                  |
| ADR-5 工作流办理人不复用设计器弹窗                        | 是                    | 设计期 API 与运行期权限不同；运行期必须走 handler 接口                            |
| ADR-6 app 任务目标不改                                    | 是                    | 服务端投影是安全边界，客户端不应自行查询候选人                                    |
| ADR-7（新增）单 store 取代三 composable                   | 是                    | 三处缓存必然漂移；单 store 让跨职责行为无需事件同步                               |
| ADR-8（新增）通用 Dialog/Field 各 1 个，不做实体专属副本  | 是                    | 三实体交互同构，专属副本必然漂移；扩展新实体只加数据源                            |
| ADR-9（新增）选择器表格用 antdv Table                     | 是                    | 避免 vxe 进 home 首包；跨页语义本就由内核接管                                     |
| ADR-10（新增）`resolve` 必填 + `capabilities` 声明        | 是                    | “仅 ID 也能回显”是 P0；可选方法会被漏实现                                         |
| ADR-11（新增）降级 = 静态 `available()` + 运行时 403 探测 | 是                    | 真实环境的 403 来自数据范围收窄，静态判断覆盖不到                                 |

---

## 十、交付清单（按文件）

| 类型         | 路径                                                                                                                                                                                                                                                         |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 新增包       | `frontend/packages/selectors/{package.json,tsconfig.json,vitest.config.ts,src/**}`                                                                                                                                                                           |
| 共享 UI      | `frontend/packages/ui/src/ui/business/selector/{index.ts,types.ts,selector-dialog.vue,selector-field.vue,selector-trigger.vue,__tests__/**}`                                                                                                                 |
| admin 数据源 | `frontend/admin/src/components/selectors/sources/{user,document,knowledge}.ts`、`frontend/admin/src/components/selectors/document-import-state.ts`                                                                                                           |
| 工作流       | `frontend/packages/workflow/src/views/start/form-controls/{handler-select-source.ts,handler-select.vue}`、`src/core/api-resolver.ts`、`src/core/runtime-types.ts`                                                                                            |
| home         | `frontend/home/src/components/selectors/sources/**`、`frontend/packages/foundation/src/i18n/namespaces.json`                                                                                                                                                 |
| app          | `frontend/app/src/components/SelectorSheet.vue`、`frontend/app/src/views/start/components/StartFormOptionField.vue`、`frontend/app/src/services/start-form-options.ts`、`frontend/app/src/api/client.ts`                                                     |
| i18n         | `frontend/packages/foundation/src/i18n/langs/*/pages/components/{selector,knowledgeSelect,userSelect,documentSelect}.json`                                                                                                                                   |
| 后端         | `modules/MudAdmin.Modules.DocumentLibrary/Dtos/DocumentDtos.cs`、`ReadModels/DocumentQueryHandlers.cs`、`Modules.AiKnowledge/{Controllers,Application,ReadModels}`；`openapi.baseline.json` 仅在出现非新增变更时同步（本次纯新增查询参数，门禁「允许新增」） |
| 文档         | 本文件                                                                                                                                                                                                                                                       |

---

## 十一、实施口径补充

1. **“一步到位”的边界**：允许删除旧组件、修改共享包契约、增加后端查询参数；不允许保留“旧下拉/旧弹窗”双实现。
2. **优先级排序理由**：先解决“显示错 ID”和“选不到人”，再解决“多选/预填”，最后处理分享弹窗、部门负责人等 P2 场景。
3. **跨端同步顺序**：内核 → PC（admin/home）→ 工作流办理人 → app。app 最后接入，避免移动端先被未稳定的契约拖住。
4. **可回滚点**：阶段 0/1 可单独回滚；阶段 2 起共享包契约变更需与后端 `ids` 参数同批发布。
5. **评审留痕**：v1.0 → v1.1 的改动集中在 §2（新增评审）、§3.2 优先级与 SEL-BUG-17、§5.2（单 store）、§5.3（1 弹窗 + 1 字段）、§5.4（3 处下游）、§5.9（app 命名空间）、§7（测试三层）。原 v1.0 的 16 条缺陷编号保持不变，便于对照。
6. **阶段 5 落地口径**：`DocumentPageQuery.Ids` 与 `/ai/knowledge/list` 的 `ids` 均为可选查询参数，仍在 ACL/可见性之后过滤；OpenAPI 契约为「允许新增、禁止变更」，故基线无需重写，`dotnet test tests/MudAdmin.ContractTests --filter OpenAPI` 全绿。过滤器行为分别由 DocumentLibrary 与 AiKnowledge 模块测试覆盖。
7. **阶段 6 清理与门禁结果**：
   - 旧组件零引用：`user-select-modal|document-select-modal|entity-picker|user-picker-field|document-picker-field` 在 `frontend/` 下零匹配。`接收人 id，逗号分隔` 唯一命中 `mimic/automationAction.userIdsPlaceholder`（`AutomationActionEditor.vue` 已在阶段 2 迁移为 `SelectorField`），文案改为「选择接收人」/「Select recipients」后该检索模式亦零匹配。
   - i18n：`pages/components` 从 admin/home/app 三组收敛到 `core`（三端共享选择器词条，供 `packages/ui` 等共享包使用），`check:i18n`、`check:i18n-namespaces` 与 7 个门禁脚本测试（50 例）全绿。
   - 前端：`pnpm lint` 0 error（118 warning）；admin/home/app 三端 `vue-tsc` 干净；15 个 workspace 包单测全绿（277 文件 / 2005 用例，含本轮验证补测的 SelectorDialog 分组树与 SelectorSheet 触底加载共 2 例）；`check:boundaries`、`check:dup`、`check:api-drift`、`check:secrets`、`check:i18n`、`check:i18n-namespaces` 与门禁脚本测试均全绿。
   - 后端：ArchTests 97、Modules.Demo.Tests 27、Modules.Workflow.Tests 980、AiKnowledge 396（2 skip）、DocumentLibrary 128、离线 IntegrationTests 311 全绿；UnitTests 1699 通过 / 5 跳过 / 1 失败——唯一失败 `PdfPageRendererTests.多页请求应按页号升序返回` 为本机字体环境缺失：PdfPig 的 SystemFontFinder 拿不到有效西文字体字节流，Skia 渲染含标准 14 字体的页抛 `InvalidOperationException`，被 PdfPageRenderer 按设计吞掉后返回空集合（用例在含常规字体的机器/CI 上可通过）；该用例属 PRD-13 提交 7ee01ddb，与本次改动无关。ContractTests 123 通过、17 失败，均为既有 MCP 用例失败（clean tree 可复现，与本次改动无关），OpenAPI 子集 65 全绿。
   - 人工冒烟清单（§7.3）无 e2e，需人工逐条执行。
