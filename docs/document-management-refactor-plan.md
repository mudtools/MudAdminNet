# 文档管理功能重构方案（PRD + 系统架构设计）

> 角色：产品经理 + 系统架构师
> 依据：`images/文档原型设计/` 下 11 张原型图（文档列表 ×2、分类管理、新建分类、标签管理、新增标签、回收站、权限管理、配置权限、分享管理、统计报表）
> 基线代码：当前 `MudAdmin.Net`（.NET 10 + DDD/CQRS + FreeSql + Vben/antdv-next）
> 结论先行：**新增独立纵向切片模块 `MudAdmin.Modules.DocumentLibrary`（文档中心），以 OSS 为唯一二进制存储、以既有权限/种子/前端范式落地；AiKnowledge 通过「导入知识库」按需接入文档（不做存量迁移）；Office 文档采用纯前端开源组件直接渲染，不依赖服务端转换。**

---

## 1. 背景与目标

### 1.1 背景
原型呈现的是一个**企业级文档中心**：文档列表（卡片/列表双视图）、树形分类、标签、回收站、文档级权限（用户/部门/角色 × 查看/下载/编辑/删除/分享）、分享管理（分享码/提取码/有效期/访问次数）、统计报表。

而当前项目**没有独立文档中心**，与"文档"相关的能力分散在三处：

| 现有资产 | 位置 | 能力 | 局限 |
| --- | --- | --- | --- |
| 知识库文档 | `backend/modules/MudAdmin.Modules.AiKnowledge` | 知识库→知识文档上传、抽取、分段、向量化、引用 | 仅服务于 RAG；只有"知识库/文档"两级；无分类树、标签、回收站、文档级 ACL、分享、统计 |
| 文件管理 | `frontend/admin/src/views/system/oss`、`SysOss`(`sys_oss`) | 通用对象存储上传/下载/列表 | 纯文件托管，无业务元数据/权限/分类/分享 |
| 文档能力适配器 | `backend/framework/MudAdmin.Documents` | Excel 导入导出、PDF 导出、打印渲染 `IDocumentRenderer`、文本抽取 `IDocumentTextExtractor` | 是"能力"而非"业务"，无文档实体/生命周期 |

### 1.2 目标
1. **产品目标**：交付与原型一致的文档中心，覆盖文档全生命周期（上传 → 分类/标签 → 预览/下载 → 权限/分享 → 回收站 → 统计）。
2. **架构目标**：
   - 文档二进制**只存 OSS 一份**（`oss_id` 引用），杜绝字节重复存储；
   - 权限**两级治理**：功能权限（菜单按钮码）+ 数据权限（部门子树兜底 + 文档级 ACL）；
   - 遵循既有模块范式（纵向切片、CQRS、事务、审计、种子、门禁），**不引入第二套上传管道**；
   - 与 AiKnowledge **解耦并打通**，避免"知识库文档 / 文档中心文档"两套并存。
3. **非目标（本期不做）**：在线协同编辑、文档版本历史（原型未体现，列入 P2）、全文检索（P2）、OA 审批流（复用工作流另行立项）。

### 1.3 名词
- **文档（Document）**：业务文档实体，持有元数据 + `oss_id` 引用，是权限/分享/回收站的主体。
- **分类（Category）**：树形多级分类，文档归属唯一分类。
- **标签（Tag）**：多对多，文档可打多个标签。
- **ACL（文档级权限）**：按 用户/部门/角色 授予 查看/下载/编辑/删除/分享 五类动作。
- **分享（Share）**：对外可访问的分享码/链接，带可选提取码与有效期。

---

## 2. 原型解读（功能地图）

```
文档管理（一级目录 /document）
├─ 文档列表     /document/list       卡片 + 列表双视图，左分类树 + 顶部筛选 + 批量操作
├─ 分类管理     /document/category    树形表格，多级分类，新增/编辑/删除
├─ 标签管理     /document/tag         标签 CRUD，颜色，使用次数
├─ 回收站       /document/recycle     恢复 / 彻底删除 / 批量
├─ 权限管理     /document/permission  文档维度列表 → 设置权限（ACL 矩阵弹窗）
├─ 分享管理     /document/share       分享码/链接/密码/有效期/访问次数/取消
└─ 统计报表     /document/report      6 指标卡 + 类型环形图 + 分类柱状图 + 明细表
```

各页面关键元素（已核对原型）：

| 页面 | 核心字段/控件 |
| --- | --- |
| 文档列表 | 关键字（文档名称）、标签筛选、视图切换（卡片/列表）、上传、新建分类、批量删除/下载/分享/转移；卡片含缩略图、类型·大小、状态、分类、标签、编号、上传人、日期、行操作（预览/下载/分享/权限/删除）；列表表格列：序号/缩略图/名称/编号/状态/大小/分类/标签/创建人/操作 |
| 分类管理 | 树形表格列：分类名称/编码/颜色/排序/描述/修改记录；查询、重置、新增分类、全部展开/折叠；内置分类：全部文档(ALL)、办公文档(OFFICE→Word/Excel/PPT)、图片资料(IMAGE)、PDF、压缩文件(ARCHIVE)、影音(MEDIA)、其他(OTHER) |
| 新建分类 | 上级分类、分类名称(*)、分类编码、图标、排序(默认100)、分类颜色(选择器+预览)、描述 |
| 标签管理 | 标签名称、标签颜色、使用次数、修改记录；新增标签含名称(*，≤64)/颜色 |
| 回收站 | 规则提示条；列：名称/编号/大小/分类/创建人/删除时间/操作；预览/下载/恢复/彻底删除；批量恢复/批量彻底删除 |
| 权限管理 | 文档维度列表（文档名称/编号/分类/创建人/创建时间）→「设置权限」 |
| 配置权限 | 授权对象（用户/部门/角色单选）+ 选择对象；权限矩阵（对象类型/对象名称/查看/下载/编辑/删除/分享/移除）；全部权限；保存/取消 |
| 分享管理 | 分享码查询；列：文件名称/文档编号/分类/分享人/分享码/分享链接(复制)/密码/访问次数/过期时间/状态/操作（取消/删除） |
| 统计报表 | 6 指标卡（文档总数、总大小、今日上传、今日访问、分享数量、回收站）；按类型环形图、按分类柱状图；类型/分类明细表 |

---

## 3. 产品方案

### 3.1 信息架构与菜单
一级目录「文档管理」挂 7 个菜单；沿用既有 `sys_menu` 驱动（种子定义于 C# `MenuSeed`），前端路由与组件路径如下：

| 菜单 | 路由 | 组件路径 | 权限码（菜单 C 型，须与列表端点一致） |
| --- | --- | --- | --- |
| 文档管理（目录） | - | - | - |
| 文档列表 | `document/list` | `document/list/index` | `document:list` |
| 分类管理 | `document/category` | `document/category/index` | `document:category:list` |
| 标签管理 | `document/tag` | `document/tag/index` | `document:tag:list` |
| 回收站 | `document/recycle` | `document/recycle/index` | `document:recycle:list` |
| 权限管理 | `document/permission` | `document/permission/index` | `document:permission:list` |
| 分享管理 | `document/share` | `document/share/index` | `document:share:list` |
| 统计报表 | `document/report` | `document/report/index` | `document:report:view` |

### 3.2 功能清单与业务规则

**（1）文档列表 / 上传**
- 列表：`keyword`（名称/编号模糊）、`categoryId`（含子树）、`tagIds`、`status` 过滤；双视图共用同一分页接口，前端仅切换渲染方式。
- 上传：单文件经 `/document/upload`（multipart），落 OSS 得 `oss_id`，生成业务编号；支持批量上传。默认状态 `草稿`（与原型一致），可编辑元数据。
- 预览/下载：鉴权通过后返回流或临时 URL；敏感动作写访问日志。
- 批量：删除（进回收站）、下载（打包 zip）、分享（批量建分享）、转移（改分类）。
- 列表可见性 = 部门数据权限子树 ∪ 本人创建 ∪ ACL 显式授权 ∪ 公开（见 §4.5）。

**（2）分类管理**
- 树形多级；字段：上级、名称、编码（唯一）、颜色、图标、排序、描述。
- 规则：有子分类或含文档的分类禁止删除（或删除时二次确认级联策略）；编码唯一；内置分类不可删（`is_system=1`）；排序同级唯一可选。
- 提供默认分类种子（全部文档/办公文档/图片/PDF/压缩/影音/其他）。

**（3）标签管理**
- CRUD，名称唯一（或同租户唯一）；颜色十六进制；`use_count` 由绑定关系维护（删除文档/解绑时回减）。
- 新增标签校验：非空、≤64、重名拒绝。

**（4）回收站**
- 文档删除 = 逻辑删除（`del_flag=1` + `deleted_by/deleted_time`），列表默认排除。
- 恢复 = 还原 `del_flag=0`；彻底删除 = 删 OSS 对象 + 物理删记录（含分段/绑定/ACL/分享级联）。
- 自动清理：保留 `RecycleRetentionDays`（默认 30 天）后由 Job 彻底删除；原型提示条补充"到期自动清理"文案。

**（5）权限管理（文档级 ACL）**
- 入口：文档维度列表 → 对某文档「设置权限」。
- 权限项：查看 / 下载 / 编辑 / 删除 / 分享（注意：**"删除"是权限项，操作列动作应叫"移除"以消除歧义**，见 §9）。
- 主体：用户 / 部门 / 角色；支持批量选择对象、行/列全选。
- 生效规则：超管全通；拥有者全通；显式 ACL 授权；未命中则退回部门数据权限兜底。
- 建议补充原型缺失项（列为 P1 可选）：**可见范围（公开/内部/指定）**、**授权有效期 `expires_at`**；架构上表结构预留字段。

**（6）分享管理**
- 生成分享码（16 位短码）+ 可选提取码；分享链接 `https://<host>/#/s/{code}`；有效期（默认 7 天，可配置）。
- 访问：公开端点校验 code/提取码/过期/状态，命中则计数 +1 并返回文件访问；**分享是独立授权通道**（不依赖登录，但受文档 ACL 的"分享"授权约束创建）。
- 状态：分享中 / 已取消 / 已过期；操作：取消（幂等置状态）/ 删除。
- 安全：分享码与提取码脱敏展示；访问加限流；记录访问 IP/UA。

**（7）统计报表**
- 指标卡：文档总数、总大小、今日上传、今日访问（预览+下载+分享访问）、分享数量（有效）、回收站数量。
- 图表：按文件类型分布（环形）、按分类分布（柱状）。
- 明细表：类型维度、分类维度的数量与大小。
- 增强（P1）：**时间范围筛选**、环比趋势、导出。

### 3.3 状态与生命周期
- 文档状态：`草稿(Draft)` → `已发布(Published)`（可选）→ `归档(Archived)`（P2）；删除走 `del_flag`。
- 索引/预览状态（若接入 AiKnowledge）：`待处理/处理中/已就绪/失败`，复用 AiKnowledge 的状态机思路。
- 分享状态：`Active / Cancelled / Expired`。

---

## 4. 系统架构方案

### 4.1 模块划分与命名
- 新增纵向切片模块：**`backend/modules/MudAdmin.Modules.DocumentLibrary`**（对外称"文档中心/Document Library"）。
  - 命名刻意避开框架适配器 `MudAdmin.Documents` 与实体 `Document` 的重名，满足"模块名不得与模块内实体类名同名"约束。
- 目录范式（与 `MudAdmin.Modules.AiKnowledge` 对齐）：
  ```
  MudAdmin.Modules.DocumentLibrary/
  ├─ Domain/            Document、DocumentCategory、DocumentTag、DocumentShare、DocumentPermission、DocumentAccessLog、DocumentStatus
  ├─ Application/
  │  ├─ Commands.cs     (分文件：Document/Category/Tag/Share/Permission)
  │  ├─ Queries.cs
  │  ├─ Validators.cs
  │  └─ Ports/          IDocumentRepository、IDocumentAccessChecker、IDocumentFileStore(? 用 Contracts 端口)
  ├─ Persistence/       Repository + IEntityMappingContributor
  ├─ ReadModels/        QueryHandlers（FreeSql ISelect → DTO）
  ├─ Jobs/              RecycleCleanupJob、ShareExpireJob、AccessLogCleanJob
  ├─ Notifications/     （可选：DocumentShared 集成事件，通知/审计）
  ├─ Controllers/       DocumentController、DocumentCategoryController、...、DocumentShareController(匿名访问)
  ├─ Dtos/              Vo/Bo/Mapping
  └─ DocumentLibraryModule.cs  (Assembly + AddMudAdminDocumentLibraryModule)
  ```
- 宿主接线三处：`MudAdmin.Api.csproj` ProjectReference、模块清单 `moduleAssemblies`、`AddMudAdminDocumentLibraryModule`（Api 另 `AddApplicationPart`）。
- 依赖面：仅允许引用 `SharedKernel` / `Api.Contracts` / `Infrastructure.Abstractions`（`InfrastructureBoundaryTests` 门禁）。

### 4.2 领域模型与表设计（FreeSql CodeFirst，显式映射）

> 所有实体继承 `AuditableEntity`（含 `CreateDept/CreateBy/CreateTime/UpdateBy/UpdateTime`）；需乐观锁的继承 `ConcurrencyEntity`（`Version`）；需软删的继承 `LogicalDeleteEntity`（`DelFlag`）。雪花主键、审计字段由 AOP 统一处理。

**`document`（文档主表 `Document : LogicalDeleteEntity, IAggregateRoot`）**

| 列 | 类型 | 说明 |
| --- | --- | --- |
| id | bigint PK | 雪花 |
| name | varchar(255) | 文档名 |
| code | varchar(64) | 业务编号（`DOC-{TYPE}-{yyyyMMdd}-{seq}`，唯一） |
| category_id | bigint | 分类 |
| oss_id | bigint | OSS 引用（唯一二进制来源） |
| file_suffix | varchar(32) | 扩展名 |
| content_type | varchar(150) | MIME |
| file_size | bigint | 字节 |
| thumbnail_oss_id | bigint null | 缩略图（图片/文档首屏） |
| status | varchar(16) | Draft/Published/Archived |
| owner_id | bigint | 上传人 |
| owner_dept_id | bigint | 归属部门（数据权限用） |
| visibility | tinyint | 0 私有 / 1 部门 / 2 公开（ACL 兜底扩展点） |
| del_flag | char(1) | 逻辑删除（回收站） |
| deleted_by | bigint null | 删除人 |
| deleted_time | datetime null | 删除时间 |
| create_* / update_* / version | - | 审计与 CAS |

索引：`uk_document_code(code)`、`idx_document_category(category_id)`、`idx_document_owner(owner_id)`、`idx_document_del(del_flag, deleted_time)`。

**`document_category`（`DocumentCategory : ConcurrencyEntity`）**

| 列 | 类型 | 说明 |
| --- | --- | --- |
| id | bigint PK | |
| parent_id | bigint | 0=根 |
| name | varchar(100) | |
| code | varchar(64) | 唯一 |
| color | varchar(16) | 十六进制 |
| icon | varchar(64) | 图标名 |
| sort | int | 默认 100 |
| description | varchar(500) | |
| is_system | tinyint | 内置不可删 |
| ancestors | varchar(500) | 祖先路径（便于子树查询，可选） |

索引：`uk_document_category_code(code)`、`idx_document_category_parent(parent_id)`。

**`document_tag`（`DocumentTag : AuditableEntity`）**：`id/name(唯一,64)/color/use_count`。
**`document_tag_binding`（绑定表）**：`document_id + tag_id` 唯一索引；用于多对多与 `use_count` 维护。

**`document_permission`（ACL，`DocumentPermission : AuditableEntity`）**

| 列 | 说明 |
| --- | --- |
| id / document_id | |
| subject_type | User / Dept / Role |
| subject_id | 对象 ID |
| can_view / can_download / can_edit / can_delete / can_share | tinyint(1) |
| expires_at | datetime null（有效期，预留） |

唯一：`uk_doc_perm(document_id, subject_type, subject_id)`。

**`document_share`（`DocumentShare : ConcurrencyEntity`）**：`id/document_id/share_code(唯一)/password_hash(null)/expire_time/visit_count/max_visit(null)/status(Active/Cancelled/Expired)/created_by/create_time`。

**`document_access_log`（`DocumentAccessLog`，轻量审计，可定期清理）**：`id/document_id/user_id(null=匿名)/action(View/Preview/Download/ShareAccess)/ip/user_agent/create_time`。索引 `(create_time)`、`(document_id, action)`。

> 与 `sys_oss` 关系：`document.oss_id → sys_oss.oss_id`。文档中心**不存字节**，彻底删除时联动删除 OSS 对象。

### 4.3 CQRS 用例清单（Mediator）

- 写（标 `ITransactionalCommand`）：
  - `UploadDocumentCommand`、`UpdateDocumentCommand`（改元数据/分类/标签）、`MoveDocumentsCommand`、`DeleteDocumentsCommand`（→回收站）、`RestoreDocumentsCommand`、`PurgeDocumentsCommand`；
  - `Add/Update/DeleteDocumentCategoryCommand`；
  - `Add/Update/DeleteDocumentTagCommand`；
  - `SetDocumentPermissionsCommand`（整批覆盖 ACL）；
  - `CreateDocumentShareCommand`、`CancelDocumentShareCommand`、`DeleteDocumentShareCommand`、`RecordShareAccessCommand`（原子 +1）；
  - `RecordDocumentAccessCommand`（预览/下载访问日志，可异步）。
- 读（`IQueryHandler` 实现于 `ReadModels/`）：
  - `GetDocumentPageQuery`、`GetDocumentQuery`、`GetDocumentPreviewQuery`；
  - `GetCategoryTreeQuery`、`GetTagPageQuery`；
  - `GetRecyclePageQuery`；
  - `GetPermissionPageQuery`、`GetDocumentPermissionsQuery`；
  - `GetSharePageQuery`、`GetShareByCodeQuery`；
  - `GetDocumentOverviewQuery`、`GetDocumentByTypeQuery`、`GetDocumentByCategoryQuery`。
- 领域不变量写在工厂/行为（抛 `DomainException`→601）；Handler 仅编排，禁止逐字段装配。

### 4.4 与 OSS 的集成（唯一上传管道）
- 新增 Contracts 端口（零基础设施依赖）：`MudAdmin.Api.Contracts.Documents.IDocumentFileStore`
  ```csharp
  public sealed record DocumentStoredFile(long OssId, string FileName, string? ContentType, long Size);
  public interface IDocumentFileStore {
      Task<DocumentStoredFile> WriteAsync(string originalName, string? contentType, long length, Stream content, CancellationToken ct = default);
      Task<DocumentStoredFile?> ReadAsync(long ossId, CancellationToken ct = default);
      Task DeleteAsync(long ossId, CancellationToken ct = default);
  }
  ```
- 实现放 `MudAdmin.Application/System/DocumentFileStore.cs`（与既有 `KnowledgeFileWriter` 同法），内部复用 `SysOssUploader.UploadAsync`（`IOssProviderResolver` + `ISysOssRepository`）。**不新建上传逻辑**。
- 装配：`ApplicationExtensions` 注册 `IDocumentFileStore → DocumentFileStore`（Scoped）。

### 4.5 权限模型（两层）

**功能权限（菜单按钮码）**：见 §3.1；写操作叠加 `[OperLog]`，GET 查询也需动作级 `[OperLog]`。

**数据权限（可见性）**：读模型/仓储查询统一叠加 `ApplyDataPermissionAsync(currentUser, dataScope, ...)`（`Infrastructure.Abstractions.Persistence.DataPermission`），得到部门子树可见集；再 OR 上 ACL/本人/公开：

```
可见条件 = ApplyDataPermission(owner_dept_id 在子树)
        OR owner_id = 当前用户
        OR exists(document_permission: 命中 当前用户/其部门/其角色 且 can_view=1 且未过期)
        OR visibility = 公开
```

`IDocumentAccessChecker.CheckAsync(user, documentId, action)` 作为**唯一**鉴权入口：
- `user.IsSuperAdmin` → 通过；
- `document.owner_id == user.UserId` → 通过；
- ACL 命中且对应 action=1 且未过期 → 通过；
- 否则按部门数据权限兜底（查看/下载）；
- 未命中 → `NotPermissionException`（防 IDOR）。
- 下载/预览/编辑/删除/分享控制器**必须先过该 Checker**（对齐 `AiKnowledgeContentReader.GetForUserAsync` 的用法）。

### 4.6 关键流程时序

1. **上传**：`POST /document/upload` → 校验大小/扩展名/配额 → `IDocumentFileStore.WriteAsync`（OSS）→ `Document.Create(...)` 生成编号 → 仓储保存（事务）→ 可选触发 `DocumentUploadedEvent`（缩略图/索引）。
2. **预览/下载**：`GET /document/{id}/content` → `IDocumentAccessChecker(Download)` → OSS 读流 → `RecordDocumentAccess`。预览按 MIME 分流：图片/PDF 直读；Office 见 §7。
3. **分享访问（匿名）**：`GET /document/share/visit/{code}` → 校验状态/过期/提取码 → `RecordShareAccessCommand` 原子 +1（`update ... set visit_count=visit_count+1`）→ 流式返回文件。端点列入认证白名单 + 限流。
4. **回收站清理 Job**：`RecycleCleanupJob`（`MudAdminJob`）扫描 `del_flag=1 且 deleted_time < now-retention` → 物理删 OSS + 级联删记录；`ShareExpireJob` 将过期分享置 `Expired`。

### 4.7 前端结构（admin）
```
frontend/admin/src/
├─ api/document/            index.ts + model.d.ts（复用 @/api/common 的 PageQuery/PageResult）
├─ views/document/
│  ├─ list/index.vue        卡片/列表双视图 + 左分类树 + 工具栏（复用 Page/useAccess/Table）
│  ├─ category/index.vue    树形表格（可参考现有 tree 组件）
│  ├─ tag/index.vue
│  ├─ recycle/index.vue
│  ├─ permission/index.vue  + permission-modal.vue（ACL 矩阵）
│  ├─ share/index.vue
│  └─ report/index.vue      指标卡 + 图表（复用 dashboard/analytics 的 base-chart 能力）
```
- 统一 `runtime.http`，权限用 `hasAccessByCodes`；时间用 `formatDateTime`；`ID` 用 `@/api/common`。
- 卡片/列表共用一套查询与选中状态；批量按钮按选中数联动禁用（修正原型"未选中仍可点"）。
- 水印：全局敏感水印可按原型放在文档容器（可配置开关）。

### 4.8 菜单与种子（遵循规范）
- 模块实现 `IInstallSeedContributor`，菜单 ID 从 `1761400000000020000` 起；按钮码覆盖：`document:list`、`document:document:{upload,edit,remove,download,preview,share}`、`document:category:{list,add,edit,remove}`、`document:tag:{list,add,edit,remove}`、`document:recycle:{list,restore,purge}`、`document:permission:{list,set}`、`document:share:{list,cancel,remove}`、`document:report:view`。
- 内置分类种子（ALL/OFFICE/IMAGE/PDF/ARCHIVE/MEDIA/OTHER + Word/Excel/PPT）走 `InstallSeedData` 或模块 `IInstallSeedContributor`（非演示数据、随安装落库）。
- 字典（可选）：`doc_status`、`doc_share_status`，ID 段 `1761602000000000000` 起。
- 门禁：`ArchTests.SeedDataArchitectureTests` 校验 ID 段与越界；`ConfigManifestArchitectureTests` 校验新增配置键。

### 4.9 配置项（新增 `DocumentLibraryOptions`，同步 `config.manifest.json`）
`MaxUploadBytes`、`AllowedExtensions`、`RecycleRetentionDays`（默认30）、`ShareDefaultExpireDays`（默认7）、`WatermarkEnabled`/`WatermarkText`、`ThumbnailMaxSize`、`OfficePreviewMode`。全部经 `IOptions<T>` 注入，禁止裸读配置。

### 4.10 OpenAPI / 契约
- 新增 `document` 分组（`MudAdmin.Api/OpenApi/OpenApiGroupExtensions.cs`）或在 `resource` 分组下登记；每个新控制器必须落组，否则 `ContractTests` 分组覆盖用例红。
- 契约门禁 `ContractTests`：允许新增 schema/权限目录条目，禁止变更既有；新增后按流程 `-UpdateBaseline` 审查提交。

---

## 5. 与现有 AiKnowledge / OSS 的整合策略（「导入知识库」）

> 决策（已确认）：**文档中心是唯一文档库；AiKnowledge 通过「导入知识库」按需接入文档，不做存量数据迁移、不改变现有知识库上传入口。** OSS 复用既有唯一上传管道。

**（1）导入流程**
1. 在文档列表/文档详情点「导入到知识库」→ 选择目标知识库（可多选）。
2. 文档中心**不复制字节**，仅把 `document.oss_id` 引用交给 AiKnowledge，生成 `AiKnowledgeDocument`（沿用其状态机 `Pending → Processing → Ready/Failed`）。
3. 触发既有索引管线（`AiKnowledgeIndexJob` → `IKnowledgeIndexer` + `IDocumentTextExtractor` + 向量化），文档无需二次上传。

**（2）跨模块契约（禁止跨模块直写表）**
- 在 `MudAdmin.Api.Contracts` 定义导入契约（端口或集成事件），例如：
  ```csharp
  // 集成事件：文档中心发布，AiKnowledge 消费
  public sealed record DocumentImportToKnowledgeRequested(
      long DocumentId, long OssId, string FileName, string? ContentType, long FileSize,
      IReadOnlyList<long> KnowledgeIds, long OperatorId) : IIntegrationEvent;
  ```
- 文档中心只 `IPublisher.Publish`；AiKnowledge 新增 Handler 消费并落 `ai_knowledge_document`，幂等键 `(document_id, knowledge_id)`。
- 文档中心维护「已导入知识库」轻量标记（由读模型/端口查询，不新增跨模块外键）。

**（3）去重与幂等**
- 同一 `(document_id, knowledge_id)` 重复导入不重复建记录（唯一索引 + 幂等消费，`sys_event_inbox` 已保证事件只读一次）。
- 文档中心在文档详情展示「已导入的知识库」列表（读模型经 Contracts 端口查询，不直连 Ai 表）。

**（4）明确不做**
- 不迁移存量 `ai_knowledge_document`；不新增 `document_id` 回填迁移；不改变知识库页面的独立上传入口（保留为轻量场景）。

**（5）P2 可选增强**
- 双向打通：知识库文档详情可回链到文档中心原文；共享抽取/分段缓存（同一 oss_id 只抽取一次）。

---

## 6. 接口清单（REST，基线 `/document`）

| 方法 | 路径 | 说明 | 权限 |
| --- | --- | --- | --- |
| GET | `/document/list` | 分页（keyword/categoryId/tagIds/status/排序） | `document:list` |
| GET | `/document/{id}` | 详情 | `document:list` |
| POST | `/document/upload` | 上传（multipart） | `document:document:upload` |
| PUT | `/document` | 编辑元数据/分类/标签 | `document:document:edit` |
| DELETE | `/document/{ids}` | 删除（进回收站） | `document:document:remove` |
| GET | `/document/{id}/content` | 下载 | `document:document:download` |
| GET | `/document/{id}/preview` | 预览（分流） | `document:document:preview` |
| GET | `/document/category/tree` | 分类树 | `document:category:list` |
| POST/PUT/DELETE | `/document/category[/{id}]` | 分类 CRUD | `document:category:*` |
| GET | `/document/tag/list` / POST/PUT/DELETE | 标签 | `document:tag:*` |
| GET | `/document/recycle/list` | 回收站分页 | `document:recycle:list` |
| PUT | `/document/recycle/restore` | 批量恢复 | `document:recycle:restore` |
| DELETE | `/document/recycle/purge` | 批量彻底删除 | `document:recycle:purge` |
| GET | `/document/permission/list` | 文档维度列表 | `document:permission:list` |
| GET/PUT | `/document/{id}/permissions` | 查询/批量设置 ACL | `document:permission:set` |
| GET | `/document/share/list` | 分享分页 | `document:share:list` |
| POST | `/document/share` | 创建分享 | `document:document:share` |
| PUT | `/document/share/{id}/cancel` | 取消分享 | `document:share:cancel` |
| DELETE | `/document/share/{id}` | 删除分享 | `document:share:remove` |
| GET | `/document/share/visit/{code}` | **匿名**访问（校验码/密码/过期） | 白名单 + 限流 |
| GET | `/document/report/overview` | 指标卡 | `document:report:view` |
| GET | `/document/report/by-type` `by-category` | 图表/明细 | `document:report:view` |

---

## 7. 非功能性设计

- **预览**：图片/PDF 直接流式；Office 文档（docx/xls(x)/pdf/pptx）采用**纯前端开源组件直接渲染**，无需服务端转换，详见 §7.1。
- **大文件**：P2 支持分片上传/断点续传/秒传（按 OSS 指纹去重）。
- **安全**：下载/预览强制过 `IDocumentAccessChecker`；分享端点限流 + 提取码哈希（BCrypt）；分享码脱敏展示；水印（防截屏）。
- **审计**：写操作 `[OperLog]`；预览/下载/分享访问写 `document_access_log`（可定期清理）。
- **并发**：修改用 `Version` CAS（`ConcurrencyEntity`）；分享访问计数用原子 SQL；上传去重（P2）。
- **时间**：统一 `TimeProvider`；UTC 持久化；统计区间用 `QueryDateRange` 半开区间。
- **性能**：列表分页 + 必要索引；统计短期缓存（可选 `ICacheStore`）；缩略图异步生成。

---

### 7.1 Office 前端在线预览方案（调研 + 选型 + 实现）

> 决策（已确认）：采用**纯前端开源组件直接渲染**，不引入服务端 Office→PDF 转换（降低部署复杂度与成本）。

**（1）候选组件调研对比**

| 组件 | 支持格式 | 渲染内核 | 许可证 | Vue3 | 优点 | 风险/局限 |
| --- | --- | --- | --- | --- | --- | --- |
| `@vue-office/docx` / `excel` / `pdf` | docx / xlsx(xls) / pdf | docx-preview / ExcelJS+x-data-spreadsheet / PDF.js | MIT（封装）/ Apache-2.0（内核） | ✅(vue-demi) | 生态最广、API 统一、社区活跃、支持 URL/ArrayBuffer/Blob | 复杂 docx 保真有限；xls 支持较弱 |
| `@vue-office/pptx` | pptx | 自研 pptx-preview（源码付费，npm 可免费使用） | MIT（包） | ✅ | 与上面 API 一致 | pptx 内核源码不可得，长期维护存疑 |
| `@meshesha/pptxjs`（PPTXjs v2） | pptx | 自研 TS + fflate，浏览器/SVG | MIT（完全开源） | ✅（`/vue`） | 纯开源、可放映/编辑、支持 URL/File/Blob | v2 仍 alpha，需回归 |
| `docx-preview`（底层） | docx | DOM | Apache-2.0 | 框架无关 | 完全开源、可深度定制 | 复杂样式/表格/文本框渲染不稳定 |
| `vue-files-preview` | 多格式（office/图片/音视频/md/epub…） | 封装 vue-office + pptx-preview + iframe(pdf) | MIT | ✅ | 一个组件通吃、按需引入 | pdf 走 iframe（难加鉴权头/水印）；pptx 依赖闭源内核 |
| `@pangju666/file-viewer` | office | Microsoft Office Online / OnlyOffice（服务端） | Apache-2.0 | ✅ | 格式全 | 非纯前端，需外网或自建服务，不符"纯前端直渲" |
| `office-preview-kit` | office/wps/pdf | Rust/WASM | 非开源（免费可用） | ✅ | 移动端体验好、WASM 保真高 | 源码不开放，不符"开源"要求 |

**（2）选型结论**
- **主选（推荐）**：`@vue-office/docx` + `@vue-office/excel` + `@vue-office/pdf`（MIT/APache，成熟稳定），**pptx 用 `@meshesha/pptxjs`（MIT 完全开源）**；四者用统一 `<OfficePreview>` 按扩展名分发，差异化的 `src/requestOptions/options` 封装在内部。
- **备选**：若追求"一个组件通吃"且可接受 pptx 内核闭源，用 `vue-files-preview` 或 `@vue-office/pptx`。
- **明确不选**：任何需要服务端转换（OnlyOffice / MS Office Online）或源码不开放的方案，除非后续业务要求高保真且可接受部署成本。

**（3）组件架构**
```
src/components/office-preview/
├─ index.vue           # 统一入口：按扩展名/MIME 分发 + 加载态/错误态/水印
├─ renderers/
│  ├─ docx.vue         # @vue-office/docx
│  ├─ excel.vue        # @vue-office/excel
│  ├─ pdf.vue          # @vue-office/pdf
│  ├─ pptx.vue         # @meshesha/pptxjs
│  └─ text.vue         # txt/md/csv 兜底
└─ use-office-blob.ts  # 用 runtime.http 带 Bearer 拉取 Blob（关键）
```
关键点：下载端点需要 `Authorization` 头，**不能把 URL 直接丢给组件**；先用 `runtime.http` 取回 `Blob`，再以 `Blob/ArrayBuffer` 传入组件 `src`（同源/代理下也不依赖 CORS）。

**（4）核心代码（实现骨架）**
```vue
<!-- src/components/office-preview/index.vue -->
<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { Spin, Alert, Empty } from 'antdv-next';
import { runtime } from '@/runtime';
import DocxRenderer from './renderers/docx.vue';
import ExcelRenderer from './renderers/excel.vue';
import PdfRenderer from './renderers/pdf.vue';
import PptxRenderer from './renderers/pptx.vue';
import TextRenderer from './renderers/text.vue';

const props = defineProps<{ documentId: string | number; fileName: string }>();
const loading = ref(false);
const error = ref('');
const blob = ref<Blob>();
const ext = computed(() => props.fileName.split('.').pop()?.toLowerCase() ?? '');

async function load() {
  loading.value = true; error.value = ''; blob.value = undefined;
  try {
    // 带 Authorization 拉取二进制（与下载共用同一鉴权端点）
    blob.value = await runtime.http.get<Blob>(`/document/${props.documentId}/content`, {
      isTransformResponse: false, responseType: 'blob',
    });
  } catch (e) {
    error.value = e instanceof Error ? e.message : '文档加载失败';
  } finally { loading.value = false; }
}
watch(() => [props.documentId, props.fileName], load, { immediate: true });
</script>

<template>
  <Spin :spinning="loading">
    <Alert v-if="error" type="error" :message="error" show-icon />
    <template v-else-if="blob">
      <DocxRenderer  v-if="['docx','docm','dotx'].includes(ext)" :src="blob" :file-name="fileName" />
      <ExcelRenderer v-else-if="['xlsx','xls','xlsm','csv'].includes(ext)" :src="blob" :file-name="fileName" />
      <PdfRenderer   v-else-if="ext === 'pdf'" :src="blob" :file-name="fileName" />
      <PptxRenderer  v-else-if="['pptx','pptm','ppsx'].includes(ext)" :src="blob" :file-name="fileName" />
      <TextRenderer  v-else-if="['txt','md','json','xml','log'].includes(ext)" :src="blob" :file-name="fileName" />
      <Empty v-else description="该文件类型暂不支持在线预览，请下载后查看" />
    </template>
  </Spin>
</template>
```
```vue
<!-- renderers/docx.vue -->
<script setup lang="ts">
import VueOfficeDocx from '@vue-office/docx';
import '@vue-office/docx/lib/index.css';
defineProps<{ src: Blob; fileName: string }>();
</script>
<template>
  <vue-office-docx :src="src" style="height: 100%" :options="{ inWrapper: true, breakPages: true }" />
</template>
```
```vue
<!-- renderers/pptx.vue（@meshesha/pptxjs） -->
<script setup lang="ts">
import { PptxViewer } from '@meshesha/pptxjs/vue';
import '@meshesha/pptxjs/style.css';
defineProps<{ src: Blob; fileName: string }>();
</script>
<template>
  <PptxViewer :src="src" :options="{ mode: 'list', scale: 'fit' }" style="height: 100%" />
</template>
```
> `@vue-office/*` 通过 `vue-demi` 适配 Vue3；`@meshesha/pptxjs` 提供 `/vue` 入口。渲染器统一 `height:100%` 撑满预览容器，外层由文档详情抽屉/弹窗给定高度。为控制首屏体积，四个渲染器在 `index.vue` 中用 `defineAsyncComponent(() => import(...))` 动态加载。

**（5）依赖与版本（写入 `frontend/pnpm-workspace.yaml` 的 catalog，admin 用 `catalog:` 引用）**
```yaml
catalog:
  '@vue-office/docx': 1.6.3
  '@vue-office/excel': 1.6.3
  '@vue-office/pdf': 1.6.3
  '@meshesha/pptxjs': 2.0.0-alpha.0
  vue-demi: 0.14.6
```
> 按 workspace 规范用 `catalog:` 引用、`pnpm add -w --filter @mud/admin-web ...` 安装；`vue-demi` 已在 `allowBuilds` 白名单。`@meshesha/pptxjs` 若仍为 alpha，可回退 `@vue-office/pptx`（接受其内核闭源）。

**（6）工程与安全要点**
- **PDF.js 资源**：`@vue-office/pdf` 内置 pdf.js，需确保 worker/cmaps 可达（中文避免方块/乱码）；若改用 `pdfjs-dist`，用 `vite-plugin-static-copy` 把 `cmaps`/`standard_fonts` 拷到 `public`。
- **旧格式**：`.doc`/`.ppt`/`.xls` 兼容性差，文档中心**上传时校验并提示转存为 `.docx/.pptx/.xlsx`**（或后端 LibreOffice 离线预转换，P2）。
- **按需加载**：四渲染器动态 import，避免首屏加载 pdf.js/exceljs 大依赖；仅打开预览时拉取对应内核。
- **大文件**：超阈值（大小/页数）提示下载；Excel 限制 maxRows；PDF 使用 vue-office 内置虚拟列表。
- **安全**：预览内容视为不可信；禁用宏/脚本执行；水印叠层；若使用 iframe 方案加 `sandbox`。
- **一致性**：预览与下载共用 `/document/{id}/content`，两者都过 `IDocumentAccessChecker`。

**（7）与后端配合**
- 后端**不新增** Office→PDF 转换接口；`/document/{id}/content` 原样返回 `application/octet-stream`。
- 前端依据文档详情 DTO 的 `fileSuffix/contentType/fileSize` 选择渲染器；图片缩略图仍由后端异步生成（P1），列表卡片直接 `<img>`。

---

## 8. 迁移与兼容

- 现有 `system/oss` 文件管理保留（底层存储入口不变）；文档中心是其上层业务封装。
- 现有 `ai-knowledge` 页面保留至 Phase 2；文档中心通过绑定/迁移衔接，避免用户重复上传。
- 数据迁移以只读 `SeedDiff` 核对 + 一次性迁移 Command，迁移前后行数/大小对账，失败可回滚。

---

## 9. 原型问题与修正建议（PM 视角）

| 问题 | 原图位置 | 建议 |
| --- | --- | --- |
| 权限项缺失"可见范围/有效期" | 配置权限 | 表结构预留 `visibility` / `expires_at`；P1 补 UI |
| "查看"与需求"预览"术语不一致 | 配置权限 | 统一为"查看（预览）"或"预览" |
| 表头"删除"列与操作"删除"同名歧义 | 配置权限 | 操作列改"移除"；权限列保持"删除" |
| 权限弹窗未显示文档名 | 配置权限 | 标题补"权限设置 · {文档名}" |
| 面包屑"全部文档 / 全部文档"重复 | 文档列表 | 改为"文档管理 / 全部文档"或动态路径 |
| 视图切换图标激活态与内容不一致 | 文档列表 | 修正激活态绑定 |
| 未选中仍可点批量按钮 | 文档列表/回收站 | 按选中数禁用并提示 |
| 分类/标签搜索条件单一、无分页 | 分类/标签 | 增加编码/状态筛选、分页或虚拟滚动 |
| 回收站未写自动清理周期 | 回收站 | 提示条补"X 天后自动清理" |
| 统计无时间筛选/趋势 | 统计报表 | P1 增加时间范围与环比 |
| 柱状图 0.5 小数刻度、单色 | 统计报表 | 整数刻度、复用类型配色 |
| 分享码完整展示、无状态列 | 分享管理 | 脱敏 + 增加状态列/状态筛选 |
| 示例数据错配（txt 归 PPT、未来日期） | 多处 | 演示数据规范化；编号与类型校验 |

---

## 10. 里程碑与工作量估算

| 阶段 | 范围 | 预估 |
| --- | --- | --- |
| P0 基础 | 模块骨架、Document/Category/Tag、OSS 接入、列表(双视图)/上传/下载、**前端 Office 预览(docx/xlsx/pdf)**、回收站、功能权限 + 部门数据权限、菜单/种子、前端 4 页 | ≈ 12–15 人日 |
| P1 安全与共享 | 文档级 ACL + 权限弹窗、分享（码/密码/有效期/访问统计）、访问日志、水印、统计报表、自动清理/过期 Job、**PPTX 前端预览** | ≈ 10–12 人日 |
| P2 整合与增强 | AiKnowledge「导入知识库」打通、复杂 Office 预览增强、大文件分片/秒传、版本历史、全文检索、导入导出 | ≈ 12–18 人日 |

---

## 11. 验收标准与门禁

- **功能**：7 个页面与原型一致；上传→分类/标签→预览/下载→ACL/分享→回收站→统计闭环可用；分享链接可匿名访问且受有效期/提取码约束。
- **权限**：无权限用户看不到文档且无法通过 ID 猜测下载（IDOR 用例）；ACL 变更即时生效；部门数据权限生效。
- **后端门禁**：`ArchTests`（模块依赖/种子 ID/配置清单/命名）、`ContractTests`（OpenAPI 分组 + 权限目录 + 黄金报文）、`UnitTests`、模块测试、离线 `IntegrationTests` 全绿。
- **前端门禁**：`pnpm lint` + `pnpm typecheck` + `pnpm test:unit` 全绿；`pnpm check:boundaries` 通过。
- **数据**：迁移前后对账一致；回收站保留期、分享过期由 Job 正确执行。

---

## 12. 风险与回滚

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| 与 AiKnowledge 双存储并存 | 数据重复/口径不一致 | 分期收敛 + 绑定表 + 只读对账 |
| ACL + 部门数据权限叠加复杂 | 越权/漏授权 | `IDocumentAccessChecker` 单入口 + 针对性集成用例（IDOR/越权） |
| 前端 Office 预览保真度/兼容性不一 | 复杂文档（SmartArt/复杂表格/水印）渲染差异 | 按格式选成熟库（docx-preview/ExcelJS/PDF.js/PPTXjs），失败降级文本抽取或下载；大文件懒加载/虚拟滚动 |
| 分享端点匿名暴露 | 安全风险 | 限流 + 提取码哈希 + 有效期 + 审计 + 可一键取消 |
| 回收站物理删除不可逆 | 误删 | 二次确认 + 仅超管 purge + 保留期 |
| 大表统计性能 | 报表慢 | 索引 + 短期缓存 + 只读从库（可接受延迟） |

回滚：`DocumentLibrary` 为独立模块，裁剪即删除宿主三处接线；AiBridge 开关可关闭，旧 AiKnowledge 路径保留。

---

## 13. 现有代码落点速查（实施参考）

- 模块范式：`backend/modules/MudAdmin.Modules.AiKnowledge/`（`AiKnowledgeModule.cs`、`AiKnowledgeEntityMappings.cs`、`Controllers/AiKnowledgeController.cs`、`Persistence/AiKnowledgeRepository.cs`、`ReadModels/AiKnowledgeQueryHandlers.cs`）。
- OSS 唯一管道：`framework/MudAdmin.Application/System/KnowledgeFileWriter.cs`（`SysOssUploader.UploadAsync`）、`SysOss`(`framework/MudAdmin.Domain/System/SysClientOss.cs`)。
- 数据权限：`Infrastructure.Abstractions.Persistence.DataPermission.ApplyDataPermissionAsync`（用法见 `AiKnowledgeRepository.cs`、`AiKnowledgeQueryHandlers.cs`）。
- 文档能力：`framework/MudAdmin.Documents/DocumentsServiceCollectionExtensions.cs`（`IDocumentTextExtractor` / `IDocumentRenderer` / Excel / PDF）。
- 菜单种子：`framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs`（ID 段与 `MenuSeed`/`Btn` 写法）。
- 前端范式：`frontend/admin/src/views/system/ai-knowledge/*`、`frontend/admin/src/api/ai/knowledge/*`、`frontend/admin/src/views/dashboard/analytics/components/base-chart.vue`。
