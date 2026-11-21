# 验收清单：工作流前端「钉钉式」流程编辑与预览重构

> 后续变更（2026-11-20）：`CLASSICS` 经典画布已整体移除，清单中「CLASSICS 行为与改造前一致」等条目作废，
> 现行验收口径见 `docs/workflow-remove-classic-designer-plan.md` §4。

## 门禁

- [x] `pnpm lint`：本次改动文件零错误（工作流范围 eslint + prettier 全绿；全局 36 个历史遗留问题均位于未修改文件）
- [x] `pnpm typecheck`：通过
- [x] `pnpm test:unit`：47 files / 326 tests 全绿（工作流 12 files / 77 tests）
- [x] `pnpm build`：通过
- [x] 构建产物中 MIMIC chunk 不含 `@logicflow/*`（其依赖 `app-workflow-components` 亦无）
- [x] `grep -r "logicflow" src/views/workflow/components/designer/mimic` 零命中
- [x] 旧路径 / 旧标识符（`nodes/mimic`、`setupMimicNodeView`、`initMimicData`）零残留

## 功能

- [x] 新增审批节点 ≤ 2 次点击（`InsertLine` 的「＋」→ `AddStepPopover` 选择类型）；新增条件分支 ≤ 2 次点击
- [x] 桌面端属性面板常驻（1280px 起 340px 右栏）且不遮挡流程列（`FlowColumn` 默认 `max-w-[640px]`，顶层条件分支时放宽至 960px）
- [x] MIMIC 无网格 / 缩放 / 调色板（纯 DOM 竖向列表，无 LogicFlow 依赖）
- [x] 同层拖拽排序可用，跨层拖入被禁止（`useSortable` 不配置 `group`，每层独立实例）
- [x] 条件可读、可编辑、可添加「其他情况」（`ConditionEditor`：构建器 / 表达式 / 摘要）
- [x] 保存后重开：结构 / 办理人 / 条件 / 监听器 / 扩展属性完整还原（`parse`↔`serialize` 往返单测锁定）
- [x] 旧 MIMIC 定义可归一化打开；失败有明确诊断（`parseDefinition` + `FlowParseError.issues`，预览/设计均展示错误）
- [x] 预览无需 hover 即可看到状态与审批人（`FlowPreviewList` / `PreviewApprovalCard` 常显状态与办理人）
- [x] 375px 无横向滚动（流程列流式宽度，`max-w-[640px]`；顶层分支桌面端 960px），底部 Sheet 可编辑（`Drawer` bottom 85%）
- [x] 暗黑模式语义 token 正确（统一 `bg-card` / `border-border` / `text-muted-foreground`）
- [x] CLASSICS 编辑与预览行为与改造前一致（`classic/**` 迁移 + 原 `tool` 契约测试 10 项通过）

## 复检（2026-11-20）

- [x] 并行/包含分支保存结构符合后端 `EnsureParallelSplitOnly`（无汇聚网关，分支尾直接到 `end`）
- [x] 串行分支汇聚到 `end` 时无重复 `end` 节点
- [x] 雪花 ID 以字符串回传，保存不丢定义
- [x] 新建流程保存后自动回填 `id` 并同步路由 query
- [x] 发布只读状态、插入分支、初始信息覆盖、票签前缀、条件归一化、`formCustom` 保留等缺陷已修复
- [x] 预览意见/附件展示正确（附件取 `Flow.ext` OSS id）
- [x] 保存失败按节点定位；解析失败可一键重建空白流程
- [x] 超时自动审批二次确认（ADR-05）
- [x] E2E 已复验（2026-11-20）：SQLite + Redis 实例下真实浏览器跑通插入/办理人/分支/保存/刷新持久化/预览/375px/暗黑模式/CLASSICS 画布；Playwright 脚本为临时验证，未入库（见 spec §11）。

## 复检（2026-11-21）：条件分支横向泳道

- [x] 桌面端（≥1024px）顶层条件分支横向泳道，窄屏与嵌套分支纵向降级（`BranchBlock` / `BranchRow` / `PreviewBranchBlock`）。
- [x] bus/stub 连线、前移/后移、分支区独立横向滚动、页面无横向滚动。
- [x] 预览态与设计态同构；暗黑模式列头可读；375px 无横向滚动。
- [x] 单测新增宽屏泳道 / 嵌套纵向 / 预览泳道 3 项，全量 326 通过；方案见 `branch-horizontal-layout.md`。
