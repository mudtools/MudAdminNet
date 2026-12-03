# 文档管理功能重构方案（PRD + 系统架构设计）

> 适用基线：当前 `MudAdmin.Net`（.NET 10 + DDD/CQRS + FreeSql + Vue 3/Vben/antdv-next）
> 需求依据：`images/文档原型设计/` 下 11 张原型图
> 交付约束：项目未发布，按最终态一步到位实施；不设计存量迁移、兼容开关、双写或回滚通道。
>
> **[2026-12-03] 资源级授权已由统一方案取代**：本文中的 `DocumentPermission` 实体、`document_permission` 表与 ACL 矩阵描述已过时。文档资源授权现统一落在 `sys_resource_grant`（`document` 资源类型，View/Download/Edit/Delete/Share 动作位，加法授权 + 数据范围 OR 组合），由 `IResourceGrantService` 求值，前端使用统一 `ResourceGrantEditor` 组件。以 `resource-permission-unification-plan.md` 为准。

---

## 1. 背景、目标与边界

### 1.1 问题真实性

原型要求的是企业级文档中心：文档列表（卡片/列表双视图）、树形分类、标签、回收站、文档级权限、分享和统计报表。当前仓库没有独立文档业务模块，相关能力分散在：

| 现有资产 | 当前位置 | 可复用能力 | 不能直接承担的事项 |
| --- | --- | --- | --- |
| 知识库文档 | `backend/modules/MudAdmin.Modules.AiKnowledge` | OSS 上传、文本抽取、分段、向量化、知识文档状态机 | 文档分类树、标签、回收站、文档 ACL、分享、经营统计 |
| OSS 文件管理 | `system/oss`、`sys_oss` | 对象存储、上传/下载、配置解析 | 业务元数据、文档生命周期、权限与分享 |
| 文档能力适配器 | `framework/MudAdmin.Documents` | Excel/PDF/打印渲染、文本抽取 | 文档业务实体与用例编排 |

因此，新增独立文档业务模块是必要的，但必须复用既有 OSS、权限、审计、种子和前端范式，不能形成第二套文件上传或权限体系。

### 1.2 产品目标

1. 交付与原型一致的 7 个管理页面，打通“上传 → 分类/标签 → 预览/下载 → 权限/分享 → 回收站 → 统计”闭环。
2. 文档二进制只保存一份，统一由 OSS 托管；文档表只保存元数据与 `oss_id` 引用。
3. 功能权限与数据权限叠加，文档级 ACL 作为显式授权通道，所有读写操作防止 IDOR。
4. 分享支持匿名访问，但分享码高熵、提取码不进 URL、端点限流、访问可审计、可随时取消。
5. Office 文档采用纯前端开源渲染，不引入服务端转换集群。

### 1.3 非目标

- 在线协同编辑、文档版本历史、全文检索、OA 审批流。
- 服务端 Office → PDF 转换、LibreOffice/OnlyOffice 部署。
- 存量知识库数据迁移、历史 OSS 回填、旧接口兼容。
- 缩略图生成、标签冗余计数、分享过期状态 Job 等无闭环设计。

### 1.4 边界定义

- **文档中心**：企业正式文档的唯一管理入口，负责元数据、分类、标签、权限、分享、回收站和统计。
- **AiKnowledge**：负责 RAG 索引与检索；通过 Contracts 导入文档中心文档，不直写文档表。知识库页面可保留轻量、临时的知识素材上传，但该类数据不进入文档中心管理面，也不承诺与企业正式文档同生命周期。
- **OSS**：唯一二进制存储；`system/oss` 仍是底层文件管理入口，文档中心不复刻上传实现。

---

## 2. 原型功能地图

```text
文档管理（一级目录 /document）
├─ 文档列表     /document/list       卡片 + 列表双视图、分类树、筛选、批量操作
├─ 分类管理     /document/category    树形表格、多级分类、新增/编辑/删除
├─ 标签管理     /document/tag         标签 CRUD、颜色、使用数量
├─ 回收站       /document/recycle     恢复、彻底删除、批量操作
├─ 权限管理     /document/permission  文档列表 → ACL 矩阵弹窗
├─ 分享管理     /document/share       分享码、链接、提取码、有效期、访问次数、取消/删除
└─ 统计报表     /document/report      指标卡、类型/分类图表、明细表
```

| 页面 | 关键字段与动作 |
| --- | --- |
| 文档列表 | 关键字、标签、分类、状态筛选；卡片/列表切换；上传、新建分类；批量删除、下载、分享、转移；行操作：预览、下载、发布/归档、分享、权限、删除 |
| 分类管理 | 名称、编码、颜色、图标、排序、描述、修改记录；全部展开/折叠；内置分类只读 |
| 新建/编辑分类 | 上级分类、名称、编码、图标、排序、颜色、描述 |
| 标签管理 | 名称、颜色、使用数量、修改记录；使用数量由绑定关系实时汇总 |
| 回收站 | 名称、编号、大小、分类、创建人、删除时间；预览、下载、恢复、彻底删除；批量恢复/彻底删除 |
| 权限管理 | 文档维度列表 → 设置权限；主体为用户/部门/角色；动作为查看、下载、编辑、删除、分享 |
| 分享管理 | 分享码查询；文档、分类、分享人、分享码、链接、提取码、访问次数、过期时间、状态、取消/删除 |
| 统计报表 | 文档总数、总大小、今日上传、今日访问、有效分享、回收站数量；类型环形图、分类柱状图、两类明细表 |

原型修正直接纳入实现：面包屑不重复；批量按钮按选中数禁用；权限弹窗显示文档名；分享码脱敏并增加状态列；统计使用整数刻度；示例数据不得出现类型/日期错配。

---

## 3. 多维评审结论与最终处置

| 视角 | 核验结论 | 最终处置 |
| --- | --- | --- |
| 产品经理 | 文档中心需求真实，原型主链路完整；但可见范围、缩略图、分享过期 Job 等设计没有对应业务闭环 | 删除无消费者字段/Job；补发布、归档、分享状态实时计算、统计权限口径和回收站提示 |
| 系统架构师 | 模块化、CQRS、OSS 复用方向正确；原方案让模块反向依赖 `MudAdmin.Application`，且预览/下载同端点与独立权限矛盾 | Contracts 定义文件端口，`MudAdmin.Application` 实现；模块只依赖 Contracts/SharedKernel/Infrastructure.Abstractions；预览、下载拆端点拆权限 |
| 高级程序员 | `visibility`、`thumbnail_oss_id`、`use_count`、`Expired` 状态、过期 Job、无消费者配置均为冗余或易漂移设计 | 全部删除；分类树按全量分类内存建树；标签数量 SQL 汇总；分享过期由时间实时推导；配置只保留真实消费者 |
| 质量保障 | 原测试方案只有原则，没有覆盖匿名分享、IDOR、并发、OSS 一致性、Job 和前端渲染 | 增加领域单测、应用用例测试、离线集成测试、契约/权限目录校验、前端组件测试与浏览器验收矩阵 |

### 3.1 关键规则定稿

1. **状态闭环**：文档状态为 `Draft → Published ↔ Archived`；上传默认 `Draft`，提供发布、归档、重新发布动作。删除进入回收站，恢复后回到删除前状态。
2. **权限为加法模型**：超管、所有者全通；显式 ACL 授予动作权限；未命中时按归属部门的数据权限兜底查看/下载。没有拒绝规则，也不存在 `visibility` 字段。
3. **预览与下载分离**：`/preview` 需要查看权限并内联返回；`/download` 需要下载权限并以附件返回。前端预览调用 `/preview`，不得借用下载权限。
4. **分享安全**：分享码为 128-bit 随机值（Base64Url 22 位）；提取码仅通过 POST Body 提交并哈希存储；匿名端点只暴露分享码，不暴露密码、OSS ID 或内部路径。
5. **分享状态**：只持久化 `Active/Cancelled`；是否过期由 `expire_time` 与当前时间实时判断，不运行过期 Job。
6. **分类根**：`ALL` 是前端虚拟根，不落库；内置分类不可删除、不可换父。自定义分类禁止成环，最大深度 8 层；有子分类或文档时禁止删除。
7. **标签数量**：不在标签表存 `use_count`，查询时从绑定表实时汇总。
8. **OSS 一致性**：上传采用“先写 OSS、再落库、失败补偿删除”；彻底删除采用“事务内删业务数据 + Outbox 事件，提交后幂等删除 OSS”。
9. **统计口径**：统计必须复用文档列表的可见性条件；文档总数、总大小、今日上传均排除回收站；回收站数量单独统计；今日访问按 `document_access_log` 行数计算，不去重；有效分享为未取消、未过期且未达访问上限的分享；所有时间区间为半开区间 `[from, to)`，“今日”固定按 UTC+8 自然日计算；访问次数包含预览、下载和分享内容访问。
10. **不做兼容**：不迁移存量知识库文档，不增加 AiBridge 开关，不保留旧上传入口的兼容分支。

---

## 4. 系统架构

### 4.1 模块与依赖

新增纵向切片模块 `backend/modules/MudAdmin.Modules.DocumentLibrary`，对外称“文档中心”。

```text
MudAdmin.Modules.DocumentLibrary/
├─ Domain/                 Document、DocumentCategory、DocumentTag、DocumentShare、DocumentPermission、DocumentAccessLog
├─ Application/            Commands、Queries、Validators、上传白名单策略与用例编排
│  └─ Ports/               IDocumentRepository、IDocumentAccessChecker 等模块内端口
├─ Persistence/            FreeSql 仓储、显式实体映射、DocumentAccessChecker、IDocumentKnowledgeImportGuard 实现
├─ ReadModels/             IQueryHandler、投影 DTO
├─ Controllers/            管理端与匿名分享端点
├─ Dtos/                   Vo/Bo
├─ Jobs/                   DocumentRecycleCleanupJob、DocumentAccessLogCleanupJob
├─ Events/                 DocumentPurgedEvent 等 Outbox 事件与消费者
├─ Install/                IInstallSeedContributor（菜单、按钮权限码、内置分类）
└─ DocumentLibraryModule.cs
```

依赖约束：

- 模块只能引用 `MudAdmin.SharedKernel`、`MudAdmin.Api.Contracts`、`MudAdmin.Infrastructure.Abstractions` 及框架层抽象。
- 模块不得引用 `MudAdmin.Application`、`MudAdmin.Domain`、适配器、组合根或其他业务模块。
- `IDocumentFileStore` 定义在 `MudAdmin.Api.Contracts.Documents`；实现位于 `MudAdmin.Application/System/DocumentFileStore.cs`，内部复用 `SysOssUploader`。
- 宿主 `MudAdmin.Api` 与 `MudAdmin.JobWorker` 完成 ProjectReference、模块清单、装配扩展注册；Api 另注册 `AddApplicationPart`。

### 4.2 领域模型与表设计

所有实体使用显式 FreeSql 映射；主键、审计字段、逻辑删除和乐观锁沿用项目基类。时间统一由 `TimeProvider` 提供，持久化为 UTC。

#### `document`

| 列 | 类型 | 说明 |
| --- | --- | --- |
| `id` | bigint PK | 雪花 ID |
| `name` | varchar(255) | 文档名称 |
| `code` | varchar(64) | 业务编号，唯一 |
| `category_id` | bigint | 分类 ID |
| `oss_id` | bigint | OSS 对象 ID，唯一二进制来源 |
| `file_suffix` | varchar(16) | 小写扩展名 |
| `content_type` | varchar(150) | 服务端判定的安全 MIME |
| `file_size` | bigint | 字节数 |
| `status` | varchar(16) | `Draft/Published/Archived` |
| `owner_id` | bigint | 上传人 |
| `owner_dept_id` | bigint | 归属部门，用于数据权限兜底 |
| `del_flag` | char(1) | 逻辑删除 |
| `deleted_by` | bigint null | 删除人 |
| `deleted_time` | datetime null | 删除时间 |
| `create_* / update_* / version` | - | 审计与 CAS |

索引：`uk_document_code(code)`、`idx_document_category(category_id)`、`idx_document_owner(owner_id)`、`idx_document_del(del_flag, deleted_time)`、`idx_document_status(status)`。

#### `document_category`

`id/parent_id/name/code/color/icon/sort/description/is_system/create_*/update_*/version`。

- `parent_id=0` 表示根下分类；`ALL` 不入表。
- `code` 唯一；内置分类 `is_system=1`。
- 分类树每次加载全量分类后内存构建；文档分类筛选先解析子树 ID，再分页查询。
- 不保存 `ancestors`，避免移动分类时级联维护冗余路径。

#### `document_tag` 与 `document_tag_binding`

- `document_tag`：`id/name/color/create_*/update_*`，名称唯一。
- `document_tag_binding`：`document_id + tag_id` 唯一索引。
- 使用数量通过 `count(binding.document_id)` 实时汇总。

#### `document_permission`

`id/document_id/subject_type/subject_id/can_view/can_download/can_edit/can_delete/can_share/create_*/update_*`。

- `subject_type`：`User/Dept/Role`。
- 唯一索引：`(document_id, subject_type, subject_id)`。
- 保存 ACL 采用整批覆盖，但必须在事务内校验文档存在、操作者具备授权管理权。

#### `document_share`

`id/document_id/share_code/password_hash/expire_time/visit_count/max_visit/cancelled_by/cancelled_time/create_*/update_*/version`。

- `share_code` 唯一，128-bit 随机。
- `password_hash` 可为空；使用项目现有密码哈希服务。
- 不存 `Expired` 状态；`cancelled_*` 任一非空即为已取消，`expire_time <= now` 即为已过期。
- `max_visit` 可为空；达到上限后拒绝访问。

#### `document_access_log`

`id/document_id/share_id(null)/user_id(null=匿名)/action/ip/user_agent/create_time`。

- `action`：`Preview/Download/SharePreview/ShareDownload`。
- 索引：`(create_time)`、`(document_id, action)`、`(share_id, create_time)`。

### 4.3 CQRS 用例

写命令统一标 `ITransactionalCommand`，仓储保存后调用 `AggregateEvents.MarkSaved`，更新使用 CAS。

- 文档：`UploadDocumentCommand`、`UpdateDocumentCommand`、`PublishDocumentCommand`、`ArchiveDocumentCommand`、`MoveDocumentsCommand`、`DeleteDocumentsCommand`、`RestoreDocumentsCommand`、`PurgeDocumentsCommand`、`PurgeExpiredDocumentsCommand`。
- 分类：`Create/Update/DeleteDocumentCategoryCommand`。
- 标签：`Create/Update/DeleteDocumentTagCommand`。
- 权限：`SetDocumentPermissionsCommand`。
- 分享：`CreateDocumentShareCommand`、`CancelDocumentShareCommand`、`DeleteDocumentShareCommand`。
- 内容读取：`ReadDocumentContentCommand`、`ReadDocumentShareContentCommand`、`ReadDocumentBatchCommand`；访问日志由读取用例在同一事务内写入。
- 知识库导入：`ImportDocumentToKnowledgeCommand` 只发布集成事件；AiKnowledge 的 `ImportAiKnowledgeDocumentCommand` 在独立事务内消费。
- 审计清理：`CleanupDocumentAccessLogsCommand`。

读查询：

- `GetDocumentPageQuery`、`GetDocumentQuery`、`GetCategoryTreeQuery`、`GetTagPageQuery`、`GetRecyclePageQuery`。
- `GetPermissionPageQuery`、`GetDocumentPermissionsQuery`、`GetSharePageQuery`、`ResolveShareQuery`。
- `GetDocumentOverviewQuery`、`GetDocumentByTypeQuery`、`GetDocumentByCategoryQuery`。

领域不变量放在实体工厂/行为中；Handler 只负责权限校验、编排、事务和事件发布。

### 4.4 OSS 文件端口

```csharp
public sealed record DocumentStoredFile(
    long OssId,
    string FileName,
    string ContentType,
    long Size,
    Stream Content);

public interface IDocumentFileStore
{
    Task<DocumentStoredFile> WriteAsync(
        string originalName,
        string contentType,
        long length,
        Stream content,
        CancellationToken ct = default);

    Task<DocumentStoredFile?> ReadAsync(long ossId, CancellationToken ct = default);

    Task DeleteAsync(long ossId, CancellationToken ct = default);
}
```

- `WriteAsync` 复用 `SysOssUploader.UploadAsync`，使用专用配置键 `document-library` 与 `private/document-library/` 对象前缀；未配置专用存储时回退本地私有目录。专用 S3 配置必须为私有桶，否则拒绝上传。
- `ReadAsync` 通过现有 `IStoredFileReader` 读取字节并封装为可释放的 `MemoryStream`，调用方负责 `await using`。
- `DeleteAsync` 必须幂等：对象不存在视为成功，并同步清理 `sys_oss` 记录与翻译缓存。
- 上传落库失败时立即补偿删除；补偿失败记录包含 `oss_id` 的结构化错误日志。
- 彻底删除在业务事务内发布 `DocumentPurgedEvent(ossId)`，Outbox 提交后由消费者删除 OSS；消费者按 `oss_id` 幂等重试。
- 文档 API 永不返回 `sys_oss.Url`；本地静态文件中间件必须拒绝 `private/document-library/` 前缀，通用 OSS 列表、按 ID 查询、下载和预签名端点必须排除/拒绝该前缀。S3 专用桶必须禁用公共访问。

### 4.5 权限模型

#### 功能权限

| 菜单/动作 | 权限码 |
| --- | --- |
| 文档列表 | `document:list` |
| 上传/编辑/删除/预览/下载/分享/发布/归档 | `document:document:{upload,edit,remove,preview,download,share,publish,archive}` |
| 分类 | `document:category:{list,add,edit,remove}` |
| 标签 | `document:tag:{list,add,edit,remove}` |
| 回收站 | `document:recycle:{list,restore,purge}` |
| 权限 | `document:permission:{list,set}` |
| 分享管理 | `document:share:{list,cancel,remove}` |
| 统计 | `document:report:view` |

所有业务 GET 与写操作按项目规范标注动作级 `[OperLog]`。

#### 数据权限与 ACL

统一鉴权入口为 `IDocumentAccessChecker.CheckAsync(user, documentId, action)`：

1. 超管通过。
2. 文档所有者通过。
3. 显式 ACL 命中用户/部门/角色且对应动作开启，通过。
4. 查看/下载未命中 ACL 时，使用 `ApplyDataPermissionAsync` 按 `owner_dept_id` 做部门子树兜底。
5. 其他动作或未命中任何条件，抛 `NotPermissionException`。

ACL 不设授权有效期；权限变更在下一请求生效。设置 ACL 仅允许超管或文档所有者，且必须同时具备 `document:permission:set` 功能权限。保存时携带文档 `version`，在事务内校验版本并更新文档版本后整体替换 ACL 行，避免并发覆盖。发布与归档在 ACL 矩阵中没有独立列，按“编辑”动作判定（授予 `can_edit` 即可发布/归档），不额外引入无消费者的 ACL 列。

列表、详情、预览、下载、编辑、删除、分享、权限设置和统计必须使用同一可见性条件，避免“列表看不到但 ID 可猜”“统计泄露不可见文档”等问题。

### 4.6 关键流程

#### 上传

1. 校验登录、功能权限、扩展名、MIME、大小。
2. `IDocumentFileStore.WriteAsync` 写 OSS。
3. 创建 `Document` 聚合，生成业务编号，保存审计与分类/标签绑定。
4. 事务提交；失败则补偿删除 OSS。

#### 预览/下载

1. 分别校验 `preview` / `download` 功能权限与文档动作权限。
2. 服务端按扩展名映射安全 MIME，不信任客户端 Content-Type。
3. `/preview` 内联返回并设置 `X-Content-Type-Options: nosniff`；`/download` 以附件返回。
4. 写访问日志后返回文件流。

#### 匿名分享

1. 分享链接只包含 22 位分享码：`/#/s/{code}`。
2. 页面通过 `POST /document/public/share/resolve` 提交 `{code,password}` 获取分享元数据；分享设有提取码而未提交时，只回传 `requiresPassword` 信号与有效期（不含文件名/大小/后缀），页面据此展示提取码表单而不是报错；提交了错误提取码才返回“提取码错误”。
3. 预览/下载通过 `POST /document/public/share/content` 提交 `{code,password,download}`，服务端校验取消、过期、访问上限后原子增加访问次数并写日志，再返回文件流。
4. 两个匿名端点均加入认证白名单和限流策略；密码不出现在 URL、日志或分享管理列表明文中。

#### 回收站与彻底删除

1. 删除为逻辑删除，保留删除前状态；普通预览、下载和批量下载默认只读取未删除文档。
2. 回收站预览、下载使用独立端点，必须同时具备 `document:recycle:list` 与对应 `document:document:preview/download` 权限，并通过同一文档可见性规则校验。
3. 恢复在事务内还原。
4. 彻底删除在事务内先锁定文档行，再校验权限与知识库引用，随后删除文档、标签绑定、ACL、分享，并写入 `DocumentPurgedEvent` Outbox。
5. 知识库导入消费也在事务内先锁定同一文档行；两者通过行锁串行化，确保“引用检查后、删除前”不会插入新引用。SQLite 测试/provider 路径使用事务内无字段变化 UPDATE 获取写锁，其他provider使用 `SELECT ... FOR UPDATE`。
6. Outbox 消费者删除 OSS；失败重试且幂等。
7. `RecycleCleanupJob` 按保留期批量调用彻底删除用例，不使用直接 SQL 跨模块删表。

### 4.7 配置

新增 `DocumentLibraryOptions`，全部经 `IOptions<T>` 注入，并同步 `backend/config.manifest.json`：

| 配置 | 默认值 | 消费者 |
| --- | --- | --- |
| `MaxUploadBytes` | 104857600（100 MiB） | 上传用例 |
| `AllowedExtensions` | 文档、图片、PDF、压缩包、音视频等安全白名单 | 上传用例 |
| `RecycleRetentionDays` | 30 | 回收站清理 Job |
| `ShareDefaultExpireDays` | 7 | 创建分享用例 |
| `AccessLogRetentionDays` | 90 | 访问日志清理 Job |
| `OssConfigKey` | `document-library` | 文档专用 OSS 配置解析；缺省回退本地私有目录 |

不增加 `ThumbnailMaxSize`、`OfficePreviewMode`、水印等无真实后端消费者的配置。

### 4.8 菜单与种子

- 模块实现 `IInstallSeedContributor`，菜单 ID 从 `1761400000000020000` 起，按钮码覆盖 §4.5。
- 内置分类：`ALL` 仅前端虚拟根；落库分类为 `OFFICE`（子分类 `WORD/EXCEL/PPT`）、`IMAGE/PDF/ARCHIVE/MEDIA/OTHER`。
- 内置分类属于安装种子，不是演示数据；运行期同步只缺补、不覆盖用户修改。
- 状态字典如确需前端下拉复用，使用模块字典 ID 段并登记种子；否则由前端常量提供，避免无用途字典。

### 4.9 OpenAPI 与契约

- 新增 `document` OpenAPI 分组，所有新控制器必须登记。
- 匿名分享端点放入独立 tag，并在契约测试中验证不要求认证。
- `ContractTests` 允许新增 document schema、operation 和权限目录条目；不得修改既有 document 之外的操作。
- 更新契约基线时使用 `MUDADMIN_CONTRACT_UPDATE=1`，生成后按 operations/schemas 校验为纯增量。

---

## 5. AiKnowledge 整合

文档中心与 AiKnowledge 通过 Contracts 集成事件和查询端口通信，禁止跨模块直写表。

```csharp
public sealed record DocumentImportToKnowledgeRequestedEvent(
    long DocumentId,
    long OssId,
    string FileName,
    string ContentType,
    long FileSize,
    IReadOnlyList<long> KnowledgeIds,
    long OperatorId) : IIntegrationEvent;
```

- 文档中心只发布事件；AiKnowledge 消费并创建知识文档，唯一键 `(document_id, knowledge_id)`，通过 Inbox 与事务内查重保证幂等。
- 文档中心通过 Contracts 查询端口展示“已导入知识库”，不直接查询 `ai_*` 表。
- 彻底删除前通过 Contracts 引用检查端口确认没有知识库引用；存在引用时拒绝彻底删除并提示先移除知识库导入，避免删除仍被 RAG 使用的 OSS 对象。
- 文档中心提供 `IDocumentKnowledgeImportGuard`，AiKnowledge 导入命令在事务内锁定文档行后再查重和写入；彻底删除使用同一行锁。任一并发顺序都得到安全结果：先导入则删除被引用检查拒绝，先删除则导入发现文档不存在并跳过。
- 不复制 OSS 字节；索引管线复用 `IDocumentTextExtractor` 与现有向量化流程。
- 不迁移存量知识文档，不增加回填 `document_id` 的兼容逻辑。

---

## 6. REST 接口

统一返回 `R<T>`，ID 按项目契约序列化为字符串，时间使用 ISO 8601。

| 方法 | 路径 | 说明 | 权限 |
| --- | --- | --- | --- |
| GET | `/document/list` | 分页，支持 keyword/categoryId/tagIds/status | `document:list` |
| GET | `/document/{id}` | 详情 | `document:list` + 数据权限 |
| POST | `/document/upload` | 单文件上传 | `document:document:upload` |
| PUT | `/document/{id}` | 编辑元数据、分类、标签 | `document:document:edit` + ACL |
| POST | `/document/{id}/publish` | 发布 | `document:document:publish` + ACL |
| POST | `/document/{id}/archive` | 归档/重新发布 | `document:document:archive` + ACL |
| DELETE | `/document/{ids}` | 批量移入回收站 | `document:document:remove` + ACL |
| POST | `/document/batch/move` | 批量转移分类 | `document:document:edit` + ACL |
| GET | `/document/{id}/preview` | 内联预览 | `document:document:preview` + ACL |
| GET | `/document/{id}/download` | 附件下载 | `document:document:download` + ACL |
| POST | `/document/batch/download` | 批量打包下载 | `document:document:download` + 逐文档 ACL |
| POST | `/document/{id}/knowledge-import` | 请求导入到指定知识库（只发布集成事件） | `document:document:edit` + ACL |
| GET/POST/PUT/DELETE | `/document/category[/{id}]` | 分类树与 CRUD | `document:category:*` |
| GET | `/document/category/tree` | 分类树 | `document:category:list` |
| GET/POST/PUT/DELETE | `/document/tag[/{id}]` | 标签 CRUD | `document:tag:*` |
| GET | `/document/recycle/list` | 回收站分页 | `document:recycle:list` |
| GET | `/document/recycle/{id}/preview` | 回收站文档内联预览 | `document:recycle:list` + `document:document:preview` + ACL |
| GET | `/document/recycle/{id}/download` | 回收站文档附件下载 | `document:recycle:list` + `document:document:download` + ACL |
| POST | `/document/recycle/restore` | 批量恢复 | `document:recycle:restore` |
| DELETE | `/document/recycle/purge` | 批量彻底删除 | `document:recycle:purge` |
| GET | `/document/permission/list` | 文档维度分页 | `document:permission:list` |
| GET/PUT | `/document/{id}/permissions` | 查询/覆盖 ACL | `document:permission:set` |
| GET | `/document/share/list` | 分享分页 | `document:share:list` |
| POST | `/document/share` | 创建分享 | `document:document:share` + ACL |
| PUT | `/document/share/{id}/cancel` | 取消分享 | `document:share:cancel` |
| DELETE | `/document/share/{id}` | 删除分享 | `document:share:remove` |
| POST | `/document/public/share/resolve` | 匿名校验并返回元数据 | 白名单 + 限流 |
| POST | `/document/public/share/content` | 匿名预览/下载 | 白名单 + 限流 |
| GET | `/document/report/overview` | 指标卡 | `document:report:view` |
| GET | `/document/report/by-type` | 类型分布/明细 | `document:report:view` |
| GET | `/document/report/by-category` | 分类分布/明细 | `document:report:view` |

批量下载必须在打包前逐文档校验下载权限，禁止先打包后鉴权。

---

## 7. 前端设计

### 7.1 管理端结构

```text
frontend/admin/src/
├─ api/document/
│  ├─ index.ts
│  └─ model.d.ts
└─ views/document/
   ├─ list/index.vue
   ├─ category/index.vue
   ├─ tag/index.vue
   ├─ recycle/index.vue
   ├─ permission/index.vue
   ├─ permission/permission-modal.vue
   ├─ share/index.vue
   └─ report/index.vue
```

- 请求统一使用 `runtime.http`，接口类型放 `api/document`。
- 权限使用 `hasAccessByCodes`；按钮权限码与后端一致。
- 卡片/列表共用查询、选中态和批量动作；未选中时批量按钮禁用。
- 分类树、标签使用数量、分享状态均由服务端口径计算。
- 图表复用 `echarts`，不引入第二套图表库。

### 7.2 公共分享页

- 新增 admin 路由 `/#/s/{code}`，位于空白布局，不进主导航。
- 页面只展示分享元数据；密码输入通过 POST Body 提交。
- 内容预览/下载调用匿名 POST 端点并接收 Blob。
- 分享码从路由读取，不写入查询字符串；页面不展示 OSS ID、内部路径或密码哈希。

### 7.3 Office 与文本预览

```text
src/components/office-preview/
├─ index.vue
├─ renderers/docx.vue
├─ renderers/excel.vue
├─ renderers/pdf.vue
├─ renderers/pptx.vue
├─ renderers/text.vue
└─ use-document-blob.ts
```

| 格式 | 组件 | 版本 | 许可证 |
| --- | --- | --- | --- |
| DOCX | `@vue-office/docx` | 1.6.3 | MIT |
| XLSX/XLSM | `@vue-office/excel` | 1.7.14 | MIT |
| PDF | `@vue-office/pdf` | 2.0.10 | MIT |
| PPTX | `@file-viewer/pptx` | 3.3.7 | Apache-2.0 |
| TXT/MD/JSON/XML/LOG/CSV | 内置文本渲染 | - | - |

定稿说明：

- `@meshesha/pptxjs@2.0.0` 的 npm 标签虽为稳定版，但包内 README/CHANGELOG 仍标记 `alpha.0/unreleased`，不作为生产默认。
- PPTX 使用 `@file-viewer/pptx` 的 Web Worker 解析与按页渲染，外层 Vue 组件负责生命周期和 `destroy()`。
- DOCX/XLSX/PDF 使用 vue-office 封装；三个包的 postinstall 必须加入 pnpm `allowBuilds`，否则根入口可能未生成。
- `.xls` 允许上传和下载，但在线预览明确提示转换为 `.xlsx`，不承诺旧格式保真。
- 所有渲染器通过 `defineAsyncComponent` 动态加载。
- `use-document-blob` 使用 `runtime.http` 携带鉴权头调用 `/preview`，以 Blob 传入渲染器；组件卸载时释放 Object URL。
- 不支持预览的类型显示“暂不支持在线预览，请下载后查看”，不得降级为不可信 HTML 执行。
- 超过预览大小阈值或渲染失败时提供下载入口；宏、脚本、外链内容不得执行。

依赖写入 `frontend/pnpm-workspace.yaml` 的 `catalog:`，admin 使用 `catalog:` 引用；`vue-demi` 与 vue-office 构建脚本白名单一并登记。

---

## 8. 非功能性设计

- **安全**：预览/下载/写操作逐文档鉴权；匿名分享限流；提取码哈希；分享码高熵；文件扩展名与 MIME 双校验；文本不作为 HTML 渲染。
- **审计**：业务操作使用 `[OperLog]`；预览、下载、分享内容访问写 `document_access_log`。
- **并发**：实体更新使用 `Version` CAS；分享访问计数使用原子自增；ACL 整批覆盖使用事务；知识库导入与彻底删除通过文档行锁串行化。
- **时间**：禁止 `DateTime.Now/Today`；使用 `TimeProvider`；UTC 持久化；报表区间为 `[from, to)`。
- **OSS 一致性**：上传失败补偿删除；彻底删除通过 Outbox 幂等清理；禁止在数据库事务中长时间持有 OSS 流。
- **性能**：列表分页与索引；分类全量加载仅限分类维度；报表先应用可见性条件再聚合；批量下载限制数量与总大小。
- **可观测性**：OSS 补偿失败、Outbox 重试、Job 失败均有结构化日志；不使用“通知成功”作为验收证据。

---

## 9. 测试方案

### 9.1 后端单元测试

- 文档状态机：草稿发布、归档、重新发布、非法迁移拒绝。
- 分类：编码唯一、禁止成环、最大深度、内置分类保护、非空分类禁止删除。
- 标签：名称校验、绑定/解绑、删除前检查引用。
- ACL：主体类型、动作矩阵、所有者和超管规则。
- 分享：128-bit 码格式、提取码校验、取消/过期/访问上限、原子计数。
- 业务编号：格式与唯一性。

### 9.2 后端应用与离线集成测试

- 上传成功；OSS 写入后落库失败触发补偿删除。
- 预览权限与下载权限分离；无权限 IDOR 返回拒绝；普通端点拒绝回收站文档，回收站端点要求回收站与内容权限同时满足。
- 部门数据权限、本人、ACL 四类可见性结果一致。
- 列表映射批量回填分类、标签与知识库导入状态，避免逐文档 N+1 查询。
- 逻辑删除/恢复/彻底删除；Outbox 事件提交后删除 OSS，重复消费幂等。
- 彻底删除与知识库导入共用文档行锁；SQLite 事务写锁路径、非事务拒绝、引用存在时禁止删除均有覆盖。
- 回收站保留期 Job 只处理到期文档；访问日志 Job 只清理过期日志；重复执行、崩溃重试、分批游标、固定 `TimeProvider`、Quartz misfire 与双执行防护均有覆盖。
- ACL 授权/撤销后下一请求生效；角色、部门成员变化按当前身份实时计算；元数据、分类、标签、ACL、分享更新冲突由文档 `version` CAS 拒绝。
- 匿名分享 resolve/content：错误密码、过期、取消、超限、限流、计数与日志。
- 直连本地 `private/document-library/` 静态 URL 返回 404；通用 OSS 列表、按 ID 查询、下载、预签名端点不返回/不服务文档私有对象；文档 API 不泄露 `sys_oss.Url`。
- 彻底删除前存在 AiKnowledge 引用时拒绝删除；移除引用后可成功删除 OSS。
- 批量下载逐文档鉴权，任一文档无权限则整批拒绝。
- 报表与列表可见性一致，时间区间边界正确。
- AiKnowledge 导入事件重复投递只创建一条知识文档；文档不可锁定时跳过导入；导入命令必须进入事务管道。

### 9.3 契约与架构门禁

- `ArchTests`：模块依赖边界、实体命名、显式映射、配置清单与配置消费、禁用本地时钟、OpenAPI 分组相关约束；将 DocumentLibrary 纳入 OperLog 与匿名授权扫描，或增加等价的模块级测试。
- 种子 ID 由运行期 `InstallSeedValidator` 与 UnitTests 校验，不声称由 ArchTests 覆盖；600 行文件上限当前仅约束 Workflow，不作为 DocumentLibrary 的通用门禁。
- `ContractTests`：新增 document operations/schemas 必须为纯增量；权限目录基线必须精确更新，新增、删除、改名都不能遗漏；匿名端点认证要求正确；黄金报文覆盖 ID/时间/枚举序列化。
- 使用 `backend/tools/contract-gate.ps1 -UpdateBaseline` 统一重生 OpenAPI、权限目录和黄金报文三类基线；生成后逐类审查 diff，再运行普通契约门禁。前端 API 漂移检查直接消费 OpenAPI 基线，新增前端路径前必须先更新基线。
- 配置清单双向校验：每个新增配置键都有真实消费者。

### 9.4 前端测试

- API 模块：路径、权限码、ID 字符串、Blob 响应类型。
- 列表：卡片/列表切换、筛选、批量按钮禁用、错误态。
- 分类：树构建、展开/折叠、内置分类只读。
- 权限弹窗：主体选择、全选、保存载荷。
- 分享页：密码 POST、错误密码、过期、取消、内容 Blob 获取。
- OfficePreview：按扩展名分发、动态加载、Object URL 释放、不支持类型降级。
- 报表：指标卡、图表数据、空数据、权限过滤。
- 工具函数：分类树构建/展开、分享状态推导边界、分享码脱敏、体积与下载名格式化。
- 回收站：批量按钮按选中态禁用、恢复与彻底删除调用参数。
- 列表补充：知识库导入入口加载可选知识库。

### 9.5 浏览器验收

1. 上传 DOCX/XLSX/PDF/PPTX/TXT，分别预览与下载。
2. 无预览权限但有下载权限（及反向场景）验证端点隔离。
3. 创建分享，匿名访问正确/错误密码、过期、取消、访问上限。
4. 回收站恢复与彻底删除，确认 OSS 对象最终删除。
5. 切换用户/部门/角色验证列表、详情、统计范围一致。
6. 7 个页面分别验证首屏、空态、加载态、错误态和移动端窄屏回退。

---

## 10. 实施阶段

阶段是交付顺序，不是兼容或迁移策略；最终代码只保留一套实现。

| 阶段 | 交付内容 | 完成判据 |
| --- | --- | --- |
| 阶段 1：领域与基础设施 | 模块骨架、Contracts 文件端口、Application OSS 适配器、实体/映射/仓储、配置、菜单种子、OpenAPI 分组 | 后端构建通过；ArchTests/ContractTests 新增部分通过 |
| 阶段 2：核心业务 | 文档上传/编辑/发布/归档/删除/恢复、分类、标签、预览/下载、批量操作、访问日志 | 领域与应用测试通过；权限与 IDOR 用例通过 |
| 阶段 3：安全与运营 | ACL、分享、匿名端点、限流、回收站/访问日志 Job、Outbox OSS 清理、报表 | 分享与并发测试通过；OSS 一致性用例通过 |
| 阶段 4：前端 | 7 个管理页面、公共分享页、OfficePreview、API/types、catalog 与构建白名单 | 前端 lint/typecheck/test:unit/boundaries 通过；浏览器主链路通过 |
| 阶段 5：知识库整合 | Contracts 导入事件、AiKnowledge 幂等消费、文档中心导入状态查询 | 重复事件幂等测试通过；跨模块边界门禁通过 |
| 阶段 6：全量验收 | 后端全套门禁、前端全部门禁、契约基线增量核验、文档逐项核对 | 全部绿色，无未闭合字段/配置/接口 |

---

## 11. 验收标准

- 7 个页面与原型主链路一致，上传到统计闭环可用。
- 文档列表、详情、预览、下载、批量操作、报表使用同一数据可见性口径。
- 预览与下载权限独立；IDOR、部门权限、ACL、所有者、超管场景全部覆盖。
- 分享匿名访问受分享码、提取码、取消、过期、访问上限和限流约束。
- 回收站保留期与访问日志清理 Job 可验证；彻底删除最终删除 OSS 对象。
- Office 四类格式与文本预览可用，失败时明确降级下载。
- AiKnowledge 通过 Contracts 导入，不跨模块直写表，不复制字节。
- 后端：`ArchTests`、`ContractTests`、`UnitTests`、`Modules.Demo.Tests`、`Modules.DocumentLibrary.Tests`、`Modules.AiKnowledge.Tests`、`Modules.Workflow.Tests`、离线 `IntegrationTests` 全绿。
- 前端：`pnpm lint`、`pnpm typecheck`、`pnpm test:unit`、`pnpm check:boundaries`、`pnpm build:admin` 全绿。
- 文档中每个字段、配置、接口、权限码、页面和测试均能在最终代码中找到对应实现；不存在仅为未来预留的字段或开关。

---

## 12. 风险与缓解

| 风险 | 影响 | 缓解 |
| --- | --- | --- |
| ACL 与部门权限叠加复杂 | 越权或漏授权 | 单一 `IDocumentAccessChecker`；列表与报表复用条件；IDOR 集成测试 |
| OSS 外部 I/O 与数据库不一致 | 孤儿对象或记录指向缺失对象 | 上传补偿删除；彻底删除 Outbox 幂等；失败结构化日志与重试 |
| vue-office 维护活跃度较低 | 上游修复滞后 | 固定版本、记录许可证、浏览器回归、渲染失败降级下载 |
| 复杂 Office 保真度有限 | 复杂表格/SmartArt 展示差异 | 明确支持边界；大文件与失败降级；不承诺高保真编辑 |
| 匿名分享暴露 | 暴力猜测或密码攻击 | 128-bit 码、提取码哈希、限流、有效期、取消、审计 |
| 报表大表性能 | 查询慢 | 可见性条件下聚合、必要索引、限制时间范围与批量大小 |

## 13. 实现核对结论（2026-12 全量走查）

### 13.1 与方案一致的部分

- 模块布局、依赖边界、实体/表/索引、OSS 私有前缀与通用 OSS 端点排除、Outbox 事件清理、两个清理 Job 及 `Scheduling:Jobs` 触发器、配置清单与消费者、菜单/按钮权限码与内置分类种子、OpenAPI `document` 分组均已按本方案落地。
- 权限链路：功能权限（`RequirePermission`）+ `IDocumentAccessChecker`（所有者 / 显式 ACL / 部门数据权限兜底）在列表、详情、预览、下载、回收站、分享、报表间复用同一可见性条件；预览与下载端点、权限码分离；批量下载逐文档鉴权后打包。
- 分享安全：128-bit 分享码、提取码仅 POST Body 且哈希存储、状态由时间实时推导、访问计数原子自增、匿名端点限流与白名单。
- AiKnowledge 整合：`DocumentImportToKnowledgeRequestedEvent` 只发布事件，AiKnowledge 侧 Inbox + 唯一键幂等消费，删除前引用检查，导入与彻底删除共用文档行锁。

### 13.2 本次走查修复的缺陷

| # | 位置 | 缺陷 | 修复 |
| --- | --- | --- | --- |
| 1 | `DocumentCategory.ValidatePlacement` | `categoryId=0`（新建）与 `parentId=0`（根级）被判为“父节点无效”，导致**新建根级分类必然失败** | 仅当 `categoryId != 0` 时比较自身与父节点 |
| 2 | `IDocumentAccessChecker` | 发布/归档未映射到任何 ACL 动作，只有所有者能发布，授予“编辑”的协作者无法发布 | 发布/归档按 `can_edit` 判定（含 `DocumentPermission.Allows`） |
| 3 | `ResolveShareQueryHandler` | 未提交提取码直接报“提取码错误”，公共分享页首屏红屏；`RequiresPassword` 字段无消费者 | 未提交时只回传 `requiresPassword` 信号（不含文件元数据），提交错误提取码才报错 |
| 4 | `ImportDocumentToKnowledgeCommandHandler` | 未取文档行锁，与彻底删除的“引用检查后插入引用”竞态未消除 | 改为 `GetForUpdateAsync`，与彻底删除串行化 |
| 5 | 内容读取用例 | 预览/下载返回存储层 Content-Type，未使用文档记录的权威 MIME | 统一使用 `Document.ContentType` |
| 6 | `DocumentUploadPolicy` | 客户端未声明或声明 `octet-stream` 即拒绝上传 | 仅当声明了具体类型且与扩展名不符时拒绝 |
| 7 | 分类/标签命令 | 编码/名称重复落到唯一索引抛数据库异常 | 写库前给出“分类编码已存在”“标签名称已存在”业务提示 |
| 8 | `DocumentCategoryVo` / `DocumentTagVo` | 缺少创建/更新时间，分类页与标签页“修改记录”列恒为空 | VO 补 `createTime/updateTime` 并投影 |
| 9 | 文档列表页 | 无知识库导入入口，`POST /document/{id}/knowledge-import` 无前端消费者 | 增加导入入口、目标知识库选择与状态展示闭环 |
| 10 | 文档列表页 | 未知状态值直接下标取值导致渲染崩溃；切换卡片/列表清空选中态 | 状态展示兜底 `documentStatusTag`；视图切换共用同一选中集合 |
| 11 | 分类/标签页 | 表单校验失败被 `instanceof Error` 吞掉，保存无任何反馈 | 校验与提交分离，失败按业务错误提示 |
| 12 | 公共分享页 | 首屏误报“提取码错误”；`requiresPassword` 未使用 | 按信号展示提取码表单，错误码才提示 |
| 13 | OfficePreview | 文本渲染器静态引入，未按方案动态加载 | 改为 `defineAsyncComponent` |
| 14 | 报表页 | 概览缺字段时整页白屏 | 概览空值兜底 |

### 13.3 测试与门禁

- 新增后端用例：根级分类创建、分类编码唯一、标签名称唯一与列表使用数量/时间、分享 resolve 未提交提取码只回信号、导入知识库先取行锁、编辑 ACL 可发布归档且不可分享。
- 更新后端用例：ACL 动作矩阵（发布/归档归入编辑）。
- 新增前端用例：`shared.ts` 工具函数、分类页只读与删除、回收站批量禁用与恢复/彻底删除、分享页脱敏与状态/取消、报表指标与空态/无权限、列表知识库导入入口；重写公共分享页用例（信号 → 表单 → 元数据 → 内容 Blob）。
- 结果：`ArchTests` 85、`ContractTests` 135、`Modules.DocumentLibrary.Tests` 74、`Modules.AiKnowledge.Tests` 97 全绿；前端 `typecheck`、`eslint`、`prettier` 与文档相关 `test:unit`（10 个文件 42 例）全绿。
