# PRD-26 · AI 技能包 Bug 修复与功能完善实施方案 v1.0

| 项目 | 内容 |
| --- | --- |
| 文档类型 | 实施方案（产品经理 + 系统架构师联合视角，可排期施工） |
| 上游输入 | [PRD-25 AI 技能包功能验证分析与完善方案](./PRD-25-AI技能包功能验证分析与完善方案-v1.0.md) |
| 适用范围 | `sys_ai_skill_package` / `ai_agent_skill_ref` / OSS(ai-skill) / 对话运行时消费链路 / admin「AI 技能」页面 |
| 前置约定 | **项目未发布**：不兼容老数据、不留过渡分支；表结构由 CodeFirst 自动重建；契约基线按流程重生成并人工审查 |
| 架构基准 | DDD + CQRS + FreeSql + IUnitOfWork 事务管道（`ITransactionalCommand`/`ICompensatingCommand`）、Quartz JobWorker、ICacheStore(L1+L2)、OSS 端口（`IOssStorageProvider.DeleteAsync` 已具备）、契约测试 baseline 机制 |

---

## 0. 实施状态（2026-12-11 回填）

**结论：M1–M4 全部完成，后端门禁与前端 lint/typecheck/boundaries 全绿。**

| 里程碑 | 状态 | 关键落点 |
| --- | --- | --- |
| M1-A/B/C/D 数据模型与一致性底座 | ✅ 完成 | 版本行模型（同名多版本、sha256 幂等升版、逻辑删除时间）、引用去版本列、三命令事务化 + 上传补偿、发布去重绑、绑定校验启用、目录按 ID 精确匹配 |
| M2 管理端重构 | ✅ 完成 | 真分页 + 时间筛选、详情（概览/正文/资源）、版本历史抽屉、引用影响面、下载、上传确认流、i18n 双语、页面单测 11/11 |
| M3 运行时缓存收敛 | ✅ 完成 | `Ai:Skill:Enabled` 校验上移到命令层；启停/删除主动失效 `ai:skill:catalog:*` |
| M4 回收与收尾 | ✅ 完成 | `skillPackageRecycle` Job + `Ai:Skill:RecycleGraceDays`（默认 7 天）+ config.manifest 登记 + 调度架构门禁纳入 JobWorker 执行器 |

**验证记录**
- 后端：`ArchTests 97`、`ContractTests 148`、`Modules.AiKnowledge 566`、`Modules.Demo 27`、`Modules.DocumentLibrary 128`、`Modules.Workflow 989`、`UnitTests 1894`、`IntegrationTests(Component) 449`，net10/net11 双框架全绿；2 个用例缺环境按 `Skip.If(...)` 显式跳过。
- 契约：`MUDADMIN_CONTRACT_UPDATE=1` 重生成 `openapi.baseline.json`/`permissions.baseline.json` 并人工审查；除本方案新增外，一并纳入基线自 `b7a801b6` 后未跟上的历史新增（`POST /ai/agent/preview-chat/stream`、预览/OCR 字段等，均为「允许新增」项，无端点丢失或语义变更）。
- 前端：`pnpm lint`（0 error）、`pnpm typecheck`、`pnpm check:boundaries` 全通过。
- 已知既有失败（非本方案引入，相关测试与被测组件均不在本次改动集内）：`app/src/__tests__/ai-chat-view.test.ts`（`@mud/markdown` CSS transform 报错）、`admin/.../verify-panel.test.ts`（重排模型降级断言）。

**偏离说明（1 处）**：§3.5 原设计 `/download` 返回 302 跳转到 presigned URL；实际实现为 `R<string>` 直接返回 URL。理由：302 会把访问令牌带入浏览器导航链，且本地 OSS 提供商无签名语义需回直链；前端拿到 URL 后自行取字节，行为等价且更安全。

---

## 1. 目标与原则

### 1.1 目标（一句话）

把技能包从「ZIP 登记簿」重构为**可演进、可见、状态闭环的技能资产库**，同时消除 PRD-25 中全部 P0/P1 缺陷。

### 1.2 设计原则

1. **不可变快照**：已发布智能体引用的技能版本永远不被改写、不被重绑——管理操作（停用/删除/升版）不得波及线上快照。
2. **拒绝优于静默**：凡是会导致运行期缺席的操作一律在入口处拒绝并给出影响面；运行侧再做防御性告警兜底。
3. **最终一致、任务兜底**：跨 OSS 与 DB 的操作不在请求链路追求原子，采用「事务内落库 + 事务外补偿（`ICompensatingCommand`）+ 定时回收 Job」三段式。
4. **一步到位**：直接落地目标模型（多版本行），不做 v1→v2 的数据迁移与双写过渡。
5. **复用既有设施**：不引入新中间件；缓存/任务/OSS/事务全部走仓库现有端口。

### 1.3 关键决策记录（ADR 摘要）

| # | 决策 | 备选与取舍 |
| --- | --- | --- |
| D1 | 表 `sys_ai_skill_package` 改为**版本行模型**（唯一键 `name+version`），列表按 Name 聚合 | 备选：单行覆盖升版（丢掉历史）。取前者：版本冻结、历史查看、回滚才有载体 |
| D2 | `ai_agent_skill_ref` **删除 `skill_version` 列**，引用具体版本行 ID | 备选：保留列做冗余校验。取前者：引用即冻结，语义无歧义；同步修订发布重绑逻辑 |
| D3 | 同名上传 = **幂等或升版**：同 sha256 返回既有版本；不同则 `version+1` | 备选：继续拒绝同名。取前者：契合「覆盖更新入口」的既有注释承诺 |
| D4 | 停用/删除被引用版本 → **一律拒绝并返回引用清单**（含草稿引用）；新增影响面查询端点 | 备选：允许操作+运行期降级提示。取前者：消灭静默失效，语义对称 |
| D5 | 删除 = 逻辑删（新增 `delete_time`），OSS 对象由**回收 Job 宽限后清理** | 备选：请求内直删 OSS。舍：提交前删对象会制造"行在字节没"的不一致；Job 兜底最简单可靠 |
| D6 | 上传事务标注 `ITransactionalCommand` 并实现 `ICompensatingCommand`：Commit 失败补偿删除 OSS 对象 | OSS 调用置于事务内、DB 提交失败由管道触发补偿，是现有机制的原生用法 |
| D7 | 运行时目录引入 **ICacheStore 分钟级缓存**，管理写操作主动失效 key | 直读 DB 亦可工作（数据量小），缓存为多实例一致性预留，M3 落地 |
| D8 | `Ai:Skill:Enabled` 语义收敛为**管理面全部写操作总开关**（上传/启停/删除），同步修正配置清单描述 | 备选：仅上传。取前者：命名与行为一致 |

---

## 2. 目标数据模型（CodeFirst 映射调整）

> 未发布，直接改映射，启动时 CodeFirst 重建；无需手写 DDL、无需 SeedDiff 对账（无既有数据）。

```text
sys_ai_skill_package（版本行表）
  id                  long PK 雪花
  name                string(100)  -- 技能包名（聚合标识）
  version             int          -- 版本号，从 1 递增
  description         string(1000)
  skill_md            text         -- 冻结正文（不可信内容）
  resource_manifest_json text      -- [{path,bytes,summary}]
  zip_oss_id          long         -- sys_oss.id
  zip_sha256          string(64)   -- ZIP 字节指纹（幂等判定 + 展示）
  zip_size_bytes      long
  status              string(1)    -- 0 启用 / 1 停用（版本行级）
  remark              string(500)? -- 变更说明（升版时填写）
  create_dept/by/time, update_by/time
  del_flag            string(1)
  delete_time         datetime?    -- 逻辑删时间（回收 Job 依据）
  UNIQUE (name, version)           -- 替换原 uk_sys_ai_skill_package_name
  INDEX  (name, del_flag, version)

ai_agent_skill_ref（引用表，语义=冻结快照）
  agent_version_id    long PK
  skill_package_id    long PK      -- 指向"版本行 ID"
  INDEX (skill_package_id)
  -- 移除 skill_version 列（版本信息由所指向的行承载）
```

**概念对齐**：产品侧「技能包」= Name 聚合（卡片）；「版本」= 行。领域不变量：

- 同一 `(name, version)` 全局唯一；`name` 下版本号连续递增，删除中间版本不回补号。
- 逻辑删只隐藏、不释放版本号；同名升版始终 `max(version)+1`。
- 引用完整性：`ai_agent_skill_ref.skill_package_id` 指向的版本行**只允许** del_flag=0 且 status=0 时被新绑定引用（草稿保存校验），已存在引用不受后续升版影响。

## 3. 后端详细变更

### 3.1 领域层

- `Domain/System/SysAiSkillPackage.cs`
  - `Create(name, version, description, skillMd, manifestJson, ossId, sha256, sizeBytes, remark)`；版本由调用方计算。
  - 新增 `GetLatestVersion` 支撑方法不需要（放仓储）。
  - `Enable/Disable/SoftDelete(TimeProvider)`（`SoftDelete` 填 `delete_time`）。
  - 常量补充 `MaxSha256Length=64`。
- `Domain/System/AgentSkillRef.cs`：`Create(agentVersionId, skillPackageId)`（去掉 skillVersion 参数）。
- `Domain/System/SysAiAgentVersion.cs`：`BindSkills`/快照相关若携带版本号字段需同步（实施时以 `AiAgentConfigCodec` 实际序列化结构为准，见 3.4）。

### 3.2 应用层

- `System/SysAiSkillPackageCommands.cs`（重写）：
  - `UploadAiSkillPackageCommand`：增加 `ChangeNote`；Handler 标注 `: ITransactionalCommand, ICompensatingCommand`。流程：
    1. ZIP 校验（既有 `AiSkillZipValidator`，已支持包裹目录）。
    2. 计算 `sha256(zipBytes)`；事务内查同名最新版本：
       - 同 sha256 → 直接返回 `{Id, Name, Version, Message:"内容与现有版本一致，未创建新版本"}`（幂等，不写 OSS）。
       - 否则 `version=max+1`。
    3. OSS 上传（前缀 `ai-skill`）→ 组装实体 → `AddAsync`（未标事务则整体由管道包裹；此处依赖管道 Commit）。
    4. `CompensateAsync`：删除本次 OSS 对象（`IOssProviderResolver.ResolvePrivateAsync` + `DeleteAsync(key)`；IOException 不阻断），并删 `sys_oss` 行。
  - `SetAiSkillPackageStatusCommand`：`: ITransactionalCommand`；逐 ID：先 `HasReferencesAsync` 拦截（消息含引用数），再 Enable/Disable；返回每 ID 结果。
  - `DeleteAiSkillPackageCommand`：`: ITransactionalCommand`；逐 ID：引用保护 → `SoftDelete`（写 del_flag + delete_time）。OSS 不在此处删。
  - `GetAiSkillPackageListQuery`：改分页参数 `(Name, Status, BeginTime, EndTime, PageNum, PageSize)`，返回 `{ Rows, Total }`；行=按 Name 聚合的最新版本视图。
  - 新增 `GetAiSkillPackageReferencesQuery(long Id)`：返回引用该版本的智能体清单（名称/版本号/状态/是否草稿）。
  - `ISysAiSkillPackageRepository` 扩展：`GetLatestByNameAsync`、`ListVersionsByNameAsync`、`CountByNameAsync`、`ListAggregatedAsync(分页+过滤)`、`UpdateAsync`、`SoftDeleteAsync`。
- `System/AiAgentPublishValidator.cs`：体检语义随 D2 调整——引用解析为「版本行 ID」，校验存在/未删/启用（Block）与「非最新版本」（Warning，提示可升级但不阻断）。
- `System/Ports/IAiAgentSkillStore.cs` / `Infrastructure` 侧 `AiAgentSkillStore`：
  - `EnsureDraftAndTargetsAsync` 增加 `status==Normal` 校验（错误文案：「技能包 {name} v{n} 已停用，无法绑定」）。
  - `CopyRefsAsync` 改为按行拷贝引用（不再写版本）。
- `System/AiAgentConfigCodec.cs` / `SysAiAgentCommands.cs`：
  - 快照 JSON 中技能引用简化为 `[packageId]`（或 `{id}`），**移除发布时按当前版本重绑**（`SysAiAgentCommands.cs:307-312` 语义变为「草稿绑定原样拷贝到发布版本」）。
- `System/AiSkillPackageCatalog` 运行时目录（Persistence 侧）：
  - `ListEnabledByIdsAsync` 按版本行 ID 精确匹配，删除版本比对。
  - 防御日志：对「被引用但未命中目录」的版本输出 `[LoggerMessage]` Warning（宿主类 partial + 内部 Log，遵守 CA1848 门禁）。
  - M3：目录全量结果走 `ICacheStore`（key 登记于 `SharedKernel/Constants/CacheConstants.cs`，如 `AiSkillCatalog`），写操作（上传/启停/删除）后 `RemoveAsync` 失效。

### 3.3 持久化层

- `EntityMappings/AiExtensionEntityMappings.cs`：两张表映射按 §2 调整（列增减、唯一键替换、`delete_time` 新增）。
- `Repositories/SysAiSkillPackageRepository.cs`：聚合查询（`GROUP BY name` 取 `max(version)` 对应行 + count）、分页、软删写 `delete_time`、按 ID 批量、`ExistsByNameAndSha256Async`。
- `ReadModels/System/AiSkillPackageQueryHandlers.cs`：DTO 映射调整（UpdateTime 有值保证：聚合视图统一取行时间；CreateTime 空值兜底 MinValue 的既有逻辑保留）。
- `FreeSqlConfigurator` 审计回调无需改动（Insert/Update 既有填充）。

### 3.4 契约层（Api.Contracts）

- `AiSkillPackageVo` 重构：`Id, Name, Version, Description, Status, Resources[], Content, Sha256, SizeBytes, CreateTime, UpdateTime`。
- 新增 `AiSkillVersionVo`（版本历史行）、`AiSkillReferenceVo`（引用影响面）。
- `AiSkillUploadResult`：`{ Id, Name, Version, Created(bool), Message }`（区分"新建版本 / 幂等命中"）。
- 分页返回沿用仓库 `{ rows, total }` 约定（参照 document 模块）。

### 3.5 控制器

`hosts/MudAdmin.Api/Controllers/Ai/AiSkillPackageController.cs` 端点目标态：

| 方法 | 路由 | 权限 | 变更 |
| --- | --- | --- | --- |
| GET | `/ai/skill-package/list` | ai:skill:list | 真分页（pageNum/pageSize/name/status/时间区间）；返回聚合视图 |
| GET | `/ai/skill-package/{id}` | ai:skill:list | 详情含 `Content`、`sha256`、资源明细 |
| GET | `/ai/skill-package/{id}/references` | ai:skill:list | 引用影响面（智能体+版本+状态） |
| GET | `/ai/skill-package/{id}/versions` | ai:skill:list | 该 Name 的全部版本行 |
| GET | `/ai/skill-package/{id}/download` | ai:skill:list | 原 ZIP：presigned URL 302 重定向（本地提供商回直链） |
| POST | `/ai/skill-package/upload` | ai:skill:manage | multipart `file` + 可选 `changeNote`；同名→幂等/升版 |
| PUT | `/ai/skill-package/status` | ai:skill:manage | 批量启停；被引用版本拒绝并计数 |
| DELETE | `/ai/skill-package/{ids}` | ai:skill:manage | 逻辑删 + delete_time；OSS 交回收 Job |
| POST | `/ai/skill-package/switch` | ai:skill:manage | （可选）便捷升版：指定 `targetVersion` 供智能体草稿切换绑定 |

- 同步**删除失实注释**（"分页""覆盖更新入口""返回正文"），OperLog 保持。
- `Ai:Skill:Enabled` 校验从 Validator 提升到命令层（上传/启停/删除统一拦截），或保留在 Validator + 状态/删除 Handler 各加一次校验；二选一在实施时定，配置描述同步更新（`config.manifest.json`）。

## 4. 前端改造（admin）

文件：`views/ai/skill-package/{index.vue, ai-skill-package-card.vue, skill-package-search.vue, data.tsx}`、`api/ai/skill-package/{index.ts, model.d.ts}`。

1. **真分页**：`use-dual-view-list` 去掉 `paged:false`，`pagerConfig` 开启，`fetch` 返回 `{rows,total}`（照抄 `views/document/list/index.vue:461-484` 模式）。
2. **卡片聚合视图**：主卡显示 Name、最新版本号徽章、描述、状态、资源数、版本数、更新时间（修复 "-"：取行 `update_time`，为空时回退 `create_time`，两者皆空才显示 "-"）。
3. **详情弹窗升级为 Tab**：概览（元信息+sha256+大小+时间）｜正文（Markdown 渲染 SKILL.md，用 `@mud/markdown/vue` 的 `MarkdownContent`，异步导入示例见 `frontend/app/src/views/ai/AiChatView.vue:64-65`；若样式不达标可退回 admin 既有 `@antdv-next/x-markdown`）｜资源（表格：路径/字节/摘要）。
4. **版本历史抽屉**：列出各版本（版本号/时间/sha 前 8 位/大小/状态），支持单版本下载、停用/启用、删除（删除被引用的版本时后端返回影响面，前端弹出引用清单引导解绑）。
5. **上传交互**：
   - 选择文件 → 若同名已存在，二次确认「已存在同名技能包：覆盖将升级为新版本 vN」→ 可选 `changeNote` 输入；
   - 成功 toast（区分"已创建 vN"与"内容与 vN 一致，未重复创建"）；
   - 失败保留全局错误通知并高亮文件选择框。
6. **下载原 ZIP**：详情页/版本行按钮，调 `/download` 拿 presigned URL 后 `window.open`（或 `utils/file/download.ts` 的 `triggerDownload`）。
7. **搜索区**：补时间区间（QueryDateRange 半开区间），与后端 Query 参数对齐，消除死参数。
8. **健壮性**：启停/删除按钮 loading + try/catch（消除未处理 rejection）；批量操作结果反馈。
9. **i18n**：zh-CN/en-US `pages/ai/skillPackage.json` 同步新增文案；`__tests__` 用例更新。

## 5. 配置 / 种子 / 契约基线

- `backend/config.manifest.json`：更新 `Ai:Skill:Enabled` 描述为「技能包管理面写操作（上传/启停/删除）总开关」；新增回收 Job 相关键（如 `Scheduling:Jobs` 为 dynamic 键，按现有惯例登记）。
- `backend/hosts/MudAdmin.JobWorker/appsettings.json`：新增触发器条目「技能包存储回收」（Cron 每日），Job 类置于 **`hosts/MudAdmin.JobWorker/Jobs/`**（该程序集确定在调度扫描清单 `Program.cs:93` 中；避免放进装配规则未明示的程序集）。
- 种子数据：技能包菜单权限维持 `ai:skill:list/manage`（不新增权限码，避免 `SeedPermissionCoverageTests` 与权限基线连锁改动）。
- 契约测试：`MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests` 重生成 `Baselines/openapi.baseline.json`，人工审查 diff（分页参数、响应结构、新增端点）后提交；权限基线预期不变。
- 前端边界/依赖：`pnpm check:boundaries` 通过（@mud/markdown 属共享包，admin 可用）。

## 6. 测试策略

| 层级 | 覆盖点 |
| --- | --- |
| 单元 | 领域：版本递增/唯一约束/软删；命令：同名幂等与升版、引用保护拒绝（含草稿引用）、补偿逻辑（模拟 Commit 失败）、聚合查询映射；`AiSkillZipValidator` 既有 16+ 用例回归 |
| 集成 | 上传→运行时目录可见→工具注册→停用→发布拦截/目录缺席告警→删除→回收 Job 清理 OSS；presign 下载链路 |
| 契约 | 新基线 diff 审查 + 权限码集合不变性 |
| 前端 | 上传确认流、版本历史、详情 Tab、真分页、loading/错误态 |
| 对账 | `SeedSmoke` 无关；回收 Job 加执行日志与失败重试（Quartz 重试策略惯例） |

## 7. 实施计划（里程碑）

| 阶段 | 内容 | 验收标准 |
| --- | --- | --- |
| **M1 数据模型与一致性底座** | 表映射/领域模型重构；三命令事务化 + 上传补偿；发布逻辑去重绑；绑定校验加启用检查；契约 DTO 与端点骨架；baseline 重生成 | 编译通过；ArchTests/ContractTests/UnitTests 全绿；上传→升版→幂等→引用保护用例通过；发布快照不再改写引用 |
| **M2 管理端可见性与体验** | 列表真分页/聚合卡/时间筛选；详情正文 Markdown；资源明细；版本历史抽屉；下载；上传确认流与 toast；前端单测 | 页面无 "- " 时间；可预览正文/下载 ZIP；同名上传确认流正确；lint/typecheck/test:unit 全绿 |
| **M3 运行时治理** | 目录精确匹配 + 缓存与失效；缺席防御告警；`Ai:Skill:Enabled` 收敛为写操作总开关；发布体验检查（非最新版 Warning） | 停用被引用版本被拒并返回清单；多实例缓存失效正确；日志出现缺席告警用例 |
| **M4 回收与收尾** | 回收 Job（宽限期默认 7 天，配置化）+ 触发器配置 + config.manifest 登记；全量门禁；文档同步（PRD-25/26 状态回写） | `./tools/gate.ps1 -Profile Full` 全绿；删除后 OSS 无残留（宽限后）；JobWorker 启动自检通过 |

## 8. 风险与对策

| 风险 | 对策 |
| --- | --- |
| 表重建导致本地开发数据丢失 | 未发布可接受；在 M1 说明中注明"启动即重建，技能包需重新上传" |
| 契约 baseline 大量 diff | Diff 只允许新增式比对会红 → 用 `MUDADMIN_CONTRACT_UPDATE=1` 重生成并人工审查，确认无意外端点丢失 |
| 缓存与 DB 短暂不一致 | 分钟级 TTL + 写操作主动失效；停用/删除路径先失效后提交顺序容忍秒级窗口（管理态操作低频） |
| 回收 Job 误删仍被引用的对象 | Job 删除前二次校验引用与 del_flag；宽限期提供人为干预窗口 |
| 旧快照 JSON 兼容 | 未发布无旧快照；若担心安装向导演示数据，随 M1 一并重置 |
| 多实例发布并发绑定已删版本 | 引用保护 + 目录精确匹配已覆盖；必要时发布校验器 Block 兜底 |

## 9. 与 PRD-25 缺陷的对应关系（追踪矩阵）

| PRD-25 缺陷 | 本方案落点 |
| --- | --- |
| P0-1 版本机制空转 | §2 D1/D3：版本行模型 + 幂等升版 + 发布去重绑 |
| P0-2 运行期静默失效 | §3.2 引用保护对称 + §3.2 目录防御告警 + §3.2 绑定校验启用 |
| P0-3 写命令无事务 | §3.2 三命令 `ITransactionalCommand` + 上传 `ICompensatingCommand` |
| P0-4 删除残留 / 更新时间空洞 | §2 `delete_time` + §3.5 回收 Job；§4.2 时间回退展示 |
| P1-1 伪分页 | §4.1 真分页 |
| P1-2 死参数 | §4.7 时间筛选接入 |
| P1-3 开关作用域漂移 | §1.3 D8 + §3.5 |
| P1-4 看不到正文 | §3.4/§4.3 详情 Content + Markdown |
| P1-5 资源黑盒 | §4.3 资源明细表 + §3.5 下载 |
| P2 体验项 | §4.5–4.8 |

---

## 附录 A：文件级改动总表

**后端**
- 修改：`SysAiSkillPackage.cs`、`AgentSkillRef.cs`、`AiExtensionEntityMappings.cs`、`SysAiSkillPackageCommands.cs`、`ISysAiSkillPackageRepository.cs`、`SysAiSkillPackageRepository.cs`、`AiSkillPackageQueryHandlers.cs`、`AiSkillPackageCatalog.cs`、`AiSkillPackageController.cs`、`AiAgentSkillStore.cs`、`SysAiAgentCommands.cs`、`AiAgentPublishValidator.cs`、`AiAgentConfigComparer.cs`、`AiAgentConfigCodec.cs`、`AiToolCatalog.cs`、`MafAiChatClient.cs`（如引用签名变化）、`AiFoundationDtos.cs`、`AiAssetDtos.cs`、`CacheConstants.cs`、`config.manifest.json`、`JobWorker/appsettings.json`
- 新增：`hosts/MudAdmin.JobWorker/Jobs/SkillPackageRecycleJob.cs`；单元/集成测试类
- 前端：`views/ai/skill-package/*`、`api/ai/skill-package/*`、i18n 两语、页面单测
- 契约：`Baselines/openapi.baseline.json`（重生成+审查）

**不改动**：权限码集合、种子菜单结构、OpenAPI 分组（仍在 tool 组）、AGENTS.md 硬约束（本方案即是在修复对它的违反）。

## 附录 B：术语

- **版本行**：`sys_ai_skill_package` 的一行，代表某技能包的一个不可变版本。
- **冻结引用**：智能体发布快照指向具体版本行 ID；此后任何管理操作不改写该引用。
- **宽限期回收**：逻辑删后 `delete_time` 起 N 天内保留字节，逾期的由 Job 删除 OSS 与 `sys_oss` 记录。
