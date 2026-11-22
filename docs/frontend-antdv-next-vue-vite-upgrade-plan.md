# 前端 UI 与 Vue/Vite 工具链升级方案（antdv-next 1.8 / Vue 3.5 / Vite 8.3）

- 版本：v1.0（2026-11-21）
- 状态：已完成（2026-11-21）
- 适用范围：`frontend/admin/`（Vben 5.7 单仓管理端），仅调整依赖版本与必要的兼容代码，不改业务功能
- 关联文档：`backend/AGENTS.md`（后端门禁无关）、`frontend/admin/AGENTS` 约定（版本只写 catalog、锁文件不入库）

## 1. 目标

1. UI 组件库 antdv-next 从 `1.4.6` 升到最新稳定版 `1.8.2`。
2. 同步升级 Vue / Vite 生态到最新稳定版，包含大版本：Pinia 4、@vueuse/core 15、Vitest 5。
3. 清理升级后暴露的弃用调用，保持 `typecheck / lint / build / test:unit` 全绿。
4. 全程可回滚：只改 catalog、`package.json` 与少量源码，锁文件与 `node_modules` 可通过重新安装还原。

## 2. 版本矩阵（catalog 唯一来源 `frontend/admin/pnpm-workspace.yaml`）

### 2.1 UI 组件库

| 包 | 当前 | 目标 | 说明 |
| --- | --- | --- | --- |
| `antdv-next` | 1.4.6 | 1.8.2 | 1.3.0 之后无 Breaking Changes，仅新增能力与弃用提示 |
| `@antdv-next/icons` | 1.1.1 | 1.1.2 | 图标包补丁 |
| `@antdv-next/x-markdown` | 0.1.2 | 0.3.0 | 仅 changelog 页面使用，主题 CSS 路径不变 |
| `@antdv-next/auto-import-resolver` | 1.1.0 | 1.2.0 | 当前 vite 配置中未启用，保持对齐 |
| `dayjs` | 1.11.21 | 1.11.23 | antdv-next 1.8 依赖 `^1.11.23`，避免重复实例 |

### 2.2 Vue / Vite 生态

| 包 | 当前 | 目标 | 说明 |
| --- | --- | --- | --- |
| `vue` | 3.5.40 | 3.5.46 | 同 minor 补丁 |
| `vue-router` | 5.2.0 | 5.5.1 | 5.x minor，无破坏性变更 |
| `vue-i18n` | 11.4.8 | 11.4.23 | 补丁 |
| `vue-tsc` | 3.3.9 | 3.3.14 | 补丁 |
| `@vueuse/core` | 14.4.0 | 15.0.0 | 大版本；移除 `templateRef`、旧 timer 选项；`useThrottleFn` trailing 默认值变更 |
| `pinia` | 3.0.4 | 4.1.0 | 大版本；ESM only，`@vue/devtools-api` 需显式安装 |
| `@vue/devtools-api` | 无 | 8.2.1 | 新增直接依赖，满足 Pinia 4 peer |
| `pinia-plugin-persistedstate` | 4.7.1 | 4.7.1 | 已是最新，peer `pinia >=3` 兼容 4 |
| `vite` | 8.2.0 | 8.3.8 | 同 major minor |
| `@vitejs/plugin-vue` | 6.0.8 | 6.0.11 | 补丁 |
| `@vitejs/plugin-vue-jsx` | 5.1.6 | 5.1.6 | 已是最新 |
| `vitest` | 4.1.10 | 5.1.1 | 大版本；本项目仅用默认配置，风险集中在报告格式与 mock 元数据 |
| `@vue/test-utils` | 2.4.11 | 2.6.0 | minor |
| `happy-dom` | 20.11.1 | 21.0.4 | 大版本；`handleDisabledFileLoadingAsSuccess` 配置保留 |
| `@intlify/unplugin-vue-i18n` | 11.2.4 | 11.2.8 | 补丁，peer 支持 Vite 8 |
| `rollup-plugin-visualizer` | 7.0.1 | 7.1.3 | 补丁 |
| `sass` / `sass-embedded` | 1.102.0 / 1.100.0 | 1.108.2 / 1.108.2 | minor |

### 2.3 本次不升级（有上游阻塞）

| 包 | 当前 | 最新 | 原因 |
| --- | --- | --- | --- |
| `typescript` | 6.0.3 | 7.0.2 | `@typescript-eslint/*` 最新 8.73.0 的 peer 仍为 `>=4.8.4 <6.1.0`，`vue-tsc` 也未声明支持 7；升级会同时破坏 lint 与类型检查。6.0.3 已是 6.x 最新 |

> 解除条件：`@typescript-eslint` 发布支持 TS 7 的版本、`vue-tsc` 声明支持后，再单独提交 TS 7 升级。

## 3. 兼容性结论（升级前静态核查）

1. **无 ant-design-vue 残留**：仓库内所有组件 / 类型均从 `antdv-next` 导入。
2. **未命中弃用 API**：没有 `suffixIcon`、`labelAlign: left/right`、`popupClassName`、`styles.popupOverlayInner`、Typography `classes.copy/content` 等调用。
3. **样式覆盖基于稳定选择器**：`src/styles/antdv-next/index.css` 只覆写 `--ant-*` token 与 `.ant-form-item`、`.ant-menu-*`、`.ant-drawer-body`，未依赖 1.7/1.8 清理或变形的内部 DOM。
4. **深层类型导入仍有效**：12 处 `antdv-next/dist/*` 导入（`AliasToken`、`Rule`、`Key`、`MessageInstance` 等）在 1.8.2 仍存在；属于非公开 API，列为技术债。
5. **Vue 生态大版本影响面**：`@vueuse/core` 15 移除的 `templateRef` 与旧 timer 选项仓库未使用；Pinia 4 为 ESM only，Vite/Vitest 均为 ESM，不受影响。

## 4. 实施步骤

1. 按 §2 更新 `frontend/admin/pnpm-workspace.yaml` catalog；`package.json` 增加 `@vue/devtools-api`。
2. `pnpm install`，处理 peer 依赖告警（仅允许与本升级无关的既有告警）。
3. 兼容性修正：
   - [drawer.vue](../frontend/admin/src/core/ui/popup/drawer/drawer.vue)：Drawer 的 `destroyOnClose` 改为 `destroyOnHidden`（1.5.5 起弃用并告警）。
   - [image-upload.vue](../frontend/admin/src/components/upload/src/image-upload.vue)：移除 `preview.afterOpenChange`（`@v-c/image` 1.1.x 已无此配置，关闭态由 `onOpenChange` 覆盖）。
   - 其余按 `typecheck / lint / build / test` 实际报错逐个修复，不做无关重构。
4. 更新本文档“执行结果”章节并改为已落地。

## 5. 验证门禁

| 门禁 | 命令（`frontend/admin/`） | 通过标准 |
| --- | --- | --- |
| 类型检查 | `pnpm typecheck` | 0 error |
| 代码规范 | `pnpm lint` | 0 error（允许既有 warning） |
| 单元测试 | `pnpm test:unit` | 全部通过（基线 51 文件 / 354 用例） |
| 生产构建 | `pnpm build` | 构建成功，产物可生成 |
| 运行时冒烟 | `pnpm dev` + 浏览器 | 登录页正常渲染，无运行时错误（后端未启动的网络错误不计） |

## 6. 风险与回滚

- **主要风险**：antd 上游 6.6→6.7 的样式微调 + 项目自有的菜单 / 抽屉 / 搜索表单 / vxe 表格覆盖，可能出现视觉回归；`useThrottleFn` 默认 trailing 变化可能影响滚动类交互的触发频率。
- **次要风险**：Vitest 5 的报告格式与 mock 行为变化；Pinia 4 的错误提示体系变化。
- **回滚**：`git checkout -- frontend/admin/pnpm-workspace.yaml frontend/admin/package.json` 后 `pnpm install` 即可恢复（锁文件未入库）。源码兼容修正可单独 revert。
- **人工回归重点**：深色侧边栏与菜单折叠、表格分页与下拉浮层、日期选择器、Form 校验、图片上传预览、全局搜索节流。

## 7. 后续项（不在本次范围）

1. 将 12 处 `antdv-next/dist/*` 深层导入逐步替换为公开导出或本地类型定义。
2. `size="middle"` 统一为 `medium`。
3. TypeScript 7 升级（等待 §2.3 的阻塞解除）。

## 8. 执行结果

### 8.1 落地版本

§2.1、§2.2 版本矩阵全部按计划落地；`package.json` 新增 `@vue/devtools-api: catalog:`。`typescript` 保持 `6.0.3`（原因见 §2.3）。

### 8.2 门禁结果

| 门禁 | 结果 | 说明 |
| --- | --- | --- |
| `pnpm typecheck` | 通过 | 0 error |
| `pnpm test:unit` | 通过 | 51 文件 / 354 用例 |
| `pnpm build` | 通过 | Vite 8.3.8，12.61s；antdv-vendor 1959.80 kB（gzip 531.69 kB） |
| 浏览器冒烟 | 通过 | 登录页正常渲染，无运行时异常；仅后端未启动导致的 `/dev-api` 502 |
| `pnpm lint` | 本次改动文件通过 | 仓库存在既有 ESLint / Prettier 问题（见 §8.4），本次未扩大范围修复 |

### 8.3 升级中发现的兼容修正

1. **Drawer 弃用**：`drawer.vue` 的 `destroy-on-close` 改为 `destroy-on-hidden`。
2. **图片预览**：`image-upload.vue` 移除已不存在的 `preview.afterOpenChange`，关闭时的清理逻辑并入 `handleOpenChange`。
3. **VueUse 15**：`useWebSocket` 心跳的 `interval` 被移除，改为 `scheduler: (cb) => useIntervalFn(cb, 10_000)`（`src/utils/message.ts`）。
4. **Vitest 5**：`use-sortable.test.ts` 中嵌套在 `beforeEach` 里的 `vi.mock` 提升到模块顶层，否则 Vitest 5 直接报错。
5. **vue-tsc 3.3.14 模板作用域回归**：`NodeKindPanel.vue` 的自动化动作列表在 `v-for` 内第二个及之后的兄弟节点丢失 `action`/`index` 作用域（联合类型窄化同时失效）。将单条动作编辑器抽取为子组件 `AutomationActionEditor.vue` 后恢复正常，同时消除了模板中的类型断言。

### 8.4 遗留问题

- 仓库既有 ESLint 报错（如 `no-non-null-assertion`、`perfectionist` 排序）与 Prettier 格式问题分布在未改动文件中，属升级前既有状态，本次未处理。
- TypeScript 7 仍受 `@typescript-eslint` / `vue-tsc` 上游限制，未升级。
- 视觉回归仍需在有后端的环境下人工确认：深色侧边栏与菜单折叠、表格分页与浮层、日期选择器、Form 校验、上传预览、工作流自动化面板。

