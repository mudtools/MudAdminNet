# 文档中心阶段 3–6 实施方案（Spec）

> 来源：`docs/document-management-remediation-plan.md` §3–§5。
> 前置状态：阶段 1–2 已提交（`5d336fd1`），后端门禁与 admin 门禁全绿。
> 约束：项目未发布，一次性重构，不保留兼容层；注释/日志/错误文案中文；不改无关 warning；共享包禁止 `import.meta.env`、`@/` 别名与 UI 运行时。

## 1. 目标与范围

| 阶段 | 目标 | 退出标准 |
| --- | --- | --- |
| 3 | 抽取 `@mud/contracts/document`、`@mud/foundation/document`、新增 `@mud/documents`、PC 预览壳 `@mud/ui/document-preview`，admin 迁移并删除重复实现 | `pnpm check:boundaries`、三端 `typecheck`、相关单测通过；admin 不再持有文档类型/纯逻辑/预览 renderer 副本 |
| 4 | 业务 PC（`frontend/home`）文档中心：我的文档、共享给我、最近访问、我的收藏、我的回收站 | 业务端可完成上传/预览/下载/分享/编辑元数据/回收站恢复，无需跳管理端 |
| 5 | 移动端（`frontend/app`）文档模块：列表/详情/回收站、入口映射、Vant 壳 + 共享预览 | H5 冒烟通过；入口宫格出现“我的文档”；不打包 PC UI 依赖 |
| 6 | 运营增强：访问日志、报表时间范围/趋势/导出、分享续期与重生成、收藏/最近访问后端、知识库阻断深链 | P2 清单逐项核销；后端 Arch/Contract/Unit/Document 测试与前端门禁通过 |

非目标：不引入搜索引擎/向量检索；不改知识库模块表结构；不做历史数据迁移；不移除管理端现有治理页面。

## 2. 阶段 3：共享层抽取

### 2.1 依赖方向调整（必须先行）

- `frontend/packages/contracts/package.json`：删除未使用的 `@mud/foundation` 依赖（已确认 `packages/contracts/src` 无引用）。
- `frontend/packages/foundation/package.json`：新增 `"@mud/contracts": "workspace:*"`。
- 原因：`foundation/document` 需要复用契约类型；若保留 contracts→foundation 会形成 workspace 环，`check-boundaries` 的环检测会失败。
- 执行 `pnpm install` 重新链接 workspace。

### 2.2 `@mud/contracts/document`

新增文件：

- `frontend/packages/contracts/src/document/index.ts`
- `frontend/packages/contracts/src/document/model.ts`

内容：把 `frontend/admin/src/api/document/model.d.ts` 全量迁入，改为本地定义分页类型，避免依赖应用 `@/api/common`：

```ts
export interface DocumentPageQueryBase {
  isAsc?: string;
  orderByColumn?: string;
  pageNum?: number;
  pageSize?: number;
  [key: string]: any;
}
export interface DocumentPageResult<T> {
  rows: T[];
  total: number;
}
```

全部既有类型原样保留，并新增阶段 6 类型：

- `DocumentScope = 'all' | 'favorite' | 'mine' | 'recent' | 'shared'`
- `DocumentAccessLogItem`、`DocumentAccessLogQuery`
- `DocumentTrendItem { date: string; uploadCount: number; accessCount: number }`
- `DocumentShareRenewPayload { version: number; expireTime?: string | null; expireDays?: number | null; maxVisit?: string | null; regenerateCode?: boolean }`
- `DocumentReportQuery { beginTime?: string; endTime?: string }`
- `DocumentReportOverview` 增加 `uploadCount: number; accessCount: number`
- `DocumentItem` 增加 `favorite?: boolean`

`frontend/packages/contracts/package.json` 增加导出：

```json
"./document": {
  "types": "./src/document/index.ts",
  "default": "./src/document/index.ts"
}
```

### 2.3 `@mud/foundation/document`

新增文件：

- `frontend/packages/foundation/src/document/index.ts`
- `frontend/packages/foundation/src/document/file-meta.ts`
- `frontend/packages/foundation/src/document/category-tree.ts`
- `frontend/packages/foundation/src/document/share.ts`
- `frontend/packages/foundation/src/document/constants.ts`

从 `frontend/admin/src/views/document/shared.ts` 迁入以下纯逻辑（签名保持不变，类型改为 `import type ... from '@mud/contracts/document'`）：

- `documentStatusMeta`、`documentStatusTag`
- `documentFileTypeMeta`
- `formatFileSize`
- `documentDownloadName`
- `documentPreviewHeaderInfo`
- `buildCategoryTree`、`flattenCategories`、`excludeCategorySubtree`、`categorySelectOptions`、`uniqueStrings`
- `getShareState`、`shareStatusMeta`、`maskShareCode`

`constants.ts`：

```ts
export const DEFAULT_BATCH_OPERATION_MAX_COUNT = 50;
export const DEFAULT_BATCH_DOWNLOAD_MAX_BYTES = 200 * 1024 * 1024;
export const DEFAULT_PREVIEW_MAX_BYTES = 50 * 1024 * 1024;
export const TEXT_PREVIEW_EXTENSIONS = new Set([
  'csv', 'json', 'log', 'markdown', 'md', 'txt', 'xml',
]);
```

`package.json` 增加导出：

```json
"./document": {
  "types": "./src/document/index.ts",
  "default": "./src/document/index.ts"
}
```

`buildShareUrl` 不放入 foundation（禁止读取环境）；改由 `@mud/documents/share` 接收 `baseUrl` 参数。

### 2.4 新增 `@mud/documents`

目录：`frontend/packages/documents`

- `package.json`
  - name `@mud/documents`，private，type module
  - scripts：`typecheck`、`test:unit`
  - exports：
    - `.` → `./src/index.ts`
    - `./api` → `./src/api/index.ts`
    - `./preview` → `./src/preview/index.ts`
    - `./share` → `./src/share/index.ts`
  - dependencies：`@mud/contracts`、`@mud/foundation`、`vue`、`@vue-office/docx`、`@vue-office/excel`、`@vue-office/pdf`、`@file-viewer/pptx`
  - devDependencies：`@vben/tsconfig`、`typescript`、`vite`、`vitest`、`vue-tsc`、`happy-dom`
- `frontend/packages/documents/src/index.ts`：re-export `./api`、`./preview`、`./share`
- `frontend/packages/documents/src/api/index.ts`
  - `import type { AlovaInstanceType } from '@mud/contracts/http'`
  - `export function createDocumentApi(http: AlovaInstanceType) { ... }`
  - 方法名与 `frontend/admin/src/api/document/index.ts` 完全一致（`documentList`、`documentUpload`、`documentPreview`、`documentPublicShareResolve`、`documentRecyclePurge`、`documentReportOverview` 等），全部改用 `http`。
  - 新增方法：`documentAccessLogList`、`documentAccessLogExport`、`documentReportTrend`、`documentShareRenew`、`documentFavoriteAdd`、`documentFavoriteRemove`、`documentReportByTypeExport`、`documentReportByCategoryExport`。
  - `blobRequestConfig`、`ContentTypeEnum` 从 `@mud/contracts/http` 获取（`ContentTypeEnum` 已导出）。
- `frontend/packages/documents/src/preview/index.ts`
  - `resolveDocumentPreviewKind(fileName?, fileSuffix?)`：从 admin `office-preview/index.vue` 的 `suffix/previewKind` 逻辑迁入，返回 `'docx' | 'excel' | 'legacy-excel' | 'pdf' | 'pptx' | 'text' | 'unsupported'`。
  - `useDocumentBlob(options)`：从 `admin/src/components/office-preview/use-document-blob.ts` 迁入，改为注入：
    ```ts
    interface UseDocumentBlobOptions {
      api: Pick<DocumentApi,'documentPreview'|'documentRecyclePreview'|'documentPublicShareContent'>;
      documentId?: MaybeRefOrGetter<string | undefined>;
      shareCode?: MaybeRefOrGetter<string | undefined>;
      password?: MaybeRefOrGetter<string | null | undefined>;
      recycled?: MaybeRefOrGetter<boolean>;
      enabled?: MaybeRefOrGetter<boolean>;
    }
    ```
  - `useDocumentDownload(options)`：从 admin `use-document-download.ts` 迁入，改为注入 `api`、`save(blob, fileName)`、`notifyError(message)`，移除 `window.message` 与 `@/utils/download` 依赖。
  - 迁移 renderer：`src/preview/renderers/{docx,excel,pdf,pptx,text}.vue`，内容与 admin 现有 renderer 一致（它们只依赖 vue + 第三方渲染库）。
  - `DocumentPreviewContent.vue`：从 admin `office-preview/index.vue` 迁入，去掉 antdv `Alert/Button/Spin`，改用语义化容器与插槽：
    - props 同上 + `api`
    - 通过 `useDocumentBlob` 加载 blob
    - 对外暴露 `status`（`loading | ready | error | unsupported | too-large | legacy-excel`）与 `retry()`，供 PC/Vant 壳渲染提示与重试。
    - 简化实现：仍可在共享包内用普通 `div` 渲染错误/加载文案，避免 UI 依赖。
- `frontend/packages/documents/src/share/index.ts`
  - `normalizeShareBaseUrl(baseUrl: string)`：空值回退 `/`，确保末尾 `/`。
  - `buildShareUrl(baseUrl: string, code: string)`：`${normalize(baseUrl)}s/${encodeURIComponent(code)}`；不读取 `window`/`import.meta.env`。
  - `shareStateLabel` 等如需展示由 foundation 提供。

### 2.5 `@mud/ui/document-preview`

新增：

- `frontend/packages/ui/src/ui/business/document-preview/index.ts`
- `frontend/packages/ui/src/ui/business/document-preview/document-preview.vue`

`document-preview.vue`：antdv 壳，props：

```ts
{
  api: DocumentApi;
  documentId?: string;
  fileName?: string;
  fileSize?: number | string;
  fileSuffix?: string;
  password?: string | null;
  recycled?: boolean;
  shareCode?: string;
}
```

使用 `DocumentPreviewContent` + `Alert`（legacy/unsupported/too-large/error）+ `Spin` + 重试按钮；样式类 `document-preview-content` 的全局样式保留在 admin 侧（或移到组件内 `<style>`）。

`frontend/packages/ui/package.json`：
- 增加 `@mud/documents`: `workspace:*`
- 增加导出 `"./business/document-preview"`。

### 2.6 管理端迁移（删除重复副本）

- `frontend/admin/src/api/document/model.d.ts` → 内容改为 `export * from '@mud/contracts/document';`（保留文件以免改 20+ 导入；禁止再定义类型）。
- `frontend/admin/src/api/document/index.ts` → 改为：
  ```ts
  import { createDocumentApi } from '@mud/documents/api';
  import { runtime } from '@/runtime';
  const api = createDocumentApi(runtime.http);
  export const documentList = api.documentList;
  // ...逐个导出，保持既有函数名
  ```
- `frontend/admin/src/views/document/shared.ts` → 改为：
  ```ts
  export * from '@mud/foundation/document';
  import { buildShareUrl as build } from '@mud/documents/share';
  export function buildShareUrl(code: string) {
    return build(import.meta.env.VITE_BASE || '/', code);
  }
  export function errorMessage(error: unknown, fallback: string) { ... }
  ```
- `frontend/admin/src/components/office-preview/`
  - `index.vue` → 薄壳：`DocumentPreviewContent`（来自 `@mud/documents/preview`）+ antdv Alert/Spin/Button；保留 `document-preview-content` 样式。
  - 删除 `use-document-blob.ts`、`use-document-download.ts`、`renderers/*`。
  - 两个弹窗（`document-preview-modal.vue`、`share-preview-modal.vue`）改为从 `@mud/documents/preview` 取 `useDocumentDownload`，注入 `api`、`downloadFileFromBlob`、`message.error`。
- `use-document-categories.ts`：树构建改用 `@mud/foundation/document` 的 `buildCategoryTree`；状态实例仍按端创建（不改单例）。
- 删除 admin 内重复状态/类型/分享状态定义，仅保留 re-export。

### 2.7 阶段 3 测试

- 新增 `frontend/packages/foundation/src/document/__tests__/document.test.ts`：状态 meta、文件类型、`formatFileSize`、分类树、分享状态。
- 新增 `frontend/packages/documents/src/share/__tests__/share.test.ts`：`buildShareUrl` 基址归一化与编码。
- 新增 `frontend/packages/documents/src/preview/__tests__/preview-kind.test.ts`。
- 更新 admin `shared.test.ts` 导入路径断言；更新 `office-preview.test.ts` 适配新壳。
- 验证：`pnpm check:boundaries && pnpm typecheck && pnpm test:unit`（或分端执行）。

## 3. 阶段 4：业务 PC 文档中心

### 3.1 页面与路由

业务端动态菜单通过 `frontend/home/src/router/access.ts` 的 `localPages = import.meta.glob('../views/**/*.vue')` 自动注册，无需改 `sharedPages`。

新增文件：

- `frontend/home/src/views/document/components/document-browser.vue`：列表/卡片、搜索、上传、预览、下载、分享、编辑、分页；props `scope: DocumentScope`、`title: string`。
- `frontend/home/src/views/document/components/document-preview-modal.vue`：基于 `@mud/ui/document-preview` 的弹窗。
- `frontend/home/src/views/document/components/document-share-modal.vue`：创建分享并展示 `buildShareUrl(runtime.baseUrl, code)`。
- `frontend/home/src/views/document/list/index.vue`：`scope="mine"`。
- `frontend/home/src/views/document/shared/index.vue`：`scope="shared"`。
- `frontend/home/src/views/document/recent/index.vue`：`scope="recent"`。
- `frontend/home/src/views/document/favorite/index.vue`：`scope="favorite"`。
- `frontend/home/src/views/document/recycle/index.vue`：回收站列表、恢复、彻底删除、清空、保留天数提示。

API：`frontend/home/src/api/document.ts`：

```ts
import { createDocumentApi } from '@mud/documents/api';
import { runtime } from '@/runtime';
export const documentApi = createDocumentApi(runtime.http);
```

依赖：`frontend/home/package.json` 增加 `@mud/documents`: `workspace:*`。

行为要求：

- 列表请求统一 `documentList({ scope, ...query })`；后端 `scope` 见 5.6。
- 预览弹窗根据 `allowedActions.includes('download')` 决定是否显示下载。
- 上传前用 `documentPolicy()` 校验扩展名与大小；展示上传进度（`FormData` 走 alova 时用 `onUploadProgress`，若运行时不支持则显示 loading + 失败重试）。
- 分享仅对 `allowedActions.includes('share')` 的文档显示。
- 回收站恢复后刷新列表并提示；彻底删除错误含知识库引用时展示深链按钮。

### 3.2 菜单与种子（后端）

修改 `backend/modules/MudAdmin.Modules.DocumentLibrary/Install/DocumentLibraryInstallSeedContributor.cs` 的 `BuildMenus()`：

- 根：`1761400000000021000`，名称“文档中心”，`Path="document"`，`Domain=MenuSeed.BizDomain`，图标 `mdi:file-document-multiple-outline`，Order 9。
- 子菜单（`Domain=MenuSeed.BizDomain`）：
  - `1761400000000021101` 我的文档，Path `mine`，Component `document/list/index`，Perms `document:list`，Mobile=true，Order 1
  - `1761400000000021102` 共享给我，Path `shared`，Component `document/shared/index`，Perms `document:list`，Order 2
  - `1761400000000021103` 最近访问，Path `recent`，Component `document/recent/index`，Perms `document:list`，Order 3
  - `1761400000000021104` 我的收藏，Path `favorite`，Component `document/favorite/index`，Perms `document:list`，Order 4
  - `1761400000000021105` 我的回收站，Path `recycle`，Component `document/recycle/index`，Perms `document:recycle:list`，Order 5
- 仍在 `DocumentLibrary` 的 ID 段内（`1761400000000020000` 起），`SeedAsync` 无需额外逻辑。

### 3.3 阶段 4 测试

- `frontend/home/src/views/document/__tests__/document-browser.test.ts`：scope 参数、按钮按 `allowedActions`、回收站恢复调用。
- 后端种子测试：现有 Install 测试若断言菜单数量，需要同步；新增断言 biz 菜单 domain/mobile。
- 验证：`pnpm --dir home typecheck`、`pnpm --dir home test:unit`、后端 ArchTests。

## 4. 阶段 5：移动端文档模块

### 4.1 路由与视图

修改 `frontend/app/src/router/index.ts`，在 `/` 的 `MobileLayout` children 中新增（顺序：`documents/recycle` 在 `documents/:id` 之前）：

- `documents` → `@/views/documents/DocumentListView.vue`，`meta.title='文档'`
- `documents/recycle` → `@/views/documents/DocumentRecycleView.vue`，`meta.title='我的回收站'`
- `documents/:id` → `@/views/documents/DocumentDetailView.vue`，`meta.title='文档详情'`

新增：

- `frontend/app/src/api/documents.ts`：`createDocumentApi(runtime.http)` 或 `mobileApi` 包装（直接用 `runtime.http`）。
- `frontend/app/src/views/documents/DocumentListView.vue`
  - Vant `NavBar`、`Search`、`PullRefresh`、`List`、`FloatingBubble`（上传）
  - 列表展示名称/大小/状态标签；点击进详情；长按/动作菜单分享、收藏。
  - 上传：`<input type=file>` + `documentPolicy` 预检；原生端可用 Capacitor 文件选择（现有依赖无 file-picker，先使用 H5 input）。
- `frontend/app/src/views/documents/DocumentDetailView.vue`
  - 展示元数据、预览（Vant 全屏 `Popup` + `@mud/documents/preview` 的 `DocumentPreviewContent` 或直接 renderer）、下载、分享/复制链接、收藏。
- `frontend/app/src/views/documents/DocumentRecycleView.vue`：列表、恢复、彻底删除、保留天数提示。
- `frontend/app/src/views/documents/components/vant-preview.vue`：Vant 壳，处理 `unsupported/too-large/legacy-excel` 降级为下载。

依赖：`frontend/app/package.json` 增加 `@mud/documents`: `workspace:*`。

### 4.2 入口映射

修改 `frontend/app/src/workspace/entries.ts` 的 `ENTRY_DEFINITIONS`：

```ts
'document/list/index': {
  color: '#1989fa',
  icon: 'description-o',
  routeName: 'documents',
},
```

更新 `frontend/app/src/__tests__/workspace-entries.test.ts`：新增该映射与 mobile=false 过滤用例。

### 4.3 阶段 5 测试

- `pnpm --dir app typecheck`、`pnpm --dir app test:unit`
- `pnpm check:boundaries` 确认 APP 未引入 `@mud/ui`/`@mud/shell`/antdv。
- 人工：H5 登录 → 首页宫格“我的文档” → 列表 → 详情预览 → 分享链接 → 回收站恢复。

## 5. 阶段 6：运营增强

### 5.1 访问日志（后端）

修改：

- `Dtos/DocumentDtos.cs`
  - 新增 `DocumentAccessLogVo`：`Id, DocumentId, DocumentName, FileSuffix, Action, UserId, UserName, Ip, UserAgent, CreateTime`
  - 新增 `DocumentAccessLogPageQuery : PageQuery`：`DocumentId, UserId, Action, BeginTime, EndTime`
- `Application/DocumentQueries.cs`
  - `GetDocumentAccessLogPageQuery(DocumentAccessLogPageQuery Page) : IQuery<PageResult<DocumentAccessLogVo>>`
- `Application/Ports/IDocumentPorts.cs` + `Persistence/DocumentRepositories.cs`
  - `IDocumentAccessLogRepository` 增加：
    ```csharp
    Task<(IReadOnlyList<DocumentAccessLog> Rows, int Total)> PageAsync(
        IReadOnlyCollection<long> visibleDocumentIds, int pageNum, int pageSize,
        long? documentId, long? userId, string? action, DateTime? beginUtc, DateTime? endUtc,
        CancellationToken ct = default);
    ```
  - 实现：`visibleDocumentIds` 为空直接返回空；过滤 `DocumentId`、`UserId`、`Action`、`CreateTime` 范围；按 `CreateTime desc, Id desc` 分页。
- `ReadModels/DocumentQueryHandlers.cs`
  - `GetDocumentAccessLogPageQueryHandler`：`DocumentReadGuard.RequireUser` → `ApplyVisibilityAsync(View)` 取可见 ID → 分页 → join `Document` 取名称/后缀；`UserName` 用 `[Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]` 自动翻译。
- `Controllers/DocumentController.cs`
  - `GET document/access-log/list`，`[RequirePermission("document:access-log:list")]`，`[OperLog("查询文档访问日志", Query, ...)]`。
- `Persistence/DocumentLibraryEntityMappings.cs`
  - `DocumentAccessLog` 增加 `a.Index("idx_document_access_log_user", "user_id,create_time");`

### 5.2 访问日志导出

- `DocumentController` 新增 `GET document/access-log/export`（同样权限），复用同一查询（最多 10000 行），注入 `IExcelExporter`：
  ```csharp
  var bytes = await exporter.ExportAsync(rows, "文档访问日志", "document-access-log");
  return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "document-access-log.xlsx");
  ```
- 若 `IExcelExporter` 所在程序集不被模块引用，则在 `MudAdmin.Modules.DocumentLibrary.csproj` 增加对 `MudAdmin.Documents` 的项目引用（先检查现有引用；ArchTests 允许模块依赖 Documents 框架库）。

### 5.3 报表时间范围与趋势

- `Dtos/DocumentDtos.cs`
  - `DocumentReportQuery`：`DateTime? BeginTime, DateTime? EndTime`
  - `DocumentOverviewVo` 增加 `UploadCount`、`AccessCount`（范围口径）
  - 新增 `DocumentTrendPointVo { DateTime Date; int UploadCount; int AccessCount; }`
- `Application/DocumentQueries.cs`
  - `GetDocumentOverviewQuery(DocumentReportQuery Range)`
  - `GetDocumentByTypeQuery(DocumentReportQuery Range)`
  - `GetDocumentByCategoryQuery(DocumentReportQuery Range)`
  - 新增 `GetDocumentTrendQuery(DocumentReportQuery Range) : IQuery<IReadOnlyList<DocumentTrendPointVo>>`
- 口径：
  - `beginTime/endTime` 为空时默认近 7 天（UTC+8 自然日，`DocumentReportClock` 扩展 `Utc8DayStart`）。
  - by-type/by-category 按 `Document.CreateTime` 落在范围内过滤。
  - overview 原有 `TodayUploadCount/TodayAccessCount` 保留；新增 `UploadCount/AccessCount` 按范围统计。
  - trend 按天补齐缺失日期，上传取 `Document.CreateTime`，访问取 `DocumentAccessLog.CreateTime`。
- `DocumentController`：
  - 现有 `report/overview`、`report/by-type`、`report/by-category` 增加 `[FromQuery] DocumentReportQuery range`
  - 新增 `GET document/report/trend`
  - 新增 `GET document/report/by-type/export`、`GET document/report/by-category/export`（Excel）

### 5.4 分享续期/重生成

- `Domain/DocumentShare.cs` 增加：
  ```csharp
  public void Renew(DateTime expireTimeUtc, long? maxVisit, bool regenerateCode, DateTime nowUtc)
  ```
  校验：未取消、`expireTimeUtc > nowUtc`、`maxVisit is null or > 0`；更新 `ExpireTime`、`MaxVisit`，`regenerateCode` 时替换 `ShareCode`。
- `Persistence/DocumentRepositories.cs` 的 `DocumentShareRepository.UpdateAsync` 补充 `ShareCode`、`ExpireTime`、`MaxVisit` 字段更新。
- `Application/DocumentCommands.cs` + `DocumentCommandHandlers.cs`
  - `RenewDocumentShareCommand(long Id, DocumentShareRenewBo Body)`；处理器校验文档可见/所有者或 `document:share:renew` 权限、分享未取消，调用 `Renew`，返回 `DocumentShareCreatedVo`。
  - `DocumentShareRenewBo { int Version; DateTime? ExpireTime; int? ExpireDays; long? MaxVisit; bool RegenerateCode; }`
- `Controllers/DocumentController.cs`
  - `POST document/share/{id}/renew`，`[RequirePermission("document:share:renew")]`。
- 种子：分享菜单下新增按钮 `1761400000000020603` “续期/重生成” `document:share:renew`。
- 前端 `frontend/admin/src/views/document/share/index.vue`：行操作增加“延期”“重生成链接”；调用后刷新并提示新链接。

### 5.5 收藏与最近访问（后端 + 业务端）

- 新实体 `Domain/DocumentFavorite.cs`：
  ```csharp
  public sealed class DocumentFavorite : EntityBase {
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public long UserId { get; set; }
    public DateTime CreateTime { get; set; }
  }
  ```
- `Persistence/DocumentLibraryEntityMappings.cs`：映射 `document_favorite`，唯一键 `uk_document_favorite (document_id,user_id)`，索引 `idx_document_favorite_user (user_id)`。
- `Application/Ports/IDocumentPorts.cs`
  - `IDocumentFavoriteRepository`：`AddAsync`、`RemoveAsync`、`ExistsAsync`、`ListDocumentIdsAsync(userId, take)`。
  - `IDocumentAccessLogRepository` 增加 `ListRecentDocumentIdsAsync(long userId, int take, CancellationToken)`（按 `CreateTime desc` 去重）。
- `Persistence/DocumentRepositories.cs`：实现 `DocumentFavoriteRepository`，并把 `PurgeAsync` 增加 `fsql.Delete<DocumentFavorite>().Where(a => a.DocumentId == document.Id)`。
- 命令：`AddDocumentFavoriteCommand(long DocumentId)`、`RemoveDocumentFavoriteCommand(long DocumentId)`；处理器先 `CheckAsync(user, id, View)`，再插入/删除。
- 查询：`DocumentPageQuery` 增加 `string? Scope`（`all/mine/shared/recent/favorite`）；`GetDocumentPageQueryHandler` 中：
  - `mine`：`select.Where(a => a.OwnerId == user.UserId)`
  - `shared`：`select.Where(a => a.OwnerId != user.UserId)`
  - `favorite`：取收藏 ID，过滤并保持收藏时间倒序
  - `recent`：取最近访问 ID（最多 200），过滤并保持最近顺序
  - 行投影增加 `Favorite`：每页一次 `ListDocumentIdsAsync` 后回填。
- Controller：
  - `POST document/{id}/favorite`、`DELETE document/{id}/favorite`，权限 `document:list`。
  - `GET document/list` 已支持 `Scope`（模型绑定）。
- 业务端页面使用 `scope` 参数；文档卡片/列表显示收藏星标并可切换。

### 5.6 知识库引用深链（管理端）

- 检查 `PurgeDocumentsCommandHandler`/知识库守卫的异常文案，保留“被知识库引用”原因。
- `frontend/admin/src/views/document/recycle/index.vue`：批量彻底删除失败时，若错误信息包含“知识库”，在 `Modal.error` 中追加“前往知识库移除引用”按钮：
  - `router.push({ path: '/system/ai-knowledge', query: { documentId } })`（若目标路由不存在则仅展示文案）。
- 不新增后端字段，不直接写 AI 表。

### 5.7 管理端访问日志页与报表增强

- `frontend/admin/src/views/document/access-log/index.vue`
  - 搜索区：文档名称/ID、操作人、动作（Preview/Download/SharePreview/ShareDownload）、时间范围。
  - 表格：时间、文档、动作、操作人、IP、User-Agent（截断）。
  - 导出按钮调用 `documentAccessLogExport`。
  - 权限码 `document:access-log:list`。
- `frontend/admin/src/views/document/report/index.vue`
  - 时间范围 Segmented：今日/近 7 天/近 30 天/自定义（`RangePicker`）。
  - 新增访问趋势 `BaseChart`（折线/柱状）。
  - 新增类型/分类导出按钮。
  - 指标卡增加“区间上传”“区间访问”。
- 菜单种子：根下新增 `1761400000000020008` “访问日志”，Component `document/access-log/index`，Perms `document:access-log:list`，图标 `mdi:history`。

### 5.8 阶段 6 契约与测试

后端测试（`backend/tests/MudAdmin.Modules.DocumentLibrary.Tests`）：

- 访问日志：按文档/用户/动作/时间过滤；只能看到可见文档日志。
- 报表：时间范围过滤、趋势补齐日期、空范围默认近 7 天。
- 分享续期：续期后 `expireTime` 生效；重生成后旧码 `Resolve` 失败、新码成功；已取消分享拒绝。
- 收藏/最近：收藏幂等、取消、`scope=favorite/recent` 分页与顺序；彻底删除后收藏行删除。
- 契约：`MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests` 重写基线并人工审查 diff。

前端测试：

- admin：访问日志筛选参数、报表范围、分享续期调用。
- home：`scope` 切换、收藏切换、回收站深链。
- app：入口映射、回收站路由。

验证命令（收尾必须全绿）：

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
pnpm install
pnpm check:boundaries
pnpm typecheck
pnpm test:unit
```

## 6. 风险与决策

| 风险 | 处置 |
| --- | --- |
| foundation↔contracts 依赖环 | 先删除 contracts 对 foundation 的未使用依赖，再让 foundation 依赖 contracts |
| `@mud/documents` 引入第三方渲染库导致 APP 包体增大 | renderer 用动态 import；不支持/超限统一降级为下载 |
| 业务端菜单权限未分配给角色 | 菜单种子只建菜单；上线前在角色管理勾选 `document:list`、`document:recycle:list` 等 |
| 访问日志导出依赖 `IExcelExporter` | 先确认模块 csproj 已引用 `MudAdmin.Documents`；未引用则补项目引用 |
| `scope=recent` 排序成本 | 最多取 200 条最近 ID，再在内存分页，避免复杂 SQL CASE |
| 报表口径变化 | 保留 `Today*` 字段，新增区间字段，前端同时展示，避免破坏现有页面 |

## 7. 审批与执行顺序

1. 阶段 3（共享层 + admin 迁移）→ 门禁通过后进入 4。
2. 阶段 4（home 页面 + biz 菜单种子）→ 门禁通过后进入 5。
3. 阶段 5（app 路由/页面/入口）→ 门禁通过后进入 6。
4. 阶段 6（后端 + admin 页）→ 全量门禁 + 契约基线。

每阶段独立提交，提交信息使用中文 `feat(document): ...`。
