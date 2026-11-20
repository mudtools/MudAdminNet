# 引擎层上游基线

本目录（`designer/classic/core/`）为 warm-flow 经典设计器的图形引擎层，源码级保留自上游仓库，UI 层（属性面板/选人/工具栏等）按 antdv-next 原生重写，不在本目录内。仿钉钉（MIMIC）已改为 DOM 流程树，不再使用 LogicFlow，也不在本目录内。

- 上游仓库：`D:\Repos\warm-flow`（gitee/dromara warm-flow）
- 基线 commit：`c083ee8b647cf0df090fa4bbbe38c44d6e156b8a`（2026-08-07）
- 上游源目录：`warm-flow-vue-designer/src`

## 文件对应

| 本目录 | 上游 |
| --- | --- |
| `nodes/classics/*.ts` | `components/design/classics/js/*.ts` |
| `tool.ts` | `components/design/common/js/tool.ts` |
| `use-logic-flow-canvas.ts` | `composables/useLogicFlowCanvas.ts` |
| `theme-config.ts` | `config/themeConfig.ts` |
| `init-data/initClassicsData.json` | `components/design/classics/initClassicsData.json` |

## 入仓时的解耦改动（同步上游 diff 时需注意）

- `use-logic-flow-canvas.ts`：`useDark` → `canvas-theme.ts`（去 URL/跨框消息）； `FlowDesignerProps` → 本地 `CanvasHostProps`；抽屉 DOM 检测 `.el-drawer*` → `.ant-drawer-open`； `background` 由 `grid` 下归位到 LogicFlow 顶层选项（上游误置被引擎忽略）。已删除 MIMIC 节点注册、菜单与仿钉钉事件分支。
- `canvas-theme.ts` / `window.d.ts` 为本仓新增，无上游对应。
- 上游纯 vendored 文件（`tool.ts`、`theme-config.ts`、`nodes/classics/*`）首行加 `// @ts-nocheck`：上游为非严格模式 TS（大量隐式 any），不入本仓 typecheck 门禁；其行为由 `__tests__/tool.test.ts` 契约单测锁定。胶水层（`use-logic-flow-canvas.ts`、`canvas-theme.ts`）与单测保持全量类型检查。eslint 对同一批 vendored 文件做目录级 override（见 `eslint.config.mjs`）。

## 契约红线

DefJson/NodeJson/SkipJson 字段、coordinate 字符串格式、ext `[{code,value}]`、 `@@`/`|` 分隔符、nodeRatio/skipCondition 表达式前缀、chartStatusColor 状态色语义不可破坏，详见 `docs/workflow-frontend-migration-plan.md` §4。
