# 管理端表单交互与标签规范

- 版本：**v1.0（2026-11-24）**
- 定位：统一 `frontend/admin` 业务表单的弹层形态与标签布局，降低“短表单却从右侧滑出抽屉”的认知成本，消除标签位置与宽度不一致。
- 适用范围：`frontend/admin/src/views` 下的业务表单弹层（列表页新增/编辑）。
- 不适用：登录/验证码/忘记密码等认证页、工作流设计器属性面板、列表页检索区（`SearchForm`）、锁屏表单。

---

## 1. 目标与规范

### 1.1 弹层形态

1. **短/中表单使用 Modal**：字段数 ≤ 11 且不含大表格、复杂树编辑或大段 JSON/文本编辑的表单，一律使用 `useVbenModal`。
2. **长表单保留 Drawer**：字段数 > 12，或包含条件显隐 + JSON 编辑器 + 多级树选择的表单，保留 `useVbenDrawer`，保证纵向空间。
3. **非表单弹层保留 Drawer**：选人、详情、日志、预览等以高度取胜的场景不转 Modal。

### 1.2 标签布局

1. 业务表单统一使用 **水平布局**：标签固定显示在字段左侧，保留 antd 默认右对齐。
2. 不允许在业务表单中使用 `layout="vertical"` 或 `label-position="top"`。
3. 标签列宽度统一由公共常量提供，默认 **100px**；仅超长标签表单允许覆盖：
   - 客户端管理（`Token活跃超时时间`、`Token固定超时时间`）：140px
   - OSS 配置（`是否https`、`accessKey`、`secretKey`）：110px
4. 公共常量定义在 `frontend/admin/src/constants/form.ts`，经 `constants/index.ts` 导出：

```ts
formLabelCol(100) // { style: { width: '100px' } }
FORM_LABEL_COL    // 默认 100px 常量
```

5. 窄容器内的流程表单（`workflow/form/index.vue`、`category-tree.vue`、`task-workbench.vue`）已使用 `label-col="{ span: 6 }"`，属于左侧布局，保持现状，不强行换算为像素宽度。
6. 认证页、设计器属性面板、锁屏表单不纳入本规范。

---

## 2. 改造范围

### 2.1 Drawer → Modal

| 批次 | 页面 | 组件 | 字段数 | 目标宽度 | 标签宽度 |
| --- | --- | --- | --- | --- | --- |
| A | 岗位管理 | `system/post/post-modal.vue` | 7 | 600 | 100 |
| A | 部门管理 | `system/dept/dept-modal.vue` | 8 | 600 | 100 |
| A | 字典数据 | `system/dict/data/dict-data-modal.vue` | 7 | 600 | 100 |
| A | 请假申请 | `workflow/leave/leave-modal.vue` | 6 | 600 | 100 |
| A | 流程定义 | `workflow/processDefinition/process-definition-modal.vue` | 4 | 550 | 100 |
| B | 客户端管理 | `system/client/client-modal.vue` | 10（双列） | 720 | 140 |
| B | 单据编号规则 | `system/bill-rule/rule-modal.vue` | 10（含分段编辑器） | 760 | 100 |
| B | OSS 配置 | `system/oss-config/oss-config-modal.vue` | 11 | 650 | 110 |

### 2.2 保留 Drawer

| 页面 | 原因 |
| --- | --- |
| 菜单管理（15 字段） | 条件显隐字段多，含图标/组件路径/权限字符与 JSON 配置复制 |
| AI 模型（15 字段） | 含模型指令、系统提示词等大段文本 |
| 角色分配选人 | 内嵌检索 + 表格，依赖抽屉高度 |
| 操作日志预览、调度任务/日志详情、偏好设置 | 非表单或只读内容 |

### 2.3 垂直布局转水平布局（Modal）

`system/dict/type/dict-type-modal.vue`、`system/notice/notice-modal.vue`、`system/role/role-modal.vue`、`system/user/user-reset-pwd-modal.vue`、`workflow/processInstance/instance-invalid-modal.vue`；请假、客户端随 2.1 一并处理。

---

## 3. 实施约定

### 3.1 Drawer → Modal 的机械改动

1. `useVbenDrawer` → `useVbenModal`，列表页同步调整 import 与组件变量名。
2. `<BasicDrawer :size="x">` → `<BasicModal :width="x">`；移除无意义的 `:fullscreen-button="false"`。
3. `drawerApi` → `modalApi`，`drawerLoading` → `modalLoading`。
4. 组件文件 `*-drawer.vue` 重命名为 `*-modal.vue`（`process-definition-modal.vue` 仅换实现，不改名）。
5. `useBeforeCloseDiff`、校验、提交、`center-footer`（请假页“暂存”）逻辑保持不变。

### 3.2 行为差异（已确认可接受）

- Modal 默认 `destroyOnClose: true`：各表单已在 `onOpenChange` 回填、`onClosed` 重置，无数据残留。
- Modal 内容区高 `max-h-[70vh]` 内部滚动：批次 B 需实测 OSS 配置与单据规则的滚动体验。
- Modal 默认带右上角全屏按钮，与现有 `config-modal`、`dict-type-modal` 等保持一致，不额外关闭。
- Modal 默认 `centered: false`，与现有业务 Modal 一致。

### 3.3 标签常量落地

- 新增 `FORM_LABEL_COL` 常量后，统一替换既有内联宽度：70/80/90/100/110/150 全部收敛到 100（客户端 140、OSS 110）。
- `tool/gen/edit-steps/basic-setting.vue` 由 150 收敛到 100。
- `SearchForm` 检索区的 `labelWidth`（默认 80）属于列表筛选，保持独立。

---

## 4. 验收

### 4.1 门禁

```powershell
pnpm typecheck
pnpm lint
pnpm test:unit
```

### 4.2 手工矩阵（每个改造页面）

1. 新增：打开 → 必填校验 → 提交 loading → 成功关闭 → 列表刷新。
2. 编辑：回填 → 修改 → 未保存关闭弹出确认 → 取消/确认均正确。
3. 二次打开无残留数据；Esc、遮罩点击、右上角关闭行为一致。
4. 批次 B 额外检查：Modal 内滚动、分段编辑器/路径列表/文本域宽度、长标签不换行。

### 4.3 约束

- 仅前端改动，不涉及接口、契约与后端门禁。
- 后续新增业务表单不得再使用 `layout="vertical"`，也不得为非长表单新增 Drawer 弹层。
