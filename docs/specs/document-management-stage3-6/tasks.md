# 文档中心阶段 3–6 任务清单

> 对应 `spec.md`。按顺序执行；每个任务完成后勾选。阶段 3 全绿后才进入阶段 4，依此类推。

## 阶段 3：共享层抽取

- [x] T3.1 调整依赖方向
  - 文件：`frontend/packages/contracts/package.json`、`frontend/packages/foundation/package.json`
  - 变更：contracts 删除 `@mud/foundation`；foundation 增加 `@mud/contracts`；执行 `pnpm install`
  - 验证：`pnpm check:boundaries`

- [x] T3.2 新建 `@mud/contracts/document`
  - 文件：`frontend/packages/contracts/src/document/index.ts`、`frontend/packages/contracts/src/document/model.ts`、`frontend/packages/contracts/package.json`
  - 变更：迁入 admin 文档类型；新增阶段 6 类型；增加 `./document` 导出
  - 验证：`pnpm --dir packages/contracts typecheck`

- [x] T3.3 新建 `@mud/foundation/document`
  - 文件：`frontend/packages/foundation/src/document/{index,file-meta,category-tree,share,constants}.ts`、`package.json`
  - 变更：迁入状态/文件类型/格式化/分类树/分享状态纯逻辑；增加 `./document` 导出
  - 验证：`pnpm --dir packages/foundation typecheck`

- [x] T3.4 新建 `@mud/documents` 包
  - 文件：`frontend/packages/documents/package.json`、`src/index.ts`、`src/api/index.ts`、`src/preview/*`、`src/share/index.ts`
  - 变更：`createDocumentApi(http)`；迁移 renderer、`useDocumentBlob`、`useDocumentDownload`；`buildShareUrl(baseUrl, code)`
  - 验证：`pnpm --dir packages/documents typecheck`

- [x] T3.5 新增 `@mud/ui/document-preview`
  - 文件：`frontend/packages/ui/src/ui/business/document-preview/{index.ts,document-preview.vue}`、`frontend/packages/ui/package.json`
  - 变更：antdv 预览壳；增加 `./business/document-preview` 导出与 `@mud/documents` 依赖
  - 验证：`pnpm --dir packages/ui typecheck`

- [x] T3.6 admin API 迁移
  - 文件：`frontend/admin/src/api/document/model.d.ts`、`frontend/admin/src/api/document/index.ts`
  - 变更：model 改为 re-export；index 改为 `createDocumentApi(runtime.http)` 薄导出
  - 验证：`pnpm --dir admin typecheck`

- [x] T3.7 admin 视图逻辑迁移
  - 文件：`frontend/admin/src/views/document/shared.ts`、`frontend/admin/src/views/document/use-document-categories.ts`
  - 变更：shared re-export foundation；保留 `buildShareUrl`（注入 base）与 `errorMessage`；分类树用 foundation
  - 验证：`pnpm --dir admin typecheck`

- [x] T3.8 admin 预览迁移
  - 文件：`frontend/admin/src/components/office-preview/index.vue`、`document-preview-modal.vue`、`share-preview-modal.vue`；删除 `use-document-*.ts` 与 `renderers/*`
  - 变更：改用 `@mud/documents/preview` + `@mud/ui/document-preview`
  - 验证：`pnpm --dir admin test:unit`

- [x] T3.9 阶段 3 测试
  - 文件：foundation/document、documents/share、documents/preview 的 `__tests__`
  - 变更：新增/更新单测
  - 验证：`pnpm check:boundaries && pnpm typecheck && pnpm test:unit`

## 阶段 4：业务 PC 文档中心

- [x] T4.1 业务端 API 与依赖
  - 文件：`frontend/home/src/api/document.ts`、`frontend/home/package.json`
  - 变更：`createDocumentApi(runtime.http)`；增加 `@mud/documents`
  - 验证：`pnpm --dir home typecheck`

- [x] T4.2 通用浏览组件
  - 文件：`frontend/home/src/views/document/components/document-browser.vue`
  - 变更：列表/卡片、搜索、上传、预览、下载、分享、编辑、分页；`scope` 驱动
  - 验证：单测 + 手工

- [x] T4.3 预览/分享弹窗
  - 文件：`frontend/home/src/views/document/components/{document-preview-modal,document-share-modal}.vue`
  - 变更：`@mud/ui/document-preview`；分享链接 `buildShareUrl`
  - 验证：单测

- [x] T4.4 五个业务页面
  - 文件：`frontend/home/src/views/document/{list,shared,recent,favorite}/index.vue`、`recycle/index.vue`
  - 变更：挂载 `DocumentBrowser`；回收站操作
  - 验证：`pnpm --dir home test:unit`

- [x] T4.5 biz 菜单种子
  - 文件：`backend/modules/MudAdmin.Modules.DocumentLibrary/Install/DocumentLibraryInstallSeedContributor.cs`
  - 变更：根 `1761400000000021000` + 子菜单 `2101–2105`，`Domain=BizDomain`，仅我的文档 `Mobile=true`
  - 验证：后端 ArchTests/UnitTests

- [x] T4.6 阶段 4 测试
  - 文件：`frontend/home/src/views/document/__tests__/document-browser.test.ts`
  - 变更：scope、按钮态、回收站恢复
  - 验证：`pnpm --dir home typecheck && pnpm --dir home test:unit`

## 阶段 5：移动端

- [x] T5.1 APP API 与依赖
  - 文件：`frontend/app/src/api/documents.ts`、`frontend/app/package.json`
  - 变更：`createDocumentApi(runtime.http)`；增加 `@mud/documents`
  - 验证：`pnpm --dir app typecheck`

- [x] T5.2 APP 路由
  - 文件：`frontend/app/src/router/index.ts`
  - 变更：新增 `documents`、`documents/recycle`、`documents/:id`
  - 验证：`pnpm --dir app test:unit`

- [x] T5.3 APP 视图
  - 文件：`frontend/app/src/views/documents/{DocumentListView,DocumentDetailView,DocumentRecycleView}.vue`、`components/vant-preview.vue`
  - 变更：Vant 壳 + 共享预览；降级下载
  - 验证：`pnpm --dir app test:unit`

- [x] T5.4 入口映射
  - 文件：`frontend/app/src/workspace/entries.ts`、`frontend/app/src/__tests__/workspace-entries.test.ts`
  - 变更：`'document/list/index' -> documents`
  - 验证：`pnpm --dir app test:unit`

- [x] T5.5 边界与冒烟
  - 验证：`pnpm check:boundaries`；H5 手工路径

## 阶段 6：运营增强

- [x] T6.1 访问日志后端
  - 文件：`Dtos/DocumentDtos.cs`、`Application/DocumentQueries.cs`、`Application/Ports/IDocumentPorts.cs`、`Persistence/DocumentRepositories.cs`、`ReadModels/DocumentQueryHandlers.cs`、`Controllers/DocumentController.cs`、`Persistence/DocumentLibraryEntityMappings.cs`
  - 变更：DTO/查询/仓储/处理器/端点/索引
  - 验证：DocumentLibrary.Tests

- [x] T6.2 访问日志导出
  - 文件：`Controllers/DocumentController.cs`、`MudAdmin.Modules.DocumentLibrary.csproj`（如缺引用）
  - 变更：`GET document/access-log/export` 使用 `IExcelExporter`
  - 验证：单元/接口冒烟

- [x] T6.3 报表范围与趋势
  - 文件：`Dtos/DocumentDtos.cs`、`Application/DocumentQueries.cs`、`ReadModels/DocumentQueryHandlers.cs`、`Controllers/DocumentController.cs`
  - 变更：`beginTime/endTime`、`UploadCount/AccessCount`、趋势端点
  - 验证：DocumentLibrary.Tests

- [x] T6.4 报表导出
  - 文件：`Controllers/DocumentController.cs`
  - 变更：by-type/by-category Excel 导出
  - 验证：接口冒烟

- [x] T6.5 分享续期/重生成
  - 文件：`Domain/DocumentShare.cs`、`Persistence/DocumentRepositories.cs`、`Application/DocumentCommands.cs`、`Application/DocumentCommandHandlers.cs`、`Controllers/DocumentController.cs`、`Install/DocumentLibraryInstallSeedContributor.cs`
  - 变更：`Renew`、仓储字段、命令/端点、权限种子
  - 验证：DocumentLibrary.Tests

- [x] T6.6 收藏与最近访问后端
  - 文件：`Domain/DocumentFavorite.cs`、`Persistence/DocumentLibraryEntityMappings.cs`、`Application/Ports/IDocumentPorts.cs`、`Persistence/DocumentRepositories.cs`、`Application/DocumentCommands.cs`、`Application/DocumentCommandHandlers.cs`、`Application/DocumentQueries.cs`、`ReadModels/DocumentQueryHandlers.cs`、`Controllers/DocumentController.cs`
  - 变更：实体/映射/仓储/命令/查询/scope
  - 验证：DocumentLibrary.Tests

- [x] T6.7 分享/报表/日志管理端页面
  - 文件：`frontend/admin/src/views/document/access-log/index.vue`、`report/index.vue`、`share/index.vue`
  - 变更：访问日志页、报表范围/趋势/导出、分享续期与重生成
  - 验证：`pnpm --dir admin test:unit`

- [x] T6.8 知识库阻断深链
  - 文件：`frontend/admin/src/views/document/recycle/index.vue`
  - 变更：错误弹窗追加跳转按钮
  - 验证：单测/手工

- [x] T6.9 契约基线
  - 文件：`backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json`、黄金报文
  - 变更：`MUDADMIN_CONTRACT_UPDATE=1` 重生成并审查 diff
  - 验证：`dotnet test tests/MudAdmin.ContractTests`

- [x] T6.10 全量门禁
  - 命令：
    ```powershell
    cd backend
    dotnet build MudAdmin.slnx
    dotnet test tests/MudAdmin.ArchTests
    dotnet test tests/MudAdmin.ContractTests
    dotnet test tests/MudAdmin.UnitTests
    dotnet test tests/MudAdmin.Modules.DocumentLibrary.Tests
    dotnet test tests/MudAdmin.Modules.Demo.Tests
    dotnet test tests/MudAdmin.Modules.Workflow.Tests
    ```
    ```powershell
    cd frontend
    pnpm check:boundaries
    pnpm typecheck
    pnpm test:unit
    ```
  - 变更：修复所有失败
  - 验证：全绿

## 审批点

- 阶段 3 完成后：确认共享包导出与 admin 构建无回归。
- 阶段 4/5 完成后：确认业务端与 APP 入口/菜单可用。
- 阶段 6 完成后：确认契约基线与全量测试。
