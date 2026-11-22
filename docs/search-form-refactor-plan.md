# 前端搜索区统一重构方案（SearchForm）

> 状态：已实施。目标是在系统未发布阶段一次性收敛 25 个 `*search*.vue` 的重复实现，统一折叠规则、取值契约、日期范围转换与布局。

## 1. 背景与问题

仓库 `frontend/admin/src/views` 下共有 25 个 `*search*.vue`，合计约 2040 行。它们的结构几乎完全一致：

```
Card(size=small) -> Form(model/label-col) -> tableSeachClass 栅格
  -> FormItem 列表 -> SearchButtonGroup
```

实际控件只有 4 类：`FormInput`、`FormSelect`（字典/外部 options）、`DateRangePicker`、`FormInputNumber`。

重复实现带来的问题：

1. **折叠即全部隐藏**：多数表单把所有字段放在 `v-if="!searchCollapsed"` 内，折叠后搜索区空白，主筛选条件也一起消失。
2. **折叠绑定失效**：`dept-search`、`role-search`、`role-assign-search` 绑定了 `v-model:collapsed` 但没有传入 `collapsible`，折叠按钮永不渲染，相关状态是死代码。
3. **契约不一致**：`config-search` 只暴露 `getValues`，缺少 `resetFields`，与 `VxeTableSearchFormInstance` 契约不符。
4. **日期转换重复**：7 个文件各自实现 `buildSearchParams + toDayRangeParam + delete 原字段`。
5. **配置漂移**：label 宽度存在 60/80/100px 三种；`role`、`role-assign`、`dict-data`、`dict-type` 各自复制/覆盖栅格定义。
6. **空壳抽象**：多数 `buildSearchParams` 只是 `return { ...values }`。
7. **样式与交互无法集中演进**：白底、边框、折叠规则等问题只能逐页修。

## 2. 方案决策

**需要一个公共搜索组件，但定位是「搜索区壳组件」，不是通用表单引擎。**

| 方案 | 结论 |
| --- | --- |
| 维持现状 | 否决：25 份复制持续扩散，问题无法收敛 |
| 只增强 `SearchButtonGroup` | 仅解决折叠，重复仍在 |
| **轻量 `SearchForm` + 字段配置 + 插槽（采用）** | 收口布局、折叠、取值契约、日期转换；特殊控件留插槽 |
| `form-create` 通用表单引擎 | 否决：它是工作流动态表单运行时，需独立 app 实例，不适合静态后台搜索 |

分层职责保持不变：

```
页面 / 业务组件
  └─ useTableQuery(searchFormRef, tableRef)          # 查询值真相源，保持不动
       └─ *-search.vue（只声明字段 schema）
            └─ <SearchForm :fields="fields" />        # 新增公共组件
                 ├─ Card / tableSeachClass 栅格 / 折叠 / Enter 提交
                 ├─ 内置控件：input / select / dateRange / number
                 └─ #field-<name> 插槽：自定义控件
```

`SearchForm` 实现 `VxeTableSearchFormInstance`（`getValues` / `resetFields`），页面侧 `useTableQuery` 零改动。

## 3. 组件 API

位置：`frontend/admin/src/components/table/src/search-form.vue`，从 `@/components/table` 导出。

```ts
type SearchFieldType = 'input' | 'select' | 'dateRange' | 'number' | 'slot';

interface SearchField {
  name: string;                       // 表单字段名
  label: string;                      // 标签
  type?: SearchFieldType;             // 默认 input
  dict?: string;                      // 字典名，自动 getDictOptions
  options?: { label: string; value: any }[]; // 外部选项
  placeholder?: string;
  allowClear?: boolean;               // 默认 true
  defaultValue?: any;                 // 默认值（reset 回到该值）
  min?: number;                       // number 专用
  alwaysVisible?: boolean;            // 折叠时常驻
  transform?: 'dayRange';             // 取值时自动转 params.beginTime/endTime
  slot?: string;                      // type=slot 时的插槽名，默认 field-<name>
}

interface SearchFormInstance {
  getValues: () => Record<string, any>;
  resetFields: () => void;
  setValues: (values: Record<string, any>) => void;
  validate: () => Promise<any>;
}
```

Props：

| prop | 默认值 | 说明 |
| --- | --- | --- |
| `fields` | 必填 | 字段 schema，支持 computed |
| `collapsedCount` | `1` | 折叠时保留的字段数（从第一个开始） |
| `labelWidth` | `80` | 标签宽度（px），全站统一 |
| `variant` | `'card'` | `card` 渲染 `Card size=small`；`plain` 用于 Modal 或已在白卡片内的场景 |

事件：`submit(values)`、`reset`。

### 折叠规则（统一收口）

- 折叠时展示前 `collapsedCount` 个字段 + 所有 `alwaysVisible` 字段；
- 当「可隐藏字段数 >= 2」时才显示折叠按钮，避免 1~2 个字段的表单出现无意义按钮；
- Enter 提交；校验失败不触发 `submit`。

### 取值规则

- `getValues()` 返回表单当前值（浅拷贝）；
- `transform: 'dayRange'` 的字段在取值时删除原字段，并写入 `params`（沿用 `toDayRangeParam` 的 `beginTime/endTime` 约定）；
- `resetFields()` 清空校验状态并回到 `defaultValue`。

## 4. 迁移清单

25 个搜索文件全部改为「字段 schema + `<SearchForm>`」，并转发原有实例方法：

| 模块 | 文件 | 字段（折叠时首字段常驻） |
| --- | --- | --- |
| 监控 | `monitor/operlog/operlog-search.vue` | 系统模块、操作人员、操作类型(dict)、操作IP、状态(dict)、操作时间(dateRange) |
| 监控 | `monitor/logininfo/logininfo-search.vue` | IP地址、用户账号、登录状态(dict)、登录日期(dateRange) |
| 监控 | `monitor/online/online-search.vue` | IP地址、用户账号 |
| 监控 | `monitor/scheduler/components/job-log-search.vue` | 任务名称、任务分组、执行器、执行状态(dict)、开始时间(dateRange)；保留 `setJobName` |
| 系统 | `system/user/user-search.vue` | 用户账号、用户昵称、手机号码、状态(dict)、创建时间(dateRange) |
| 系统 | `system/role/role-search.vue` | 角色名称、角色状态(dict) |
| 系统 | `system/role-assign/role-assign-search.vue` | 用户账号、手机号码 |
| 系统 | `system/menu/menu-search.vue` | 菜单名称、菜单状态(dict)、显示状态(dict) |
| 系统 | `system/dept/dept-search.vue` | 部门名称、部门状态(dict) |
| 系统 | `system/post/post-search.vue` | 岗位编码、岗位名称、状态(dict) |
| 系统 | `system/config/config-search.vue` | 参数名称、参数键名、系统内置(dict)、时间(dateRange) |
| 系统 | `system/client/client-search.vue` | 客户端key、客户端密钥、状态(dict) |
| 系统 | `system/notice/notice-search.vue` | 公告类型(dict)、公告标题、发布人 |
| 系统 | `system/oss/oss-search.vue` | 文件名、原名、拓展名、服务商、创建时间(dateRange) |
| 系统 | `system/oss-config/oss-config-search.vue` | 配置名称、桶名称、是否默认(dict) |
| 系统 | `system/dict/type/dict-type-search.vue` | 字典名称、字典类型 |
| 系统 | `system/dict/data/dict-data-search.vue` | 字典标签 |
| 工具 | `tool/gen/gen-search.vue` | 数据源(select, options, 不清空)、表名称、表描述 |
| 工具 | `tool/gen/table-import-search.vue` | 数据源(select, options, 默认 master, 不清空)、表名称、表描述 |
| 工作流 | `workflow/category/category-search.vue` | 分类名称、分类编码 |
| 工作流 | `workflow/processDefinition/process-definition-search.vue` | 流程名称、流程code |
| 工作流 | `workflow/processInstance/process-instance-search.vue` | 任务名称、流程名称、流程编码 |
| 工作流 | `workflow/spel/spel-search.vue` | SpEL表达式 |
| 工作流 | `workflow/leave/leave-search.vue` | 请假天数(number,min=1)、至(number,min=1) |
| 工作流 | `workflow/components/user-select-search.vue` | 用户账号（`variant=plain`，Modal 内使用） |

布局统一：

- label 宽度统一为 80px；
- 栅格统一使用 `tableSeachClass`（1/2/3/4 列），删除局部覆盖。

## 5. 验收标准

1. 25 个文件均不再 import `SearchButtonGroup`、`tableSeachClass`、`toDayRangeParam`；
2. 折叠态至少保留一个主筛选字段；
3. 所有搜索组件暴露 `getValues` + `resetFields`，需要时额外暴露 `setJobName` 等业务方法；
4. 新增/修改筛选条件只改一个 schema 文件；
5. `pnpm lint`、`pnpm typecheck`、`pnpm test:unit` 全绿；
6. 手测冒烟：查询、重置、翻页、排序、删除后刷新仍带筛选值。

## 6. 边界

- 不改 `useTableQuery` / `resolveQueryFormValues` 的契约；
- 不改后端接口与 `params` 日期约定；
- 不引入跨页筛选状态共享、URL query 同步；
- 不启用 vxe-grid 内置表单。
