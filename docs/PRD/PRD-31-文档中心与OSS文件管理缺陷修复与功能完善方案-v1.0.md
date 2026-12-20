# PRD-31 文档中心与 OSS 文件管理缺陷修复与功能完善方案 v1.0

| 项目 | 内容 |
| --- | --- |
| 文档编号 | PRD-31（承接 PRD-28/29 的文档域治理，聚焦前端文件管理双模块的行为正确性、交互一致性与测试兜底） |
| 文档版本 | v1.4（v1.1 四视角复核 + v1.2 实施回填 + v1.3 验证复核 + v1.4 ENH-2 文案落地，见 §8.6） |
| 编写日期 | 2026-12-20 |
| 编写视角 | 高级程序员 + 系统架构师（附产品 / 测试复核） |
| 审查对象 | ①`frontend/admin/src/views/document`（业务文档中心，9 个子页面）②`frontend/admin/src/views/system/oss`（系统对象存储文件管理） |
| 上游依据 | `docs/需求说明-04-文档管理.md`（文档生命周期/分类标签/预览下载/授权/分享/回收站/统计）；`backend/AGENTS.md`（分层、CQRS、扩展模块范式、请求管道与安全约定） |
| 产出性质 | **方案**（不落地代码）：缺陷清单 + 分级修复方案 + 架构落点 + 测试矩阵 + 风险回滚 + 验收清单 |
| 对外契约影响 | 默认**零后端契约变更**（复用既有 `presignedUrl`、`allowedActions`、批量逐行校验能力）；仅前端视图层 + 1 处 OSS 前端 API 增补；不含 DB/权限/菜单/i18n/配置键变更 |

## 变更记录

| 版本 | 日期 | 修订人 | 说明 |
| --- | --- | --- | --- |
| v1.0 | 2026-12-20 | 高级程序员 / 系统架构师（AI 辅助） | 首版：基于对两模块的通读与代码级核实，输出 P0/P1/P2/P3 分级缺陷与完善项、架构落点、分批实施、测试矩阵、风险回滚与验收清单 |
| v1.1 | 2026-12-20 | 产品经理 / 系统架构师 / 高级程序员 / 测试（联合复核） | 四视角逐条比对当前代码：问题全部属实；修正 3 处事实偏差（presignedUrl 权限码、本地存储预签名行为、批量动作→校验映射）；补充 product/架构/测试复核结论与实施注意（§8） |
| v1.2 | 2026-12-20 | 实施回填 | 按 §5 完成四批实施与补测：新增 OSS API/视图、access-log/tag/permission 索引、card-actions、move/edit 弹窗、预览权限位等单测；补充实施差异说明（i18n 键、ENH-2 文案决策）与测试结果（§8.6） |
| v1.3 | 2026-12-20 | 验证复核回填 | 对已实现代码逐项复验：修复「改动文件未过 Prettier 致 `pnpm lint` 失败」「回收站预览未传下载权限位」两处缺陷并补测；修正 ENH-2 落地结论与用例统计口径（§8.6） |
| v1.4 | 2026-12-20 | ENH-2 文案落地 | 落地「OSS 与文档中心『文件管理』心智区分」的入口/引导文案：文档上传弹窗补充落对象存储说明、OSS 列表页标题下补充系统级文件说明，新增 2 个 i18n 键（zh/en 双份）；ENH-2 结论由「尚未落地」改为「已落地」（§8.6） |

---

## §0 结论与决策记录

### 0.1 总体结论

**总判定：文档中心链路成熟、测试扎实；OSS 文件管理链路基本可用，但存在 1 个安全缺陷、1 个语义错配，以及两模块共有的交互一致性与测试盲区。所有修复均可在"前端视图层为主 + 复用既有后端能力"的约束内完成，不触碰分层边界、不新增抽象、不改变既有契约。**

四视角复核：

| 视角 | 结论 |
| --- | --- |
| 产品经理 | ① **用户可感知问题真实且高频**：OSS 下载把登录令牌拼进 URL（安全与体验双输）；OSS "预览图片"开关刷新即丢失且与系统参数语义错位；文件/图片上传按钮图标相同，难以区分。② **文档中心体验整体良好**：双视图、批量、分享/授权/回收站闭环完整，问题集中在"批量勾选含无权限行导致整批失败""回收站剩余天数不刷新"等细节。③ **修复不改变产品承诺**，仅收敛安全与一致性。④ **两模块"文件管理"心智重叠**，需在入口/文案层面区分（产品决策项）。 |
| 系统架构师 | ① **逻辑链清晰**：文档 `Controller→Command/Query→Handler→Persistence` 与前端 `runtime.http→@mud/documents/api` 下沉架构一致；OSS 经 `SysOssController→Mediator→IOssProviderResolver` 分层明确。② **缺陷集中在表示层**：OSS 下载/预览开关、文档批量勾选均为视图层可修；后端批量命令**已逐行注入 `IDocumentAccessChecker`**，越权不成立，仅体验问题。③ **可复用能力已就绪**：OSS 已有 `presignedUrl` 端点（令牌不进 URL 的正确解法）、文档已逐行下发 `allowedActions`（前端勾选可据此禁用）。④ **落点不越界**：前端只经 `runtime.http`；不改 `Api.Contracts`、不改 DB、尽量不新增配置键。 |
| 高级程序员 | ① **P0 根因单一**：`oss/index.vue` 为"浏览器接管下载不阻塞"而把 `Authorization` 塞进 query；项目本就存在 `ossDownload`（blob，header 鉴权）与后端 `presignedUrl`，属"绕过既有正确能力"。② **OSS 预览开关是语义误用**：`sys.oss.previewListResource` 的种子注记是"为 false 时 `/resource/oss/list` 仅返回本人上传资源"，是**列表可见范围**开关，前端却当"图片预览开关"读取，且切换不回写、刷新重置。③ **批量体验问题前端可解**：`use-document-batch-actions` 只用全局功能码，未利用逐行 `allowedActions` 在勾选层禁用。④ **可测性充分**：核心均为纯函数/composable，单测友好，遵循 `Skip.If` 跳过规范即可。 |
| 测试 | ① **文档中心覆盖扎实**：`list/share/recycle/report/category/public-share/permission-modal/shared` 等覆盖良好。② **明确盲区**：`access-log`、`tag`、`permission` 索引页、`document-card-actions`、`preview/move/edit` 弹窗无直测；**OSS 模块零测试**（`**/system/oss/**/*.test.ts` 无文件）。③ **回归基线**：以"文档既有单测全绿 + 新增用例全绿 + 前端 `lint/typecheck/test:unit` + `check:boundaries`"为门禁。 |

### 0.2 决策记录（D）

| 编号 | 决策 | 理由 / 约束 |
| --- | --- | --- |
| D1 | **OSS 下载改走 `presignedUrl` 直链，blob 兜底** | 复用既有后端端点 `GET /resource/oss/presignedUrl/{ossId}`，URL 仅含短时签名、不含用户令牌；本地磁盘等不支持预签名的 provider 回退到既有 `ossDownload`（blob + `Authorization` 头）。零后端改动。 |
| D2 | **OSS 预览开关与系统参数解耦** | `sys.oss.previewListResource` 为"列表可见范围"参数，语义不可挪用为预览开关；预览开关改为**纯前端 UI 偏好**（`localStorage` 持久化，键 `mud:admin:oss-preview-image`）。不改后端、不新增配置键。 |
| D3 | **文档批量操作在勾选层按 `allowedActions` 禁用** | 后端批量命令已逐行 `IDocumentAccessChecker` 校验（不会越权），前端只需避免把"不可操作行"纳入批次：表格/卡片 checkbox 对无权限行动态禁用；提交前再过滤并提示被跳过数量。**不改后端契约**。 |
| D4 | **动作模型单一来源** | 表格行内动作与卡片动作共用一份"动作列表 + 权限 + 状态标签"纯函数（`@mud/documents` 或 list 内 composable），消除双套实现漂移。属既有逻辑抽取，非新增抽象。 |
| D5 | **预览能力收敛到 `@mud/documents/preview`** | 回收站预览与列表预览统一复用已下沉的 `useDocumentDownload`/`OfficePreview`，消除第二套预览实现。 |
| D6 | **不新增后端批量 per-item 明细接口（P3 可选）** | 逐行 `allowedActions` 前端已可拿到，足以在勾选层拦截；新增"批量返回 skipped 明细"需改 `Api.Contracts`+共享包+admin，爆炸半径大，列为后续可选增强。 |
| D7 | **UI 一致性与空态复用既有范式** | 删除确认、空态 `Empty`、图标、时间格式等一律照抄文档中心/同模块既有写法（遵循"UI 重排优先复用既有页面布局范式"）。 |
| D8 | **测试用 `Skip.If`、不新增测试专用抽象** | 缺环境用例显式跳过；新增用例优先覆盖纯函数/composable，必要时测试内手工 stub（沿用 `vxe-grid-stub`/`vben-modal-stub` 范式）。 |
| D9 | **三批独立交付**：P0 安全 → P1 语义与体验 → P2/P3 一致性与完善 + 补测 | 小步、可回滚、可审计；每批前端门禁绿后进入下一批。 |

---

## §1 审查范围与架构落点

### 1.1 两模块定位与前端分层

- **文档中心**：业务文档全生命周期（上传/分类/标签/列表/预览/下载/分享/授权/回收站/报表/日志/公开分享）。前端 API 已下沉共享包：`frontend/packages/documents/src/api/index.ts`（`createDocumentApi`），admin 仅 `frontend/admin/src/api/document/index.ts` 注入 `runtime.http`；预览/下载在 `frontend/packages/documents/src/preview/*`。三端（admin/home/app）共用同一套 URL 与类型。
- **OSS 文件管理**：系统级对象存储文件。前端 `frontend/admin/src/api/system/oss/index.ts`（`ossList/ossDownload/upload/remove/checkLoginBeforeDownload`），后端 `backend/hosts/MudAdmin.Api/Controllers/Resource/SysOssController.cs` + `framework/MudAdmin.Application/System/Storage/SysOssCommands.cs` + `Persistence.FreeSql/ReadModels/System/Storage/SysOssStorageQueryHandlers.cs`。

### 1.2 修复相关文件与职责

| 层 | 文件 | 职责 | 本方案关注 |
| --- | --- | --- | --- |
| 前端-OSS | `views/system/oss/index.vue` | 列表/下载/删除/预览开关 | ★★★ OSS-1/2/3/4/5/6/7 |
| 前端-OSS | `api/system/oss/index.ts` | OSS 请求封装 | ★★ 增补 `ossPresignedUrl` |
| 前端-文档 | `views/document/list/use-document-batch-actions.ts` | 批量动作 | ★★ DOC-1 |
| 前端-文档 | `views/document/list/use-document-selection.ts` | 选择态/勾选 | ★★ DOC-1 勾选禁用 |
| 前端-文档 | `views/document/list/index.vue`、`document-card-actions.vue` | 表格/卡片动作 | ★★ DOC-2 |
| 前端-文档 | `views/document/recycle/recycle-preview-modal.vue`、`list/document-preview-modal.vue` | 预览 | ★★ DOC-3 |
| 前端-文档 | `views/document/recycle/index.vue` | 剩余天数展示 | ★ DOC-4 |
| 前端-文档 | `views/document/access-log/index.vue` | 提交取值 | ★ DOC-5 |
| 后端-OSS | `Api/Controllers/Resource/SysOssController.cs` | `presignedUrl`/`download` 端点 | 复用（不改） |
| 后端-文档 | `Core/Application/DocumentCommandHandlers.cs`、`DocumentAllowedActions.cs` | 批量逐行校验 / 逐行动作下发 | 复用（不改） |

---

## §2 缺陷与完善项清单（分级）

> 分级：**P0** 安全；**P1** 语义错配 / 影响主链路的体验缺陷；**P2** 一致性/健壮性打磨；**P3** 可选增强。"层"指改动落点。

### 2.A OSS 文件管理

| 编号 | 级别 | 问题（含证据） | 根因 | 修复方案 | 层 |
| --- | --- | --- | --- | --- | --- |
| **OSS-1** | **P0 安全** | 下载把 `Authorization: Bearer <token>` 拼进下载 URL 的 query（`oss/index.vue:150-161`），令牌会留在浏览器历史、Referer、网关日志中 | 为"浏览器接管下载不阻塞"绕过 `ossDownload`/预签名端点 | 优先新增 `ossPresignedUrl(ossId, expireSeconds?)` 调 `GET /resource/oss/presignedUrl/{ossId}`，`downloadByUrl` 用短时直链；失败（无 `system:oss:query` 权限、直链不可用、网络错误）回退到 `ossDownload(ossId)`（blob + `Authorization` 头，`api/system/oss/index.ts:53-59` 已具备）。**移除 query 拼 token**（勘误：本地磁盘 provider 也会返回 `/upload` 直链而非报错，兜底触发条件以权限/网络失败为主，见 §8.2） | 前端-OSS |
| **OSS-2** | **P1 语义** | `preview` 开关初值读 `configInfoByKey('sys.oss.previewListResource')`（`oss/index.vue:192-196`），切换仅改本地 `ref`（`:318-324`）不回写、刷新重置；且该参数种子注记为"为 false 时 `/resource/oss/list` 仅返回本人上传资源"（`InstallSeedData.cs:673`），实为**列表可见范围**开关，非图片预览开关 | 语义挪用 + 未持久化 | 预览开关改为**纯前端 UI 偏好**：`localStorage` 键 `mud:admin:oss-preview-image`，初始化读、切换写。与系统参数彻底解耦；系统参数仅由后端 list 语义使用 | 前端-OSS |
| **OSS-3** | P2 UI | "文件上传"与"图片上传"图标相同（均 `UploadOutlined`，`oss/index.vue:279-292`），区分度低 | 复制粘贴遗留 | 文件用 `CloudUploadOutlined`/`FolderOpenOutlined`，图片用 `PictureOutlined`（`@antdv-next/icons` 既有库），文案保留"文件上传/图片上传" | 前端-OSS |
| **OSS-4** | P2 交互 | 单删用气泡 `Popconfirm`（`:358-370`），批删用 `window.modal.confirm`（`:170-185`），同一语义两种确认 | 未统一 | 统一为 `Modal.confirm`（与文档中心批量删除范式一致），或统一 `Popconfirm`；并统一 `okType:'danger'`、按钮文案 | 前端-OSS |
| **OSS-5** | P2 清理 | 删除按钮 `@click.stop=""` 空语句残留（`:366`） | 历史残留 | 删除空 handler；如确需阻止冒泡则改为有效处理 | 前端-OSS |
| **OSS-6** | P2 一致性 | 列表未定义 `#empty`，依赖 vxe 默认空态，观感弱于文档模块 | 未对齐范式 | 增加 `#empty` 插槽使用 `Empty`（文案走 i18n，如 `pages.common.noData`），对齐文档列表 | 前端-OSS |
| **OSS-7** | P2 正确性 | `isImageFile(row.url)`/`isPdfFile(row.url)` 以 URL 字符串 `includes` 判断类型（`:202-214`），带 query 的 URL 或路径误判 | 判断依据错误 | 改用 `row.fileSuffix`（`OssFile` 已下发）判断图片/PDF，URL 仅用于渲染 | 前端-OSS |
| **OSS-8** | P2 测试 | 整个 OSS 模块无任何单测 | 缺测 | 见 §5 新增清单 | 测试 |

> 说明：经核实 `oss-search.vue` 未显式传 `keyword`，但 `@mud/ui` 的 `SearchForm` 默认 `keyword: {}` 即开启关键词框（覆盖 fileName/originalName），**OSS 搜索能力完整，不构成缺陷**；后端 `SysOssBo` 亦支持 fileName/originalName/service/时间区间/keyword，无需改动。

### 2.B 文档中心

| 编号 | 级别 | 问题（含证据） | 根因 | 修复方案 | 层 |
| --- | --- | --- | --- | --- | --- |
| **DOC-1** | **P1 体验** | 批量删除/下载/分享/移动仅按全局功能码启用（`use-document-batch-actions.ts:47-81`），**未利用逐行 `allowedActions`**；后端批量命令逐行 `IDocumentAccessChecker` 校验（`DocumentCommandHandlers.cs:242-273`），选中含无权限行时会**整批失败**且无逐行提示 | 前端选择层未接逐行动作 | ①表格/卡片 checkbox 对 `allowedActions` 缺失对应动作的行**禁用勾选**；②`ensureBatchWithinLimit` 之外增加"可操作行过滤"，提交前剔除不可操作行并 `message.warning` 提示被跳过数量；③批量菜单 disabled 逻辑保持全局码兜底。不改后端契约 | 前端-文档 |
| **DOC-2** | P2 重复 | 表格行内动作（`list/index.vue:361-401` + `document-list-model.ts:getRowActionItems`）与卡片动作（`document-card-actions.vue:67-147`）**两套动作生成/权限/状态标签逻辑**，需手工同步，易漂移 | 历史并行实现 | 抽取单一"动作模型"纯函数（输入 `record/allowedActions/flags/t` → 动作项数组，含 icon/label/danger/key/是否次级），表格与卡片共同消费；`getRowActionItems` 作为其筛选子集 | 前端-文档 |
| **DOC-3** | P2 重复 | 回收站预览 `recycle-preview-modal.vue` 与列表 `document-preview-modal.vue` 两套预览 | 未复用下沉能力 | 统一复用 `@mud/documents/preview`（`useDocumentDownload`/`OfficePreview`），回收站预览改为参数化调用同一预览组件（`canDownload`、`docId` 区分） | 前端-文档 |
| **DOC-4** | P2 一致性 | 回收站剩余天数用 `Date.now()` 且无定时器（`recycle/index.vue:295-305`），停留/跨天不刷新；分享页有 60s timer（`share/index.vue:255-257`） | 实现不一致 | 增加 `now` ref + 60s `setInterval`（`onBeforeUnmount` 清理），对齐分享页口径 | 前端-文档 |
| **DOC-5** | P2 一致性 | `access-log` 的 `handleSearchSubmit()` 丢弃 submit 参数改 `reload()`（`access-log/index.vue:97-103`），与其它页 `reload(data)` 不一致（现依赖内部取值可工作） | 签名不统一 | 统一为 `handleSearchSubmit(data)` → `reload(data)`；或显式注释说明依赖表单取值 | 前端-文档 |
| **DOC-6** | P3 交互 | 发布/归档状态切换无二次确认（`use-document-actions.ts:204-222`） | 轻操作直执行 | 评估对"归档"加 `Modal.confirm`（发布可保持轻量）；按产品确认 | 前端-文档 |
| **DOC-7** | P3 规范 | `handleExport` 魔法数 `pageSize:10000`（`use-document-actions.ts:149`） | 硬编码 | 提常量（如 `ExportPageSize`）或读策略导出上限；语义"服务端全量不跟随分页"注释保留 | 前端-文档 |
| **DOC-8** | P2 测试 | `access-log`、`tag`、`permission` 索引页、`document-card-actions`、`preview/move/edit` 弹窗无直测 | 缺测 | 见 §5 新增清单 | 测试 |

### 2.C 功能完善（可选增强，非缺陷）

| 编号 | 级别 | 事项 | 说明 |
| --- | --- | --- | --- |
| ENH-1 | P3 | 批量分享 N 次请求（`document-share-modal.vue:186-213` 逐篇 `documentShareCreate`） | 后端提供批量分享端点（per-item 结果）可减少往返；属契约变更，列为后续增强，非本方案必需 |
| ENH-2 | P3 | OSS 与文档中心"文件管理"心智重叠 | 产品层：在文档上传说明中明确"文档文件实体落对象存储"，入口文案区分"系统文件（OSS）/业务文档（文档中心）"；纯文案/引导，无代码架构变更 |
| ENH-3 | P3 | 回收站保留天数跨天自动过期 | 依赖后端 `PurgeExpiredDocumentsCommand` 定时清理（`DocumentCleanupJobs`）；前端仅做展示刷新（DOC-4），无需额外能力 |

---

## §3 架构落点与影响面

### 3.1 分层与边界

- **前端**：所有请求只经 `runtime.http`（`packages/core/src/runtime/http.ts`）；admin 仅注入实例。OSS 增补 `ossPresignedUrl` 属 admin 端 `api/system/oss/index.ts`，不涉及共享包 `import.meta.env` 违规。动作模型抽取若落在 `views/document` 内 composable，则无需触碰 `@mud/documents`；若需三端共用再下沉共享包（默认先在 admin 内抽取）。改完跑 `pnpm check:boundaries`。
- **后端**：本方案默认**不改后端**。复用 `presignedUrl` 端点、`DocumentAllowedActions` 逐行下发、批量命令逐行 `IDocumentAccessChecker`。若后续做 ENH-1（批量分享端点），才涉及 `Api.Contracts`+模块 Controller+共享包，按扩展模块范式另立 PRD。
- **配置**：D2 采用前端偏好，不新增配置键，`config.manifest.json` 无需变更；`sys.oss.previewListResource` 仅恢复其"列表可见范围"原语义使用，不回写、不挪作预览。

### 3.2 与既有能力的对应关系

| 需求 | 复用的既有能力 |
| --- | --- |
| OSS 下载安全 | `SysOssController.presignedUrl`（`GetSysOssPresignedUrlQuery`）+ `ossDownload`(blob) |
| OSS 预览持久化 | 浏览器 `localStorage`（admin 端偏好范式） |
| 文档批量可操作行 | 后端 `DocumentAllowedActions`（逐行 `allowedActions`） |
| 文档动作单一来源 | 现有 `getRowActionItems` + `createDocumentPermissions` 收敛 |
| 预览收敛 | `@mud/documents/preview`（`useDocumentDownload`/`OfficePreview`） |
| UI 一致性 | 文档中心 `Empty`/`Modal.confirm`/`Popconfirm`/日期 `formatDateTime` 范式 |

---

## §4 分批实施计划

| 批次 | 范围 | 依赖 | 交付判据 |
| --- | --- | --- | --- |
| **批次一（P0）** | OSS-1 令牌出 URL | 无 | 下载链路代码中不再出现 `Authorization` 进 URL；手动验证 presignedUrl 与 blob 兜底两路径可下载 |
| **批次二（P1）** | OSS-2 预览开关解耦；DOC-1 批量勾选过滤 | 无 | 刷新后预览开关保持；含无权限行的批次被过滤并提示，不出整批 403 |
| **批次三（P2）** | OSS-3/4/5/6/7；DOC-2/3/4/5；DOC-8 补测 | 批次二后 | UI 一致性达标；动作/预览单一实现；新增用例全绿 |
| **批次四（P3，可选）** | DOC-6/7；ENH-1/2/3 | 按产品确认 | 视排期单独评审 |

每批收尾：`pnpm lint && pnpm typecheck && pnpm test:unit`；动到共享包边界再 `pnpm check:boundaries`。后端若被 ENH-1 触及，另跑 `./tools/gate.ps1`。

---

## §5 测试方案与矩阵

### 5.1 新增/补强单测

| 目标 | 用例要点 | 参考范式 |
| --- | --- | --- |
| `system/oss/index` | ①下载调用 presignedUrl 并 `downloadByUrl`，不把 token 拼 URL；②预览开关从 localStorage 初值、切换写回；③`isImageFile/isPdfFile` 依 `fileSuffix` 判定；④批删走统一确认；⑤空态渲染 | 仿 `document/list/__tests__/index.test.ts`（stub vxe/vben-modal/table） |
| `api/system/oss` | `ossPresignedUrl` URL/参数正确 | 直接单测 |
| `use-document-batch-actions`（增强） | 选中含 `allowedActions` 缺动作的行时被过滤并提示；过滤后为空则拦截 | 现有 `use-document-batch-actions.test.ts` 扩展 |
| `use-document-selection`（增强） | 不可操作行 checkbox 禁用、不进入选中集合 | 现有 `use-document-selection.test.ts` 扩展 |
| 动作模型（DOC-2 抽取后） | 表格/卡片动作来源一致：同输入产出同动作集合；`allowedActions`/权限/状态标签三向组合 | 纯函数直测（仿 `document-list-model.test.ts`） |
| `access-log/index` | 日期区间 `toDayRangeParam` 映射、动作字典渲染、导出、无权限空态、submit 取值 | 仿 `recycle/__tests__/index.test.ts` |
| `tag/index` | 新增/编辑/删除、分页、无权限隐藏按钮 | 同上 |
| `permission/index` | 列表渲染、设置入口、无 `permission:set` 提示 | 同上 |
| `document-card-actions` / `use-toolbar-overflow` | 溢出收纳、删除 Modal 二次确认、`allowedActions` 隐藏 | 纯逻辑 + 组件 stub |
| `document-preview-modal` / `move` / `edit` | 打开回显、下载权限位、确认调用与版本号 | 仿 `document-share-modal.test.ts` |

### 5.2 测试红线

- 缺环境/需网络用例必须 `Skip.If(...)`，禁止 `if (!ready) return;` 假绿。
- 不新增测试专用抽象/程序集；沿用仓库既有 `vxe-grid-stub.ts`、`vben-modal-stub.ts` 手工替身范式。
- 既有文档单测零 diff 通过为回归基线；OSS 首次引入 OSS 视图测试需同时保证 `pnpm test:unit` 整体不退化。

---

## §6 风险、回滚与兼容

| 风险 | 影响 | 缓解 / 回滚 |
| --- | --- | --- |
| `presignedUrl` 直链不可用（权限不足 / 本地 `/upload` 静态映射未部署 / 网络失败） | OSS 下载失败 | 已核实本地 provider 会退化为 `/upload` 直链而非报错；代码内置 blob 兜底（`ossDownload`），失败提示走 `message.error` |
| `presignedUrl` 端点权限与下载按钮不一致 | 安全 / 体验 | 已核实端点注解为 `[RequirePermission("system:oss:query")]`（`SysOssController.cs:75`），而下载按钮只校验 `system:oss:download`：有下载无查询的角色走直链会 403。**不放开后端权限**（保持 query 最小面），前端以 blob 兜底并提示；若后续要统一，另立后端变更评审 |
| 预览开关改 localStorage 后用户旧习惯（读系统参数）消失 | 极低 | 默认值保持"开启预览"，与旧行为观感一致；参数仍在后端 list 生效 |
| 批量勾选禁用改变原有"全选"体感 | 低 | 全选仅纳入可操作行；顶部提示"已过滤 N 项不可操作" |
| 动作模型抽取引入回归 | 中 | 先补 DOC-2 一致性用例，再重构；重构批独立提交、可回滚 |
| 预览收敛改动回收站预览 | 中 | DOC-3 单独批次，保留快照回滚；自测覆盖回收站预览/下载两路径 |

**兼容性**：本方案默认不改任何后端契约、不新增配置键、不改 DB、不改权限/菜单/i18n 键值；前端 `mud:admin:*` 存储键遵循三端命名约定。项目未发布，无历史数据兼容负担。

---

## §7 验收清单

- [ ] OSS 下载链路源码中不再出现 `Authorization` 进入 URL；presignedUrl 与 blob 兜底均可下载成功。
- [ ] OSS 预览开关刷新后保持（localStorage），与 `sys.oss.previewListResource` 语义解耦。
- [ ] 文档批量操作：选中含无权限行时被过滤并给出数量提示，不再整批失败。
- [ ] 表格/卡片动作来源单一，同输入动作集合一致；回收站预览与列表预览共用同一能力。
- [ ] OSS 上传图标区分、删除确认统一、无 `@click.stop=""` 残留、有标准空态、类型判断依 `fileSuffix`。
- [ ] 回收站剩余天数定时刷新；`access-log` 提交取值口径统一。
- [ ] ENH-2 心智区分文案落地：文档上传说明明确「文件实体落对象存储」，OSS 列表页标明系统级文件定位（zh/en 双份）。
- [ ] 新增单测覆盖：OSS 视图/API、access-log、tag、permission 索引、card-actions、preview/move/edit 弹窗、动作模型、批量过滤；既有用例零 diff。
- [ ] 门禁：`pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；涉及共享包边界时 `pnpm check:boundaries` 全绿。

---

## §8 四视角评审复核结论（v1.1）

> 复核方式：对 v1.0 引用的每个代码点逐一比对当前仓库（含后端端点注解、存储 Provider 实现、vxe-table 类型定义与前端既有测试），问题清单全部属实；修正 3 处事实偏差，补充实施注意如下。

### 8.1 产品经理视角

- **问题真实性**：逐条复核成立——OSS-1（令牌入 URL）、OSS-2（预览开关读系统参数且刷新重置）、OSS-3/4/5/6/7、DOC-1（批量仅全局功能码）、DOC-2（两套动作生成）、DOC-3（两套预览壳）、DOC-4（剩余天数不刷新）、DOC-5（提交取值不一致）均与代码一致。
- **必要性与优先级**：OSS-1 为唯一安全项，维持 P0；OSS-2 语义错位会让运维误以为「关预览」而实际改了列表可见范围，维持 P1；DOC-1 直接造成用户可感知的整批失败，维持 P1。
- **业务链完整性**：批量场景闭环完整——勾选层禁用（防误选）+ 提交前过滤（防跨页 reserve 带入无权限行）+ 数量提示（可解释）三段齐全；全选、跨页保留选中已由 `useDocumentSelection` 统一承担，无需另建状态。
- **最优性**：维持「前端视图层修复、零后端契约变更」。新增后端 per-item 明细接口（D6）在逐行 `allowedActions` 已下发的前提下没有增量信息，否决合理。
- **产品决策项**：ENH-2（OSS 与文档中心心智区分）建议随批次四落地文案层区分，纯 copy 改动、零风险。

### 8.2 系统架构师视角

- **链路核实**：文档 `Controller→Command/Query→Handler→Persistence` 与前端 `runtime.http→@mud/documents/api` 下沉一致；OSS `SysOssController→Mediator→IOssProviderResolver` 分层清晰；批量命令逐行 `IDocumentAccessChecker.CheckAsync` 属实（`MoveDocumentsCommandHandler` 校验 Edit、`DeleteDocumentsCommandHandler` 校验 Delete）。
- **勘误 1（权限码）**：`presignedUrl` 端点注解为 `[RequirePermission("system:oss:query")]`，非 v1.0 §6 假设的 download；而下载按钮仅校验 `system:oss:download`，且种子权限中 query/upload/download/remove 是四个独立权限点——**blob 兜底是必需路径而非可选优化**，前端捕获 403/失败后降级并给出提示。
- **勘误 2（本地存储行为）**：`LocalOssStorageProvider.GetPresignedUrlAsync` 不退化为异常，而是返回 `/upload/...` 相对直链（`LocalOssStorageProvider.cs:69`）；因此“不支持预签名的 provider 回退 blob”表述不准确。相对直链能否命中取决于部署是否映射 `Oss:PublicBase=/upload` 静态目录，未映射时同样落入 blob 兜底。
- **勘误 3（动作→校验映射）**：DOC-1 前端过滤的动作映射必须逐一对齐后端校验动作：批量**删除→`delete`**、批量**移动→`edit`**、批量下载→`download`、批量分享→`share`；不能统一按 `edit` 过滤。
- **边界核查**：不改 `Api.Contracts` / DB / 配置键 / 菜单权限 / i18n 键值；请求只经 `runtime.http`；localStorage 键 `mud:admin:*` 合约定；OSS 列表查询已在 SQL 层排除文档中心私有前缀（`DocumentFileStore.PrivateObjectPrefix`），OSS 页不会出现文档文件，无需额外过滤。
- **测试环境注意**：OSS 与文档批量均为纯前端可测逻辑；预览收敛后回收站预览走 `recycled` 分支，需同时覆盖两条下载路径。

### 8.3 高级程序员视角（查重与冗余）

- **DOC-2 重复属实**：表格侧（`list/index.vue` 三个主按钮 + `getRowActionItems` 更多菜单）与卡片侧（`document-card-actions.vue` 的 `actions` computed）确为两套实现，权限/状态标签逻辑重复。抽取单一动作描述函数（`createDocumentActions`，含 key/label/danger/icon）可行；`getRowActionItems` 降级为“筛选子集”，保持既有单测契约。落点维持 admin 视图层，不下沉共享包，避免三端影响面。
- **DOC-3 重复属实且成本低于预估**：两个预览 modal 均已复用 `@mud/documents/preview` 的 `useDocumentDownload` + `OfficePreview`，差异仅 payload 形状、标题、`recycled`/`canDownload` 参数；合并为一个参数化组件即可，删除 `recycle-preview-modal.vue`，无需新抽象。
- **P0 根因确认**：`handleDownload` 拼 token 属绕过既有 `ossDownload`/预签名能力；改造后 `checkLoginBeforeDownload` 在仓库内无其他调用方（已 grep 核实），一并移除 API 函数，避免死代码。
- **冗余风险评估**：DOC-4/DOC-5 为微小一致性改动，不产生新代码路径；DOC-2/3 是“删重复”而非“加抽象”，净代码量下降。

### 8.4 测试视角

- **盲区核实**：OSS 模块零单测属实；`access-log` / `tag` / `permission` 索引页、`document-card-actions`、preview/move/edit 弹窗无直测属实。已有覆盖：list/share/recycle/report/category/public-share/permission-modal/shared/upload/knowledge-modal/preview-modal-content/use-document-categories 等。
- **测试方案评价**：§5 矩阵与仓库既有范式（手工 stub、`Skip.If`、既有用例零 diff 基线）一致，可执行；补充两点要求：①OSS 视图测试需 stub `vxe-table`/`antdv-next`/`@/api/system/oss`，断言“URL 中不含 token 字符串”作为安全回归红线；②DOC-1 增强用例必须构造 `allowedActions` 缺动作的行，验证过滤数量提示与空集拦截。
- **结论**：测试方案充分，可作为交付判据；不需要新增测试专用抽象或程序集。

### 8.5 复核后结论

方案整体**可行、必要、为当前架构下的最优解**，按 v1.1 正文与本节勘误实施；批次划分维持四章不变，实施时以 §8.2 勘误 3 的动作映射为准。

### 8.6 实施与验证回填（v1.2 实施 / v1.3 验证复核）

- **实施范围**：批次一~四全部落地；`recycle-preview-modal.vue` 已删除，回收站与列表共用 `list/document-preview-modal.vue`（`recycled` + `titleKey` 参数化）。
- **i18n 差异说明**：与 v1.0「零 i18n 变更」的表述对齐修正——为落地统一空态/失败提示/批量跳过提示/归档二次确认，新增 4 个键：`pages.common.noData`、`pages.system.oss.downloadFailed`、`pages.document.list.batchSkippedInoperable`、`pages.document.list.confirmArchive`（zh/en 双份）。均为纯文案键，无逻辑分支依赖。
- **ENH-2 落地结论（v1.4 修正）**：状态动作文案区分（草稿→发布、归档→重新发布、已发布→归档）已在动作模型中实现，归档动作统一走 `Modal.confirm` 二次确认；「OSS 与文档中心『文件管理』心智重叠」的入口/引导文案**已于 v1.4 落地**：① 文档上传弹窗 `#hint` 增说明「文件实体保存在对象存储（OSS）；系统级文件管理请前往『系统文件』」（`pages.document.list.uploadOssHint`）；② OSS 列表页标题下增次级说明「此处为系统级对象存储文件；业务文档请使用『文档中心』」（`pages.system.oss.entryHint`）。均为纯文案键、zh/en 双份，无逻辑分支依赖，不阻塞其余项。
- **DOC-1 落点差异说明**：批量可操作行过滤落在 `use-document-batch-actions`（提交前过滤 + 数量提示 + 空集拦截），勾选层禁用落在 `document-list-grid.ts checkboxConfig.checkMethod` 与卡片 `Checkbox disabled`；`use-document-selection` 不感知行级动作，保持「选中集合」单一职责。
- **测试结果（v1.3 复验口径）**：新增/扩展单测全部通过——OSS 视图 10、OSS API 4、批量过滤 +4、动作模型 +4、表格勾选配置 2、access-log 4、tag 5、permission 2、card-actions/溢出 4、move/edit 弹窗 5、预览权限位 +2、回收站预览参数化 +2；文档 + OSS 相关目录合计 26 个测试文件 / 160 用例全绿。
- **验证轮次修复（v1.3）**：① 实施产物未跑 Prettier，`pnpm lint` 因 17 个文件代码风格不合规而失败，已格式化并复跑通过；② 回收站预览打开时未向共用预览组件传 `canDownload`，导致仅有预览权无下载权的用户也会看到下载按钮（后端 `recycle/{id}/download` 要求 `document:recycle:list` + `document:document:download`），已补齐并增加权限位用例。
- **门禁（v1.3 复验 / v1.4 重跑）**：`pnpm lint` 0 error（276 warning 为既有基线）、`pnpm typecheck` 全 workspace 通过、`pnpm test:unit` 全 workspace 通过（三端 + 共享包共 205 个测试文件；其中 admin 163 文件 / 1061 用例）；`pnpm check:boundaries` 无违规（63 条「共享包导出仅被单端引用」为健康度告警，属既有基线，仅 `pnpm check:exports` 才判失败）。

---

## 附录 A 预期改动文件清单（实施参考）

**前端-OSS**
- `views/system/oss/index.vue`：下载改 presignedUrl/blob、预览开关 localStorage、图标、确认统一、空态、类型判断、清理 `@click.stop`。
- `api/system/oss/index.ts`：新增 `ossPresignedUrl(ossId, expireSeconds?)`。
- `views/system/oss/__tests__/index.test.ts`、`api/system/oss/__tests__/index.test.ts`（新增）。

**前端-文档**
- `views/document/list/use-document-batch-actions.ts`、`use-document-selection.ts`：批量可操作行过滤与勾选禁用。
- `views/document/list/document-list-model.ts` + `document-card-actions.vue`：动作模型单一来源。
- `views/document/recycle/recycle-preview-modal.vue`、`list/document-preview-modal.vue`：预览收敛。
- `views/document/recycle/index.vue`：剩余天数定时刷新。
- `views/document/access-log/index.vue`：提交取值统一。
- 对应 `__tests__` 新增/扩展（见 §5）。

**后端**：默认无改动（复用 `SysOssController.presignedUrl`、`DocumentAllowedActions`、批量逐行 `IDocumentAccessChecker`）。ENH-1 若采纳再另立契约变更。

**文档**：本方案；`docs/需求说明-04-文档管理.md` 若需补充"批量过滤"与"OSS/文档心智区分"验收口径，随实施同步小改。