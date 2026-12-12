# PRD-26 · AI 技能包 Bug 修复与功能完善实施方案 v1.1

| 项目 | 内容 |
| --- | --- |
| 文档类型 | 实施方案（产品经理 + 系统架构师 + 高级开发 + 测试四视角复审版，可排期施工） |
| 版本 | **v1.1（复审修订版，取代 v1.0）** |
| 复审日期 | 2026-12-12 |
| 上游输入 | [PRD-25 AI 技能包功能验证分析与完善方案](./PRD-25-AI技能包功能验证分析与完善方案-v1.0.md) |
| 适用范围 | `sys_ai_skill_package` / `ai_agent_skill_ref` / OSS(ai-skill) / 对话运行时消费链路 / admin「AI 技能」页面 |
| 前置约定 | **项目未发布**：不兼容老数据、不留过渡分支；表结构由 CodeFirst 自动重建；契约基线按流程重生成并人工审查 |
| 架构基准 | DDD + CQRS + FreeSql + IUnitOfWork 事务管道（`ITransactionalCommand`/`ICompensatingCommand`）、Quartz JobWorker、ICacheStore(L1+L2)、OSS 端口、契约测试 baseline 机制 |

---

## 0. 复审结论（2026-12-12 回填，取代 v1.0 §0）

### 0.1 一句话结论

**v1.0 的产品判断、架构选型与目标模型成立；但 v1.0 §0「M1–M4 全部完成」的结论不成立。**
代码主体确实已落地，但存在 3 个会导致「存储长期不回收 / 运行期静默丢弃技能 / 并发上传 500」的 P0 级残留，
以及 1 个 v1.0 §4.8 明确要求却未实现的前端 P1（操作无 loading、失败产生未处理 rejection）。
本轮已按 R1–R3 修复代码、按 R4 补测并回写本文档。

> 复审方法：不采信文档自述状态，逐条对照当前代码、映射、DI、契约基线与测试用例；
> 每条结论都能指到「哪个文件哪一行 / 哪个门禁会红」。仅文档描述与实现不一致的，按实现修正文档。

### 0.2 四视角复审结论

| 视角 | 判定 | 结论与证据 |
| --- | --- | --- |
| **产品经理** | 问题真实、方案必要、业务闭环 | ① P0-1 版本空转、P0-2 运行期静默失效、P0-4 删除残留等问题在代码中均可复现（旧实现无引用保护、删除不落 `delete_time`）。② 「上传→草稿绑定→发布冻结→运行期取正文→停用/删除治理→宽限回收」链路完整。③ 发现 1 个原方案未识别的语义缺口：**同一智能体可同时绑定同一技能名的多个版本**，运行期按 `skill_{name}` 去重后只生效一个（低版本先入者胜），用户会以为绑定了新版。已改为绑定入口拒绝。④ 原 P1-1「伪分页」确已修为服务端分页；仍存在 CK 边界（见 0.4）。 |
| **系统架构师** | 链路完整、与现有架构一致，2 处硬伤 | ① 前后端链路：Controller → Command/Query → 仓储/目录 → OSS/ICacheStore/Quartz，全部走既有端口；未引入新中间件，未越层。② **硬伤 A（P0）**：回收 Job 只按 `delete_time` 取批且回收后不写任何标记，同一批已回收行永远占满 `TOP 100`，**后续删除行永远轮不到**；且 OSS 删除失败仍删 `sys_oss` 记录，制造「字节还在、账已销」。③ **硬伤 B（P1）**：运行期目录把**全量启用技能正文**塞进单条缓存 key，一次对话为取 1 个技能要反序列化全部正文；且缓存失效逻辑同时存在于命令层与目录实现（双份）。均已修复（按 ID 分片 + 端口收敛）。④ 分层、事务标记、日志源生成、`OrderByMapper`/`ApplyDataPermission` 等硬约束未被破坏（ArchTests 103 全绿）。 |
| **高级开发** | 无重复实现，有 4 处可删可并 | ① 前端复用 `useDualViewList` / `CardViewPanel` / `@antdv-next/x-markdown` / `downloadByUrl`，后端复用 `SysOssUploader`、`AiSkillZipValidator`、`QueryDateRange`，无第二套上传或解析。② 发现并处理：`MaxVersionLength` 死常量；版本历史用对象引用相等判 `IsLatest`；`EnsureDraftAndTargetsAsync` 逐 ID 查询（N+1）；`EventInbox` 与上传命令各写一份唯一键识别（已抽 `DbErrorUtils`）。③ 文档 §3.5 端点表与实现路径不一致（`/{id}/references` vs `/references/{id}`），已按实现修正。 |
| **测试** | v1.0 测试承诺未兑现，本轮补齐主体 | ① v1.0 §6 声称「上传→升版→幂等→引用保护」单测通过，实际 `SysAiSkillPackageCommandTests` 只覆盖启停/删除，**上传幂等、升版、补偿、聚合查询、目录缓存、回收 Job 均无用例**。② 本轮新增 18 个单测（上传 4 / 回收 2 / 绑定不变量 1 / 既有 11 回归）与 2 个目录缓存用例，前端新增 1 个失败路径用例。③ 仍缺：DB 级集成链路（SQLite/测试库跑真实 SQL）、JobWorker DI smoke 对回收 Handler 的解析断言 → 列入 backlog B1/B2。 |

### 0.3 本轮修复清单（代码已落地）

| 编号 | 级别 | 缺陷 | 修复落点 | 验收 |
| --- | --- | --- | --- | --- |
| R1-1 | P0 | 回收批次不可推进 | `SysAiSkillPackage.RecycleTime` + `MarkRecycled`；`ListDeletedBeforeAsync` 只取 `recycle_time IS NULL`；`MarkRecycledAsync` 绕过 del_flag 过滤器写回 | `回收按行出队并跳过仍被引用与删除失败的行` |
| R1-2 | P0 | OSS 删除失败仍销账 | 失败时**不删** `sys_oss` 行、**不写** `recycle_time`，保留下一轮重试；成功才双清理 | 同上（断言只删成功行） |
| R1-3 | P1 | 回收规则埋在 Quartz Job 不可测 | 规则上移 `RecycleAiSkillPackageStorageCommand` + `RecycleStorageHandler`（Application），Job 只做调度与结果上报（对齐 `DocumentRecycleCleanupJob` 范式） | `回收宽限期关闭时不读取待回收行` |
| R2-1 | P0 | 同一技能多版本可同时绑定，运行期静默丢一个 | `SysAiSkillPackage.EnsureSingleVersionPerName`（域不变量）；`AiAgentSkillStore.ReplaceRefsAsync` / `CopyRefsAsync` 校验 | `同一技能只允许绑定一个版本` |
| R2-2 | P1 | 目录缓存放大全量正文 | `AiSkillPackageCatalog` 改按版本行 ID 分片缓存（`ai:skill:catalog:{id}`），全量视图仅保留 `:all` | `按ID读取只回源缺失项并在第二次命中缓存` |
| R2-3 | P1 | 缓存失效双份实现 | `IAiSkillPackageCatalog.InvalidateAsync` 进端口；三条写命令不再依赖 `ICacheStore` 与缓存键字面量 | `失效目录按前缀清理ID分片与全量键` |
| R2-4 | P1 | 并发上传撞唯一键返回 500 | `DbErrorUtils.IsUniqueViolation`（方言无关）→ 翻译为「同名技能包正在被并发上传，请刷新后重试」；`EventInbox` 复用同一工具 | `并发上传撞唯一键时给出可读提示` |
| R3-1 | P1 | 启停/删除/批量无 loading、失败产生未处理 rejection | `index.vue` 增加 `actionBusyId` + try/catch；卡片透传 `busy`；版本抽屉按钮 `loading` | `启停失败时不抛出未处理异常且不刷新清单` |
| R4-1 | — | 绑定校验 N+1；死常量；脆弱引用相等 | 目标行一次批量读取；删除 `MaxVersionLength`；`IsLatest` 改按 ID 比较 | 编译 + 既有用例回归 |

### 0.4 保留偏差与理由（复审后仍不按 v1.0 原方案执行）

| # | v1.0 原方案 | 实际执行 | 理由 |
| --- | --- | --- | --- |
| E1 | `/download` 302 跳转 presigned URL | `R<string>` 返回 URL，前端 `downloadByUrl` | 302 会把访问令牌带进浏览器导航链；本地 OSS 无签名语义。v1.0 已记录，本轮维持 |
| E2 | 发布体检对「非最新版本」给 Warning | 取消该 Warning | 引用冻结到版本行 ID 后，绑旧版本是合法诉求，报警告即噪音；改为运行时目录按 ID 精确命中 |
| E3 | 上传补偿「删除 OSS 对象并删 `sys_oss` 行」 | 补偿只删对象 | `sys_oss` 行与技能行在同一事务内插入，回滚时随事务一起消失；再删一次属多余且可能误删。原方案此处事实有误 |
| E4 | 列表聚合下推 SQL（`GROUP BY name` 取 max(version)） | 读模型内存聚合，服务端分页 | 管理端技能包为百级、行不可变；跨 6 种方言做「取每组最新行」的窗口/自连接，复杂度与方言风险大于收益。已在仓储注释标注数据量边界；超过 1000 条时按 backlog B3 下推 |
| E5 | `Ai:Skill:Enabled` 只做上传开关 | 收敛为**全部写操作**总开关 | 命名与行为一致；停用/删除在关停期同样不应放行 |
| E6 | 可选端点 `POST /ai/skill-package/switch` | 不实现 | 版本切换在智能体草稿编排中完成（绑定即选版本行），独立 switch 端点没有调用方，属冗余接口 |

### 0.5 仍待完成（不影响本轮交付，已排期）

| 编号 | 事项 | 优先级 | 说明 |
| --- | --- | --- | --- |
| B1 | DB 级集成用例：回收推进、唯一键并发、逻辑删除全局过滤器 | P1 | 现有单测用替身，无法证明 SQL 过滤条件（`recycle_time IS NULL`、`DisableGlobalFilter`）在方言下正确 |
| B2 | JobWorker DI smoke：断言 `RecycleAiSkillPackageStorageCommand` 可解析并执行 | P1 | 防止执行端漏注册 Application Handler 时只在运行时暴露 |
| B3 | 列表聚合下推 SQL + 阈值告警 | P2 | 技能包数量级上升后再做，避免过早引入方言风险 |
| B4 | 引用影响面按「技能版本」粒度展示 | P2 | 当前整包口径（安全但偏保守）；需契约新增 `skillVersion` 字段 |

---

## 1. 目标与原则

### 1.1 目标（一句话）

把技能包从「ZIP 登记簿」重构为**可演进、可见、状态闭环、存储可回收的技能资产库**，同时消除 PRD-25 中全部 P0/P1 缺陷。

### 1.2 设计原则

1. **不可变快照**：已发布智能体引用的技能版本行永远不被改写、不被重绑；管理操作（停用/删除/升版）不得波及线上快照。
2. **拒绝优于静默**：凡会导致运行期缺席或语义歧义的操作，一律在入口拒绝并给出影响面（停用/删除被引用版本、同一技能多版本绑定）。
3. **最终一致、任务兜底**：跨 OSS 与 DB 不在请求链路追求原子，采用「事务内落库 + 事务外补偿 + 定时回收」三段式。
4. **一步到位**：直接落地目标模型（多版本行），不做数据迁移与双写过渡。
5. **复用既有设施**：不引入新中间件；缓存/任务/OSS/事务全部走仓库现有端口。
6. **可测**：业务规则放在可单测的 Application/领域层，Quartz Job 只做调度（R1-3）。

### 1.3 关键决策记录（ADR 摘要）

| # | 决策 | 备选与取舍 |
| --- | --- | --- |
| D1 | `sys_ai_skill_package` 为**版本行模型**（唯一键 `name+version`），列表按 Name 聚合 | 备选单行覆盖升版会丢历史；取版本行：冻结、历史、回滚才有载体 |
| D2 | `ai_agent_skill_ref` **不含版本列**，引用具体版本行 ID | 引用即冻结，语义无歧义；快照 JSON 不存引用 ID（关系表唯一真相） |
| D3 | 同名上传 = **幂等或升版**：同 sha256 返回既有未删版本；不同则 `max(version)+1` | 契合「覆盖更新」入口；墓碑参与版本号计算，删过的名字不复用旧号 |
| D4 | 停用/删除被引用版本 → **一律拒绝并返回引用清单**（含草稿引用） | 消灭静默失效；启用方向放行（恢复可见幂等无害） |
| D5 | 删除 = 逻辑删（`delete_time`），OSS 对象由**回收任务宽限后清理** | 请求内删对象会制造「行在字节没」；Job 兜底最可靠 |
| D6 | 上传标 `ITransactionalCommand` + `ICompensatingCommand`，Commit 失败补偿删 OSS 对象 | 原生机制用法；`sys_oss` 行随事务回滚，无需二次删除（E3） |
| D7 | 运行时目录 **按版本行 ID 分片缓存**，写操作按前缀失效 | 原「全量 key」会把所有正文塞进一条缓存并整体回源，已废弃 |
| D8 | `Ai:Skill:Enabled` = 管理面**全部写操作**总开关 | 命名与行为一致 |
| D9 | **同一智能体仅允许绑定同一技能名的一个版本** | 运行期工具按名去重，多版本必然静默丢一个；绑定入口拒绝 |
| D10 | 回收完成写 `recycle_time` 出队 | 无出队标记时分页游标永远停在同一批，后续行饿死 |
| D11 | 上传撞唯一键**翻译为可读错误**，不做同请求内重试 | 事务已中止，重试需新事务；冲突概率极低，唯一键保证无脏数据 |

---

## 2. 目标数据模型（CodeFirst 映射）

> 未发布，直接改映射，启动时 CodeFirst 重建；无需手写 DDL。

```text
sys_ai_skill_package（版本行表）
  id                     long PK 雪花
  name                   string(100)  -- 技能包名（聚合标识）
  version                int          -- 版本号，从 1 递增（墓碑参与计算）
  description            string(1000)
  skill_md               text         -- 冻结正文（不可信内容）
  resource_manifest_json text         -- [{path,bytes,summary}]
  zip_oss_id             long         -- sys_oss.id
  zip_sha256             string(64)   -- ZIP 字节指纹（幂等判定 + 展示）
  zip_size_bytes         long
  status                 string(1)    -- 0 启用 / 1 停用（版本行级）
  remark                 string(500)? -- 变更说明（升版时填写）
  create_dept/by/time, update_by/time
  del_flag               string(1)
  delete_time            datetime?    -- 逻辑删时间（回收候选起点）
  recycle_time           datetime?    -- ★本轮新增：存储回收完成时间（出队标记）
  UNIQUE (name, version)
  INDEX (del_flag, delete_time)
```

```text
ai_agent_skill_ref（引用表，语义=冻结快照）
  agent_version_id    long PK
  skill_package_id    long PK      -- 指向"版本行 ID"
  INDEX (skill_package_id)
```

**概念对齐**：产品侧「技能包」= Name 聚合（卡片）；「版本」= 行。领域不变量：

- 同一 `(name, version)` 全局唯一（含逻辑删除墓碑）；`name` 下版本号递增，删中间版本不回补号；同名升版始终 `max(version)+1`。
- 行一经创建，只允许改三件事：`status`、`del_flag/delete_time`、`recycle_time`；正文/资源/指纹不可变。
- 引用完整性：只有 `del_flag=0` 且 `status=0` 的版本行可被草稿绑定；已存在引用不受后续升版/停用影响。
- 绑定不变量：同一个草稿/发布版本内，同一 `name` 至多一个版本行（D9）。

---

## 3. 后端详细变更（按现状描述）

### 3.1 领域层

- `Domain/System/SysAiSkillPackage.cs`
  - `Create(name, version, description, skillMd, manifestJson, ossId, sha256, sizeBytes, remark)`：校验名称正则、版本 > 0、正文/清单/备注长度、sha256 64 位、ZIP 字节数 > 0。
  - `Enable/Disable/SoftDelete(now)/MarkRecycled(now)`。
  - `EnsureSingleVersionPerName(packages)`：同 Name 出现多行即 `DomainException`（D9）。
  - 不继承 `ConcurrencyEntity`：行不可变，业务 `Version` 与并发令牌同名会冲突。
- `Domain/System/AgentSkillRef.cs`：`Create(agentVersionId, skillPackageId)`，无 `skillVersion` 列。

### 3.2 应用层命令

文件 `Application/System/SysAiSkillPackageCommands.cs`：

| 命令 | 事务/补偿 | 语义 |
| --- | --- | --- |
| `UploadAiSkillPackageCommand` | `ITransactionalCommand` + `ICompensatingCommand` | `Ai:Skill` 开关 → ZIP 校验 → sha256 → 同 sha 且未删 → 幂等返回；否则 `max(version)+1` → OSS 上传 → 插入行 → 失效目录；任一失败补偿删对象；唯一键冲突翻译为可读错误 |
| `SetAiSkillPackageStatusCommand` | `ITransactionalCommand` | `Scope=package`（默认，Name 下全部未删版本）/`version`（单行）；**停用**先做引用保护（任一目标被引用→整体拒绝并列出智能体），**启用**放行；逐行 `ForUpdate` + 影响行数校验 |
| `DeleteAiSkillPackageCommand` | `ITransactionalCommand` | 作用域同上；引用保护 → `SoftDelete` 写 `del_flag/delete_time`；OSS 交回收任务；单版本遇已删行拒绝，整包跳过已删行 |
| `RecycleAiSkillPackageStorageCommand` | 非事务（逐行提交，失败可续跑） | 宽限期 ≤0 直接跳过；取 `delete_time < cutoff AND recycle_time IS NULL` 一批；引用二次校验 → 跳过；OSS 删除失败 → 不销账、不标记；成功 → 删 `sys_oss` + 写 `recycle_time` |

**功能开关**：`EnsureFeatureEnabled` 在三条管理命令入口统一调用（上传/启停/删除）；回收命令不受开关影响（存储卫生必须持续）。

### 3.3 持久化层

`ISysAiSkillPackageRepository` / `SysAiSkillPackageRepository`：

| 方法 | 用途 |
| --- | --- |
| `GetAsync / GetForUpdateAsync / GetByIdsAsync` | 详情、治理（行锁）、绑定校验 |
| `GetLatestByNameAsync` | 含墓碑，算升版号 |
| `FindByNameAndSha256Async` | 幂等命中（未删行） |
| `ListVersionsByNameAsync(name, includeDeleted)` | 版本历史 / 整包治理 |
| `ListDeletedBeforeAsync(cutoff, batch)` | 回收候选：`del_flag=1 AND delete_time<cutoff AND recycle_time IS NULL`，`DisableGlobalFilter` |
| `ListAsync / ListEnabledAsync / ListEnabledByIdsAsync` | 管理列表聚合源 / 工具目录 |
| `AddAsync / UpdateAsync / SoftDeleteAsync / MarkRecycledAsync` | 写路径；`MarkRecycledAsync` 必须 `DisableGlobalFilter` 才能命中已删行 |

读模型 `AiSkillPackageQueryHandlers`：

- 列表按 Name 聚合（大小写不敏感）、取最新版本行、按 `name/status/创建时间半开区间` 过滤后服务端分页，返回 `PageResult<AiSkillPackageVo>`；`VersionCount` 为同名未删行数。
- 详情返回冻结正文、资源明细、sha256、大小、备注。
- 版本历史返回同 Name 未删行（版本降序，`IsLatest` 按 ID 判断）。
- 引用影响面以**整包**为准：传入任一版本行 ID → 解析 Name → 汇总该名下全部版本的引用，与管理端整包停用/删除的拒绝口径一致。
- 下载按 `zip_oss_id` 解析服务商生成 presigned URL（本地回直链）；已删/已回收给出可读错误。

### 3.4 引用与绑定（`AiAgentSkillStore`）

- 只能改草稿：目标版本必须 `Status=Draft`。
- 目标行一次性批量读取，校验 `del_flag=0` 且 `status=Normal`，并执行 `EnsureSingleVersionPerName`。
- `CopyRefsAsync` 复制来源引用到草稿，同样执行名称唯一性校验。
- 发布：关系表是唯一真相，快照 JSON **不写**引用 ID；发布时把草稿的版本行 ID 原样落到发布版本，不重绑最新版。
- 运行期：`AiAgentRuntimeReader` 批量回填 `SkillRefs`，`AiToolCatalog` 按 ID 取启用行注册 `skill_{name}` 工具；未命中的 ID 输出 `LogSkillPackagesMissing` Warning（防静默）。

### 3.5 运行时目录与缓存（`AiSkillPackageCatalog`）

- `ListEnabledByIdsAsync`：逐个 ID 读 `ai:skill:catalog:{id}`；缺失项一次批量回源并**逐项**写缓存（TTL 5 分钟）；已停用/已删除不缓存空值，避免延长错误窗口。
- `ListEnabledAsync`：`ai:skill:catalog:all`，仅供「工具授权/目录」全量展示。
- `InvalidateAsync`：`RemoveByPatternAsync("ai:skill:catalog:*")`，覆盖 ID 分片与全量键；上传/启停/删除成功后调用（端口化，命令层不再认识缓存键）。
- 已知窗口：失效发生在事务提交前，极端并发下可能被其他实例回填旧值（≤5 分钟 TTL 兜底）；管理操作低频，接受该窗口。

### 3.6 控制器（`hosts/MudAdmin.Api/Controllers/Ai/AiSkillPackageController.cs`）

| 方法 | 路由（**以实现为准**） | 权限 | 说明 |
| --- | --- | --- | --- |
| GET | `/ai/skill-package/list` | ai:skill:list | 服务端分页（pageNum/pageSize/name/status/params[beginTime]/params[endTime]） |
| GET | `/ai/skill-package/{id}` | ai:skill:list | 详情含 `Content`/`sha256`/资源明细 |
| GET | `/ai/skill-package/versions/{id}` | ai:skill:list | 同 Name 全部未删版本 |
| GET | `/ai/skill-package/references/{id}` | ai:skill:list | 整包引用影响面 |
| GET | `/ai/skill-package/{id}/download` | ai:skill:list | 返回 presigned URL / 直链（`R<string>`） |
| POST | `/ai/skill-package/upload` | ai:skill:manage | multipart `file` + 可选 `changeNote` |
| PUT | `/ai/skill-package/status` | ai:skill:manage | body `{ids,status,scope?}` |
| DELETE | `/ai/skill-package/{ids}` | ai:skill:manage | query `scope=package|version` |

> 与 v1.0 差异：v1.0 §3.5 写的 `/{id}/versions`、`/{id}/references` 与实际路由不符，按实现修正；`switch` 端点取消（E6）。

### 3.7 一致性与事务边界

- **上传**：请求链路内 = 校验 + OSS 写 + DB 写；失败由管道回滚 DB 并触发补偿删对象（`sys_oss` 行随事务消失，E3）。
- **治理**：停用/删除在事务内完成引用校验与写入，影响行数为 0 即视为并发冲突。
- **回收**：非事务，逐行提交；成功才落 `recycle_time`，因此**中断可续跑、单行失败不影响其他行、失败行下一轮重试**。
- 领域事件：技能包行无跨模块事件；缓存失效是显式调用而非事件（避免多实例事件风暴）。

---

## 4. 前端改造（admin）

文件：`views/ai/skill-package/{index.vue, ai-skill-package-card.vue, skill-package-search.vue, data.tsx, helpers.ts}`、`api/ai/skill-package/{index.ts, model.d.ts}`。

已落地：

1. **服务端分页**：表格与卡片共用 `useDualViewList`，`fetch` 返回 `{rows,total}`；表格 `pagerConfig` 开启。
2. **聚合卡片**：Name、最新版本徽章、描述、状态、资源数、版本数、更新时间（`updateTime || createTime || '-'`，`helpers.ts` 单一实现）。
3. **详情 Tab**：概览（版本/版本数/大小/时间/sha256/备注）｜正文（`@antdv-next/x-markdown`，异步 chunk）｜资源（路径/字节/摘要）。
4. **版本抽屉**：版本号/最新标记/状态/sha 前 8 位/大小/时间，单版本下载、启停、删除（`scope=version`）。
5. **上传确认流**：体积预检 → 确认框（`changeNote`）→ toast 区分「新建 vN / 内容一致未重复创建」。
6. **下载**：先取 URL 再 `downloadByUrl`，不把令牌带进导航。
7. **搜索**：关键字 + 状态 + 日期区间（`transform: dayRange` → `params[beginTime]/[endTime]`）。
8. **健壮性（本轮）**：`actionBusyId` 统一驱动启停/删除/批量按钮 `loading` 并阻止重复点击；所有操作 `try/catch` 复位状态，失败仅由运行时统一提示；批量失败保留选中态便于重试。
9. **i18n**：`pages/ai/skillPackage.json` zh-CN/en-US 已同步。

未做（P2）：引用影响面未按技能版本粒度展示（B4）。

---

## 5. 配置 / 种子 / 契约基线

- `Ai:Skill:*`（`AiOptions.AiSkillOptions`）：

  | 键 | 默认 | 消费方 |
  | --- | --- | --- |
  | `Enabled` | true | 上传/启停/删除命令统一拦截 |
  | `RecycleGraceDays` | 7 | 回收命令（≤0 关闭自动清理） |
  | `MaxPackageBytes` | 2MB | ZIP 校验 |
  | `MaxEntryBytes` | 500KB | ZIP 校验 |
  | `MaxEntries` | 50 | ZIP 校验 |
  | `MaxTotalUncompressedBytes` | 20MB | 防压缩炸弹 |
  | `AllowedExtensions` | .md/.txt/.json/.csv/.yaml | 白名单 |
  | `MaxInjectChars` | 8000 | 运行时正文注入上限 |

- `backend/config.manifest.json` 已登记上述键；`Scheduling` 说明中标注 `Ai:Skill:RecycleGraceDays → skillPackageRecycle`。
- `hosts/MudAdmin.JobWorker/appsettings.json` 已配置 `skillPackageRecycle` 触发器（每日）。
- 种子数据：菜单权限维持 `ai:skill:list/manage`，不新增权限码，权限基线不变。
- 契约基线：本轮**无端点增删**，`openapi.baseline.json` / `permissions.baseline.json` 不需要重生成；ContractTests 148 全绿。
- 前端边界：`@mud/markdown` 虽在共享包，但 admin 采用 `@antdv-next/x-markdown`（admin 专属依赖），未触碰共享包边界；`pnpm check:boundaries` 不受影响。

---

## 6. 测试策略与验证记录

### 6.1 覆盖矩阵

| 层级 | 已覆盖 | 本轮新增 |
| --- | --- | --- |
| 领域 | 名称/版本/正文/指纹校验、启停、软删、回收标记、**名称唯一绑定不变量** | `同一技能只允许绑定一个版本` |
| 应用命令 | 启停/删除作用域、非法状态、并发冲突、引用保护、开关拦截、**上传幂等/升版/唯一键冲突/补偿**、**回收推进与失败重试** | `AiSkillPackageGovernanceTests` 7 例 |
| 读模型/缓存 | 详情/版本/引用 DTO 映射、**按 ID 分片缓存与命中**、**前缀失效** | `AiSkillPackageCatalogTests` 2 例 |
| ZIP 校验 | 16+ 用例（大小/条目/白名单/路径/frontmatter）回归 | — |
| 契约 | 端点集合、权限码集合、OpenAPI 形状 | 无变更，148 全绿 |
| 架构 | 分层、事务标记、日志源生成、调度执行器登记 | 103 全绿 |
| 前端 | 列表/卡片/详情/版本/上传/下载/分页/时间参数（13 例）+ **失败不刷新**（1 例） | 14/14 |

### 6.2 验证命令与结果（2026-12-12）

> `backend/tools/gate.ps1` 在本机 Windows PowerShell 5.1 下无法解析（脚本为 UTF-8 无 BOM、含中文注释），
> 本次按 gate.ps1 的 Fast 档等价参数手动串行执行：`-f net10.0` + `-- xUnit.ParallelizeTestCollections=false`，
> 集成子集用 `--filter Category=Component`。

```powershell
cd backend
dotnet build MudAdmin.slnx                                   # 0 error
dotnet test tests/MudAdmin.ArchTests                          # 103 / 103 通过
dotnet test tests/MudAdmin.ContractTests                      # 148 / 148 通过
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests          # 609 通过 / 3 跳过 / 612
dotnet test tests/MudAdmin.Modules.Demo.Tests                 # 27 / 27 通过
dotnet test tests/MudAdmin.Modules.DocumentLibrary.Tests      # 128 / 128 通过
dotnet test tests/MudAdmin.Modules.Workflow.Tests             # 989 / 989 通过
dotnet test tests/MudAdmin.IntegrationTests --filter "Category=Component"   # 450 通过 / 1 跳过 / 451
dotnet test tests/MudAdmin.UnitTests                          # 1938 通过 / 2 跳过 / 1 失败（PDF 渲染，见下）
dotnet test tests/MudAdmin.UnitTests --filter "FullyQualifiedName~AiSkillPackage"   # 18 / 18 通过
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~AiSkillPackageCatalogTests"  # 2 / 2 通过

cd frontend
pnpm check:boundaries                                         # 通过（仅提示共享包导出被 admin 引用）
pnpm --dir admin typecheck                                    # 通过
pnpm --dir admin test:unit src/views/ai/skill-package/__tests__/skill-package-index.test.ts  # 14 / 14 通过
```

已知环境噪声（非本方案引入，均与技能包无关）：

- `PdfPageRendererTests.多页请求应按页号升序返回`：本机渲染结果为空页列表（缺 PDFium/原生依赖），串行单跑仍失败；
  同套件的 `PdfLayoutTests` 也是跳过状态。技能包用例不依赖 PDF 渲染。
- 全量并行（未加 `xUnit.ParallelizeTestCollections=false`）时 `FreeSqlHandleTests` / `UserSessionManagerTests` /
  `ModuleSeedSynchronizerTests` / `AiAssetRepositoryTests` 会偶发失败，单独重跑通过（共享静态 FreeSql 的测试污染）；
  按门禁参数串行执行后只剩 PDF 一项。
- `pnpm --dir admin lint`：ESLint 0 error（95 条既有 warning）；仓库既有 304 个文件不符合 Prettier / Stylelint
  （非本次改动），本次改动文件已通过 Prettier / Stylelint 单文件检查。

### 6.3 缺口（对应 backlog）

- B1：回收 SQL 过滤条件与 `DisableGlobalFilter` 只在替身层验证，缺真实数据库用例。
- B2：JobWorker 侧 `RecycleAiSkillPackageStorageCommand` 的 DI 解析与端到端执行无 smoke。

---

## 7. 实施计划

### 7.1 已交付里程碑（v1.0 M1–M4，复审确认主体成立）

| 里程碑 | 状态 | 关键落点 |
| --- | --- | --- |
| M1 数据模型与一致性底座 | ✅ | 版本行模型、sha256 幂等升版、引用去版本列、三命令事务化 + 上传补偿、发布去重绑、绑定校验启用、目录按 ID 精确匹配 |
| M2 管理端重构 | ✅ | 服务端分页 + 时间筛选、详情三 Tab、版本历史抽屉、引用影响面、下载、上传确认流、i18n、页面单测 |
| M3 运行时缓存收敛 | ✅（本轮重做） | `Ai:Skill:Enabled` 上移命令层；启停/删除主动失效；目录改按 ID 分片（R2-2/R2-3） |
| M4 回收与收尾 | ✅（本轮重做） | `skillPackageRecycle` Job + `RecycleGraceDays` + manifest + 调度门禁；回收规则命令化与出队标记（R1） |

### 7.2 本轮里程碑（R1–R4）

| 阶段 | 内容 | 验收标准 | 状态 |
| --- | --- | --- | --- |
| **R1 回收一致性** | `recycle_time`、出队、失败不销账、规则命令化 | 回收用例 2 例通过；Job 仅调度 | ✅ |
| **R2 绑定与缓存** | 同名单版本不变量、按 ID 缓存、失效端口化、唯一键翻译 | 7 + 2 例通过；ArchTests/ContractTests 绿 | ✅ |
| **R3 前端健壮性** | loading / try-catch / busy 透传 | 14 例通过；typecheck 绿 | ✅ |
| **R4 测试与文档** | 补测、文档回写、验证记录 | 本文档 v1.1 与实际代码一致 | ✅ |

### 7.3 后续排期（推荐顺序）

1. **B1** 引入 SQLite/测试库集成用例（覆盖回收推进、唯一键、全局过滤器），半天。
2. **B2** JobWorker DI smoke + 端到端回收演练（含 OSS 失败注入），半天。
3. **B4** 引用影响面版本粒度（契约 + 前端抽屉），1 天。
4. **B3** 聚合下推 SQL，待技能包数量接近 1000 时启动。

---

## 8. 风险与对策

| 风险 | 对策 |
| --- | --- |
| 表重建导致本地开发数据丢失 | 未发布可接受；启动即重建，技能包需重新上传 |
| 回收对象删除持续失败（存储不可用） | 失败不销账、不标记，下一轮重试；任务日志计数并告警；行始终留在候选集，不会静默丢字节 |
| 回收任务与人工恢复并发 | 回收前二次校验引用；`recycle_time` 只在成功清理后写入，误删不可逆风险仅限「宽限期已过且无引用」 |
| 缓存与 DB 短暂不一致 | 分钟级 TTL + 写操作主动失效；接受提交前失效的秒级窗口 |
| 同名并发上传 | 唯一键兜底 + 可读错误；不产生脏数据，但用户需重试 |
| 同名多版本历史数据（若曾通过 API 写入） | 运行期按 ID 取行不会串版本；再次保存草稿即被不变量拒绝并提示 |
| 列表内存聚合随规模退化 | 已标注百级边界；B3 在数量级上升时下推 SQL |
| 旧快照 JSON 兼容 | 未发布无旧快照；快照本就不存技能引用 ID（关系表唯一真相） |

---

## 9. 与 PRD-25 缺陷的对应关系（复审追踪矩阵）

| PRD-25 缺陷 | 本方案落点 | 复审判定 |
| --- | --- | --- |
| P0-1 版本机制空转 | §2 D1/D2/D3：版本行模型 + 幂等升版 + 发布去重绑 | ✅ 真实修复，代码与用例均有 |
| P0-2 运行期静默失效 | §3.2 引用保护对称 + §3.4 绑定不变量 + §3.5 目录防御告警 | ✅ 补强：新增同名多版本拒绝（R2-1） |
| P0-3 写命令无事务 | §3.2 三命令 `ITransactionalCommand` + 上传 `ICompensatingCommand` | ✅ 事务管道原生用法成立 |
| P0-4 删除残留 / 更新时间空洞 | §2 `delete_time`/`recycle_time` + §3.2 回收命令；§4 时间回退展示 | ✅ 但 v1.0 回收实现不可推进，已修（R1） |
| P1-1 伪分页 | §4.1 服务端分页 | ✅ 实现为读模型内存聚合 + 服务端分页（E4，百级边界） |
| P1-2 死参数 | §4.7 时间区间接入 | ✅ 参数贯通至 SQL 过滤（读模型过滤） |
| P1-3 开关作用域漂移 | §1.3 D8 + §3.2 | ✅ 三条写命令统一拦截 |
| P1-4 看不到正文 | §3.6 详情 `Content` + §4 正文 Tab | ✅ |
| P1-5 资源黑盒 | §4 资源明细 + 下载 | ✅ |
| P2 体验项 | §4.5–4.8 | ⚠️ 大部分已做；引用版本粒度待 B4 |

---

## 附录 A：文件级改动总表

**后端（★ = 本轮 R1–R4 新增/修改）**

- 领域：`Domain/System/SysAiSkillPackage.cs`★（`RecycleTime`/`MarkRecycled`/`EnsureSingleVersionPerName`，删除死常量）、`Domain/System/AgentSkillRef.cs`
- 应用：`Application/System/SysAiSkillPackageCommands.cs`★（回收命令 + 唯一键翻译 + 目录端口失效）、`Application/System/Ports/ISysAiSkillPackageRepository.cs`★（`MarkRecycledAsync`、回收候选语义）、`Application/System/Ports/IAiAgentSkillStore.cs`、`Application/System/AiAgentPublishValidator.cs`、`Application/System/AiAgentConfigCodec.cs`、`Application/System/SysAiAgentCommands.cs`
- 持久化：`Persistence/EntityMappings/AiExtensionEntityMappings.cs`★（`recycle_time`）、`Repositories/SysAiSkillPackageRepository.cs`★（回收过滤 + 标记写回）、`Repositories/AiAgentSkillStore.cs`★（批量校验 + 名称不变量）、`ReadModels/System/AiSkillPackageQueryHandlers.cs`★（`IsLatest` 按 ID）、`ReadModels/System/AiSkillPackageCatalog.cs`★（按 ID 分片缓存）
- 契约：`Api.Contracts/Ai/AiFoundationDtos.cs`★（`InvalidateAsync`）、`Api.Contracts/Ai/AiSkillScopes.cs`、`Dtos/System/AiAssetDtos.cs`
- 共享：`SharedKernel/Utils/DbErrorUtils.cs`★（唯一键识别）、`Persistence/Inbox/EventInbox.cs`★（复用）
- 宿主：`hosts/MudAdmin.Api/Controllers/Ai/AiSkillPackageController.cs`、`hosts/MudAdmin.JobWorker/Jobs/SkillPackageRecycleJob.cs`★（瘦身为调度壳）
- 配置：`config.manifest.json`、`hosts/MudAdmin.JobWorker/appsettings.json`

**前端（★ = 本轮）**

- `views/ai/skill-package/index.vue`★、`ai-skill-package-card.vue`★、`skill-package-search.vue`、`data.tsx`、`helpers.ts`
- `api/ai/skill-package/{index.ts, model.d.ts}`
- `packages/foundation/.../pages/ai/skillPackage.json`（zh-CN/en-US）
- `views/ai/skill-package/__tests__/skill-package-index.test.ts`★（14 例）

**测试（★ = 本轮）**

- `tests/MudAdmin.UnitTests/AiSkillPackageGovernanceTests.cs`★（7 例）
- `tests/MudAdmin.IntegrationTests/AiSkillPackageCatalogTests.cs`★（2 例）
- `tests/MudAdmin.IntegrationTests/AiToolCatalogTests.cs`★（Stub 补 `InvalidateAsync`）
- `tests/MudAdmin.UnitTests/SysAiSkillPackageCommandTests.cs`★（依赖改目录端口）

**不改动**：权限码集合、种子菜单结构、OpenAPI 分组（tool 组）、数据库 DDL 脚本（无）、AGENTS.md 硬约束。

---

## 附录 B：术语

- **版本行**：`sys_ai_skill_package` 的一行，代表某技能包的一个不可变版本（除状态/墓碑/回收标记）。
- **冻结引用**：智能体发布快照指向具体版本行 ID；此后任何管理操作不改写该引用。
- **宽限期回收**：逻辑删后 `delete_time` 起 N 天内保留字节，逾期且无引用时由任务删除 OSS 与 `sys_oss` 记录，并写 `recycle_time` 出队。
- **整包作用域**：`scope=package`，指同一 Name 下全部未删除版本；`scope=version` 只作用于传入版本行。
