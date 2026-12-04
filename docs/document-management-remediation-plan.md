# 文档中心缺陷修复与功能完善方案

> 状态：阶段 1–6 全部落地并通过门禁（2026-12-04 全链路验收复核）
> 日期：2026-12-04（评审修订 + 阶段 1–6 实施 + 全链路验收修复）
> 关联：`docs/document-management-refactor-plan.md`、`docs/resource-permission-unification-plan.md`
> 约束：项目未发布。本方案按最终形态一次性落地，不保留兼容层、不做数据迁移、不维护新旧双实现；接口、权限码、菜单种子可直接调整。

## 0. 多维评审结论

### 0.1 产品经理视角

**问题真实性核验（以当前代码为准）**

| 编号 | 原判断 | 核验结果 | 备注 |
| --- | --- | --- | --- |
| P0-1 | 状态不参与访问控制 | **成立** | `DocumentAccessChecker.ApplyVisibilityAsync` 对读动作只叠加“所有者 + 授权 + 部门数据范围”，没有 Status 分支；`CreateDocumentShareCommandHandler` 只校验 Share 授权位，不校验 Published |
| P0-2 | 分类删除漏算回收站文档 | **成立**（表述需精确） | `DocumentCategoryRepository.HasDocumentsAsync` 依赖全局 `del_flag=0` 过滤器，回收站文档被漏算 |
| P0-3 | 授权保存是伪 CAS | **成立**（但需修正原因） | `SaveDocumentGrantsCommandHandler` 已用 `GetForUpdateAsync` 锁行并按版本比较；问题在于**保存授权不递增文档版本**，第二个会话在行锁释放后读到旧版本仍能通过校验 |
| P1-1 | 功能权限码与资源 ACL 不一致 | **成立** | 列表/详情 VO 无 `allowedActions`，前端只能按功能码推断 |
| P1-2 | 非所有者可打开授权弹窗 | **成立** | 前端只判断 `document:permission:set`，后端 `EnsureAclManagerAsync` 才拒绝 |
| P1-3 | 重新发布走 archive 接口 | **部分成立**（描述需修正） | 领域层 `Document.Publish` 已允许 Draft/Archived，`Archive` 已只允许 Published；缺陷只在接口仍暴露 `archived=false` 参数且前端复用它做“重新发布” |
| P1-4 | 预览弹窗下载不受控 | **成立** | `document-preview-modal.vue` 始终渲染下载按钮 |
| P1-5 | 卡片/列表跨页选中不一致 | **成立** | 卡片模式 `loadCards` 会把 `selectedKeys` 裁剪到当前页；表格使用 `reserve: true` |
| P1-6 | 批量上限未前端预检 | **成立** | 后端有 50 个/200MB 限制，前端直接提交 |
| P1-7 | 标签/知识库下拉只取前 N 条 | **成立** | 标签取 100 条；知识库取 200 条并依赖本地过滤 |
| P1-8 | 回收站无留存提示/清空入口 | **成立** | 后端已有保留天数配置，但没有策略接口 |
| P1-9 | 批量分享拿不到链接 | **成立** | 创建分享只返回 id；分享页另行复制链接 |
| P1-10 | 归档/删除后外链仍有效 | **与 P0-1 重复** | 并入 P0-1 与 R2，不再单列 |
| P2-1 ~ P2-7 | 运营增强 | **成立** | 但属于增量能力，不阻塞 P0/P1 |

**必要性与最优解判断**

- P0-1/P0-2/P0-3 是语义与数据一致性缺陷，必须前置；否则业务端接入后规则会继续扩散。
- “后端逐行返回 `allowedActions`”是当前能力下的最优解：ACL 只有 5 个动作位（view/download/edit/delete/share），publish/archive 复用 edit，`grant` 不属于 ACL 位，只能由所有者/超管判定；继续让前端拼功能码与状态必然出现“按钮可点但必然 403”。
- 分类删除统计含回收站是正确取舍：项目未发布，优先数据完整性，不做“孤儿分类”兜底。
- 阶段 4/5（新增业务 PC 与移动端文档中心）不是缺陷修复，而是新产品面；应与阶段 1–3 解耦排期，避免把缺陷修复拖成跨端大改。

### 0.2 系统架构师视角

**闭环问题与修正**

1. **状态可见性必须收敛到唯一入口**：`ApplyVisibilityAsync` 增加 Status 分支，列表、详情、预览、下载、分享、回收站全部复用；Controller 与 Query Handler 不再各自判断。
2. **`allowedActions` 必须由“状态 × ACL 掩码 × 数据范围”共同求值**，不能只返回 ACL 掩码。补充求值矩阵（见 §1.2）。
3. **`publish/archive` 不是独立 ACL 位**：二者继续使用 `DocumentResourceAccess.EditBit`；`allowedActions.publish/archive` 只是“状态 + edit 权限”的派生结果。
4. **`grant` 不是 ACL 位**：`allowedActions.grant = 所有者 || 超管`，与 `document:permission:set` 功能码取交集。
5. **分享响应变更**：`POST /document/share` 由 `long` 改为 `{ id, shareCode }`，前端批量分享才能立即给出链接；旧返回无法补链接，属于必须变更。
6. **授权 CAS 闭环**：保存授权后在同一事务内递增文档版本并返回新版本；前端用返回值更新本地版本，后续保存不会拿旧版本。
7. **归档/软删除与分享联动**：取消分享必须在命令处理器内完成，不能依赖前端；恢复不恢复分享。
8. **策略外置**：上传上限、允许扩展名、分享有效期、回收站保留天数统一由 `GET /document/policy`、`GET /document/recycle/policy` 暴露，删除前端硬编码的 7 天/365 天/100MB/30 天。
9. **契约门禁**：返回值类型变更属于契约变更，必须同批更新 `tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` 与黄金报文；新增端点允许直接追加。
10. **三端共享层顺序**：必须先 `contracts` → `foundation` → `@mud/documents`，最后才允许业务端/移动端消费；`@mud/foundation` 当前没有 `document` 子路径，需要先加 `exports`，不能直接 import。

**与现有架构兼容性**

- 模块边界不变：`MudAdmin.Modules.DocumentLibrary` 只负责文档域；知识库引用继续经 `IDocumentKnowledgeReferenceReader` 端口。
- `allowedActions` 批量求值使用 `IResourceGrantService.EvaluateAsync(descriptor, ids, context, AllBits)` 一次取回每行掩码；Published 文档再补一次数据范围 ID 集合查询，符合“每页常数次查询”的约束。
- 事务与锁沿用现有约定：授权保存、彻底删除、知识库导入继续 `GetForUpdateAsync` + `ITransactionalCommand`。
- 无新增第三方依赖；不引入搜索引擎、不新增缓存层。

### 0.3 高级程序员视角（重复与冗余）

| 重复/冗余 | 处置 |
| --- | --- |
| P1-10 与 P0-1/R2 重复 | 合并，只在 P0-1 验收 |
| P1-2 与 P1-1 重复（都在讲 `allowedActions`） | 合并为 P1-1，`grant` 作为动作之一 |
| P1-3 与 R1 状态机重复 | 只保留“接口拆分 + 前端调用修正” |
| P2-4 与 R3 重复 | 合并为 R3 的深链要求 |
| P2-6 与 R2 重复 | 合并为 R2 的分享续期/重生成 |
| 前端 `shared.ts` 的状态/文件类型/分类树与后端状态常量 | 阶段 3 下沉 `@mud/foundation/document` 后删除 admin 副本；阶段 2 之前不并行维护两套 |
| `documentStatusMeta`、`shareStatusMeta`、`formatFileSize` | 阶段 3 统一到 foundation；admin 只保留 re-export 薄适配 |
| 后端 `DocumentStatuses` 与前端字符串字面量 | 阶段 3 由 `@mud/contracts/document` 提供枚举常量，前后端同源命名 |
| `ReadDocumentContentCommandHandler` 与 `ReadDocumentBatchCommandHandler` 的日志/释放逻辑 | 保持现状；不为一处复用强行抽象，避免过度设计 |

### 0.4 质量保障视角

原方案的测试清单方向正确，但缺少可落地用例。补充如下（本次阶段 1–2 必须覆盖）：

**后端**

- 状态矩阵：Draft/Published/Archived × 所有者/显式授权/部门范围用户 × view/download/edit/share/publish/archive。
- 分享：Draft/Archived 创建分享被拒；归档/软删除后 `Resolve` 与 `Content` 均失败；恢复后旧分享不复活。
- 分类：分类下文档全部在回收站时删除被阻断；恢复后分类引用完整。
- 授权 CAS：两个会话并发保存，第二个拿旧版本冲突；保存成功后返回版本递增。
- `allowedActions`：所有者全量、非所有者按掩码、Archived 无 edit、Draft/Published 的 share/publish/archive 差异。
- 策略接口：返回值与 `DocumentLibraryOptions` 一致。
- 契约：新端点与返回类型变更经 `MUDADMIN_CONTRACT_UPDATE=1` 更新基线后复核。

**前端**

- 卡片/列表选中：跨页后切换视图不丢选中；批量操作对象与“已选 N 项”一致。
- 批量预检：超过 50 个/200MB 时不发请求。
- 按钮态：非所有者有 `edit` 功能码但 `allowedActions.edit=false` 时不显示编辑；`grant=false` 时权限入口不可用。
- 预览下载：无下载权限时预览弹窗无下载按钮。
- 分享：创建后立即可复制链接；批量分享展示成功/失败明细。

**人工验收**

- 三端 × 角色（所有者/授权用户/普通可见用户/超管）。
- 状态 × 动作。
- 回收站 × 分类删除 × 分享失效 × 恢复。

## 1. 产品定稿规则

### 1.1 R1 文档状态与可见性

| 状态 | 可见范围 | 预览 | 下载 | 编辑/移动/标签 | 分享 | 发布/归档 |
| --- | --- | --- | --- | --- | --- | --- |
| Draft 草稿 | 所有者、超管、任意显式授权主体 | 可见范围内 | 所有者或 Download 授权 | 所有者或 Edit 授权 | 禁止 | 可发布 |
| Published 已发布 | 所有者 + View 授权 + 部门数据范围 | 可见范围内 | Download 授权或数据范围兜底（含所有者） | 所有者或 Edit 授权 | 允许 | 可归档 |
| Archived 已归档 | 所有者、超管、任意显式授权主体 | 可见范围内 | 所有者或 Download 授权 | **禁止**，需先重新发布 | 禁止 | 可重新发布 |

补充：

- “显式授权主体”指 `sys_resource_grant` 中任意动作位被授予的用户/部门/角色；非发布状态不叠加部门数据范围。
- Published 的“可见”沿用现状：`所有者 || View 授权 || 部门数据范围`。
- 归档是只读态：`UpdateDocument`、`BatchMove`、标签变更在 Archived 时直接拒绝，提示“已归档文档需重新发布后编辑”。
- 列表、详情、预览、下载、分享解析全部复用同一套可见性实现，禁止在 Controller 层另写判断。

### 1.2 `allowedActions` 求值矩阵

后端返回 `DocumentVo.AllowedActions: string[]`，取值 `view/download/edit/delete/share/publish/archive/grant`。求值输入：`owner`、`super`、ACL 掩码 `mask`、数据范围命中 `deptScope`、状态 `status`。

| 动作 | 求值 |
| --- | --- |
| view | `super || owner || (status == Published ? (mask & ViewBit) != 0 || deptScope : mask != 0)` |
| download | `super || owner || (status == Published ? (mask & DownloadBit) != 0 || deptScope : (mask & DownloadBit) != 0)` |
| edit | `(super || owner || (mask & EditBit) != 0) && status != Archived` |
| delete | `super || owner || (mask & DeleteBit) != 0` |
| share | `(super || owner || (mask & ShareBit) != 0) && status == Published` |
| publish | `(super || owner || (mask & EditBit) != 0) && status != Published` |
| archive | `(super || owner || (mask & EditBit) != 0) && status == Published` |
| grant | `super || owner` |

说明：`publish/archive` 复用 `EditBit`，不是新增 ACL 位；前端最终按钮态为“功能权限码 && `allowedActions`”。

### 1.3 R2 分享

- 仅 Published 可创建分享；归档、软删除时自动取消该文档全部有效分享。
- 恢复文档不自动恢复分享，需重新创建（避免“恢复即复活外链”）。
- 不提供“永久有效”：有效期 1–`ShareMaxExpireDays`（默认 365），前后端都校验；删除“长期有效”死文案。
- “访问次数”统一改称“内容访问次数”，预览与下载各计一次；`maxVisit` 按内容请求计数。
- 创建分享返回 `{ id, shareCode }`；批量分享聚合每个文档的结果（成功链接、失败原因），提供复制链接。
- 匿名解析/取内容时文档非 Published，返回“文档已下线或不可分享”，不泄露额外信息。
- **分享续期/重生成（P2）**：只允许对未取消的分享操作；续期更新 `expireTime`，重生成替换 `shareCode`，旧码立即失效。

### 1.4 R3 删除与回收站

- 软删除：`del_flag=1`，取消分享，保留状态；恢复后回到原状态（归档仍为归档）。
- 分类删除：子分类为空且**包含回收站文档在内**的引用数为 0 才允许删除。
- 标签删除：沿用绑定表校验（含回收站文档），有引用则阻断。
- 回收站展示保留天数、自动清理时间、剩余天数；提供批量恢复/彻底删除与“清空回收站”。
- 彻底删除仍受知识库引用阻断；错误文案提供“前往知识库移除引用”的深链，不在文档模块直接写 AI 表。

### 1.5 R4 授权

- 所有者或超管才能保存授权；页面按钮由后端 `allowedActions.grant` 决定。
- 保存授权必须递增文档版本并返回新版本，形成真实 CAS；并发保存后写失败并提示刷新。
- 授权读取返回文档当前版本，前端保存后用返回值更新本地版本。

### 1.6 R5 统计与审计

- 统计范围与当前用户可见性一致，页面显式标注“仅统计我可查看的文档”。
- 访问日志查询：文档、操作人、动作、IP、时间范围；支持按文档钻取。
- 报表支持时间范围（今日/近 7 天/近 30 天/自定义），并增加访问趋势。
- 报表与日志为阶段 6 增量能力，不阻塞 P0/P1。

## 2. 缺陷修复清单

### 2.1 P0：语义与数据一致性

| 编号 | 问题 | 修复方案 | 验收 |
| --- | --- | --- | --- |
| P0-1 | Draft/Published/Archived 不参与访问控制；草稿可被数据范围用户查看、可被授权用户分享 | `ApplyVisibilityAsync` 按 R1 增加状态分支；分享创建、解析、取内容都校验 Published；归档/软删除取消所有有效分享 | 非所有者看不到他人草稿；草稿/归档无法创建分享；归档/删除后匿名链接立即失效；恢复不复活 |
| P0-2 | 分类删除只统计 `del_flag=0` 文档 | `DocumentCategoryRepository.HasDocumentsAsync` 调用 `DisableGlobalFilter()`；分类页删除前提示引用数（P2-3） | 分类下文档全在回收站时删除被阻断；恢复后分类仍在 |
| P0-3 | 授权保存比较文档版本但保存授权不递增版本 | `SaveDocumentGrantsCommandHandler` 在 `ReplaceAsync` 后 `repository.UpdateAsync` 递增版本并返回新版本；接口返回 `int` | 两个会话并发保存，第二个返回版本冲突；前端拿到新版本 |

### 2.2 P1：权限与流程一致性

| 编号 | 问题 | 修复方案 | 验收 |
| --- | --- | --- | --- |
| P1-1 | 功能权限码决定按钮，资源 ACL 执行时才拒绝 | 列表/详情 VO 增加 `allowedActions`；查询后批量求值（见 §1.2）；前端按“功能码 && allowedActions”渲染 | 非所有者有 edit 功能码时不再显示编辑；授权用户正常显示 |
| P1-2 | 非所有者可打开授权弹窗 | 并入 P1-1：`allowedActions.grant = 所有者/超管`；权限页无 `grant` 时禁用“设置权限” | 非所有者看不到/点不了设置权限 |
| P1-3 | 重新发布复用 archive 接口 | `POST /archive` 只接受 Published 且移除 `archived` 参数；重新发布统一调用 `POST /publish`；ACL 仍用 Edit 位 | 仅 publish 权限用户可重新发布归档文档 |
| P1-4 | 预览弹窗下载按钮不受控 | 预览弹窗接收 `canDownload`，无权限隐藏下载；匿名分享页不受此限 | 无下载权限预览时无下载按钮 |
| P1-5 | 卡片与列表选中态跨页语义不一致 | 统一选中模型：`Map<id, DocumentItem>` + 显式清空；表格 reserve 与卡片翻页都只增删、不裁剪；批量动作使用 Map 全量数据 | 列表勾选跨页后切卡片仍保留；批量对象与“已选 N 项”一致 |
| P1-6 | 批量下载/删除/恢复/彻底删除上限未前置校验 | 前端按 `allowedActions` 与上限（下载 50 个/200MB，其余 50 个）预检；超限提示并阻止提交 | 超限时按钮前置报错，不发请求 |
| P1-7 | 标签/知识库下拉只取前 100/200 条 | 改为服务端关键字搜索 + 分页下拉；已选项回显不依赖首页数据 | 超过 100 个标签仍可搜索选择 |
| P1-8 | 回收站无留存提示，无清空入口 | 新增 `GET /document/recycle/policy`；页面顶部展示保留天数与自动清理时间；行内展示剩余天数；增加清空回收站 | 用户能知道何时彻底删除 |
| P1-9 | 批量分享拿不到链接；分享有效期文案与能力不一致 | 分享创建返回 `{ id, shareCode }`；批量分享结果弹窗展示链接/失败原因；移除“长期有效”；服务端限制最大有效期 | 批量分享后可立即复制链接 |
| P1-10 | 文档删除/归档后外链仍可解析 | 并入 P0-1/R2，不再单列 | 归档/删除后立即失效 |

### 2.3 P2：产品完善与体验（阶段 6）

| 编号 | 问题 | 修复方案 | 验收 |
| --- | --- | --- | --- |
| P2-1 | 无访问日志查询，统计只有今日 | 新增访问日志页与接口；报表支持时间范围与趋势 | 可查“谁在何时下载了什么” |
| P2-2 | 上传无 accept/大小校验/进度 | 从 `GET /document/policy` 获取允许扩展名与最大字节；前端选择时预检；上传显示进度与失败重试 | 非法类型/超限在选择阶段即提示 |
| P2-3 | 分类/标签删除无占用信息 | 删除确认展示子分类数、文档数（含回收站） | 删除前可见影响面 |
| P2-4 | 知识库引用阻断无处理入口 | 错误提示增加知识库详情深链（携带 `knowledgeId/documentId`） | 用户可跳到知识库移除引用 |
| P2-5 | 无收藏/最近访问/全文检索 | 收藏与最近访问；全文检索仅保留名称/编号/标签（不引入搜索引擎） | 业务端有“最近/收藏”视图 |
| P2-6 | 分享无延期/重新生成 | 增加分享续期与重生成码；旧码立即失效 | 分享管理可延期、重生成 |
| P2-7 | 报表无导出 | 访问日志与统计按现有导出契约导出 Excel | 管理端可导出 |

## 3. 目标架构

### 3.1 后端

模块边界不变：`backend/modules/MudAdmin.Modules.DocumentLibrary` 只负责文档域；不直接写知识库表，知识库引用继续通过 `IDocumentKnowledgeReferenceReader` 端口。

**可见性与动作求值**

- `DocumentAccessChecker` 增加：
  - `ApplyVisibilityAsync` 按 R1 加入状态分支：非 Published 只认所有者/超管/显式授权，不叠加数据范围；Published 维持现有并集。
  - `ResolveAllowedActionsAsync(LoginUser, IReadOnlyCollection<Document>)`：一次 `EvaluateAsync(Descriptor, ids, context, AllBits)` 取每行掩码；Published 文档再查一次数据范围命中 ID 集合；按 §1.2 返回每行动作。
- 列表、详情、分享、回收站查询统一走该检查器；Controller 不重复判断。
- 授权保存使用文档行锁 + 版本比较 + 版本递增，返回新版本。

**状态机**

- `Document.Publish` 允许 Draft/Archived；`Archive` 只允许 Published；`UpdateMetadata`/`Move` 在 Archived 抛业务异常；`Delete` 任意状态。
- 归档、软删除在命令处理器内调用 `IDocumentShareRepository.CancelActiveByDocumentAsync`；恢复不恢复分享。

**查询**

- `DocumentListQuery` 的 `Scope`（all/mine/shared/recent/favorite）与收藏/最近访问属于阶段 4/6；本期先落 `allowedActions`、策略与状态语义。
- 行投影增加 `AllowedActions`，不改变现有可见性过滤。
- 回收站策略、文档策略由 `GET /document/policy`、`GET /document/recycle/policy` 暴露。

**分享**

- `CreateDocumentShareCommand` 校验 Published、有效期上限，返回 `{ id, shareCode }`。
- 解析/取内容前校验文档 Published。
- 归档/软删除取消分享；彻底删除时分享行随 Purge 物理删除。
- 访问计数保持“内容请求次数”，文案改为“内容访问次数”。

**访问日志与报表（阶段 6）**

- 新增 `DocumentAccessLogQuery`（分页、文档、用户、动作、时间范围），权限码 `document:access-log:list`。
- 报表接口增加 `beginTime/endTime`；新增趋势序列接口；统计仍只覆盖当前用户可见文档。
- 访问日志表增加 `(user_id, create_time)` 索引。

### 3.2 前端共享层（阶段 3）

新增/调整三个共享层，严格遵守 `check:boundaries`：

| 层 | 内容 | 约束 |
| --- | --- | --- |
| `@mud/contracts/document` | 模型、枚举、查询参数、`DocumentPolicy`、`AllowedActions`、分享/回收站/报表 DTO | 禁止 Vue/Vant/antdv/Capacitor，禁止 `@/`；需在 `packages/contracts/package.json` 增加 `./document` 导出 |
| `@mud/foundation/document` | 状态 meta、文件类型 meta、`formatFileSize`、下载名、分享状态、分类树构建/扁平化/排除子树、批量上限常量 | 禁止 UI 运行时；需在 `packages/foundation/package.json` 增加 `./document` 导出 |
| 新增 `@mud/documents` | `createDocumentApi(http)`、匿名分享页逻辑、预览 loader 与 renderer、`buildShareUrl(baseUrl, code)` | 不依赖 `@mud/ui`、`@mud/shell`、antdv-next、vant；需加入 `pnpm-workspace.yaml`、tsconfig references、边界检查白名单 |

PC 端壳层：

- `@mud/ui/document-preview`：antdv 对话框/工具栏 + `@mud/documents` renderer，管理端与业务 PC 共用。
- 管理端保留治理页面与授权编辑器，仅替换数据层与预览壳。

APP 端：

- 直接依赖 `@mud/documents` 的 api/preview/share 子路径；壳层用 Vant，放入 `@mud/mobile-ui` 或 app 本地视图。
- 不允许依赖 `@mud/ui`、`@mud/shell`。

迁移动作：

- `frontend/admin/src/api/document/*` → `@mud/contracts/document` + `@mud/documents/api`；admin 保留薄适配（注入 `runtime.http`）。
- `frontend/admin/src/views/document/shared.ts` → `@mud/foundation/document`；admin 改为 re-export。
- `frontend/admin/src/components/office-preview/*` → `@mud/documents/preview`；admin 只保留 antdv 壳。
- `use-document-categories.ts` 的树逻辑下沉 foundation；状态实例按端创建，避免共享单例串数据。
- 删除 admin 内重复的类型、常量、分享状态判断。

### 3.3 三端定位与入口（阶段 4/5）

| 能力 | 管理端 admin | 业务 PC home | 移动端 app |
| --- | --- | --- | --- |
| 文档列表/搜索 | 全局治理视角 | 我的/共享给我/最近/收藏 | 最近/收藏/搜索 |
| 上传 | 单文件 | 单/批量/拖拽/进度 | 拍照/相册/文件 |
| 预览 | 全格式 + 回收站 + 分享 | 全格式 | PDF/图片/文本/Office 基础 |
| 下载 | 单/批 | 单/批 | 单文件/转存 |
| 分享 | 创建/管理/审计/延期 | 创建/复制链接 | 系统分享/复制链接 |
| 编辑 | 全量 | 名称/分类/标签 | 重命名/标签 |
| 回收站 | 全局 + 彻底删除 | 我的 + 恢复 | 我的 + 恢复 |
| 分类/标签 | 增删改 | 选择/筛选 | 筛选 |
| 授权 | 用户/部门/角色 ACL | 只读查看共享范围 | 不提供 |
| 统计/审计 | 全局报表 + 访问日志 | 个人/部门概览 | 不提供 |
| 知识库导入 | 全量 | 有权限可选 | 不提供 |

**菜单与种子**

- 管理端保留现有 7 个页面；阶段 6 新增“访问日志”页面（`document/access-log/index`），ID 使用 `1761400000000020008`，按钮权限 `document:access-log:list`。
- 业务 PC 新增 `domain=biz` 菜单根 `1761400000000021000`：
  - 我的文档 `2101`、共享给我 `2102`、最近访问 `2103`、我的收藏 `2104`、我的回收站 `2105`，component 指向 `document/*`。
  - 仅“我的文档”标记 `mobile=true`，作为 APP 入口；其余不标记。
- APP 增加静态路由：`/documents`、`/documents/:id`、`/documents/recycle`；`ENTRY_DEFINITIONS` 增加 `'document/list/index'` → `documents`。
- 业务 PC 在 `frontend/home/src/router/access.ts` 的 `sharedPages` 注册 `document/*.vue`，或把薄页面放 `home/src/views/document`；两者只能选一种。
- 菜单权限沿用 `document:list`、`document:upload` 等；业务端菜单只增加 domain/mobile 元数据，不新增权限码。

**匿名分享**

- 统一为一个响应式页面，管理端 external 路由 `/s/:code` 承载，业务 PC/APP 可用同一路径或独立入口。
- 分享链接基址由各端运行配置提供，`buildShareUrl` 统一拼接；不再依赖 `window.location.href` 猜测部署路径。
- 页面只依赖 `@mud/documents/share`，不依赖管理端布局与权限体系。

## 4. 接口与数据变更

### 4.1 接口

| 方法 | 路径 | 变更 | 阶段 |
| --- | --- | --- | --- |
| GET | `/document/policy` | 新增：最大上传字节、允许扩展名、分享默认/最大天数、回收站/访问日志保留天数、批量上限 | 1 |
| GET | `/document/recycle/policy` | 新增：回收站保留天数 | 1 |
| GET | `/document/list` | 行增加 `allowedActions` | 1 |
| GET | `/document/{id}` | 行增加 `allowedActions` | 1 |
| POST | `/document/{id}/publish` | 接受 Draft/Archived（行为不变，前端改调用） | 1 |
| POST | `/document/{id}/archive` | 只接受 Published，移除 `archived` 查询参数 | 1 |
| PUT | `/document/{id}/grants` | 返回新版本 `int` | 1 |
| POST | `/document/share` | 返回 `{ id, shareCode }` | 1 |
| POST | `/document/share/{id}/renew` | 新增：延期/重置次数 | 6 |
| GET | `/document/access-log/list` | 新增：访问日志分页查询 | 6 |
| GET | `/document/report/overview` | 增加 `beginTime/endTime` | 6 |
| GET | `/document/report/by-type`、`/by-category` | 增加时间范围 | 6 |
| GET | `/document/report/trend` | 新增：访问/上传趋势 | 6 |
| POST/DELETE | `/document/{id}/favorite` | 新增：收藏/取消收藏 | 6 |

### 4.2 DTO 与权限

- `DocumentVo.AllowedActions: string[]`，取值 `view/download/edit/delete/share/publish/archive/grant`。
- `DocumentPolicyVo`、`DocumentShareCreatedVo`；阶段 6 增加 `DocumentAccessLogVo`、`DocumentTrendVo`。
- 新增权限码 `document:access-log:list`（阶段 6）；分享续期使用 `document:share:renew`（阶段 6）。
- 更新 `backend/config.manifest.json` 与 `backend/hosts/MudAdmin.Api/appsettings.json`：`DocumentLibrary:ShareMaxExpireDays`（默认 365）。
- 更新 OpenAPI 契约基线与黄金报文；权限种子增加访问日志按钮（阶段 6）。

### 4.3 数据

- `document_access_log` 增加 `(user_id, create_time)` 索引（阶段 6）。
- 阶段 6 新增 `document_favorite`：`document_id`、`user_id`、`create_time`，唯一键 `(document_id,user_id)`，索引 `user_id`。
- 所有表由 FreeSql CodeFirst 自动同步；未发布，不做迁移脚本。
- 彻底删除文档时删除分享与访问日志（现有 Purge 行为）；阶段 6 追加删除收藏行。

## 5. 实施阶段

### 阶段 1：后端 P0 语义与一致性（本次迭代）

- R1 状态可见性；分享创建/解析/内容校验 Published；归档/软删除取消分享。
- 分类删除统计含回收站；授权 CAS 与版本返回。
- `allowedActions` 批量求值；策略接口；分享创建返回 `{ id, shareCode }`。
- 测试：状态矩阵、分享失效、分类孤儿、授权并发、`allowedActions`、策略接口、契约基线更新。

退出标准：P0-1/2/3 与 P1-1/2/3/4/8/9/10 的后端部分全绿，ContractTests 更新并通过。

### 阶段 2：管理端缺陷修复（本次迭代）

- `allowedActions` 驱动按钮；预览下载权限；统一选中模型；批量上限；远程搜索下拉；回收站策略提示；分享结果弹窗/文案；重新发布走 publish。
- 测试：卡片/列表选中、批量预检、非所有者按钮态、分享链接。

退出标准：P1-1 ~ P1-9 全部关闭；`pnpm lint && pnpm typecheck && pnpm test:unit` 通过。

### 阶段 3：共享层抽取（已落地，见 §10.4）

- contracts/foundation 新子路径；新增 `@mud/documents`；admin 迁移到共享层并删除重复实现；PC 预览壳下沉 `@mud/ui`。
- 测试：共享包单测；`pnpm check:boundaries`；三端 typecheck。

退出标准：admin 不再持有文档类型/纯逻辑/预览 renderer 的重复副本。

### 阶段 4：业务 PC（已落地，见 §10.4）

- 新增业务端文档页面（我的/共享给我/最近/收藏/回收站）与路由；上传、预览、下载、分享、编辑元数据。
- 菜单域切换为 biz；页面注册到 home。
- 测试：业务端冒烟、权限态、分享链接、回收站恢复。

退出标准：业务 PC 可完成日常文档闭环，无需跳管理端。

### 阶段 5：移动端（已落地，见 §10.4）

- 静态路由与入口映射；列表/详情/预览/上传/分享/收藏/我的回收站；Vant 壳 + `@mud/documents/preview`。
- 测试：H5 与原生壳冒烟；大文件/不支持格式降级；分享落地页。

退出标准：移动端可查看、上传、分享、恢复；不提供治理功能。

### 阶段 6：运营增强（已落地，见 §10.4）

- 访问日志页、报表时间范围与趋势、分享续期/重生成、报表导出、知识库引用深链、收藏/最近访问。
- 测试：日志筛选、报表口径、导出、续期后旧码失效。

退出标准：P2 清单逐项核销。

## 6. 测试与门禁

后端：

- `dotnet test tests/MudAdmin.ArchTests`：分层、模块依赖、种子/权限门禁。
- `dotnet test tests/MudAdmin.ContractTests`：OpenAPI 基线、黄金报文；返回值变更后以 `MUDADMIN_CONTRACT_UPDATE=1` 重写基线并审查 diff。
- `dotnet test tests/MudAdmin.UnitTests`
- `dotnet test tests/MudAdmin.Modules.DocumentLibrary.Tests`：状态矩阵、分享状态、分类引用、授权 CAS、allowedActions、policy。
- 离线 IntegrationTests 保持通过。

前端：

- `pnpm check:boundaries`：共享包不得引用应用、APP 不得依赖 PC 包。
- `pnpm lint`、`pnpm typecheck`、`pnpm test:unit`。
- 管理端单测：选中模型、批量上限、按钮态、分享结果。
- 业务 PC/APP（阶段 4/5）：路由生成、入口映射、预览降级、上传预检。

人工验收矩阵：

- 三端 × 角色（所有者/授权用户/普通可见用户/超管）。
- 状态 × 动作（Draft/Published/Archived × 预览/下载/编辑/分享/归档/发布）。
- 回收站 × 分类删除 × 分享失效 × 恢复。

## 7. 验收标准

1. 草稿与归档不再被数据范围用户看到；非所有者无法下载/分享草稿；归档文档需重新发布后才能编辑。
2. 分类下存在回收站文档时无法删除；恢复文档后分类引用完整。
3. 授权并发保存有且仅有一个成功，另一个收到版本冲突。
4. 列表按钮与后端执行结果一致；不存在“按钮可点但必然 403”。
5. 批量操作超过上限在提交前被阻止；卡片/列表跨页选中一致。
6. 分享创建后立即可复制链接；归档/删除后链接立即失效；恢复不复活。
7. 回收站展示保留天数与剩余天数；可清空；知识库阻断有可操作入口。
8. 访问日志可按文档/人/动作/时间查询；报表可按时间范围查看（阶段 6）。
9. 三端入口、菜单、权限、匿名分享页均可用；APP 不打包 PC UI 依赖（阶段 4/5）。

## 8. 风险与取舍

| 风险 | 处置 |
| --- | --- |
| `allowedActions` 增加查询次数 | 每页一次授权掩码批量求值 + 一次数据范围兜底；按请求缓存，不做逐行查询 |
| 状态规则改变导致用户“看不到以前能看的文档” | 这是定稿语义；上线说明中明确草稿/归档默认不共享 |
| 共享层抽取改动面大 | 先 contracts/foundation 后 preview；每步保持 admin 可构建，不并行维护双实现 |
| 移动端 Office 预览体积/兼容 | renderer 懒加载；不支持/超限统一降级为下载 |
| 菜单 ID/权限码冲突 | 业务菜单使用独立 ID 段；ArchTests/种子同步校验；契约基线同批更新 |
| 契约返回值变更导致门禁红 | 同批重写 `openapi.baseline.json` 与黄金报文，人工审查 diff |
| 接口不兼容 | 未发布，前后端同批提交；不做版本兼容分支 |

## 9. 决策记录

| 编号 | 决策 | 理由 |
| --- | --- | --- |
| D1 | 非 Published 不叠加部门数据范围，只认所有者/显式授权 | 草稿与归档是未公开内容，避免“部门内全员可见草稿” |
| D2 | 归档只读，重新发布后才能编辑 | 让归档具备冻结语义，避免状态成为纯标签 |
| D3 | 不提供永久分享 | 外链长期有效风险高；需要长期共享时由管理员定期续期 |
| D4 | 分享访问次数按内容请求计数，并改文案 | 不引入会话去重复杂度，先保证口径透明 |
| D5 | 分类删除统计包含回收站文档 | 避免恢复后分类悬空，优先数据完整性 |
| D6 | 收藏/最近访问进入业务端 | 这是业务文档中心的高频入口，且实现成本可控 |
| D7 | 匿名分享页收敛为一个响应式页面 | 三端共用一套解析/预览逻辑，避免多套外链行为漂移 |
| D8 | `publish/archive` 不新增 ACL 位，复用 Edit | 与现有 ACL 矩阵一致，避免授权编辑器出现两个“编辑”语义 |
| D9 | `grant` 由所有者/超管推导，不进入 ACL | 授权管理是文档治理权，不是内容动作 |
| D10 | 非 Published 的“可见”使用任意授权位，下载仍要求 Download 位 | 与 R1 文案一致：可见不等于可下载 |
| D11 | 先交付阶段 1–2，阶段 3–6 独立排期 | 缺陷修复与新产品面解耦，避免跨端大改阻塞一致性修复 |
| D12 | 策略参数由后端下发，前端不再硬编码 | 配置变更不需要重新发布前端 |

## 10. 阶段 1–2 实施记录

### 10.1 后端

- `DocumentAccessChecker.ApplyVisibilityAsync` 增加状态分支：非 Published 只认所有者/超管/显式授权，Published 才叠加部门数据范围；新增 `ResolveAllowedActionsAsync` 批量求值。
- `DocumentAccessChecker` 读取动作对 View 额外取“任意授权位”集合，保证 R1 的“可见不等于可下载”。
- `Document.UpdateMetadata` 拒绝 Archived；`ArchiveDocumentCommand` 移除 `archived` 参数，Archived 重新发布统一走 `Publish`。
- 归档、软删除在命令处理器内取消全部有效分享；恢复不恢复分享。
- 分享创建/解析/取内容校验 Published；分享创建校验有效期上限并返回 `DocumentShareCreatedVo`。
- `SaveDocumentGrantsCommandHandler` 保存授权后递增文档版本并返回 `int`，形成真实 CAS。
- `DocumentCategoryRepository.HasDocumentsAsync` 关闭全局过滤器，统计包含回收站文档。
- 新增 `GET /document/policy`、`GET /document/recycle/policy`、`POST /document/recycle/clear`。
- 批量下载上限改由 `DocumentLibraryOptions` 下发（默认 50 个 / 200MB）。
- `DocumentVo` 增加 `allowedActions`；列表、详情、权限页均批量回填。
- 配置新增 `DocumentLibrary:ShareMaxExpireDays`、`BatchOperationMaxCount`、`BatchDownloadMaxBytes`，并同步 `config.manifest.json`、`appsettings.Shared.json`。
- 契约基线已按新增端点与返回类型变更重新生成并人工复核。
- 新增/更新测试：状态与动作矩阵、归档取消分享、分类引用含回收站、授权保存递增版本、未发布文档禁止分享。

### 10.2 管理端

- 行内与卡片操作统一按“功能码 && `allowedActions`”渲染；权限入口要求 `grant`。
- 预览弹窗按 `canDownload` 隐藏下载按钮。
- 选中态改为 `Map<id, DocumentItem>`，卡片翻页与表格 reserve 共用，不再跨页裁剪。
- 批量操作前置校验数量与下载总大小；`document-share-modal` 移除“长期有效”，展示创建结果与可复制链接。
- 回收站展示保留天数、剩余天数，并增加“清空回收站”。
- 标签筛选与知识库选择改为服务端关键字搜索；分享链接统一由 `buildShareUrl` 生成，不再猜测 hash。
- 授权保存使用后端返回的新版本回写，避免二次保存提交旧版本。
- 新增前端测试：`allowedActions` 按钮态、卡片翻页保留选中；更新 API/知识库/回收站测试。

### 10.3 验证结果

- `dotnet test tests/MudAdmin.ArchTests`：通过（88 × 2 TFM）。
- `dotnet test tests/MudAdmin.ContractTests`：基线重生成后通过（135 × 2 TFM）。
- `dotnet test tests/MudAdmin.UnitTests`：通过（1400 × 2 TFM）。
- `dotnet test tests/MudAdmin.Modules.Demo.Tests` / `Modules.Workflow.Tests`：通过。
- `dotnet test tests/MudAdmin.Modules.DocumentLibrary.Tests`：通过（89 × 2 TFM）。
- `pnpm --dir frontend/admin typecheck`：通过。
- `pnpm --dir frontend/admin test:unit src/views/document src/api/document`：通过（60 项）。
- 变更文件 ESLint/Prettier：通过。

### 10.4 阶段 3–6 实施记录（验收复核确认）

- **阶段 3 共享层**：`@mud/contracts/document`、`@mud/foundation/document`、`@mud/documents`（api/preview/share）已建立；admin 的 `shared.ts` 改为 re-export 薄适配，`createDocumentApi(http)` 由三端注入各自 `runtime.http`；admin/home/app 均已消费共享层。
- **阶段 4 业务 PC**：home 端 `document/list|shared|recent|favorite|recycle` 页面与 `document-browser` 共用组件落地；菜单种子含 biz 域（`1761400000000021000` 段）。
- **阶段 5 移动端**：app 端 `views/documents`（列表/详情/回收站 + Vant 预览）落地。
- **阶段 6 运营增强**：访问日志查询/导出、报表时间范围与趋势、分享续期/重生成（`document:share:renew`）、收藏、报表导出、知识库阻断深链（回收站错误弹窗跳转）、菜单 `1761400000000020008` 均已实现；`document_access_log` 含 `(user_id, create_time)` 索引。

### 10.5 全链路验收修复记录（2026-12-04）

- 访问日志查询结束时间改为半开区间 `CreateTime < endTime`，与全仓 `[beginTime, endTime)` 约定一致。
- 明细报表范围解析（`TryResolveRange`）改用注入的 `TimeProvider`，移除直接 `DateTime.UtcNow`。
- 批量下载审计补齐 IP/UserAgent（`ReadDocumentBatchCommand` 增加可选审计字段），与单文档下载日志口径一致。
- 收藏命令移除冗余的文档查询（结果未使用，存在性/可见性由 `CheckAsync` 统一裁决）。
- 管理端编辑弹窗标签下拉改为服务端关键字搜索，编辑态用文档自带标签合并回显，不再依赖首页 100 条（P1-7 收口）。
- 管理端上传在选择文件时按 `GET /document/policy` 预检扩展名/大小/空文件（P2-2 验收点），文件控件补充 `accept`。
- 清理阶段 3–6 新增文件的 ESLint 遗留（import 排序/未用变量等 33 个 error 归零）；`appsettings.Shared.json` 字段加密注释与实际默认值（Enabled=true，密钥走注入）对齐。
- 本机离线门禁注意：`Encryption:Enabled=true` 要求 Api/JobWorker 运行时注入 `Encryption__Password`（16/24/32 字节），缺失时 Worker 启动自检拒绝（JobWorkerDiSmokeTests 相应失败），属环境前提而非代码缺陷。
- 验证：`dotnet build` 0 error；ArchTests（88×2）/ ContractTests（135×2）/ UnitTests（1400×2）/ Modules.DocumentLibrary.Tests（94×2）/ Modules.Demo.Tests（27×2）/ 离线 IntegrationTests（293×2，注入口令后）全绿；前端 `check:boundaries`、`typecheck`（三端+共享包）、`lint`（0 error）通过，`test:unit` admin 398 项 + home 103 项通过（1 例 workflow 用例偶发失败，单跑复现通过）。

