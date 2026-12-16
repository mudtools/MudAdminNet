# Token 额度按角色分配与策略化方案

| 项 | 内容 |
|---|---|
| 文档版本 | v2.0 |
| 状态 | 已实施（v2.0 一步到位重构完成，旧 `SysAiQuota` / `ISysAiQuotaRepository` / `AiQuotaTargetType` 与前端旧弹窗已删除，不保留兼容层）；四视角验证结论见 §2~§5，实施任务见 §20 |
| 适用代码 | `backend/framework/MudAdmin.Domain/System/SysAiQuota*.cs`、`backend/framework/MudAdmin.Api.Contracts/Ai/**`、`backend/framework/MudAdmin.Application/Ai/**`、`backend/framework/MudAdmin.Application/System/Ports/**`、`backend/framework/MudAdmin.Ai/Quota/**`、`backend/framework/MudAdmin.Persistence.FreeSql/**`、`backend/hosts/MudAdmin.Api/Controllers/Ai/AiQuotaController.cs`、`frontend/admin/src/views/ai/quota/**`、`frontend/admin/src/api/ai/quota/**`、`frontend/packages/contracts/src/ai/**`、`frontend/packages/foundation/src/i18n/langs/*/pages/ai-quota.json` |
| 依据 | 代码事实核对（`SysAiQuota` / `AiQuotaResolver` / `AiQuotaReserver` / `AiQuotaStore` / `AiQuotaCommands` / `AiQuotaController` / `MafAiChatClient` / `LoginUserBuilder` / `SysUserCommands` / `EntityMappings.System.cs` / `MudAdminJsonOptions`）、《AI 用量配额功能完善方案》v1.1 |
| 交付定义 | 后端 `./tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；ArchTests / ContractTests 不回退；`docs/需求说明-05-AI.md` FR-7 同步更新 |

---

## 0. 结论摘要

1. **「按角色分配额度」的需求成立，但角色不能直接充当限额主体。** 角色是授权事实（可临时授予、可多角色并存），不是成本事实。v1.0 的「策略 + 多主体绑定、执行主体始终是人」方向正确，本版保留。
2. **v1.0 存在 5 处必须修正的逻辑/架构缺陷**（详见 §2~§5）：
   - 解析算法「部门命中即短路、角色不再参与」与 US-2、D-8、G-3 自相矛盾；
   - 「全局默认 0 或 1 条」与唯一索引允许「每模型一条 + 通配一条」矛盾；
   - 策略携带 `ModelKey` 造成绑定表冗余字段漂移，属伪复用；
   - 每次解析调用 `ISystemDirectory.GetUserRoleIdsAsync` 会为每轮对话增加 2 次库查询，且引入 60 秒延迟；
   - 新表若沿用「逻辑删除 + 唯一索引」会在解绑后重建同组合时撞唯一键（现存 `sys_ai_quota` 已有此缺陷）。
3. **本版定稿形态**：
   - **策略（Policy）= 纯数值模板**（名称 + 每日次数 + 每日 token + 备注），不带模型；
   - **绑定（Assignment）= 主体 × 模型 → 策略**，主体为 用户 / 部门 / 角色 / 全局默认；
   - **解析 = 用户直配 > 组织/授权层取严（部门链就近 + 全部角色）> 全局默认 > 模型默认**；
   - **计数零改动**：日计数键仍为 `ai:quota:{userId}:{modelKey}:{day}`，角色与部门都只参与「上限值解析」。
4. **角色成员变化立即生效，不存在 60 秒延迟**：`LoginUser.Roles` 已随会话携带角色，角色授权/用户编辑用例都会 `RefreshByUserAsync` 刷新会话；解析器由调用方传入 `roleIds`，不查库、不依赖额度快照失效。
5. **顺带修复一个现存契约缺陷**：`AiMyQuotaVo.Source` 是枚举，HTTP 管线未注册枚举转换器，实际输出数字；前端契约却声明为 `user_specific` 字符串。本版统一改为字符串来源码，试算与「我的额度」共用。

## 1. 验证方法与证据基线

- 只读核对当前工作区代码，不修改实现；证据取自符号定义与调用点，行号以当前分支为准。
- 四视角分别回答：问题是否真实/方案是否最优（产品经理）、逻辑链与架构冲突（架构师）、重复与冗余（高级程序员）、测试完备性（质量保障）。
- 结论按「证据 → 影响 → 处置」三段式给出；无法用代码证实的判断标注「人工检查」。

### 1.1 关键证据索引

| 事实 | 证据位置 |
|---|---|
| 额度主体仅 User / Dept | `SysAiQuota.TargetTypes`、`SysAiQuota.NormalizeTargetType` |
| 解析为单条短路，无多来源合并 | `AiQuotaResolver.ResolveAsync` |
| 解析器单例 + 60 秒快照 + 广播失效 | `AiServiceCollectionExtensions`、`AiQuotaResolver.GetSnapshotAsync/Invalidate` |
| 计数键按「用户 × 模型 × 日」 | `AiQuotaReserver.Key/TokenKey` |
| 逻辑删除 + 唯一索引并存 | `SysAiQuotaRepository.DeleteAsync`、`EntityMappings.System.cs` 的 `uk_sys_ai_quota_target_model` |
| 会话已携带角色 | `LoginUser.Roles`、`LoginUserBuilder` 第 110 行 |
| 角色授权/用户编辑刷新会话 | `InsertSysUserAuthCommandHandler`、`UpdateSysUserCommandHandler` 的 `RefreshByUserAsync` |
| 角色有成员时禁止停用/删除 | `ChangeSysRoleStatusCommandHandler`、角色删除守卫 |
| 枚举未配置字符串转换器 | `MudAdminJsonOptions.Apply`（只注册 long/日期/脱敏） |
| 列表覆盖人数逐行查询（N+1） | `AiQuotaMapper.ToVoListAsync` 的 `GetUserIdsByDeptIdsAsync` 循环 |
| 主体选择器权限前置 | `/system/user/optionselect` 需 `system:user:query`；`/system/dept/optionselect` 需 `system:dept:query`；`/system/role/optionselect` 需 `system:role:query` |
| 模型标识长度上限 50 | `SysAiModel.MaxModelKeyLength` |

## 2. 产品经理视角验证

### 2.1 问题是否真实存在

| 痛点 | 代码事实 | 结论 |
|---|---|---|
| 配置成本高 | 一条配置只能挂一个用户或一个部门，无模板复用 | 成立 |
| 组织变化响应慢 | 用户角色/部门变化不会自动派生额度，需要人工逐条维护 | 成立 |
| 成本归因不清 | `sys_ai_usage` 只有 `UserId/DeptId`，角色不参与归因 | 成立；但这是「角色不适合做成本主体」的证据，不是「角色不能做配置主体」的反证 |
| 角色额度语义歧义 | 多角色并存、临时授权、计数按人 | 成立；v1.0 的分析正确 |

结论：**痛点真实，方案必要**。角色只承担「批量下发个人上限」的配置职能，执行与计数主体始终是用户，这一层定位是本方案最重要的产品决策。

### 2.2 方案业务逻辑链完整性

v1.0 有三处业务链断裂，本版已修正：

| 编号 | 问题 | 冲突对象 | 处置 |
|---|---|---|---|
| P-1 | v1.0 §6.1 规定「命中部门即停止，角色不再参与」，但 US-2 要求「部门放宽后，角色更严时取严并提示」，G-3 要求「新增绑定不会放宽既有更严格限制」，D-8 要求多角色取严 | US-2 / G-3 / D-8 | 改为「组织/授权层取严」：部门候选与全部角色候选按维度取 min，0 视为不限不参与 min（见 §9.2） |
| P-2 | v1.0 写「全局默认 0 或 1 条」，但唯一索引 `(SubjectType, SubjectId, ModelKey)` 允许「每模型一条 + 通配一条」，且「全局默认重复拒绝」会阻止为不同模型配置全局默认 | D-6 / §5.2 / §7.3 | 明确全局默认同样支持「具体模型 + 通配」两条，唯一性按 `(Global, 0, ModelKey)` 判定（见 §8.4） |
| P-3 | v1.0 让策略携带 `ModelKey`，绑定表再冗余一份并靠用例同步；策略改模型会漂移 | §5.2 / §5.3 | 策略改为纯数值模板，`ModelKey` 只存在于绑定；唯一索引原生成立（见 §8.2） |
| P-4 | 未定义「未配置（回落模型默认）」与「配置为 0（不限）」的展示区分 | G-2 / US-4 | 列表与试算显式区分：`source=model_default` 显示「未配置」；0 显示「不限」（见 §11.2） |
| P-5 | 未定义角色/部门/用户删除后的悬空绑定清理入口 | R-2 / §11 | 列表返回 `subjectActive`，失效主体标黄并提供批量清理（见 §14） |

### 2.3 方案是否最优

- **保留策略层的判断成立，但价值点要收敛**：真正解决「新部门 50 人配 50 行」的是「部门/角色主体」，不是策略。策略解决的是「同一组数值被多个主体共享，且需要一次改值全量生效」。因此策略必须只承载「值」，不能承载模型，否则会退化成「模型套餐」，复用面反而变窄。
- **不引入共享池是正确的**：计数按人天然隔离，避免「一人跑满拖垮全组」。本期不预留 `scope` 字段——未发布项目不需要为未设计的共享池留空位，等真正立项时再加列，成本更低。
- **多角色取严是当前能力下的最优安全默认**：取宽会形成绕过漏洞，取和会失真。取严的唯一代价是解释成本，用试算的 `contributors` 链路解决。
- **用户直配永远优先（D-9）保留**：临时豁免/收紧是最高频运营动作，若被更严角色静默覆盖，运营会反复加白名单，系统失去可预期性。

## 3. 系统架构师视角验证

| 编号 | 问题 | 证据 | 影响 | 处置 |
|---|---|---|---|---|
| A-1 | v1.0 事实基线写成 `{DailyCallLimit, DailyTokenLimit, AiQuotaSource}` | `AiQuotaLimit(CallLimit, TokenLimit, Source)` | 文档与代码不一致，误导实现 | 已改为实际签名 |
| A-2 | v1.0 写 `ModelKey varchar(128)`「与 SysAiModel 对齐」 | `SysAiModel.MaxModelKeyLength = 50` | 建表长度错误 | 已改为 50 |
| A-3 | 绑定表冗余 `ModelKey`，声称「由写入用例保证与策略一致」 | v1.0 §5.2 | 策略改模型或直接改库即漂移；唯一索引失去约束意义 | 策略去掉 `ModelKey`，绑定持有 `ModelKey` |
| A-4 | 每轮解析调用 `ISystemDirectory.GetUserRoleIdsAsync` | 该实现至少 2 次库查询（`GetEnabledUserIdsAsync` + `SysUserRole` + `GetEnabledRoleIdsAsync`）；`MafAiChatClient` 每轮都解析 | 对话链路数据库压力放大；且与「角色变化 60 秒延迟」的取舍说明互相印证设计假设错误 | 角色从会话 `LoginUser.Roles` 取，由调用方传入；目录端口只用于管理端试算（任意用户、低频） |
| A-5 | 新表沿用「逻辑删除 + 唯一索引」 | 现 `SysAiQuotaRepository.DeleteAsync` 只置 `del_flag`，而 `uk_sys_ai_quota_target_model` 不含 `del_flag` | 解绑后重建同主体同模型会撞唯一键；这是现存缺陷 | 两张新表使用 `AuditableEntity` + 物理删除；策略删除受引用保护，绑定解绑即物理删除 |
| A-6 | `AiMyQuotaVo.Source` 是枚举，HTTP 无枚举转换器 | `MudAdminJsonOptions.Apply` 未注册枚举转换；TS 契约声明为字符串 | 实际输出 `0..4`，前端类型失真；本版要展示来源，必须修 | VO 改为 snake_case 字符串 + `sourceName`，由读模型显式映射 |
| A-7 | 列表覆盖人数逐行查询 | `AiQuotaMapper` 对每个部门行执行一次 `GetUserIdsByDeptIdsAsync` | 新增角色行会再放大 N+1 | 部门/角色覆盖人数均改为一次批量取回后分组；用单测断言目录调用次数 |
| A-8 | 角色选择器权限耦合 | `/system/role/optionselect` 需 `system:role:query`；用户/部门选择器已分别依赖 `system:user:query` / `system:dept:query` | 仅持 `ai:quota:list` 的管理员打开角色 Tab 会被 403 | 明确「额度管理员需同时具备 user/dept/role 三个查询权限」，与现有页面一致；不新增平行选项端口 |
| A-9 | 解析器分层 | `AiQuotaResolver` 经 `IAiQuotaStore` 读库，不直连 FreeSql | 新增策略/绑定后仍应保持 | 读模型全部落 `Persistence.FreeSql/ReadModels/Ai`；解析器只依赖端口 |
| A-10 | 策略改值的影响面 | 解析器快照是全量加载，不是按绑定缓存 | 「改一次值影响 N 个绑定」不需要逐条失效 | 保留全量快照 + 一次广播；策略编辑弹窗展示 `boundCount` 并二次确认 |

架构结论：**分层与依赖方向不冲突**。新增两个聚合仍在 `MudAdmin.Domain.System`，端口在 `Application/System/Ports` 与 `Application/Ai/Ports`，实现分别在 `Persistence.FreeSql` 与 `MudAdmin.Ai`，控制器在宿主，符合 `InfrastructureBoundaryTests`。

## 4. 高级程序员视角验证

| 编号 | 重复/冗余点 | 证据 | 处置 | 删除成本 |
|---|---|---|---|---|
| E-1 | 试算若另写一套解析逻辑，会形成第二实现 | v1.0 §10 要求「同一函数」但未给接口形态 | `ResolveAsync` 增加 `explain` 模式，试算调用同一核心函数；禁止在查询处理器里重写优先级 | 低；若违反，后续规则变更必然两处漂移 |
| E-2 | `AiQuotaGuard.DescribeTarget` 等是 User/Dept 二值假设 | `AiQuotaCommands.cs` | 改为统一 `AiQuotaSubjectTypes.Describe`，避免扩主体后 if/else 复制 | 低 |
| E-3 | 旧 `AiQuotaBo/Vo/QueryFilter` 与新契约字段高度重叠 | `AiQuotaDtos.cs` | 直接替换，不保留两套 | 中；旧类型被控制器、前端、测试引用，需一次性改完 |
| E-4 | 前端用户/部门目标选择已存在，新增角色/全局会复制 Tab 分支 | `quota-modal.vue`、`quota-search.vue` | 抽出 `QuotaSubjectField.vue`，按主体类型渲染用户/部门/角色；全局不渲染 | 低 |
| E-5 | 旧实体、旧仓储、旧读模型投影将变成死代码 | `SysAiQuota`、`ISysAiQuotaRepository`、`SysAiQuotaRepository`、`AiQuotaRecord` | 删除；全仓 grep `SysAiQuota`、`AiQuotaRecord` 清零 | 中；旧测试、映射、DI 同步删除 |
| E-6 | `AiQuotaConfigTests` 每个用例重复搭建依赖 | `AiQuotaConfigTests.cs` | 改共享 fixture，但保留每个断言的独立用例名 | 低 |
| E-7 | `AiQuotaTargetType` 与新 `SubjectType` 并存会形成两套枚举 | `AiQuotaDtos.cs`、`contracts/src/ai` | 只保留 `AiQuotaSubjectType`（含 Global），前后端同名同值 | 低 |

结论：**不会产生新的重复实现**，前提是严格执行「一个解析核心 + 一个 VO 契约 + 一个主体字段组件」；旧实现（实体/仓储/契约/前端弹窗）全部删除，不做兼容层。

## 5. 质量保障视角验证

| 编号 | 测试缺口 | 影响 | 补充用例 |
|---|---|---|---|
| T-1 | 组织层取严矩阵 | 部门+角色、角色+角色、0 不参与 min、两维独立 | 参数化单测，逐档断言数值与来源 |
| T-2 | 角色来源 | 会话角色不查目录；角色变更后下一次请求生效 | 单测断言目录零调用；集成测试走角色授权后再次解析 |
| T-3 | 全局具体/通配 | 两条全局绑定的优先级 | 单测 + 契约 |
| T-4 | 物理删除后重建 | 唯一索引不再被 `del_flag` 行占用 | 集成测试：绑定→解绑→同组合再绑定；策略→删除→同名再建 |
| T-5 | 试算一致性 | 试算与真实解析漂移 | 参数化用例同时调用 `ResolveAsync` 与 `ResolveAsync(explain:true)`，断言主结果一致 |
| T-6 | 契约 | `source` 字符串、long 字符串化、OpenAPI 分组 | `ContractTests` + 黄金报文 |
| T-7 | 前端 | 4 Tab、策略弹窗、批量绑定、试算、i18n | 组件单测 + 手工验收 |
| T-8 | 失效主体 | 停用/删除主体不参与解析且可清理 | 单测 + 页面测试 |
| T-9 | 列表批量回填 | 角色/部门覆盖人数 N+1 | mock 目录端口，断言每类批量查询只调用一次 |

结论：v1.0 的测试计划覆盖了解析主链，但缺「组织层取严、会话角色、物理删除重建、试算一致性、N+1」五类；已并入 §16。

## 6. 事实基线（以当前代码为准）

| 编号 | 事实 | 证据 |
|---|---|---|
| F-1 | 解析器为单例 + 进程内快照，TTL 60 秒，写命令后经 `ai:quota:changed` 广播失效 | `AiQuotaResolver.GetSnapshotAsync/Invalidate`；`AiServiceCollectionExtensions` |
| F-2 | 解析结果为 `AiQuotaLimit(CallLimit, TokenLimit, Source)` | `AiQuotaDtos.cs` |
| F-3 | 计数为 Redis 原子预扣 + 失败归还，次数键 `ai:quota:{userId}:{modelKey}:{day}`，token 键 `ai:quota:t:{userId}:{modelKey}:{day}` | `AiQuotaReserver` |
| F-4 | 消费点：聊天链路 `MafAiChatClient.ReserveQuotaAsync`；「我的额度」`GetMyAiQuotaQueryHandler`；写命令统一调 `Invalidate()` | `MafAiChatClient`、`AiMyQuotaQueryHandler`、`AiQuotaCommands` |
| F-5 | `ICurrentUser` 暴露 `LoginUser`，其中已含 `Roles`（`RoleDto` 列表）；`UserId/DeptId` 为便捷属性 | `ICurrentUser.cs`、`LoginUser.cs` |
| F-6 | 会话在角色授权、用户编辑、角色菜单/数据范围变更时刷新 | `InsertSysUserAuthCommandHandler`、`UpdateSysUserCommandHandler`、`SysRoleCommands` 的 `RefreshByUser/RefreshByRole` |
| F-7 | 角色有成员时禁止停用与删除 | `ChangeSysRoleStatusCommandHandler`、角色删除守卫的 `CountByRoleAsync` |
| F-8 | `ISystemDirectory` 已提供 `GetUserRoleIdsAsync` / `GetEnabledRoleIdsAsync` / `GetRoleNamesAsync` / `GetUserIdsByRoleIdsAsync` / `GetUserDeptIdAsync` | `ISystemDirectory.cs` |
| F-9 | 表结构由 CodeFirst 自动同步；实体映射集中在 `EntityMappings.*.cs`；逻辑删除由 `del_flag` 承载 | `backend/AGENTS.md`、`EntityMappings.System.cs` |
| F-10 | 超过 JS 安全整数的 long 对外由全局管线字符串化；枚举没有全局字符串转换器 | `MudAdminJsonOptions` |
| F-11 | 模型标识最大 50；每日次数上限 100000；每日 token 上限 100000000 | `SysAiModel` |
| F-12 | `/ai/**` 已由 OpenAPI `resource` 组前缀覆盖 | `OpenApiGroupExtensions` |

## 7. 硬约束（方案必须满足）

| 编号 | 约束 | 违反后的门禁 |
|---|---|---|
| C-1 | 模块只引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions | `InfrastructureBoundaryTests` |
| C-2 | 需事务的写命令标 `ITransactionalCommand`；仓储不得注入 `IUnitOfWork` | ArchTests |
| C-3 | 禁用 `DateTime.Now` 等，注入 `TimeProvider`；日历日期标 `[CalendarDate]` | ArchTests |
| C-4 | 日志只用 `[LoggerMessage]` 源生成 | CA1848 / LOGGEN |
| C-5 | 禁止 `new JsonSerializerOptions(...)`，统一 `JsonDefaults.*` | `JsonSerializationArchitectureTests` |
| C-6 | 控制器显式返回 `R<T>`；授权过滤器不抛异常；写操作与业务 GET 标 `[OperLog]` | ContractTests |
| C-7 | 注释禁止装饰线、工单号与章节号；用户可见文案中文 | `CommentHygieneArchitectureTests` |
| C-8 | 前端请求只走 `runtime.http`；共享包禁止 `import.meta.env` / `@/` 别名 | `pnpm check:boundaries` |
| C-9 | 增删配置键必须同步 `backend/config.manifest.json` | `ConfigManifestArchitectureTests` |
| C-10 | 分页排序必须经 `OrderByMapper` 白名单 | ArchTests |

## 8. 领域模型

### 8.1 聚合划分

- `SysAiQuotaPolicy`（聚合根）：**值**的定义，纯数值模板，独立维护。
- `SysAiQuotaAssignment`（聚合根）：**谁在哪个模型上用哪套值**，独立增删。
- 两者分开：策略低频变更，绑定高频增删；合并会让「改一次数值」退化为「逐条改绑定」。
- 两张表均使用 `AuditableEntity`（**物理删除**），理由见 §8.4。

### 8.2 表结构

**`sys_ai_quota_policy`（额度策略）**

| 字段 | 类型 | 约束 | 说明 |
|---|---|---|---|
| `id` | bigint | 主键（应用侧雪花） | |
| `name` | varchar(64) | 非空，唯一 | 如「标准额度」「试用期额度」 |
| `daily_call_limit` | int | 0=不限，上限 100000 | 每日次数 |
| `daily_token_limit` | int | 0=不限，上限 100000000 | 每日 token |
| `remark` | varchar(500) | 可空 | |
| `create_dept/create_by/create_time/update_by/update_time` | | 审计字段 | |

不变量：`name` 去空白后非空且 ≤64；两维不得同时为 0；数值钳制到上表上限。

**`sys_ai_quota_assignment`（额度绑定）**

| 字段 | 类型 | 约束 | 说明 |
|---|---|---|---|
| `id` | bigint | 主键 | |
| `policy_id` | bigint | 非空 | 指向策略；删除策略前必须无引用 |
| `subject_type` | varchar(16) | `User` / `Dept` / `Role` / `Global` | 主体类型 |
| `subject_id` | bigint | `Global` 固定 0；其余 > 0 | 用户/部门/角色 ID |
| `model_key` | varchar(50) | 非空，空串=通配 | 与 `SysAiModel.MaxModelKeyLength` 对齐 |
| `create_dept/create_by/create_time/update_by/update_time` | | 审计字段 | |

唯一索引：`uk_sys_ai_quota_assignment_subject_model (subject_type, subject_id, model_key)`。
辅助索引：`idx_sys_ai_quota_assignment_policy (policy_id)`，用于引用计数与删除保护。

> 未发布，直接以两张新表替换 `sys_ai_quota`：删除旧实体与映射，不写迁移脚本，CodeFirst 重建。

### 8.3 替换关系与删除清单

| 对象 | 处置 |
|---|---|
| `SysAiQuota` 实体 + 映射 | 删除，替换为两个新实体 |
| `ISysAiQuotaRepository` / `SysAiQuotaRepository` | 删除，替换为策略仓储 + 绑定仓储 |
| `IAiQuotaStore.ListAllAsync` / `AiQuotaRecord` | 改为 `AiQuotaEntry`（绑定 + 策略投影） |
| `AiQuotaCommands`（Add/Update/Delete） | 拆为策略命令 + 绑定命令 + 批量绑定 |
| `AiQuotaTargetType` | 删除，统一为 `AiQuotaSubjectType`（`User/Dept/Role/Global`） |
| `AiQuotaSource` | 扩为 `UserSpecific/UserWildcard/DeptSpecific/DeptWildcard/RoleSpecific/RoleWildcard/GlobalSpecific/GlobalWildcard/ModelDefault` |
| 前端 `quota-modal.vue` | 替换为 `quota-assignment-modal.vue` + `quota-batch-modal.vue` + `quota-subject-field.vue` |

### 8.4 唯一性与删除语义（修正 A-5）

- 现 `sys_ai_quota` 同时使用逻辑删除与唯一索引，解绑后重建同组合会撞唯一键；这是现存缺陷。
- 本版两张表使用 `AuditableEntity` + **物理删除**：
  - 策略删除前校验引用数（`idx_..._policy`），有引用直接拒绝；
  - 绑定解绑即物理删除，属于关系表语义，不保留历史行；
  - 变更审计由 `[OperLog]` 承担，不依赖 `del_flag`。
- 全局默认的唯一性按 `(Global, 0, model_key)` 判定：允许「具体模型一条 + 通配一条」，不允许同一模型重复。

## 9. 解析与计数语义

### 9.1 解析主体

```text
AiQuotaSubject:
  UserId   必填
  DeptId   可空（会话携带；后台任务可能为空）
  RoleIds  会话携带的启用角色 ID 集合（可空）
```

- 请求链路（对话、`/ai/quota/my`）由调用方从 `ICurrentUser.LoginUser` 取 `UserId/DeptId/Roles`，解析器不查目录。
- 试算链路（管理员指定任意用户）由查询处理器调用 `ISystemDirectory.GetUserDeptIdAsync / GetUserRoleIdsAsync` 补齐主体；目录失败时按「无部门/无角色」降级并告警。

### 9.2 解析算法（`AiQuotaResolver.ResolveAsync`）

```text
Resolve(subject, modelKey, explain):
  entries = 快照(绑定 ⋈ 策略)                    // 60s TTL，写命令广播失效

  1) User 具体  → 命中即返回 (source = UserSpecific)
  2) User 通配  → 命中即返回 (source = UserWildcard)

  3) 组织/授权层：部门候选 + 角色候选，按维度取严
     candidates = []
     if subject.DeptId > 0:
        chain = 部门链(自身→根)
        d = chain 上第一个 Dept+具体模型 ?? chain 上第一个 Dept+通配
        if d: candidates += d
     for roleId in subject.RoleIds (去重、仅启用):
        r = Role+具体模型 ?? Role+通配
        if r: candidates += r
     if candidates 非空:
        call  = minPositive(candidates.callLimit)     // 0 视为不限，不参与 min；全 0 → 0
        token = minPositive(candidates.tokenLimit)
        primary = 决定最终值的候选（稳定 tie-break：部门 > 角色、具体 > 通配、Id 升序）
        return (call, token, primary.Source, primary.SourceName, contributors = candidates)

  4) Global 具体 → 命中即返回 (GlobalSpecific)
  5) Global 通配 → 命中即返回 (GlobalWildcard)
  6) 模型默认：AiModel.DailyCallLimit / DailyTokenLimit (ModelDefault)
```

关键规则：

- **同主体内部保留「具体 > 通配」与「部门链就近覆盖」**：这是显式覆盖语义（管理员给更近组织单独配置），不属于「意外放宽」。
- **跨主体取严**：多个角色之间、部门与角色之间，按维度分别取最小值；`0 = 不限` 不参与 min，两维独立判定。
- **用户直配不做合并**：命中用户层即终止，即使组织层更严也不改写（D-9）。
- **解释模式（`explain=true`）**：用户直配命中后继续计算组织层与全局，把未生效但更严的候选放进 `contributors`（`appliedCall/appliedToken=false`），供试算提示「角色 X 更严」；主结果与普通模式完全一致。
- **tie-break 必须确定**：同一最终值有多个候选时，按「部门 > 角色、具体 > 通配、Id 升序」选出唯一 `source`，保证同一输入永远同一来源。

### 9.3 来源与冲突展示

- `AiQuotaLimit` 增加 `SourceName` 与 `Contributors`；`Contributors` 每项包含来源码、来源名称、两维数值、两维是否生效。
- 试算返回全部候选；「我的额度」只返回主来源与 `sourceName`，避免业务端展示过重。
- 冲突提示文案示例：「用户直配额度优先；角色『试用期』的次数上限 20 更严，请确认是否符合预期」。

### 9.4 计数不变

- 日计数键：`ai:quota:{userId}:{modelKey}:{day}`；token 键：`ai:quota:t:{userId}:{modelKey}:{day}`。
- 预扣/归还、`0 = 不限`、跨天按展示时区日切分等既有行为全部保持。
- 部门与角色都只是「上限值来源」，**不新增任何共享计数器**。

### 9.5 快照与失效

| 场景 | 失效方式 |
|---|---|
| 策略增删改 | 写命令调用 `Invalidate()` 广播 `ai:quota:changed` |
| 绑定增删改/批量绑定 | 同上，一次事务成功后统一失效一次 |
| 角色成员变化 | 不需要额度失效：会话已刷新，下一次请求携带新 `RoleIds` |
| 用户部门变化 | 不需要额度失效：会话刷新后 `DeptId` 立即更新 |
| 角色有成员时停用/删除 | 被系统禁止（F-7），不存在「成员仍持有停用角色」的常态 |
| 目录读取失败（仅试算） | 退化为无部门/无角色并告警，不抛错 |

### 9.6 角色成员变化即时性（修正 A-4 / R-3）

- 角色 ID 来自 `LoginUser.Roles`，不发起目录查询；对话每轮零额外 DB 开销。
- `InsertSysUserAuthCommandHandler` 与 `UpdateSysUserCommandHandler` 都会 `RefreshByUserAsync`，所以角色变更后的下一次请求即按新角色解析。
- 结论：**v1.0 的「最长 60 秒延迟」取舍不再需要，Q-1 关闭**。

## 10. 接口与契约

### 10.1 端点（沿用 `/ai/quota` 前缀与权限码）

| 方法 | 路径 | 权限 | 说明 |
|---|---|---|---|
| GET | `/ai/quota/page` | `ai:quota:list` | 绑定分页（`subjectType` / `subjectId` / `policyId` / `modelKey` / 关键字） |
| GET | `/ai/quota/{id}` | `ai:quota:list` | 绑定详情 |
| POST | `/ai/quota` | `ai:quota:edit` | 新增绑定 |
| POST | `/ai/quota/batch` | `ai:quota:edit` | 批量绑定（多主体一次下发，返回 created/skipped/overwritten） |
| PUT | `/ai/quota` | `ai:quota:edit` | 修改绑定（**只允许换策略**，主体与模型不可改） |
| DELETE | `/ai/quota/{ids}` | `ai:quota:edit` | 批量解绑 |
| GET | `/ai/quota/policy/page` | `ai:quota:list` | 策略分页（含 `boundCount`） |
| GET | `/ai/quota/policy/options` | `ai:quota:list` | 策略下拉（绑定表单用） |
| GET | `/ai/quota/policy/{id}` | `ai:quota:list` | 策略详情 |
| POST/PUT | `/ai/quota/policy` | `ai:quota:edit` | 策略新增/修改 |
| DELETE | `/ai/quota/policy/{ids}` | `ai:quota:edit` | 策略删除（被引用拒绝） |
| GET | `/ai/quota/effective?userId=&modelKey=` | `ai:quota:list` | 试算：最终额度 + 来源 + 全部候选 |
| GET | `/ai/quota/my?modelKey=` | `ai:chat:use` | 我的额度（增加 `source` / `sourceName`） |

约束：全部显式返回 `R<T>`；写操作与业务 GET 标 `[OperLog]`；控制器落在现有 `resource` 分组；授权失败走 `context.Result = ObjectResult(R.Fail(...))`。

**修改绑定只换策略**的理由：主体与模型是唯一索引的组成部分，允许迁移会让「更新」退化为「删除 + 重建」，且并发下容易撞唯一键；需要换主体/模型时先解绑再绑定，语义更清晰。

### 10.2 契约（`packages/contracts/src/ai` 与 `Api.Contracts/Ai`）

```text
AiQuotaSubjectType   = 'User' | 'Dept' | 'Role' | 'Global'

AiQuotaPolicyBo      { id?, name, dailyCallLimit, dailyTokenLimit, remark? }
AiQuotaPolicyVo      { id, name, dailyCallLimit, dailyTokenLimit, remark?, boundCount, updateTime }

AiQuotaAssignmentBo       { policyId, subjectType, subjectId, modelKey }
AiQuotaAssignmentBatchBo  { policyId, subjectType, subjectIds[], modelKey, onConflict: 'skip' | 'overwrite' }
AiQuotaAssignmentUpdateBo { id, policyId }
AiQuotaAssignmentVo       { id, policyId, policyName, subjectType, subjectId,
                            subjectName?, subjectCode?, subjectGroupName?, subjectActive,
                            coveredUserCount?, modelKey, dailyCallLimit, dailyTokenLimit,
                            remark?, updateTime }

AiQuotaContributorVo { source, sourceName, callLimit, tokenLimit, appliedCall, appliedToken }
AiQuotaEffectiveVo   { userId, modelKey, callLimit, tokenLimit, source, sourceName, contributors[] }
AiQuotaMyVo          { modelKey, callLimit, tokenLimit, usedCalls, usedTokens,
                       remainingCalls, remainingTokens, source, sourceName }

AiQuotaQueryFilter   { keyword?, subjectType?, subjectId?, policyId?, modelKey?, pageNum, pageSize }
```

- `source` 一律为 snake_case 字符串：`user_specific / user_wildcard / dept_specific / dept_wildcard / role_specific / role_wildcard / global_specific / global_wildcard / model_default`。
- 超过 JS 安全整数的 long 对外仍为字符串（ID 类字段）。
- `subjectName` 为 `Global` 时返回 null，由前端用 i18n 渲染「全局默认」。

### 10.3 校验与错误文案（中文、可定位）

| 场景 | 行为 |
|---|---|
| 主体不存在/已停用 | 复用 `GetEnabledUserIdsAsync / GetEnabledDeptIdsAsync / GetEnabledRoleIdsAsync` 校验，提示「所选角色已停用，请刷新后重试」 |
| 同主体同模型重复绑定 | 唯一索引兜底 + 用例预检，提示「该主体在『全部模型/模型 X』下已绑定额度策略」 |
| 策略两维同时为 0 | 「每日次数与 token 上限不能同时为 0」 |
| 策略名重复 | 「策略名称已存在，请更换」 |
| 删除被引用策略 | 拒绝并提示「策略『X』已被 N 个绑定引用，请先解绑」 |
| 全局默认重复（同模型） | 「该模型的全局默认额度已存在，请直接修改」 |
| 批量绑定部分重复 | 按 `onConflict` 跳过或覆盖，返回三类计数，不整体失败 |
| 修改绑定试图改主体/模型 | 「主体与模型不可修改，请解绑后重新绑定」 |

### 10.4 权限前置（新增，修正 A-8）

- 额度页面的主体选择器复用现有系统选项接口：
  - 用户：`/system/user/optionselect` → 需 `system:user:query`；
  - 部门：`/system/dept/optionselect` → 需 `system:dept:query`；
  - 角色：`/system/role/optionselect` → 需 `system:role:query`。
- 因此「额度管理员」实际需要同时具备上述三个查询权限；页面在角色 Tab 无权限时给出明确空态提示，不静默 403。
- 新增权限码：无。页面级沿用 `ai:quota:list`，按钮沿用 `ai:quota:edit`。

## 11. 前端设计（`views/ai/quota`）

### 11.1 信息架构

| 区块 | 内容 |
|---|---|
| 搜索区（标准 `SearchForm`） | 主体选择（按 Tab 切换控件；全局 Tab 隐藏主体字段）、关键字、策略筛选 |
| 工具条（`#toolbar`） | Tab：按用户 / 按部门 / 按角色 / 全局默认；分隔线；新增绑定、批量绑定（全局 Tab 禁用）、策略管理、额度试算、刷新 |
| 表格（`bg-card` + `VxeGrid`） | 序号、主体（名称 + 编码/所属/成员数）、策略、模型、每日次数、每日 token、备注、更新时间、操作 |
| 策略管理 | 标准弹窗列表（策略名 / 次数 / token / 绑定数 / 更新时间 / 操作），未引用可删；编辑时展示「将影响 N 个绑定」并二次确认 |
| 试算 | 选择用户 + 模型 → 生效额度 + 来源链路 + 冲突提示 |
| 失效主体 | 行内标黄 + 「清理失效绑定」批量操作 |

### 11.2 交互要点

- **未配置 vs 不限**：`source=model_default` 显示「未配置（回落模型默认）」；数值 0 显示「不限」；两者用不同 Tag 颜色。
- **批量绑定**：多选主体 → 选模型 → 选策略 → 冲突策略（跳过/覆盖，默认跳过）→ 提交返回三类计数。
- **冲突提示**：试算出现「用户直配优先但组织层更严」时，用 `Alert` 展示更严来源与数值，不自动改结果。
- **弹窗**：沿用标准 `useVbenModal`（`modalLoading` / `lock` / `useBeforeCloseDiff` / Form 规则校验），不使用抽屉。
- **空态**：统一 `emptyHint`，引导「先创建策略，再绑定主体」。
- **覆盖人数**：部门按子树启用用户数、角色按成员数、用户/全局不展示；由后端批量回填，前端不做 N+1。

### 11.3 i18n 与权限

- 新增文案全部落 `packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai-quota.json`，中英同步；不新增 zh-TW（当前仓库只有中英两套）。
- 新增键至少覆盖：`tabRole`、`tabGlobal`、`globalDefault`、`policyTitle`、`policyName`、`policyBoundCount`、`policyDeleteBlocked`、`batchTitle`、`batchConflict`、`batchSkip`、`batchOverwrite`、`batchResult`、`effectiveTitle`、`effectiveSource`、`effectiveUnconfigured`、`effectiveStricterHint`、`subjectMissing`、`cleanupStale`、`roleTargetLabel` 等。
- 按钮统一 `v-access:code="['ai:quota:edit']"`；页面级权限沿用 `ai:quota:list`；种子菜单 `component = ai/quota/index` 不变。

### 11.4 组件复用（修正 E-4）

| 组件 | 职责 |
|---|---|
| `quota-subject-field.vue` | 按 `subjectType` 渲染用户选择器 / 部门树 / 角色多选；全局不渲染 |
| `quota-assignment-modal.vue` | 单条新增/编辑（编辑只读主体与模型，仅可换策略） |
| `quota-batch-modal.vue` | 批量绑定 + 冲突策略 |
| `quota-policy-modal.vue` | 策略列表 + 新增/编辑/删除 |
| `quota-effective-modal.vue` | 试算结果与来源链路 |
| `quota-search.vue` | 复用 `quota-subject-field`，删除内联用户/部门分支 |

## 12. 种子、配置与文档

| 项 | 处置 |
|---|---|
| 菜单 / 权限 | 不变（`ai:quota:list` / `ai:quota:edit` 已存在） |
| 业务策略 | 不预置；全局默认由管理员首次创建 |
| 配置键 | 不新增；如后续需要「额度总开关」，必须同步 `config.manifest.json` |
| 需求文档 | 更新 `docs/需求说明-05-AI.md` FR-7：主体扩展、策略化、解析优先级、取严规则、试算能力 |
| 旧方案文档 | 《AI 用量配额功能完善方案》标注「主体与配置形态由本文档升级，D-1/D-2/D-3 仍然有效」 |
| 契约夹具 | `docs/contracts/*.json` 当前不含额度 DTO，无需改；如后续新增夹具必须同步 |

## 13. 可观测性与运维

| 能力 | 设计 |
|---|---|
| 来源展示 | 试算返回完整 `contributors`；`/ai/quota/my` 返回 `source` / `sourceName` |
| 日志 | 快照加载失败、部门链失败、试算目录读取失败、广播失败沿用/新增 `[LoggerMessage]`，字段包含主体与耗时 |
| 审计 | 策略与绑定的写操作走 `[OperLog]`；批量绑定记录三类计数 |
| 试算 | 与解析器共用核心函数，不允许二次实现；排障入口 |
| 指标 | 复用现有日志与请求耗时；不新增 Meter，避免为单一功能扩面 |

## 14. 边界与异常

| 场景 | 处理 |
|---|---|
| 角色/部门/用户被删除 | 绑定保留但 `subjectActive=false`；解析跳过（无匹配主体）；列表标黄并提供批量清理 |
| 角色停用 | 有成员时系统禁止停用；无成员时绑定自然不命中，列表按失效主体处理 |
| 策略删除 | 被引用时拒绝；需先解绑 |
| 全局默认 | 同一模型唯一；`Global` 主体 ID 固定 0 |
| 快照故障 | 沿用「最后一次成功快照」降级；无快照时报「额度配置读取失败，请稍后重试」 |
| 并发修改 | 唯一索引兜底；写命令事务内预检，冲突返回可读文案 |
| 跨天 | 沿用展示时区自然日切分，禁止 `DateTime.Now` |
| 目录读取失败（试算） | 退化为无部门/无角色并告警，返回模型默认或全局默认 |

## 15. 兼容与迁移（项目未发布）

1. 删除 `sys_ai_quota` 实体与映射，新增两张表；CodeFirst 自动同步，不写 DDL/迁移脚本。
2. 旧枚举 `AiQuotaTargetType` 删除，统一 `AiQuotaSubjectType`；`AiQuotaSource` 直接扩展，不做旧值兼容分支。
3. 旧契约 `AiQuotaBo/AiQuotaVo/AiQuotaQueryFilter` 直接替换；前端同步改，不保留双类型。
4. 既有单测 `AiQuotaResolverTests` / `AiQuotaConfigTests` 直接改写；`AiQuotaReserverTests` 保持不变（证明计数零改动）。
5. 开发期数据库需重新初始化；`SeedSmoke` 验证种子幂等（本方案无种子变更）。

## 16. 测试方案

### 16.1 单元测试

| 用例 | 关键断言 |
|---|---|
| 策略不变量 | 名称为空/超长拒绝；双 0 拒绝；数值钳制 |
| 绑定不变量 | Global 主体 ID 必须 0；非 Global 必须 > 0；模型键归一与长度 |
| 解析：用户具体/通配 | 来源与数值双向断言 |
| 解析：部门链就近（具体 > 通配） | 就近命中，不跨级拼配置 |
| 解析：单角色/多角色 | 多角色按维度取 min；0 不参与 min；两维独立 |
| 解析：部门 + 角色 | 取严；`primary` 按 tie-break 稳定；`contributors` 标记生效维度 |
| 解析：用户直配 + 更严组织层 | 生效用户直配；`explain=true` 时 `contributors` 含更严候选且 `applied=false` |
| 解析：全局具体 > 通配 > 模型默认 | 三档回落 |
| 解析：角色来自会话 | 目录端口零调用 |
| 解析：无角色/无部门 | 回落全局/模型默认，不抛错 |
| 计数 | 预扣/归还、双维超限、归还钳负、键格式不变 |
| 试算一致性 | `explain` 主结果与普通解析完全一致 |

### 16.2 集成测试

| 场景 | 断言 |
|---|---|
| 绑定唯一 | 同主体同模型重复返回中文文案 |
| 物理删除重建 | 解绑后同组合可再次绑定；策略删除后同名可再建 |
| 策略删除保护 | 被引用拒绝并返回引用数 |
| 全局默认唯一 | 同模型重复拒绝；具体与通配可并存 |
| 批量绑定 | 部分重复按 skip/overwrite 处理，返回三类计数 |
| 角色变更即时生效 | 授权角色后下一次解析命中新角色 |
| 越权与审计 | 权限不足 403；写操作落 OperLog |
| 失效主体 | 删除主体后解析跳过，列表 `subjectActive=false` |

### 16.3 契约测试

- DTO 字段、`source` 为 snake_case 字符串、long 字符串化、OpenAPI `resource` 分组。
- OpenAPI 基线 diff 需 `-UpdateBaseline` 并人工复核。

### 16.4 前端测试

| 用例 | 断言 |
|---|---|
| 4 个 Tab 切换 | 请求参数 `subjectType` 正确；全局 Tab 隐藏主体字段 |
| 新增/编辑绑定 | 编辑只读主体与模型；只提交 `policyId` |
| 批量绑定 | 多主体、冲突策略、结果计数渲染 |
| 策略管理 | 绑定数展示；删除被引用时展示后端文案 |
| 试算 | 来源链路、未配置/不限、更严提示 |
| i18n | 中英键齐全；无裸 key 渲染 |
| 失效主体 | 标黄与批量清理 |

### 16.5 性能与回归

- 列表批量回填：mock 目录端口，断言部门/角色覆盖人数各只批量调用一次（T-9）。
- 解析热路径：断言不调用 `ISystemDirectory`（T-2）。
- 全仓 grep：`SysAiQuota`、`AiQuotaRecord`、`AiQuotaTargetType`、`quota-modal` 零残留。

## 17. 验收标准

| 编号 | 场景 | 期望 |
|---|---|---|
| AC-1 | 角色 A 配 200，用户 U 不在 A | U 走部门/全局/模型默认 |
| AC-2 | U 属于 A | U 生效 200，来源=角色 A |
| AC-3 | U 同时属于 A(30) 与 B(50) | 生效 30，来源=A；试算展示 B 候选未生效 |
| AC-4 | U 直配 100，同时属于 A(20) | 生效 100，来源=用户直配；试算提示角色 A 更严 |
| AC-5 | 部门 D(1000) + 角色 A(200) 同时命中 | 生效 200，来源=角色 A；部门候选标记未生效 |
| AC-6 | 改策略值 100→80 | 所有绑定下一次解析（≤60s 或立即广播）生效 80 |
| AC-7 | 删除角色绑定 | U 回落到部门/全局/模型默认，广播生效 |
| AC-8 | 删除被引用策略 | 拒绝，提示引用数量 |
| AC-9 | 角色停用/删除后 | 解析跳过，不报错，页面标注失效并可清理 |
| AC-10 | 解绑后重新绑定同主体同模型 | 成功，不撞唯一键 |
| AC-11 | 全局默认配具体模型 + 通配 | 具体优先；同模型重复被拒 |
| AC-12 | 角色授权后立即对话 | 下一次请求即按新角色额度生效，无 60 秒等待 |
| AC-13 | 试算与真实解析 | 同一用户同一模型结果完全一致 |

## 18. 风险与取舍

| 编号 | 风险 | 影响 | 应对 |
|---|---|---|---|
| R-1 | 多角色取严的解释成本 | 用户不理解「加了角色反而更严」 | 试算返回 `contributors`；列表透出来源；运维手册固化规则 |
| R-2 | 绑定悬空（角色/部门删除） | 配置噪音 | `subjectActive=false` + 标黄 + 批量清理；解析跳过 |
| R-3 | 策略被大量引用后改值 | 影响面大且无预演 | 策略编辑展示 `boundCount` 并要求二次确认 |
| R-4 | 表结构一次重构 | 开发期需重新初始化数据库 | 未发布可接受；`SeedSmoke` 验证幂等 |
| R-5 | 角色查询权限耦合 | 仅有 `ai:quota:list` 的管理员看不到角色选项 | 文档明确权限前置；页面给出空态提示 |
| R-6 | 会话角色与库不一致（直接改库/绕过用例） | 额度短时不准 | 仅允许经受控用例改角色；监控告警；不为此增加每次解析查库 |
| R-7 | 试算暴露他人额度 | 信息泄露 | 试算仅 `ai:quota:list` 可见；返回的是治理数据，不含对话内容 |

## 19. 交付物与门禁

| 交付物 | 要求 |
|---|---|
| 后端 | `./tools/gate.ps1` 全绿（构建 + 全部测试工程 + 离线集成） |
| 前端 | `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿；改动依赖边界再跑 `pnpm check:boundaries` |
| 文档 | 本文档 + `docs/需求说明-05-AI.md` FR-7 + 旧方案文档状态标注 |
| 契约夹具 | 本方案不改 `docs/contracts/*.json`；OpenAPI 基线需更新并复核 |

## 20. 分阶段实施任务

> 原则：每个阶段收尾必须可编译、门禁可跑；P1~P3 属同一条后端纵向切片，阶段内部允许短暂红，收尾必须全绿。每阶段完成后提交一次，便于回滚。

### P1 领域模型与持久化

| # | 任务 | 落点 |
|---|---|---|
| 1.1 | 新增策略聚合：名称/双上限/备注、不变量与钳制 | `backend/framework/MudAdmin.Domain/System/SysAiQuotaPolicy.cs` |
| 1.2 | 新增绑定聚合：主体类型/主体 ID/模型键、不变量 | `backend/framework/MudAdmin.Domain/System/SysAiQuotaAssignment.cs` |
| 1.3 | 删除旧聚合 `SysAiQuota` | `backend/framework/MudAdmin.Domain/System/SysAiQuota.cs` |
| 1.4 | 映射：删旧表，新增两表（物理删除、唯一索引、策略引用索引） | `Persistence/EntityMappings/EntityMappings.System.cs` |
| 1.5 | 新增策略/绑定仓储端口 | `Application/System/Ports/ISysAiQuotaPolicyRepository.cs`、`ISysAiQuotaAssignmentRepository.cs` |
| 1.6 | 新增仓储实现；删除旧仓储 | `Persistence.FreeSql/Persistence/Repositories/` |
| 1.7 | 新契约：`AiQuotaSubjectType`、扩展 `AiQuotaSource`、`AiQuotaLimit`、策略/绑定 BO/VO、`AiQuotaEntry` | `Api.Contracts/Ai/AiQuotaDtos.cs` |
| 1.8 | 更新 DI 注册 | `PersistenceServiceCollectionExtensions.cs` |
| 1.9 | 同步删除旧仓储接口与实现、旧测试引用 | 全仓 grep `SysAiQuota` |

**阶段门禁**：`dotnet build MudAdmin.slnx`；`dotnet test tests/MudAdmin.ArchTests`；启动宿主确认两表由 CodeFirst 建表成功；`SeedSmoke` 幂等。

### P2 解析器与计数

| # | 任务 | 落点 |
|---|---|---|
| 2.1 | 新增 `AiQuotaSubject`（UserId/DeptId/RoleIds） | `Api.Contracts/Ai/AiQuotaDtos.cs` |
| 2.2 | 端口改签名：`ResolveAsync(subject, modelKey, explain, ct)` | `Application/Ai/Ports/IAiQuotaResolver.cs` |
| 2.3 | 实现组织层取严、全局具体/通配、贡献者与 tie-break | `MudAdmin.Ai/Quota/AiQuotaResolver.cs` |
| 2.4 | `IAiQuotaStore` 改为绑定+策略投影；实现 join 与过滤 | `Application/Ai/Ports/IAiQuotaStore.cs`、`Persistence.FreeSql/ReadModels/Ai/AiQuotaStore.cs` |
| 2.5 | 对话链路传会话角色；错误文案带来源 | `MudAdmin.Ai/Chat/MafAiChatClient.cs` |
| 2.6 | 「我的额度」传角色；`Source` 改字符串 + `SourceName` | `AiQuotaQueries.cs`、`AiMyQuotaQueryHandler.cs`、`AiQuotaController.cs` |
| 2.7 | 重写解析矩阵单测；保持计数单测不变 | `tests/MudAdmin.UnitTests/Ai/Quota/` |

**阶段门禁**：`dotnet test tests/MudAdmin.UnitTests --filter "FullyQualifiedName~Ai.Quota"`；`dotnet test tests/MudAdmin.ArchTests`；确认计数键与 Redis 脚本零改动。

### P3 应用层、控制器与契约

| # | 任务 | 落点 |
|---|---|---|
| 3.1 | 策略命令/查询：新增、修改、删除（引用保护）、分页、详情、下拉 | `Application/Ai/AiQuotaPolicyCommands.cs`、`AiQuotaPolicyQueries.cs` |
| 3.2 | 绑定命令/查询：新增、修改（只换策略）、批量绑定、解绑、分页、详情 | `Application/Ai/AiQuotaAssignmentCommands.cs`、`AiQuotaAssignmentQueries.cs` |
| 3.3 | 试算查询（目录补齐主体，调用同一解析核心） | `Application/Ai/AiQuotaTrialQuery.cs` |
| 3.4 | 读模型：绑定分页/详情、策略分页（`boundCount`）、覆盖人数批量回填 | `Persistence.FreeSql/ReadModels/Ai/AiQuotaQueryHandlers.cs` |
| 3.5 | 控制器扩展：策略、批量、试算；权限与 `[OperLog]` | `hosts/MudAdmin.Api/Controllers/Ai/AiQuotaController.cs` |
| 3.6 | 统一主体描述映射，删除 User/Dept 二值 if/else | `Application/Ai/AiQuotaCommands.cs` |
| 3.7 | 集成测试 + OpenAPI 基线更新 | `tests/MudAdmin.IntegrationTests`、`ContractTests` |

**阶段门禁**：`./tools/gate.ps1`；`./tools/contract-gate.ps1`（基线更新需人工复核）。

### P4 前端

| # | 任务 | 落点 |
|---|---|---|
| 4.1 | 契约类型：主体类型、策略、绑定、试算、来源码 | `frontend/packages/contracts/src/ai/index.ts` |
| 4.2 | API 模块：绑定 CRUD、批量、策略 CRUD/下拉、试算、我的额度 | `frontend/admin/src/api/ai/quota/index.ts` |
| 4.3 | 主体字段组件（用户/部门/角色/全局） | `views/ai/quota/quota-subject-field.vue` |
| 4.4 | 列表页 4 Tab + 工具条 + 失效主体标记/清理 | `views/ai/quota/index.vue` |
| 4.5 | 单条绑定弹窗（编辑只换策略） | `quota-assignment-modal.vue` |
| 4.6 | 批量绑定弹窗（冲突策略 + 结果计数） | `quota-batch-modal.vue` |
| 4.7 | 策略管理弹窗（列表 + 编辑 + 删除保护提示） | `quota-policy-modal.vue` |
| 4.8 | 试算弹窗（来源链路 + 冲突提示） | `quota-effective-modal.vue` |
| 4.9 | 搜索区复用主体字段，删除内联分支 | `quota-search.vue` |
| 4.10 | i18n 中英键 | `packages/foundation/src/i18n/langs/*/pages/ai-quota.json` |
| 4.11 | 重写页面单测 | `views/ai/quota/__tests__/` |

**阶段门禁**：`pnpm lint && pnpm typecheck && pnpm test:unit`；`pnpm check:boundaries`。

### P5 文档与门禁收尾

| # | 任务 | 落点 |
|---|---|---|
| 5.1 | 更新 FR-7.1 / FR-7.4：主体、策略、解析优先级、取严、试算 | `docs/需求说明-05-AI.md` |
| 5.2 | 旧方案文档状态标注 | `docs/PRD/AI用量配额功能完善方案.md` |
| 5.3 | 全量后端门禁 | `./tools/gate.ps1 -Profile Full` |
| 5.4 | 全量前端门禁 | `pnpm gate` |
| 5.5 | 手工验收 AC-1~AC-13 | §17 |

### P6 验收与清理

| # | 任务 | 判据 |
|---|---|---|
| 6.1 | 死代码清零 | `SysAiQuota`、`AiQuotaRecord`、`AiQuotaTargetType`、`quota-modal` 全仓零引用 |
| 6.2 | 重复实现检查 | 试算/解析只有一个核心函数；前端只有一个主体字段组件 |
| 6.3 | 覆盖率 | 新代码行覆盖率达到 `tools/coverage-thresholds.json` 要求 |
| 6.4 | 运行观察 | 对话链路无新增目录查询；列表无 N+1；日志无额度快照异常 |

### 20.1 依赖与并行

```text
P1 ──> P2 ──> P3 ──> P4 ──> P5 ──> P6
                    └── 契约冻结后可并行启动 4.1/4.2/4.10
```

- P1 是硬前置：聚合与映射不落地，P2 无法编译。
- P3 的契约冻结后，前端 P4 可与 P3 的后端测试并行。
- P5 的全量门禁必须在 P4 合并后执行，避免前端契约与后端基线错位。

## 21. 待确认事项（v2.0 已收敛）

| 编号 | 问题 | 结论 |
|---|---|---|
| Q-1 | 角色成员变化是否允许 60 秒延迟？ | 不允许；会话已带角色并随授权刷新，下一次请求即生效（§9.6） |
| Q-2 | 试算是否对仅持 `ai:quota:list` 的管理员开放？ | 开放；排障价值大于风险（§10.1） |
| Q-3 | 全局默认未配置时如何兜底？ | 继续回落模型默认；不隐式创建 0=不限 的全局策略 |
| Q-4 | 策略是否携带模型？ | 不携带；模型在绑定上，策略只承载数值（§2.2 P-3） |
| Q-5 | 修改绑定是否允许改主体/模型？ | 不允许；只允许换策略，避免唯一索引迁移与并发冲突（§10.1） |

## 变更记录

- v2.0：四视角验证并修订。修正 P-1 组织层取严与 US-2/D-8/G-3 的矛盾；修正 P-2 全局默认唯一性；修正 P-3 策略携带模型导致的冗余；修正 A-4 每轮解析查目录的性能与 60 秒延迟假设；修正 A-5 逻辑删除 + 唯一索引的重建冲突；修正 A-6 来源枚举序列化契约；补充 A-7 N+1、A-8 权限前置、E-1~E-7 冗余清理、T-1~T-9 测试缺口；新增 §20 分阶段任务。
- v1.0：首版。固化「策略 + 多主体绑定」、角色额度=每人独立上限、多角色取严、用户直配优先、不做共享池。
