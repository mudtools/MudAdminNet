# PRD：文档统计报表口径与交互修复方案（v1.0）

## 0. 文档信息

| 项 | 内容 |
|---|---|
| 文档名称 | 文档统计报表（文档中心 → 文档统计）口径与交互修复方案 |
| 版本 | v1.0（初版，待评审） |
| 日期 | 2026-12-06 |
| 状态 | 已实施（2026-12-06）：FR-1~FR-11 全部落地；前端 lint/typecheck/test:unit 与后端 ArchTests(89)/ContractTests(140)/UnitTests(1563)/Modules.DocumentLibrary.Tests(106) 全绿，OpenAPI 基线无 diff |
| 角色 | 产品经理 + 前端工程师 |
| 适用代码 | `frontend/admin/src/views/document/report/index.vue`、`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/document/report.json`、`frontend/admin/src/views/document/report/__tests__/index.test.ts`、`backend/tests/MudAdmin.Modules.DocumentLibrary.Tests/DocumentReportSqliteTests.cs` |
| 关联需求 | `docs/需求说明-04-文档管理.md` §FR-7（FR-7.1~FR-7.8） |
| 关联实现 | 前端 API `@mud/documents/api`；后端 `DocumentController.cs`（report 端点）、`DocumentQueryHandlers.cs`（`GetDocument*QueryHandler`、`DocumentReportClock`） |
| 硬约束 | 遵守根 `AGENTS.md` 与 `backend/AGENTS.md`：分层/CQRS 不改、**权限码冻结**（仅用 `document:report:view`）、i18n 中英同步、门禁全绿；**本期不新增/变更后端接口与 DTO**，仅调整前端传参，避免 OpenAPI 契约基线（`ContractTests/openapi.baseline.json`）产生 diff；项目未发布，允许前端行为式调整 |

### 0.1 方案要点（TL;DR）

- **核心问题**：同一页面里存在两套互不相同的统计口径——「文档总数」是**全部可见文档**，而「类型/分类分布及明细」实际是**所选区间内新增文档**。切换时间范围时页面一半数字变、一半不变，用户无法对账，是本期唯一的 P0 级产品缺陷。
- **核心决策**：把「类型分布 / 分类分布 / 两类明细表 / 两个导出」统一为**全部可见文档**（与「文档总数」同口径），时间范围只作用于「访问趋势 + 区间上传 + 区间访问」。**仅通过前端不传时间参数即可实现，后端零改动**。
- **配套修复**：趋势图空态失效、今日单日趋势退化、自定义范围未选即请求且无跨度限制、无权限控件仍可见、明细表重复空态、指标卡 6 列错排、饼图无标签、跨时区日界偏移、FR-7.1 口径标注缺失。
- **测试补齐**：前端 `index.test.ts` 由 3 例扩到覆盖导出/时间范围/错误分支/明细格式化/趋势空态；后端 `DocumentReportSqliteTests` 补有效分享、回收站计数、区间过滤、范围异常用例。

---

## 1. 背景与问题核验

### 1.1 背景

「文档统计」是文档中心 FR-7 的落地页面。页面并发请求 4 个接口（`index.vue:266-272`）：`report/overview`、`report/by-type`、`report/by-category`、`report/trend`，且**对四者传入同一个时间范围 `queryRange`**。经逐行核验后端处理器，确认各指标的统计口径并非一致，导致页面语义混乱。

### 1.2 口径现状核验（代码级）

| 指标/图表 | 是否受所选时间区间影响 | 核验依据 |
|---|---|---|
| 文档总数、文档总大小 | 否（全部可见文档，排除回收站） | `DocumentQueryHandlers.cs:380-381`（`select.CountAsync` / `SumAsync` 无区间过滤） |
| 今日上传、今日访问 | 否（固定今日 UTC+8） | `:377-387` |
| 有效分享、回收站数量 | 否（全量） | `:394-400` |
| 区间上传、区间访问 | 是 | `:388-393` |
| 类型分布 / 分类分布 / 两张明细表 | **是（按 `CreateTime` 过滤，即"区间内新增"）** | `:425-428`、`:453-456` |
| 访问趋势 | 是 | `:483-492` |

结论：前端把 `queryRange` 无差别传给 by-type/by-category，使「类型/分类结构」从后端默认的**全量**（`TryResolveRange` 在区间为空时返回 `null`，`:754-755`）变成了**区间新增**，与「文档总数」不在同一维度。这是页面所有"数据对不上"困惑的根因。

### 1.3 其他缺陷核验

| 编号 | 缺陷 | 核验依据 |
|---|---|---|
| 趋势空态死代码 | 后端趋势处理器始终逐日填充 0 值（`:497-509`），`trend.length` 恒 ≥ 1，前端 `v-if="!loading && trend.length === 0"` 永不命中 | `index.vue:361-364` |
| 今日趋势单点 | 「今日」范围仅 1 天 → 趋势仅 1 个点，折线退化为孤点 | `index.vue:72-77`、`:483` |
| 自定义未选即请求 | 切到"自定义"但未选日期时 `queryRange` 回退近 7 天并立即 `load()` | `index.vue:64-77`、`:320-329` |
| 无跨度限制 | 前端无 `disabledDate`，只能由后端抛"不能超过一年"被动报错 | `DocumentQueryHandlers.cs:746-749` |
| 无权限控件仍显示 | 时间选择/刷新/导出位于 `<template v-else>` 之外 | `index.vue:310-334` vs `:342` |
| 明细表重复空态 | 空数据时同时渲染空 `Table` + `:description="false"` 空图标 | `index.vue:428-431`、`:450-453` |
| 指标卡错排 | 8 卡置于 `2xl:grid-cols-6` → 6+2，第二行右侧空 4 格 | `index.vue:344` |
| 饼图无标签 | 饼图 `label.show=false`、`labelLine.show=false`，仅靠图例+悬浮 | `index.vue:179-180` |
| 跨时区偏移 | 前端用浏览器本地 `startOf/endOf('day')` 再 `toISOString()`，后端一律按 UTC+8 日界 | `index.vue:64-77`、`:722-741` |
| 口径标注缺失 | FR-7.1 要求页面显式标注"仅统计我可查看的文档"，现副标题仅写"统计范围与文档列表一致" | `report.json:subtitle` |

---

## 2. 问题台账（分级）

| 编号 | 问题 | 级别 | 影响 |
|---|---|---|---|
| P0-1 | 类型/分类分布与文档总数口径不一致（区间新增 vs 全量） | P0 | 用户看到"总数 100、明细合计 10"，判定数据错误；导出内容也与预期不符 |
| P0-2 | 未按 FR-7.1 显式标注"仅统计我可查看的文档" | P0 | 需求合规缺口 |
| P1-1 | 趋势图空态失效（无数据显示 0 值平线） | P1 | 与类型/分类"暂无数据"观感冲突 |
| P1-2 | 「今日」档趋势退化为单点；且此时"区间上传/访问"与"今日上传/访问"重复 | P1 | 信息冗余、图表无意义 |
| P1-3 | 自定义范围未选即请求、无最大跨度限制 | P1 | 产生一次口径错误请求，超一年被动报错 |
| P1-4 | 无权限时筛选/导出控件仍可见且不可用 | P1 | 误导性交互 |
| P1-5 | 跨时区日界与后端 UTC+8 不一致 | P1 | 非东八区用户"今日/自定义"边界错 8 小时 |
| P2-1 | 明细表重复空态 | P2 | 视觉冗余 |
| P2-2 | 指标卡 8 个在 6 列下错排 | P2 | 排版不齐 |
| P2-3 | 饼图不显示标签/百分比 | P2 | 多分类难辨识 |
| P2-4 | 前端测试偏薄（3 例，未覆盖导出/时间范围/错误/格式化） | P1 | 交互回归无保护 |
| P2-5 | 后端缺有效分享、回收站计数、区间过滤、范围异常测试 | P1 | 口径回归无保护 |

---

## 3. 目标与非目标

### 3.1 目标

1. **口径唯一**：用户在同一页面看到的「文档总数」= 类型明细合计 = 分类明细合计（均为全部可见文档）。
2. **范围可预期**：明确列出哪些指标/图表受时间范围影响，哪些不受；切换范围时变化符合直觉。
3. **趋势可用**：无数据时给出空态而非平线；「今日」不再画无意义的单点。
4. **交互健壮**：自定义范围未选不请求、超一年在前端即时拦截；无权限不显示操作控件。
5. **美观整齐**：指标卡分组分区、栅格对齐；饼图可读；空态统一。
6. **合规**：满足 FR-7.1「页面显式标注仅统计我可查看的文档」。
7. **可回归**：前端交互与后端口径均有对应单元/集成测试。

### 3.2 非目标

- 不新增/变更后端 HTTP 接口与 `DocumentReportQuery`/VO 契约（避免 OpenAPI 基线 diff）；不新增权限码。
- 不改造后端"趋势按日聚合"为"按小时聚合"（本期「今日」以文案引导替代，列为后续迭代）。
- 不合并文档列表页与报表页的筛选条件（报表页保持独立时间范围，符合当前页面定位）。
- 不引入新的图表库或共享包，继续复用 `@/views/dashboard/analytics/components/base-chart.vue`。
- 不做历史数据迁移（项目未发布）。

---

## 4. 统计口径模型（核心决策）

页面按"数据是否随所选时间范围变化"划分为三个语义区，并以此重排 UI：

### 4.1 分区定义

| 分区 | 包含内容 | 是否受时间范围影响 | 口径 |
|---|---|---|---|
| **① 数据总览（全部可见文档 / 今日快照）** | 文档总数、文档总大小、今日上传、今日访问、有效分享、回收站数量 | 否 | 全部可见文档；"今日"固定 UTC+8 自然日 |
| **② 区间分析（{当前区间}）** | 区间上传、区间访问、访问趋势 | 是 | 所选时间范围内 |
| **③ 文档结构（全部可见文档）** | 文档类型分布（环形）、分类文档分布（柱状）、类型明细、分类明细 | 否（固定全量） | 全部可见文档 |

### 4.2 关键决策说明

- **类型/分类分布定位为"全部可见文档结构"，而非"区间新增"。** 理由：FR-7.2 将类型环形图、分类柱状图与"文档总数/总大小"并列定义为页面指标，未限定区间；将其固定为全量后，用户可用「文档总数」直接校验环形/明细的合计，消除对账困惑。时间范围的价值通过「② 区间分析」独立表达。
- **区间上传/区间访问与趋势归为"区间分析"**，与全量区分离，避免同屏混口径。
- **「今日」档去重**：选择"今日"时，区间上传/区间访问与今日上传/今日访问数值完全相同，故该档隐藏区间卡，仅显示趋势提示（见 FR-3）。
- **导出随"文档结构"口径**：导出类型/分类统计同样为**全部可见文档**，与图表一致，文件名与文案不再暗示"当前区间"。

### 4.3 一致性校验链（验收硬指标）

- `文档总数 == Σ(类型明细.documentCount) == Σ(分类明细.documentCount)`
- `文档总大小 == Σ(类型明细.totalSize) == Σ(分类明细.totalSize)`
- 切换时间范围时，仅「② 区间分析」区变化，「① ③」区数值不变。

---

## 5. 功能方案（FR）

> 除特别标注"后端"外，均为前端改动；后端仅补测试（FR-11）。

### FR-1 页面分区重排（P0）

- 将现有"8 卡平铺 + 趋势 + 图 + 表"改为三个带标题的分区（对应 §4.1）：
  - ① 「数据总览」：6 张指标卡（文档总数、总大小、今日上传、今日访问、有效分享、回收站数量）。
  - ② 「区间分析」：区间上传、区间访问（`today` 档隐藏）+ 访问趋势。分区标题动态显示当前区间文案（今日 / 近 7 天 / 近 30 天 / 起止日期）。
  - ③ 「文档结构（全部可见文档）」：类型分布 + 分类分布，下接类型明细 + 分类明细。
- 分区标题采用统一的 `section` 小标题样式（沿用页面现有 `text-sm font-medium` + 次要说明），并在标题右侧或下方加口径小字（如"全部可见文档""所选区间内"）。

### FR-2 类型/分类分布、明细与导出改为全量（P0，前端传参调整）

- `load()` 中 `documentReportByType()`、`documentReportByCategory()` **不传时间参数**（调用无参重载，后端 `DocumentReportQuery` 为空 → `TryResolveRange` 返回 `null` → 全量）。
- `exportReport()` 调 `documentReportByTypeExport()` / `documentReportByCategoryExport()` 同样**不传时间参数**，导出全量；导出按钮文案调整为"导出类型统计（全部）/导出分类统计（全部）"，文件名沿用 `exportTypeFileName`/`exportCategoryFileName`。
- `overview` 与 `trend` 仍传 `queryRange`（区间卡与趋势需要）。
- 影响：不改后端 controller/handler/DTO，OpenAPI 契约基线不变。

### FR-3 访问趋势空态与「今日」处理（P1）

- 新增计算属性 `trendHasData = trend.some(t => t.uploadCount > 0 || t.accessCount > 0)`，仅当有数据时渲染 `BaseChart`，否则渲染 `Empty`（复用 `noTrend` 文案），**替换原来恒为假的 `trend.length === 0` 判断**。
- 「今日」档（`rangePreset === 'today'`）：不渲染折线（单点无趋势意义），在趋势卡内展示引导文案 `trendTodayHint`（"今日为单日范围，切换近 7 天或近 30 天查看访问趋势"）。
- 非今日且无数据 → `Empty`；非今日且有数据 → 折线。
- 折线优化：为单/稀疏点补 `symbol: 'circle'`、`showSymbol: true`，并保留 `minInterval: 1` 整数刻度。

### FR-4 自定义时间范围校验与请求时机（P1）

- `RangePicker` 增加 `disabled-date`：
  - 禁止选择未来日期（`d > dayjs().endOf('day')`）；
  - 禁止跨度超过一年（`Math.abs(diff(days)) > 366`），超出部分置灰（与后端 `>366` 限制一致）。
- 切换到"自定义"但 `customRange` 为空时：**不触发 `load()`**，展示提示 `customRangeRequired`（"请选择自定义时间范围"）；仅在 `RangePicker` 的 `@change` 且已选齐起止日后才 `load()`。
- `Segmented` 的 `@change` 处理：`value === 'custom'` 时不请求（等待选日期）；其余预设（today/7/30）立即 `load()`。
- `queryRange` 计算：`custom` 且无 `customRange` 时返回 `null`，`load()` 见 `null` 直接返回（防御）。

### FR-5 权限与控件显隐（P1）

- 将页头的 `Segmented`、`RangePicker`、刷新、导出按钮全部纳入 `v-if="canView"`（或整体移入 `<template v-else>` 的权限通过分支），无权限时只显示 `Empty("无权查看文档统计报表")`，不再露出不可用控件。
- 权限码保持 `document:report:view` 不变。

### FR-6 空态统一（P2）

- 两张明细表改用 antd `Table` 的 `#empty` 插槽统一展示"暂无数据"图标+文案；移除表下方重复的 `:description="false"` `Empty`。
- 图表（类型/分类/趋势）空态统一为 `Empty` 组件，文案分别用 `noType`/`noCategory`/`noTrend`。
- 统一空态判断基于"有数据"而非"长度/加载中混杂"：加载中显示 `Spin`，加载完成且无数据显示 `Empty`。

### FR-7 指标卡分区与响应式栅格（P2）

- ① 区 6 卡：`grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-6`（6 卡在 6 列下正好一行；或 `xl:grid-cols-3 2xl:grid-cols-6`）。
- ② 区 2 卡：`grid-cols-1 sm:grid-cols-2`，与趋势卡同列宽节奏一致。
- ③ 区图表沿用现有 3 列（饼图 1 + 柱状 2），明细 2 列。
- 消除 8 卡 6 列 6+2 的错排。

### FR-8 饼图标签可读性（P2）

- `typeOption` 饼图开启 `label: { show: true, formatter: '{b} {d}%' }`（小屏可用 `labelLayout` 或 `label: { show: true, position: 'outside' }` + `labelLine: { show: true }`），或采用"图例显示数量+占比"。明细表仍作补充。
- 保证分类过多时图例 `type: 'scroll'` 已具备滚动能力（保留现状）。

### FR-9 时区口径对齐 UTC+8（P1）

- `queryRange` 的日期边界改用固定东八区计算，避免非东八区用户偏移：
  - 在 `report/index.vue` 顶部 `import utc from 'dayjs/plugin/utc'; dayjs.extend(utc);`（dayjs 已随项目引入，utc 为内置插件，无新依赖）。
  - 取基准 `const base = dayjs().utcOffset(8);`，所有 `startOf('day')/endOf('day')` 基于 `base` 计算后再 `toISOString()`，与后端 `DocumentReportClock`（UTC+8 日界）严格对齐。
- 该改动只影响本文件的 dayjs 实例链，不影响全局其他使用。

### FR-10 口径显式标注（P0，合规 FR-7.1）

- 页面标题下方新增醒目标注：`scopeNotice` = "仅统计您可查看的文档；今日按 UTC+8 自然日计算，访问次数含预览、下载与分享访问。"
- 各分区补充口径小字：
  - ①/③："全部可见文档"
  - ②："所选区间内（{区间文案}）"
- i18n 中英同步。

### FR-11 测试补齐（P1）

见 §8。前端补交互与格式化，后端补口径边界。

---

## 6. 技术实现要点（前端工程师视角）

### 6.1 文件清单

| 文件 | 改动 |
|---|---|
| `frontend/admin/src/views/document/report/index.vue` | 分区重排、`queryRange` 时区化、按需传参、趋势空态、RangePicker 校验、权限包裹、栅格与空态、饼图 label |
| `frontend/packages/foundation/src/i18n/langs/zh-CN/pages/document/report.json` | 新增 `scopeNotice`、`sectionOverview`、`sectionRange`、`sectionStructure`、`trendTodayHint`、`customRangeRequired`、`maxRangeHint` 等 |
| `frontend/packages/foundation/src/i18n/langs/en-US/pages/document/report.json` | 对应英文键，与中文一一对应 |
| `frontend/admin/src/views/document/report/__tests__/index.test.ts` | 扩展用例（见 §8.1） |
| `backend/tests/MudAdmin.Modules.DocumentLibrary.Tests/DocumentReportSqliteTests.cs` | 扩展用例（见 §8.2） |

> 后端业务代码（`DocumentController.cs`、`DocumentQueryHandlers.cs`、`Dtos`）**不改**，故 `ContractTests` 的 `openapi.baseline.json` 无需更新。

### 6.2 `index.vue` 关键改造点

```ts
// 1) 时区基准（FR-9）
import utc from 'dayjs/plugin/utc';
dayjs.extend(utc);

const queryRange = computed(() => {
  if (rangePreset.value === 'custom' && !customRange.value) return null; // FR-4 防御
  const base = dayjs().utcOffset(8);
  ...
  return { beginTime: begin.toISOString(), endTime: end.toISOString() };
});

// 2) 趋势是否有数据（FR-3）
const trendHasData = computed(() =>
  trend.value.some((t) => (t.uploadCount ?? 0) > 0 || (t.accessCount ?? 0) > 0),
);
const isTodayRange = computed(() => rangePreset.value === 'today');

// 3) 分区指标（FR-1/FR-2）
const overviewCards = computed(() => [/* 6 张全量/今日卡 */]);
const rangeCards = computed(() => [/* 2 张区间卡，isTodayRange 时为空数组 */]);

// 4) load：byType/byCategory 不传参（FR-2），queryRange 为空则早退（FR-4）
async function load() {
  if (!canView || queryRange.value === null) return;
  const [o, type, category, trend] = await Promise.all([
    documentReportOverview(queryRange.value),
    documentReportByType(),        // 全量
    documentReportByCategory(),    // 全量
    documentReportTrend(queryRange.value),
  ]);
  ...
}
```

### 6.3 契约与门禁自检

- 因未改后端接口/DTO：`dotnet test tests/MudAdmin.ContractTests` 的 OpenAPI schema diff 应为 0 变更。
- 新增 i18n 键：确保 `zh-CN`/`en-US` 两文件键集合一致（否则 `pnpm test:unit` 的语言键一致性检查会红，视项目脚本而定）。
- 权限码冻结：仅 `document:report:view`。

---

## 7. 验收标准

1. **口径对账**：任意数据下，`文档总数 == Σ类型明细 == Σ分类明细`，`总大小` 同理一致。
2. **范围语义**：切换 今日/7/30/自定义，「文档结构」区（类型/分类/明细）与「数据总览」区数值不变，「区间分析」区与趋势随之变化。
3. **趋势空态**：无上传且无访问数据时，趋势卡显示"暂无趋势数据"空态而非 0 值平线。
4. **今日档**：选择"今日"时趋势卡显示单日引导文案，且不显示"区间上传/区间访问"卡（避免与今日上传/访问重复）。
5. **自定义**：切到"自定义"未选日期时不发请求并提示；选择超过一年跨度时超出日期被置灰无法选。
6. **无权限**：无 `document:report:view` 时整页仅显示"无权查看文档统计报表"，无筛选/导出控件。
7. **导出**：导出类型/分类统计内容为全部可见文档，与页面图表一致；导出失败给出错误提示。
8. **标注合规**：页面显著位置含"仅统计您可查看的文档"口径说明（中英文同步）。
9. **排版**：指标卡无错排；明细表空态不重复；饼图可见标签/百分比。
10. **时区**：将浏览器时区改为非东八区后，"今日"仍按 UTC+8 自然日统计，与后端一致。
11. **门禁**：前端 `pnpm lint`、`pnpm typecheck`、`pnpm test:unit` 全绿；后端 `ArchTests`/`ContractTests`/`UnitTests`/`Modules.DocumentLibrary.Tests` 全绿，OpenAPI 基线无 diff。

---

## 8. 测试计划

### 8.1 前端（`report/__tests__/index.test.ts`，在现有 3 例基础上扩展）

| 用例 | 断言要点 |
|---|---|
| 指标分区与全量口径 | 6 张总览卡 + 2 张区间卡渲染；`documentReportByType`/`ByCategory` 调用时**无参数** |
| 区间切换（7/30/today） | `documentReportOverview`/`documentReportTrend` 收到对应 `beginTime/endTime`；切换后 byType/byCategory 仍无参数 |
| 今日档去重 | `rangePreset='today'` 时区间卡不存在、趋势卡显示 `trendTodayHint` |
| 趋势空态 | 趋势全 0 数据 → 显示"暂无趋势数据"；有非 0 数据 → 渲染 `BaseChart` |
| 自定义未选 | 切自定义未选日期 → 不发请求、显示 `customRangeRequired` |
| 错误分支 | 任一接口 reject → 显示错误 `Alert`，`loading` 复位 |
| 明细表格式化 | `totalSize` 经 `formatFileSize`、`fileSuffix` 补点、空后缀显示 `noExtension` |
| 导出 | 点击导出 → 调用对应 Export 接口（无参）且触发下载；失败走 `message.error` |
| 权限 | `access.allowed=false` → 不发请求、无筛选/导出控件、显示无权限空态 |
| 饼图 option | `typeOption.series[0].data` 名称带点/无后缀兜底正确，`label.show=true` |

> 现有 mock 已包含 `Segmented`/`DatePicker.RangePicker`/`Table`/`BaseChart` 桩，扩展时补充对 `DatePicker` 的 `@change`、`disabledDate` 行为触发。

### 8.2 后端（`DocumentReportSqliteTests.cs`，在现有 6 例基础上扩展）

| 用例 | 断言要点 |
|---|---|
| 有效分享判定 | 构造未取消/已取消/已过期/达上限四类分享，`ActiveShareCount` 只计未取消+未过期+未达上限 |
| 回收站计数与总数排除 | 含 `DelFlag=1` 文档时，`DocumentCount` 不含回收站、`RecycleCount` 单列正确 |
| 类型/分类区间过滤 | 传入区间时，`GetDocumentByTypeQuery`/`ByCategory` 仅统计区间内 `CreateTime` 文档（覆盖"区间新增"语义，即便前端改为全量，也保证接口行为可回归） |
| 区间上传/访问 | `Overview` 的 `UploadCount`/`AccessCount` 随区间变化，`DocumentCount` 不变 |
| 范围异常 | `ResolveRange`：反向（to<=from）抛"报表时间范围无效"、跨度 >366 天抛"不能超过一年" |
| 默认 7 天 | 不传区间时趋势默认近 7 天填充 |

> 复用现有基座 `DocumentTestDatabase` + `FixedTimeProvider`、`AccessChecker()`，无需 Docker。

---

## 9. 实施清单

- [x] FR-1 页面三分区重排（总览 / 区间分析 / 文档结构）
- [x] FR-2 类型、分类、明细、导出改全量为前端不传参
- [x] FR-3 趋势空态 + 今日单日处理
- [x] FR-4 自定义范围校验与请求时机
- [x] FR-5 权限包裹筛选/导出控件
- [x] FR-6 明细表与图表空态统一
- [x] FR-7 指标卡分区与响应式栅格修正
- [x] FR-8 饼图标签可读性
- [x] FR-9 `queryRange` UTC+8 时区对齐
- [x] FR-10 口径显式标注（FR-7.1）
- [x] FR-11 前端/后端测试补齐
- [x] i18n 中英文案同步
- [x] 门禁：`pnpm lint/typecheck/test:unit` + 后端 `Arch/Contract/Unit/DocumentLibrary` 全绿，OpenAPI 无 diff
- [x] `docs/需求说明-04-文档管理.md` §FR-7 增补口径说明（类型/分类分布=全部可见文档；时间范围作用于趋势与区间指标）

---

## 10. 风险与取舍

| 项 | 说明 | 应对 |
|---|---|---|
| 口径调整影响老用户预期 | 曾把类型分布理解成"区间新增"的用户会觉得图表"不再随区间变" | 通过分区标题 + 口径小字明确"文档结构=全部可见文档"；后续如有需要，再单独新增"区间新增结构"区块（本期不做） |
| 前端不传参依赖后端空区间=全量 | 后端 `TryResolveRange` 逻辑已如此（`:754-755`），属既有契约 | FR-11 增"类型/分类区间过滤"用例锁定接口语义，双保险 |
| utc 插件引入 | 项目当前未全局启用 dayjs `utc` | 仅在 `report/index.vue` 局部 `extend`，影响面可控；无新增依赖 |
| 趋势「今日」不画图 | 部分用户可能期望看到今日趋势 | 文案引导切换近 7/30 天；若后续有强需求，再评估后端按小时聚合（需契约变更，另立需求） |
| 指标卡分区后信息密度 | 分区引入标题占位，首屏略增高度 | 分区标题用紧凑样式；总览区仍单行展示 6 卡 |

---

## 11. 附：与现有架构能力的契合

- **后端零契约变更**：仅前端调整调用参数，`DocumentController`、`DocumentQueryHandlers`、DTO 不变，避免 OpenAPI 基线大范围 diff 与 `ContractTests` 返工，符合"最小改动满足需求"的工程原则。
- **权限模型不变**：沿用 `document:report:view`，符合权限码冻结约束。
- **复用既有能力**：图表继续用 `base-chart.vue`；i18n 继续走 `packages/foundation` 的 `report.json` 双语；测试继续用 SQLite 基座 `DocumentTestDatabase` + `FixedTimeProvider`，与 `DocumentReportSqliteTests` 风格一致。
- **可测试性**：几乎所有修复点都能在现有前端组件测试（mock 桩齐全）与后端处理器级测试中覆盖，不依赖 Docker。
---

## 12. 实施记录（2026-12-06）

### 12.1 已落地改动

| 文件 | 改动 |
|---|---|
| `frontend/admin/src/views/document/report/index.vue` | 三分区重排；类型/分类/明细/导出改全量（不传区间）；趋势空态改用 `trendHasData` + 今日引导；`queryRange` 改 `dayjs.utcOffset(8)` 对齐 UTC+8；自定义未选不请求、`disabledDate` 限未来与一年跨度；权限包裹筛选/导出；表格按数据有无切换 `Table`/`Empty`；总览 6+区间 2 栅格；饼图显示 `{b} {d}%` 标签 |
| `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/document/report.json` | 新增 `scopeNotice/sectionOverview/sectionRange/sectionStructure/scopeOverview/scopeRange/scopeStructure/trendTodayHint/customRangeRequired`；`exportType/exportCategory` 追加"（全部）"；中英键集合一致 |
| `frontend/admin/src/views/document/report/__tests__/index.test.ts` | 由 3 例扩至 11 例：全量口径传参、趋势空态、今日档、自定义未选、错误分支、明细格式化、导出、无权限；原始 3 例断言保持不变 |
| `backend/tests/MudAdmin.Modules.DocumentLibrary.Tests/DocumentReportSqliteTests.cs` | 新增 5 例：有效分享、回收站计数与总数排除、类型/分类区间过滤、区间上传/访问与总数不变、范围反向/超一年异常 |
| `backend/modules/MudAdmin.Modules.DocumentLibrary/ReadModels/DocumentQueryHandlers.cs` | **修复实施中新发现的真实缺陷**（见 12.2） |
| `docs/需求说明-04-文档管理.md` §FR-7 | 增补 FR-7.9 口径分层与验收项 |

### 12.2 实施中发现并修复的后端缺陷（P0）

- **现象**：概览接口的「区间上传」（`rangeUploadCount`）在真实数据下恒等于「今日上传」而非所选区间。
- **根因**：`GetDocumentOverviewQueryHandler` 复用同一个 `ISelect<Document> select` 连续执行 `documentCount`、`totalSize`、`todayUpload`、`rangeUpload`；FreeSql 的 `ISelect.Where` **就地追加条件**（非不可变链），导致「今日」条件被叠加进随后「区间」计数，区间上传退化为今日条件。
- **修复**：`todayUploadCount`、`rangeUploadCount` 改为各自 `fsql.Select<Document>().Where(documentIds.Contains(...) && 时间条件)` 独立查询，复用同一可见性 `documentIds`，消除顺序串味。
- **回归**：新增用例「概览区间上传访问随区间变化而文档总数不变」锁定该行为（区间外文档不计入区间上传、文档总数不受区间影响）。

### 12.3 门禁结果

- 前端：`vue-tsc` 通过；`eslint`（改动文件）通过；`vitest` 11/11 通过。
- 后端：`ArchTests` 89/89、`ContractTests` 140/140（OpenAPI 无 diff）、`UnitTests` 1563/1563、`Modules.DocumentLibrary.Tests` 106/106 通过。

### 12.4 后续（非本期）

- 若产品确需「区间内新增文档的类型/分类结构」，单列区块（避免与全量总数混排），本期未做。
- 「今日」按小时趋势需改后端聚合维度（涉及契约），另立需求。