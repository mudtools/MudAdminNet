# 业务单据规则模板（单据编号）实现方案

- 版本：**v1.0（2026-11-24）**
- 定位：为 MudAdmin 补齐“单据规则（编号模板 + 取号器）”平台能力，替代 JNPF 的三套编号实现，供在线表单、业务模块与代码生成共用。
- 前置约束：本期为新增能力，无存量数据迁移负担；不引入兼容层、双写或灰度开关。
- 事实基线：.NET 10 / FreeSql 3.5.311（MySQL、SQL Server、PostgreSQL、Oracle、SQLite 五种 Provider）/ Mediator CQRS / `TimeProvider` UTC 基准 / 在线表单为 form-create rule JSON 白名单渲染。

---

## 0. 评审结论

### 0.1 结论

1. JNPF v7 的“单据规则”= **可复用编号模板 + 取号器**，但拆成“全局规则、表单内联规则、实体编码旁路”三套实现，语义互不一致。
2. 三套实现共有的硬伤是**取号非原子**（SELECT → 计算 → UPDATE）、**超位数回绕**、**配置变更自动归零**、**前端可取号**，任何一条都会造成业务单号重复。
3. MudAdmin 当前没有任何编号能力：`TestLeave.ApplyCode` 用毫秒时间戳，在线表单 `business_id` 用 `{formCode}-{雪花}`，均不可配置、不可读。
4. 本方案用“**单一规则聚合 + 模板 DSL + 数据库原子取号 + 显式重置审计**”实现，并通过 Contracts 端口复用，不照搬源端语义。

### 0.2 源端缺陷与本方案的逐条修正

| 编号 | 源端缺陷 | 后果 | 本方案修正 |
| --- | --- | --- | --- |
| D1 | 取号为读改写，无行锁/CAS | 并发重号 | 乐观 CAS 循环 + 冲突重试（§3.5） |
| D2 | 表单内联规则超位数回绕到起始值 | 必然复用旧号 | 取消回绕，超上限明确失败 |
| D3 | 表单规则配置变更即 `Num=0`；日期段靠截取 `OutputNumber` 反解 | 改前缀/导入数据即重号 | 配置变更不归零；限制可变更项 + 显式重置 |
| D4 | 暴露 `GET BillNumber/{enCode}` 给前端取号 | 刷号、跳号 | 只提供“预览（不消耗）”，取号仅服务端写命令 |
| D5 | 生成只在提交值为空时发生，客户端可自带单号 | 伪造/重复单号 | 服务端覆盖客户端值；办理阶段强制沿用历史值 |
| D6 | 计数器维度 `(formId, moduleId, flowId)` | 复制表单/改版即分裂计数器 | 一规则一计数器 |
| D7 | 全局规则与表单内联规则两套实现 | 行为不可预测 | 单一模板 + 单一取号实现 |
| D8 | 日期格式字符串替换，固定服务器本地时间 | 跨时区错号 | 格式白名单 + `TimeProvider` + IANA 时区 |
| D9 | 随机段 `new Random()`，非密码学随机 | 碰撞概率不可控 | `RandomNumberGenerator`；唯一规则禁止随机段 |
| D10 | 规则不存在返回魔法字符串“单据规则不存在” | 静默落空单号 | 抛业务异常（中文文案） |
| D11 | 删除保护只看 `OutputNumber`，无停用替代 | 误删/无法治理 | 以计数器状态判定；已使用只能停用 |
| D12 | 无任何唯一性最终防线 | 重号只能靠业务表碰运气 | `unique_flag='Y'` 构造性唯一；台账唯一索引列为 P3 |
| D13 | 子表逐行取号，行删除后号码不可回收 | 跳号 | v1 禁止在子表单/分组内使用 |
| D14 | 代码生成与运行时两套取号语义 | 线上线下不一致 | 统一走 `IBillCodeGenerator` |

### 0.3 多维评审（2026-11-24，结合当前主干事实核对）

> 评审范围：产品必要性、架构闭环、代码复用、可测性。结论：**方案成立**，但存在 8 处与当前代码/门禁冲突或过度设计，已在本节回写修正（0.3.5），正文与文件清单同步更新。

#### 0.3.1 产品经理视角

**问题真实性：成立（高）**

- `TestLeave.ApplyCode` 原取毫秒时间戳（旧 `CurrentApplyCode()`，本案已删除），既不可读，同毫秒并发还会碰撞；在线表单 `business_id` 为 `{formCode}-{雪花}`，面向用户不可读。
- 平台没有任何可配置编号能力，业务模块只能各自拼字符串，无法统一治理。

**方案必要性：成立**

- 在线表单、业务模块、代码生成三类消费方共用一套“规则 + 取号器”，避免第三次造轮子；JNPF 三套实现的缺陷（§0.2）不能照搬。

**业务逻辑完整性：补齐 4 处**

1. **规则—表单绑定闭环**：设计器选规则 → 发布时 `EnsureUsableAsync` → 发起时取号；补充“删除规则前检查已发布表单引用”（P2，扫描 `flow_form.form_content` 中的 `ruleCode`，命中即拒绝删除）。
2. **预览语义**：预览必须标注“示例值，不占用号”，避免管理员误以为已发号。
3. **分类字典**：`bill_rule_category` 需同时登记后端字典与前端 `DictEnum`，否则编辑页分类下拉为空。
4. **字段段变量来源**：只支持“表单提交数据的顶层标量字段”，嵌套路径/数组/对象一律视为缺失；属性面板必须提示，否则设计者会误配。

**是否为当前能力下的最优解：是**

- 备选 A“固定 前缀+日期+流水”（约 1 人日）：无法表达字段/随机段，不能满足表单与代码生成复用；
- 备选 B“照搬 JNPF 三套规则”：缺陷不可控；
- 备选 C“数据库序列 / Redis INCR”：五方言与重置语义不成立（§3.6）。
- 采用“单一聚合 + 模板 DSL + CAS 取号”，复杂度集中在 1 个值对象与 2 个仓储，P0 可独立验证，是最小充分方案。

**取舍**：发号台账、多作用域、代码生成联动不阻塞主流程，P3 再评估；本期交付“可维护、可取号、可在表单使用”。

#### 0.3.2 系统架构师视角

**前后端闭环：成立**

- 端口 `IBillCodeGenerator` 放 `Api.Contracts`，模块只依赖 Contracts；实现与注册在 Application/组合根，与 `IMessageService` 先例一致（`framework/MudAdmin.Api.Contracts/Push/IPushSessionManager.cs`、`InfrastructureExtensions.AddMudAdminInfrastructure`）。
- 前端系统页只走控制器；在线表单控件只渲染/展示，取号只发生在服务端写命令内。

**与现有架构兼容性：成立，需 4 处对齐**

1. **值对象落位**：`BillCodeTemplate` 若放 `MudAdmin.Domain.System`，会触发 `DependencyTests.所有领域实体必须显式配置映射`（该门禁扫描 `MudAdmin.Domain.*` 的全部非抽象类，且不豁免值对象）。改放 `MudAdmin.SharedKernel/Numbering`；Domain/Application/Contracts/Modules 均可见，且不进入实体映射。
2. **布尔标志**：项目统一 `SystemConstants.Yes="Y"` / `No="N"`，`unique_flag` 用 char(1) 存 Y/N，禁止 '1'/'0'。
3. **计数器实体**：`SysBillRuleSequence : AuditableEntity`（物理删除、无 `del_flag`），显式映射并忽略 `DomainEvents`；仅含流水段的规则才建行。
4. **前端范式**：列表页必须是 `VxeGrid + withDefaultVxeGridOptions + useTableQuery + useVbenDrawer`（同 `system/post`），模型文件是 `model.d.ts`，API 返回 `PageResult<T>`；不存在 `useVbenVxeGrid` 写法。

**并发与事务**：纯 CAS 集中在 `GetAsync/TryAdvanceAsync`（`UPDATE ... WHERE current_value=@expected AND current_period=@expected`，不叠加行锁），五方言语义一致；生成器内最多重试 5 次，仍冲突抛 `ConcurrencyConflictException` 由调用方重试。取号在业务事务内、`ValidateData` 之前、引擎写库之前，失败回滚不消耗号。

**契约与门禁**：新增端点必须同步 `permissions.baseline.json`（`MUDADMIN_CONTRACT_UPDATE=1` 重新生成）、`SeedPermissionCoverageTests` 按钮、`DiSmokeTests`（`ValidateOnBuild` 要求端口已注册）。不新增配置键，避免 `config.manifest.json` 扩面。

**修正**：`BusinessType/BusinessId` 本期无消费者，**删除**，P3 台账再加；Excel 导入无法表达多段模板 JSON，**删除导入**，只保留导出。

**已知边界**：`business_id` 不变（§3.8）；规则停用后已发布表单发起会失败并给出中文提示，属预期。

#### 0.3.3 高级程序员视角

**复用而非重写**

- 不新建编号缓存、不建“全局/表单两套规则”；单一 `sys_bill_rule`。
- 复用 `ConcurrencyEntity`、`SysPostRepository` 的 CAS/墓碑范式、`UniqueIndexInstaller`、`InstallSeedData`、`IExcelExporter`、`useBlobExport`。
- 选项查询与分页查询共用投影，仅字段裁剪，不复制筛选逻辑。

**消除的重复**

- `TestLeave` 自造毫秒时间戳删除，改调 `IBillCodeGenerator`（P2 试点），并移除 `Create` 的 `applyCode` 入参，杜绝“客户端可传号”的第二条路径。
- 前端分段词表与后端白名单同源：新增 `docs/contracts/bill-code-segments.json` + 前端副本 + 单测断言相等（与 `workflow-form-controls.json` 同一模式），禁止两端各写一套 switch。
- 预览不复制规则校验：直接调 `IBillCodeGenerator.PreviewAsync`，解析/校验只在 `BillCodeTemplate.Parse` 一处。

**需要避免的冗余**

- 不引入 `BillRuleService` 中间层；控制器 → 命令 → 端口三层足够。
- 不缓存规则行（改规则立即生效优先）。
- 计数器只存“最后发出值”，不存号段/已发列表。

#### 0.3.4 质量保障视角

**可测性：成立，但原 POC 不可执行，已收敛**

- 仓库内可运行环境只有 SQLite（离线）与 MySQL（`MUDADMIN_TEST_MYSQL`）；SQL Server/PostgreSQL/Oracle 无环境。P0 改为：CAS 单语句（`UPDATE ... WHERE` 双键）语义用例 + SQLite 语义用例 + MySQL 并发用例；不依赖 `ForUpdate` 方言快照，其余方言的差异写入 §8 风险表，不阻塞交付。
- 并发正确性不能靠 SQLite（库级锁），必须 MySQL 50 并发用例；无环境时跳过并显式说明。

**测试分层（补齐）**

- 单元：模板黄金用例（固定时钟/时区）、`width=18` 上限、跨日/月/年、DST、非法字段变量、超长渲染失败；生成器假仓储覆盖 首次/递增/跨周期/上限/停用/计数器缺失/重试 5 次/无流水段不碰计数器。
- 集成（MySQL）：并发不重号、事务回滚不消耗、删除已发号被拒、重置后从 `start` 开始、计数器与规则同事务。
- 工作流：`billCode` 草稿可保存（`ruleCode` 空）、发布空 `ruleCode` 被拒、子表单内被拒、非法 props 被拒、发起覆盖伪造值、办理沿用历史值、隐藏字段不取号、`business_id` 仍匹配 `^{formCode}-\d+$`。
- 契约：OpenAPI/权限基线、黄金报文；种子权限双向覆盖。
- 前端：`rule-schema.test.ts` 增加 `billCode` 类型与 props 白名单用例；分段清单相等断言；`lint/typecheck/test:unit`。
- 手工：§6.5 保留，并增加“规则停用后已发布表单发起提示”“重置原因必填且审计可查”。

**验收口径**：每条不变量（R1–R9）至少 1 个自动化用例；§10.2 清单作为交付勾选。

#### 0.3.5 评审修正清单（已回写全文）

| # | 原方案问题 | 修正 |
| --- | --- | --- |
| 1 | `unique_flag` 用 '1'/'0' | 统一 `SystemConstants.Yes/No`（Y/N） |
| 2 | `BillCodeTemplate` 放 Domain | 移至 `MudAdmin.SharedKernel/Numbering`（ArchTest 要求 Domain 类全部映射） |
| 3 | POC 覆盖 5 Provider | 收敛为 CAS 语义 + SQLite + MySQL，其余记录风险 |
| 4 | 前端 `model.ts`、`useVbenVxeGrid` | 改为 `model.d.ts` + `VxeGrid/withDefaultVxeGridOptions/useTableQuery` |
| 5 | `billCode.props` 仅口头白名单 | 新增 `BillCodePropKeys` 服务端白名单 + 前端常量 + 清单用例 |
| 6 | `BusinessType/BusinessId` 死参数 | 本期删除，P3 台账再加 |
| 7 | 规则删除只看是否发号 | P2 增加“已发布表单引用检查”（扫描 `form_content` 的 `ruleCode`） |
| 8 | Excel 导入 | 删除（多段模板无法用扁平行表达），只保留导出 |
| 9 | 分段词表前后端各写一套 | 新增 `docs/contracts/bill-code-segments.json` + 副本 + 相等断言 |
| 10 | 分段 DTO 字段复用（`Value` 兼任 literal/date/field） | 拆分为 `value/format/variable/maxLength/case/...`，消除歧义 |

### 0.4 四条不可动摇的设计决策

1. **单一来源**：规则只有系统级一种（`sys_bill_rule`），消费方按 `rule_code` 引用；不存在表单内联规则。
2. **构造性唯一**：流水单调递增、超上限失败、配置变更不归零；`unique_flag='Y'` 的规则禁止重置。
3. **服务端所有**：单号只在服务端写命令中生成，前端只能预览；表单办理阶段不允许改号。
4. **可移植原子性**：只用“CAS 单语句更新”与标准 SQL，不依赖数据库序列、`RETURNING`、行锁提示或 Redis 自增。

### 0.5 交付批次与人日

| 批次 | 内容 | 人日 |
| --- | --- | --- |
| P0 | 取号原语验证（CAS 语义 + SQLite/MySQL）+ 领域模型 + 表/映射 + 后台 CRUD + 单元测试 | 3.0 |
| P1 | 在线表单 `billCode` 控件（四处白名单/注册 + 设计器 + 运行时 + 服务端取号） | 3.0 |
| P2 | 计数器视图/重置/停用治理、Excel 导出、首个业务模块试点（`TestLeave`） | 2.0 |
| P3 | 发号台账（唯一索引兜底）、代码生成联动、多作用域/号段预取评估 | 2.0 |
| P4 | 全量门禁、手工验收、文档回填 | 1.0 |
| **合计** | | **11.0** |

P0 的原语验证是闸门：CAS 单语句（`current_value + current_period` 双键条件）在 SQLite 的语义用例与 MySQL 的 50 并发用例必须通过；若 MySQL 无法保证“无重号”，则终止本方案并回到“业务表唯一键 + 失败重试”。SQL Server/PostgreSQL/Oracle 无运行环境，按标准 SQL 语义记录风险（§8），不阻塞交付。

---

## 1. 目标与边界

### 1.1 本期目标

1. 后台可维护“单据规则”：编码、名称、分类、时区、模板段、唯一性、启停、排序、说明。
2. 模板支持：常量、日期、表单/业务字段、流水、随机、UUID；可拖拽排序、可预览。
3. 取号：并发安全、跨周期自动重置、超上限失败、失败不吞异常、无前端取号入口。
4. 治理：计数器查看、显式重置（审计）、已使用只能停用、编码不可改。
5. 在线表单：新增“单据编号”控件，发起时服务端生成并落库，办理时强制沿用。
6. 复用：业务模块与代码生成通过 `IBillCodeGenerator` 取号，不直接读写规则表。

### 1.2 明确不做

- 表单内联规则（JNPF `ruleType=2`）。
- 序号回绕、跨周期复用历史号。
- 前端取号接口、号段预占（P3 评估）。
- 子表单/分组内逐行取号。
- 按组织/部门的多作用域计数器（P3 评估，届时加 `scope_key`）。
- 修改在线表单 `business_id` 的生成语义（见 §3.8）。
- 规则版本化：历史单据保存的是生成后的字符串，规则只影响未来取号。

---

## 2. 现状基线

### 2.1 源端（JNPF v7）功能拆解

| 载体 | 作用 | 关键点 |
| --- | --- | --- |
| `BASE_BILL_RULE`（`BillRuleEntity`） | 全局“单据模板” | `EnCode`、固定前后缀、`Type`(1 日期流水/2 随机/3 UUID)、`DateFormat`、`Digit`、`StartNumber`、`ThisNumber`、`OutputNumber`、`Example`、字典分类 |
| `BASE_BILL_NUM`（`BillNumEntity`） | 表单内联规则的计数器 | `(RuleId=表单, VisualId=功能, FlowId)` 三元组 + `RuleConfig` 快照 + `DateValue` + `Num` |
| `BASE_CODE_NUM`（`CodeNumEntity`） | 组织/岗位/角色编码旁路 | `编码 + yyyyMMdd + 6 位`，查重递归重试 |

取号路径：

- 全局：`BillRuleService.GetNumber` 反解 `OutputNumber` 判断日期变化；HTTP 入口按 `(租户, 用户, 编码)` Redis 缓存 3 分钟。
- 表单内联：`FormDataParsing.GetBillRule` 读 `BASE_BILL_NUM` → 配置或日期变化归零 → `Num++` → 超 `10^digit-1` 回绕；随机/UUID 分支软删计数器行。
- 前端：`templateCenter/billRule` 维护模板；设计器 `RBillRule.vue` 选择模板或配置内联规则；运行时只在提交值为空时填充。
- 代码生成：`.vm` 模板为 `billRule` 列生成 `_controlParsing.GetBillRule(...)` 调用。

### 2.2 当前项目可复用能力

| 能力 | 现状 | 复用方式 |
| --- | --- | --- |
| 事务 | `ITransactionalCommand` + `IUnitOfWork`；仓储用 Scoped `IFreeSql` 自动加入当前事务 | 取号与业务写入同事务，失败回滚不消耗 |
| 并发 | `ConcurrencyEntity.Version` + 仓储 CAS（`SysPostRepository.UpdateAsync` 范式）+ `ConcurrencyConflictException` | 规则编辑强 CAS；计数器冲突重试 |
| 时间 | 强制注入 `TimeProvider`；UTC 持久化；`DisplayOptions.Resolve()`（IANA，非法回退 UTC） | 周期键、日期段 |
| 端口 | Contracts 端口 + Application 实现 + 组合根注册（`IMessageService` 先例） | 新增 `IBillCodeGenerator` |
| 表单 | `WorkflowFormRuleValidator` 白名单 + `docs/contracts/workflow-form-controls.json` + 前端 `rule-schema.ts` | 新增 `billCode` 控件 |
| 唯一索引 | `UniqueIndexInstaller` 以启动 DDL 幂等安装（FreeSql 不支持唯一索引声明） | 规则编码、计数器 |
| 安装种子 | `InstallSeedData`（菜单/按钮/字典）+ `SeedPermissionCoverageTests` | 菜单与权限 |
| 契约门禁 | OpenAPI 基线 + 黄金报文 + 权限目录 + `contract-gate.ps1` | 新端点登记 |
| 代码生成 | `GenTemplates.cs` + `tools/GenCompileSmoke` | P3 联动 |

### 2.3 缺口

| 缺口 | 影响 |
| --- | --- |
| 无任何编号抽象 | 每个业务各写一套时间戳/雪花拼接，不可配置、不可读 |
| `flow_instance.business_id` 无唯一索引（长度 64） | 不能直接承载可重置的编号规则 |
| 表单控件白名单四处同步（源头清单 / 前端副本 / 后端常量 / 运行期注册） | 新增控件漏改任一处即“能保存但不能渲染/运行” |
| 无租户 | 规则编码全局唯一即可，缓存键无需租户前缀 |
| 离线集成测试不连 MySQL | 并发正确性必须走 MySQL 用例，SQLite 只能验证语义 |

---

## 3. 总体设计

### 3.1 组件关系

```
在线表单(Modules.Workflow) ─┐
业务模块(Modules.*) ────────┼─> IBillCodeGenerator (Api.Contracts/Numbering)
代码生成产物 ───────────────┘            │
                                        ▼
                          BillCodeGenerator (Application/System)
                            ├─ ISysBillRuleRepository        → sys_bill_rule
                            └─ ISysBillRuleSequenceRepository → sys_bill_rule_sequence
```

约束：

- 模块只引用 `SharedKernel / Api.Contracts / Infrastructure.Abstractions`，因此只能看到 Contracts 端口；
- 实现与注册在框架层（Application + 组合根），模块不感知 FreeSql；
- 端口足够小（3 个方法），模块测试可直接打桩。

### 3.2 领域模型

#### `sys_bill_rule`（聚合根 `SysBillRule : ConcurrencyEntity, IAggregateRoot`）

| 列 | 类型/约束 | 说明 |
| --- | --- | --- |
| `id` | bigint PK | 雪花主键 |
| `rule_code` | varchar(64) NOT NULL | 唯一，`^[A-Za-z][A-Za-z0-9_]{2,63}$`，保存时归一为大写，**创建后不可修改** |
| `rule_name` | varchar(100) NOT NULL | 名称 |
| `category` | varchar(64) NULL | 字典 `bill_rule_category` |
| `segments` | text NOT NULL | 模板段 JSON（服务端规范化后存储） |
| `unique_flag` | char(1) NOT NULL | `Y/N`（`SystemConstants`）；Y 要求平台保证唯一（必须有流水段，禁止随机段） |
| `time_zone` | varchar(64) NULL | IANA；空则 `DisplayOptions.TimeZone` |
| `status` | char(1) NOT NULL | '0' 正常 / '1' 停用（`SystemConstants`） |
| `sort` | int NOT NULL | 选择器排序 |
| `remark` | varchar(500) NULL | 说明 |
| 审计 + `version` + `del_flag` | 基类列 | 逻辑删除 + 强 CAS |

#### `sys_bill_rule_sequence`（计数器，`AuditableEntity`，物理删除）

| 列 | 类型/约束 | 说明 |
| --- | --- | --- |
| `id` | bigint PK | 雪花主键 |
| `rule_id` | bigint NOT NULL | 唯一索引；随规则同事务创建 |
| `current_value` | bigint NOT NULL | 最后已发出的流水值；新规则 = `start - step` |
| `current_period` | varchar(20) NOT NULL | 上次发号周期键（`yyyyMMdd` / `yyyyMM` / `yyyy` / 空） |
| 审计列 | 基类列 | `update_time` 即最后发号时间 |

仅当模板包含流水段时创建计数器；无流水段（纯 UUID/常量/字段）不建行，也不在每次发号时写库。

### 3.3 模板 DSL

```json
[
  { "kind": "literal", "value": "QJ-" },
  { "kind": "date",    "format": "yyyyMMdd" },
  { "kind": "literal", "value": "-" },
  { "kind": "field",   "variable": "deptCode", "maxLength": 8, "case": "upper" },
  { "kind": "serial",  "width": 4, "start": 1, "step": 1, "reset": "daily" }
]
```

渲染结果：`QJ-20261124-RD-0001`。

| `kind` | 字段 | 语义 |
| --- | --- | --- |
| `literal` | `value`（≤50） | 原样输出 |
| `date` | `format` | 白名单：`yyyy`、`yyyyMM`、`yyyyMMdd`、`yyyyMMddHH`、`yyyyMMddHHmm`、`yyyyMMddHHmmss`；按规则时区渲染 |
| `field` | `variable`、`maxLength`(≤32)、`case`(`keep/upper/lower`) | 取上下文变量；缺失或含 `[A-Za-z0-9_-]` 以外字符即失败（不静默清洗） |
| `serial` | `width`(1–18)、`start`(≥1)、`step`(≥1)、`reset`(`none/daily/monthly/yearly`) | 最多一段；`unique_flag='Y'` 必须有 |
| `random` | `length`(4–32)、`charset`(`numeric/alnum`) | `RandomNumberGenerator`；`unique_flag='Y'` 禁止 |
| `uuid` | 无 | `Guid.NewGuid().ToString("N")`（32 位） |

保存时服务端**反序列化为强类型并规范化后**再落库（未知键拒绝、字段顺序固定），不保存前端原始 JSON。

### 3.4 不变量与校验

| 编号 | 不变量 | 失败文案（示例） |
| --- | --- | --- |
| R1 | 段数 1–20；渲染最坏长度 ≤ 64 | 模板总长度不能超过 64 个字符 |
| R2 | 至少一个非 `literal` 段 | 模板至少需要一个动态段 |
| R3 | `serial` 最多一段；`start` 位数 ≤ `width` | 流水起始值位数不能超过流水位数 |
| R4 | `unique_flag='Y'` → 有 `serial`、无 `random` | 唯一规则必须包含流水段，且不能使用随机段 |
| R5 | `rule_code` 唯一、归一为大写、创建后不可修改 | 编码创建后不允许修改 |
| R6 | 已发号后禁止：改 `reset`/`start`、缩小 `width`、移除流水段、改 `unique_flag`；`unique_flag='Y'` 时禁止重置 | 规则已产生流水号，不能修改发号语义或重置 |
| R7 | 时区标识必须是本机可识别的 IANA | 时区标识非法 |
| R8 | `category` 若填写必须存在于字典 | 分类不存在 |
| R9 | 模板编辑使用 `version` 强 CAS | 数据已被他人修改，请刷新后重试 |

> R6 的原因：把 `reset` 从 `none` 改为 `daily` 会让当天的下一次取号回到 `start`，与当天已发出的号重复。与其“自动归零”（D3），不如禁止修改，要求管理员显式重置并承担后果。

### 3.5 取号算法

前提：计数器行随规则创建；取号在写命令（事务）内调用。

```csharp
// Application/System/BillCodeGenerator.NextAsync —— 伪代码
var rule = await rules.GetByCodeAsync(request.RuleCode, ct)
    ?? throw new ServiceException($"编码规则[{request.RuleCode}]不存在");
if (rule.IsDisabled)
    throw new ServiceException($"编码规则[{rule.RuleName}]已停用");

var template = BillCodeTemplate.Parse(rule.SegmentsJson);      // 解析即校验
var now = clock.GetUtcNow();
var zone = rule.ResolveTimeZone(displayOptions.Value);          // 规则时区 → Display → UTC
var period = template.ResolvePeriod(now, zone);                // none="" / daily=yyyyMMdd / ...

if (!template.HasSerial)
    return template.Render(0, request.Variables, now, zone);   // UUID/随机/字段模板

for (var attempt = 1; attempt <= MaxAttempts; attempt++)        // MaxAttempts = 5
{
    // 普通读 + CAS：不追加行锁提示，五方言语义一致；失败说明被并发推进，重读重试。
    var state = await sequences.GetAsync(rule.Id, ct)
        ?? throw new ServiceException($"编码规则[{rule.RuleName}]计数器缺失，请执行规则修复");

    var samePeriod = string.Equals(state.CurrentPeriod, period, StringComparison.Ordinal);
    var next = samePeriod
        ? checked(state.CurrentValue + template.Step)
        : template.Start;
    if (next > template.MaxSerial)
        throw new ServiceException(
            $"编码规则[{rule.RuleName}]流水号已达 {template.SerialWidth} 位上限，请扩展位数或重置流水");

    var affected = await sequences.TryAdvanceAsync(rule.Id, state.CurrentValue, state.CurrentPeriod,
        next, period, ct);
    if (affected == 1)
        return new BillCodeResult(template.Render(next, request.Variables, now, zone),
            rule.RuleCode, period, next, now);
}
throw new ConcurrencyConflictException("取号并发冲突，请重试");
```

关键点：

1. `current_value` 语义是“最后发出的值”，新规则初始化为 `start - step`，因此首次同周期取号得到 `start`。
2. 周期切换由 `current_period` 比较完成，不再从渲染结果反解，避免格式/前缀变化导致误判。
3. 超上限**不回绕**；事务内抛错会同时回滚规则计数器与业务写入。
4. `checked` 防止 `long` 溢出；`MaxSerial` 用整数循环计算 `10^width - 1`（不用 `Math.Pow` 的浮点）。
5. 预览（`PreviewAsync`）只读计数器、渲染“下一个值”，**不写库**；缺失变量返回 `MissingVariables`，用 `[deptCode]` 占位渲染。
6. 运行期字段值超过段 `maxLength` 或渲染后总长度 >64 时直接失败（不截断），由 `Render` 兜底校验，避免落库截断产生隐式重号。

### 3.6 并发与事务

| 场景 | 行为 |
| --- | --- |
| 正常取号 | 普通读当前值 → 算下一值 → `UPDATE ... WHERE current_value=@expected AND current_period=@expected`；成功 1 行即发号，唯一性由数据库原子更新保证 |
| CAS 冲突 | `TryAdvanceAsync` 返回 0 行 → 重读重试，最多 5 次；仍冲突抛 `ConcurrencyConflictException("取号并发冲突，请重试")`，由调用方（前端/业务命令）整单重试 |
| 事务内（`ITransactionalCommand`） | 计数器推进与业务写入同事务；MySQL 默认 `REPEATABLE READ` 下，冲突后的普通重读仍读事务快照，事务内重试可能连续空转，因此并发压力下冲突会以异常上抛而不是在生成器内自愈 |
| 业务失败 | 事务回滚，计数器回到旧值，**不消耗号**（无跳号） |
| 长事务 | 不持行锁，但计数器行是热点写行；单规则吞吐不足时再评估号段预取（P3，允许跳号换吞吐） |
| SQLite | 单写者库级锁，语义天然串行；并发正确性用例只在 MySQL 集成测试中执行 |

为什么不是其他方案：

- **锁定读（`SELECT ... FOR UPDATE`）**：会串行化单规则取号且拉长业务事务持锁时间，并无必要——CAS 更新本身已由数据库保证原子性；代价是事务内高并发时重试空转（见上表第三行）。若后续单规则热点吞吐成为瓶颈，再评估锁定读或号段预取，不在 v1 引入。
- **Redis `INCR`**：缓存驱逐/清空会把流水打回旧值，产生重号；只适合做号段预取。
- **数据库序列**：5 种方言语义与重置语义无法统一。
- **JNPF 的缓存预留**：跳号 + 同用户并发拿到同号 + 前端可刷号。

### 3.7 错误语义

| 场景 | 异常 | 用户文案 |
| --- | --- | --- |
| 规则不存在 | `ServiceException` | 编码规则[{code}]不存在 |
| 规则停用 | `ServiceException` | 编码规则[{name}]已停用 |
| 流水超上限 | `ServiceException` | 编码规则[{name}]流水号已达 {n} 位上限，请扩展位数或重置流水 |
| 计数器缺失 | `ServiceException` | 编码规则[{name}]计数器缺失，请执行规则修复 |
| 字段变量缺失/非法 | `ServiceException` | 编码规则[{name}]的字段段[{var}]取值缺失或含非法字符 |
| 模板非法 | `DomainException` | 模板第 {i} 段：…（带段序号） |
| 取号冲突 | `ConcurrencyConflictException` | 取号并发冲突，请重试（601） |
| 规则编辑冲突 | `ConcurrencyConflictException` | 数据已被他人修改，请刷新后重试（601） |

### 3.8 与 `flow_instance.business_id` 的边界

保持现状：在线表单 `business_id` 仍为 `{formCode}-{雪花}`，理由：

- `business_id` 是实例定位键，长度 64 且目前**无唯一索引**；
- 编号规则允许管理员重置，一旦作为实例键会产生重复键，属于不可逆的数据事故；
- 可读单号由表单字段承载，既满足展示，也不影响实例定位。

若业务坚持“可读单号 = 业务主键”，必须同时满足：`unique_flag='Y'`、禁止重置、`business_id` 建唯一索引、规则长度 ≤64，并作为独立变更评审（P3）。

---

## 4. 分层实现

### 4.1 文件清单

| 层 | 文件 | 动作 |
| --- | --- | --- |
| Domain | `backend/framework/MudAdmin.Domain/System/SysBillRule.cs` | 新增聚合 |
| SharedKernel | `backend/framework/MudAdmin.SharedKernel/Numbering/BillCodeTemplate.cs` | 新增值对象（解析/校验/渲染，纯函数） |
| SharedKernel | `backend/framework/MudAdmin.SharedKernel/Numbering/BillCodeSegment.cs` | 新增分段模型（强类型，DTO/JSON 均以它为唯一形状） |
| Domain | `backend/framework/MudAdmin.Domain/System/SysBillRuleSequence.cs` | 新增计数器实体 |
| Contracts | `backend/framework/MudAdmin.Api.Contracts/Numbering/IBillCodeGenerator.cs` | 新增端口 |
| Contracts | `backend/framework/MudAdmin.Api.Contracts/Numbering/BillCodeModels.cs` | 新增请求/结果/预览模型 |
| Contracts | `backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysBillRuleDtos.cs` | 新增 Bo/Vo/Query/预览入参 |
| Application | `backend/framework/MudAdmin.Application/System/SysBillRuleCommands.cs` | 新增命令 + Handler |
| Application | `backend/framework/MudAdmin.Application/System/SysBillRuleQueries.cs` | 新增查询定义 |
| Application | `backend/framework/MudAdmin.Application/System/SysBillRuleValidators.cs` | 新增 FluentValidation |
| Application | `backend/framework/MudAdmin.Application/System/BillCodeGenerator.cs` | 实现 Contracts 端口 |
| Application | `backend/framework/MudAdmin.Application/System/Ports/ISysBillRuleRepository.cs` | 新增端口 |
| Application | `backend/framework/MudAdmin.Application/System/Ports/ISysBillRuleSequenceRepository.cs` | 新增端口 |
| Persistence | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/SysBillRuleRepository.cs` | 新增（CAS + 墓碑清理） |
| Persistence | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/SysBillRuleSequenceRepository.cs` | 新增（CAS 取号 + 重置） |
| Persistence | `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysBillRuleQueryHandlers.cs` | 新增查询实现 |
| Persistence | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/EntityMappings/EntityMappings.System.cs` | 追加映射 |
| 组合根 | `backend/framework/MudAdmin.Infrastructure/InfrastructureExtensions.cs` | 注册 `IBillCodeGenerator` |
| 安装 | `backend/framework/MudAdmin.Infrastructure/Install/UniqueIndexInstaller.cs` | 追加唯一索引 |
| 安装 | `backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs` | 菜单/按钮/字典 |
| 宿主 | `backend/hosts/MudAdmin.Api/Controllers/System/SysBillRuleController.cs` | 新增控制器 |
| 工作流 | `backend/modules/MudAdmin.Modules.Workflow/Application/WorkflowFormRuleValidator.cs` | 白名单/类型/子表单限制/字段提取 |
| 工作流 | `backend/modules/MudAdmin.Modules.Workflow/Application/FlowFormCommands.cs` | 发布校验 + 发起取号 + 办理沿用 |
| 工作流 | `backend/modules/MudAdmin.Modules.Workflow/Dtos/FlowFormDtos.cs` | `FlowFormFieldVo.ServerOwned` |
| 工作流 | `frontend/admin/src/api/workflow/form/model.d.ts` | 同步 `serverOwned?: boolean` |
| 契约 | `docs/contracts/workflow-form-controls.json` | 新增 `billCode` 控件（源头） |
| 契约副本 | `frontend/admin/src/views/workflow/form/components/workflow-form-controls.json` | 与源头同步（`rule-schema.test.ts` 断言相等） |
| 契约 | `docs/contracts/bill-code-segments.json` | 新增分段 kind 与字段词表（双端同源） |
| 契约副本 | `frontend/admin/src/views/system/bill-rule/bill-code-segments.json` | 与源头同步（单测断言相等） |
| 前端 | `frontend/admin/src/api/system/bill-rule/{index.ts,model.d.ts}` | 新增 |
| 前端 | `frontend/admin/src/views/system/bill-rule/{index.vue,data.ts,rule-drawer.vue,segment-editor.vue}` | 新增（VxeGrid + useVbenDrawer 范式） |
| 前端 | `frontend/admin/src/views/workflow/components/form-controls/bill-code-field.vue` + `index.ts` | 新增运行期控件 |
| 前端 | `frontend/admin/src/views/workflow/form/components/{designer-controls.ts,rule-schema.ts}` | 设计器 + 校验 |
| 测试 | `backend/tests/MudAdmin.UnitTests/BillCodeTemplateTests.cs`、`BillCodeGeneratorTests.cs`、`BillCodeSegmentManifestTests.cs` | 新增 |
| 测试 | `backend/tests/MudAdmin.UnitTests/BillRuleUpdateTimeSqliteTests.cs`、`BillCodeSequenceTransactionSqliteTests.cs` | 新增（Sqlite：update_time 显式写入 + 事务回滚） |
| 测试 | `backend/tests/MudAdmin.IntegrationTests/BillRuleConcurrencyTests.cs` | 新增（MySQL） |
| 测试 | `backend/tests/MudAdmin.Modules.Workflow.Tests/WorkflowFormBillCodeTests.cs` | 新增 |
| 测试 | `backend/tests/MudAdmin.ContractTests/GoldenPayloadTests.cs` + `Baselines/golden-payloads.json` | 追加规则/计数器/试算黄金报文 |
| 测试 | `frontend/admin/src/views/workflow/form/components/__tests__/rule-schema.test.ts`、`frontend/admin/src/views/system/bill-rule/__tests__/segments-manifest.test.ts` | 追加/新增 |

### 4.2 Domain

```csharp
public class SysBillRule : ConcurrencyEntity, IAggregateRoot
{
    public const int MaxCodeLength = 64;
    public const int MaxNameLength = 100;
    public const int MaxRenderedLength = 64;

    public string RuleCode { get; set; } = string.Empty;
    public string RuleName { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string SegmentsJson { get; set; } = "[]";
    public string UniqueFlag { get; set; } = SystemConstants.No;
    public string? TimeZone { get; set; }
    public string Status { get; set; } = SystemConstants.Normal;
    public int Sort { get; set; }
    public string? Remark { get; set; }

    /// <summary>是否停用（计算属性，映射忽略）</summary>
    public bool IsDisabled => Status == SystemConstants.Disable;

    public static SysBillRule Create(string? code, string? name, string? category,
        IReadOnlyList<BillCodeSegment> segments, string? uniqueFlag, string? timeZone,
        string? status, int sort, string? remark);

    public void UpdateDetails(string? name, string? category, IReadOnlyList<BillCodeSegment> segments,
        string? uniqueFlag, string? timeZone, string? status, int sort, string? remark);   // 编码不可改；不变量在此

    public void ChangeStatus(string status);
    public TimeZoneInfo ResolveTimeZone(DisplayOptions display);
    public static void ValidateCode(string? code);
}
```

`BillCodeTemplate` 为纯值对象：

```csharp
public sealed class BillCodeTemplate
{
    public static BillCodeTemplate Parse(string? json);              // 未知键拒绝 + 不变量
    public bool HasSerial { get; }
    public int SerialWidth { get; }
    public long Start { get; }
    public long Step { get; }
    public long MaxSerial { get; }
    public string ResolvePeriod(DateTimeOffset nowUtc, TimeZoneInfo zone);
    public string Render(long serial, IReadOnlyDictionary<string, string?>? variables,
        DateTimeOffset nowUtc, TimeZoneInfo zone);
}
```

要求：无 `DateTime.Now`、无 `Random`、无 `TimeZoneInfo.Local`；`Render` 纯函数，便于黄金用例。

### 4.3 Contracts

```csharp
namespace MudAdmin.Api.Contracts.Numbering;

public interface IBillCodeGenerator
{
    Task<BillCodeResult> NextAsync(BillCodeRequest request, CancellationToken ct = default);

    /// <summary>试算，不消耗；缺失变量以 [变量名] 占位并回传 MissingVariables</summary>
    Task<BillCodePreview> PreviewAsync(string ruleCode,
        IReadOnlyDictionary<string, string?>? variables, CancellationToken ct = default);

    /// <summary>表单发布等入口的前置校验：不存在/停用即抛业务异常</summary>
    Task EnsureUsableAsync(string ruleCode, CancellationToken ct = default);
}

public sealed record BillCodeRequest(string RuleCode,
    IReadOnlyDictionary<string, string?>? Variables = null);

public sealed record BillCodeResult(string Code, string RuleCode, string Period,
    long Serial, DateTimeOffset IssuedAtUtc);

public sealed record BillCodePreview(string Code, string RuleCode, string Period,
    long? Serial, IReadOnlyList<string> MissingVariables);
```

本期不携带业务类型/业务 ID：无消费者，属死参数；P3 发号台账启用时再扩展请求模型。

### 4.4 Application

命令（除预览外均 `ITransactionalCommand`）：

| 命令 | 行为 |
| --- | --- |
| `AddSysBillRuleCommand` | 编码唯一 + 归一 -> 聚合工厂（解析/校验模板）-> 保存 -> 同事务创建计数器（有流水段时） |
| `UpdateSysBillRuleCommand` | 强 CAS（`MarkExpectedVersion`）-> 编码不可改 -> 已发号限制项 -> 保存 |
| `ChangeSysBillRuleStatusCommand` | 强 CAS -> 启停（停用后取号失败） |
| `DeleteSysBillRuleCommand` | 有流水段且已发号 -> 拒绝；否则逻辑删除并删除计数器 |
| `ResetSysBillRuleSequenceCommand` | 需 `system:billRule:reset`；`unique_flag='Y'` 拒绝；置 `current_value = start - step`、`current_period = ""`，写操作日志 |
| `PreviewSysBillRuleCommand` | 调 `IBillCodeGenerator.PreviewAsync`（只读命令，**不实现** `ITransactionalCommand`，避免包一层空事务） |

查询：`GetSysBillRulePageQuery`、`GetSysBillRuleQuery`、`GetSysBillRuleOptionsQuery`、`GetSysBillRuleSequenceQuery`，实现放 Persistence 读模型（FreeSql `ISelect` 直出 DTO），排序走 `OrderByMapper` 白名单。

`BillCodeGenerator` 依赖：

```csharp
public sealed class BillCodeGenerator(
    ISysBillRuleRepository rules,
    ISysBillRuleSequenceRepository sequences,
    TimeProvider clock,
    IOptions<DisplayOptions> displayOptions) : IBillCodeGenerator
```

规则定义**不缓存**：每次取号读一行规则（`rule_code` 唯一索引），换取“改规则立即生效”，避免缓存失效遗漏造成错号。

### 4.5 Persistence

映射（追加到 `EntityMappings.System.cs`，与 `SysPost` 同构）：

```csharp
Map<SysBillRule>(fsql, "sys_bill_rule", ["DomainEvents", "IsDisabled"], a =>
{
    a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
    a.Property(p => p.RuleCode).Name("rule_code").IsNullable(false).StringLength(64).Position(2);
    a.Property(p => p.RuleName).Name("rule_name").IsNullable(false).StringLength(100).Position(3);
    a.Property(p => p.Category).Name("category").IsNullable(true).StringLength(64).Position(4);
    a.Property(p => p.SegmentsJson).Name("segments").IsNullable(false).StringLength(-1).Position(5);
    a.Property(p => p.UniqueFlag).Name("unique_flag").IsNullable(false).StringLength(1).Position(6);
    a.Property(p => p.TimeZone).Name("time_zone").IsNullable(true).StringLength(64).Position(7);
    a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(8);
    a.Property(p => p.Sort).Name("sort").IsNullable(false).Position(9);
    a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(10);
    // 审计/version/del_flag 按 SysPost 同序补齐
    a.Index("idx_sys_bill_rule_status", "status");
});
```

唯一索引（`UniqueIndexInstaller`）：

```csharp
("sys_bill_rule", "uk_sys_bill_rule_code_del_flag", "rule_code, del_flag"),
("sys_bill_rule_sequence", "uk_sys_bill_rule_sequence_rule", "rule_id"),
```

- 逻辑删除表的唯一键带 `del_flag`；`SysBillRuleRepository.AddAsync` 插入前按 `rule_code` 清理墓碑（参考 `SysPostRepository.PurgeDeletedAsync`，`DisableGlobalFilter()`）。
- 计数器仓储核心方法：

```csharp
public interface ISysBillRuleSequenceRepository
{
    /// <summary>读取当前计数状态（不发号，不阻塞）</summary>
    Task<SysBillRuleSequence?> GetAsync(long ruleId, CancellationToken ct = default);

    /// <summary>CAS 推进：仅当 (current_value, current_period) 仍是读取时的值才写入；0 行表示需重读重试</summary>
    Task<int> TryAdvanceAsync(long ruleId, long expectedValue, string expectedPeriod,
        long nextValue, string nextPeriod, CancellationToken ct = default);

    /// <summary>重置为指定值（管理端重置流水；同时写回周期键）</summary>
    Task<int> ResetAsync(long ruleId, long value, string period, CancellationToken ct = default);

    /// <summary>新增计数器（与规则同事务）</summary>
    Task AddAsync(SysBillRuleSequence entity, CancellationToken ct = default);

    /// <summary>按规则批量物理删除（随规则删除）</summary>
    Task<int> DeleteByRuleIdsAsync(IReadOnlyCollection<long> ruleIds, CancellationToken ct = default);
}
```

`TryAdvanceAsync` 实现要点：`fsql.Update<SysBillRuleSequence>()` 显式 `Set` 两列 + `update_time`，`Where(a => a.RuleId == ruleId && a.CurrentValue == expectedValue && a.CurrentPeriod == expectedPeriod)`，**不要**用实体整体更新（避免误改审计列）。

方言差异：不生成 `FOR UPDATE` 等锁提示，只用标准 `UPDATE ... WHERE` 双键条件，五方言行为一致；SQLite 的库级写锁天然提供串行化。并发正确性由 MySQL 集成用例锁定，其余方言以标准 SQL 语义为准（§8 风险表）。

计数器映射 `sys_bill_rule_sequence`：`id / rule_id / current_value / current_period` + 审计四列，忽略 `DomainEvents`，`IsIdentity(false)`；无 `del_flag`（物理删除）。

### 4.6 控制器与权限

`SysBillRuleController`（`/system/billRule`，自动落入 system OpenAPI 分组）：

| 方法 | 路径 | 权限 | 说明 |
| --- | --- | --- | --- |
| GET | `/system/billRule/list` | `system:billRule:list` | 分页（关键字/分类/状态） |
| GET | `/system/billRule/{id:long}` | `system:billRule:query` | 详情（含示例、计数器摘要） |
| GET | `/system/billRule/options` | `system:billRule:query` | 选择器（code/name/example/status） |
| POST | `/system/billRule` | `system:billRule:add` | 新增 |
| PUT | `/system/billRule` | `system:billRule:edit` | 修改（body 带 `version` 强 CAS） |
| PUT | `/system/billRule/changeStatus` | `system:billRule:edit` | 启停 |
| DELETE | `/system/billRule/{ids}` | `system:billRule:remove` | 逗号分隔；已发号或被已发布表单引用时拒绝 |
| POST | `/system/billRule/preview` | `system:billRule:query` | 试算，不消耗（响应标注“示例”） |
| GET | `/system/billRule/{id:long}/sequence` | `system:billRule:query` | 计数器视图 |
| PUT | `/system/billRule/resetSequence` | `system:billRule:reset` | 显式重置（原因必填，落操作日志） |
| POST | `/system/billRule/export` | `system:billRule:export` | P2 导出（无导入） |

约定：

- 业务 GET 也必须动作级 `[OperLog(..., BusinessType.Other, Action = "...")]`；
- 控制器只做绑定与转发，校验/唯一性/状态在 Application/Domain；
- 不提供任何“取号”端点。

### 4.7 种子数据

| 项 | 值 | 说明 |
| --- | --- | --- |
| 菜单 ID | `1761400000000000135` | 系统管理下，排序 14，`C`，`bill-rule`，组件 `system/bill-rule/index`，权限 `system:billRule:list` |
| 按钮 ID | `1066`–`1071` | 查询/新增/修改/删除/导出/重置（无导入） |
| 字典类型 ID | `1761600000000000013` | `bill_rule_category`（单据规则分类） |
| 字典数据 | 追加到 `DictData` 末尾 | 业务单据 `business` / 表单 `form` / 系统编码 `system`（避免插入中部导致既有字典数据 ID 重排） |
| 前端字典 | `DictEnum.BILL_RULE_CATEGORY` | 与后端字典类型同值，编辑页分类下拉使用 |

> ID 已按当前 `InstallSeedData` 内容核对未占用；实施时仍以文件实际为准。新增后必须同步 `SeedPermissionCoverageTests` 与 `ContractTests` 权限目录。

### 4.8 前端系统页

范式与 `system/post` 完全一致，不自造表格封装：

- `src/api/system/bill-rule/index.ts`：`billRuleList / billRuleInfo / billRuleAdd / billRuleUpdate / billRuleChangeStatus / billRuleRemove / billRuleOptions / billRulePreview / billRuleSequence / billRuleResetSequence / billRuleExport`，统一走 `alovaInstance`，列表返回 `PageResult<SysBillRuleVo>`，导出走 `commonExport`。
- `src/api/system/bill-rule/model.d.ts`：`SysBillRule`、`BillCodeSegment`、`SysBillRuleOption`、`SysBillRuleSequence`、`BillCodePreview`。
- `src/views/system/bill-rule/index.vue`：`Page + SearchForm + VxeGrid`（`withDefaultVxeGridOptions`、`useTableQuery`、`id: 'system-bill-rule-index'`），列：编码/名称/分类/示例/状态/更新时间/操作；启停、删除、导出。
- `src/views/system/bill-rule/data.ts`：列定义（分类用 `renderDict(DictEnum.BILL_RULE_CATEGORY)`，状态用 `SYS_NORMAL_DISABLE`）。
- `src/views/system/bill-rule/rule-drawer.vue`：`useVbenDrawer` + `AntdFormRules` + `useBeforeCloseDiff`，基础信息 + `segment-editor` + 示例值区；`ruleCode` 仅新增可填、编辑只读，`version` 随详情回传；示例值来自列表行，并提供“按已保存模板试算”按钮调 `/preview`（只有已保存规则才有 `ruleCode`，未保存时展示提示文案）。
- `src/views/system/bill-rule/segment-editor.vue`：上移/下移按钮排序（不引新依赖，`sortablejs` 非必需）；按 `kind` 切换字段，kind/字段词表与数值上下限读 `bill-code-segments.json`。
- 状态切换：`ApiSwitch` 调 `/changeStatus`，必须带上行内 `version`（后端强 CAS），无编辑权限时禁用。
- 重置：独立 `reset-modal.vue`，打开时调 `/{id}/sequence` 展示当前流水/位数/周期/最后发号（含“暂无计数器记录”空态），二次确认 + 原因必填（≤500），提示“可能导致已发单号重复”；`unique_flag='Y'` 或无流水段的规则按钮禁用。
- 列表列包含“唯一”标志（`SYS_YES_NO`），便于识别不可重置规则。

### 4.9 在线表单控件

控件规则：

```json
{ "type": "billCode", "field": "applyNo", "title": "申请单号",
  "props": { "ruleCode": "LEAVE_APPLY", "placeholder": "提交后自动生成" } }
```

四处白名单/注册同步（漏改任一处都会出现“能保存但不能渲染/运行”）：

1. 源头清单 `docs/contracts/workflow-form-controls.json` 增加
   `{ "menu": "billCode", "label": "单据编号", "types": ["billCode"], "value": "string", "open": true }`；
2. 前端清单副本 `frontend/admin/src/views/workflow/form/components/workflow-form-controls.json` 同步（`rule-schema.test.ts` 有相等断言）；
3. 后端 `WorkflowFormRuleValidator.AllowedTypes` 增加 `billCode`（`FormControlManifestTests` 断言与清单开放类型一致）；
4. 前端 `rule-schema.ts` 的类型由清单自动展开，另需在 `designer-controls.ts` 注册拖拽项、在 `form-controls/index.ts` 注册运行期组件。

校验细则：

- 服务端新增 `BillCodePropKeys = { ruleCode, placeholder, disabled }`，在 `ValidateNodes` 中像 `upload` 一样逐键拒绝（现有通用 `props` 分支允许任意业务键，不能只靠口头约束）；前端 `rule-schema.ts` 同步 `BILL_CODE_PROP_KEYS`；
- `billCode` 不能包含 `children`，也不能出现在 `group`/`subForm` 的 `props.rule` 内（服务端下钻时拒绝）；
- `ruleCode` 在**保存草稿时允许为空**（保持清单“最小规则可保存”用例通过），**发布时**必须非空且 `EnsureUsableAsync` 通过；
- `TypeMatches` 增加 `"billCode" => string`；
- `ExtractFields/WalkFields` 结果新增 `ServerOwned`（`billCode` 为 true），`FlowFormFieldVo` 与前端 `model.d.ts` 同步；字段权限面板对 `serverOwned` 字段禁用“可编辑/只读”配置，但保留“隐藏”配置（隐藏则跳过取号）。

服务端流程：

| 入口 | 行为 |
| --- | --- |
| `PublishFlowFormCommand` | `ValidateSchema` 后对每个 `billCode` 字段调 `EnsureUsableAsync` |
| `StartOnlineFormFlowCommand` | 字段权限 -> 声明式联动 -> **取号填充** -> `ValidateData` -> 附件校验 -> 引擎发起 |
| `ExecuteFlowFormCommand` | 字段权限 -> 声明式联动 -> **强制沿用历史单号** -> `ValidateData`；历史缺失时补生成一次并记 Warning |

填充实现要求：

- 取号前 `formData.Remove(field)`，丢弃客户端值；
- 被声明式联动/字段权限隐藏的 `billCode` 字段**不取号**（避免空耗号）；`readonly` 权限对 `billCode` 无意义（服务端始终覆盖）；
- 变量取自 `formData` 的顶层标量（字符串/数字/布尔/日期字符串），数组/对象/嵌套路径视为缺失；
- 生成结果写回 `formData`，随实例变量与 `flow_form_data.data` 落库；
- 取号在事务内、字段权限与联动之后、`ValidateData` 之前，并尽量靠近引擎写库，缩短事务持有时长与计数器热点窗口。

运行期渲染：

- `form-controls/bill-code-field.vue`：禁用态 `Input`，占位“提交后自动生成”；不请求、不可编辑；
- `form-controls/index.ts` 注册 `billCode`；`designer-controls.ts` 增加拖拽项与“规则选择器”属性面板（弹窗调 `/system/billRule/options`；设计器不做试算，试算只在系统页对已保存规则开放）；
- 详情/打印直接展示 `formData` 中的值。

### 4.10 业务模块与代码生成

业务模块（只能引用 Contracts）：

```csharp
var code = await billCodes.NextAsync(new BillCodeRequest("LEAVE_APPLY"));
```

- 首个试点：`TestLeave.ApplyCode`（替换毫秒时间戳），验证“模块 -> Contracts -> 系统域”的完整链路；规则编码集中在 `TestLeaveCodes.LeaveApplyRuleCode`，申请编号在领域层留空、由应用层命令经 `IBillCodeGenerator` 取号后写入（新增与提交发起两个入口一致）。
- 同时删除 `TestLeave.Create` 的 `applyCode` 入参和 `TestLeaveBo.ApplyCode`（客户端不再能传号），同步 `TestLeaveTests`（含“新增命令_申请编号经取号器生成”假实现用例）。
- 试点不带变量（模板只用常量/日期/流水），避免业务字段名与请假单字段耦合；`LEAVE_APPLY` 规则随**安装演示数据包**写入（安装勾选演示数据，或管理端「模块数据 → 导入演示数据」，见 `docs/install-demo-data-plan.md`），未导入演示数据时由管理员在系统页配置，缺失时取号报“单据规则[LEAVE_APPLY]不存在”。
- 代码生成（P3）：`/tool/gen` 字段配置新增“自动编号 + 规则编码”，`GenTemplates.cs` 生成上述注入代码；`tools/GenCompileSmoke` 验证产物可编译；生成列长度取模板 `MaxLength`。
- v1 以本节示例为准，不改 `GenTemplates.cs`，避免扩大门禁面；P3 再落模板。

---

## 5. 关键流程

### 5.1 规则保存

1. FluentValidation 校验形状（编码格式、段数、字段值范围）；
2. Handler 归一编码为大写、唯一性检查（插入前清墓碑）；
3. 聚合工厂 `BillCodeTemplate.Parse` 做不变量校验（R1–R4、R7）；
4. 保存规则；若有流水段，同事务插入计数器（`current_value = start - step`、`current_period = ""`）；
5. 修改路径：加载旧聚合与计数器（`current_value > start - step` 即已发号）-> `MarkExpectedVersion(body.Version)` -> 已发号限制项（R6）-> CAS 更新，0 行抛 `ConcurrencyConflictException`。

### 5.2 表单发起

1. 定义/表单状态校验（现有逻辑）；
2. 字段权限 + 声明式联动；
3. 遍历 `billCode` 字段（跳过被隐藏的字段）：丢弃客户端值 -> `NextAsync` -> 写回 `formData`；
4. `ValidateData`（此时必填已满足）-> 附件校验；
5. 生成 `business_id`（保持雪花语义）-> 引擎发起 -> 完成申请任务 -> 单据投影落库。

### 5.3 表单办理

1. 解析在线表单与历史 `formData`；
2. 字段权限 + 声明式联动；
3. `billCode` 字段用历史值覆盖（客户端值无效）；可见但历史缺失时补生成一次并记 Warning，隐藏字段不生成；
4. `ValidateData` -> 附件 -> 引擎办理 -> 投影落库。

### 5.4 重置

1. 权限 `system:billRule:reset` + 二次确认 + 原因必填；
2. `unique_flag='Y'` 直接拒绝（唯一规则只能新建）；
3. 无流水段拒绝；
4. 置 `current_value = start - step`、`current_period = ""`，`[OperLog]` 落审计；
5. 前端提示“重置可能导致已发出的单号重复，请确认业务可接受”。

---

## 6. 测试计划

### 6.1 单元（`tests/MudAdmin.UnitTests`）

- `BillCodeTemplateTests`：
  - 每种段渲染；多段组合；日期格式白名单；UTC+8 跨日/跨月/跨年；
  - 未知键/缺字段/负值/超长模板拒绝；`start` 位数 > `width` 拒绝；
  - 最坏长度计算；`MaxSerial` 边界（width=18）；
  - `field` 段缺失变量、非法字符、大小写转换。
- `BillCodeGeneratorTests`（假仓储 + `FakeTimeProvider`）：
  - 首次取号 = `start`；同周期 `+step`；跨周期回到 `start`；
  - 超上限抛错且不写库；计数器缺失抛错；规则停用抛错；
  - CAS 首次 0 行、重试成功；5 次失败抛 `ConcurrencyConflictException`；
  - 无流水段（UUID/随机）不读写计数器；
  - 事务回滚语义（用 Sqlite + `UnitOfWork` 验证计数器不前进）。
  - Sqlite 仓储用例（`BillRuleUpdateTimeSqliteTests`）锁定逐列 `Set` 更新时 `update_time` 仍被显式写入（取号即“最后发号时间”、编辑刷新列表“更新时间”）。

### 6.2 集成（`tests/MudAdmin.IntegrationTests`，MySQL）

- `BillRuleConcurrencyTests`（文件同名，Docker / `MUDADMIN_TEST_MYSQL` 二选一，缺失两条路径自动跳过）：
  - 规则新增与计数器同事务创建；
  - 50 个并发 `NextAsync`：CAS 冲突由调用方重试（等价业务重试语义），结果全部不重复且连续；
  - 重置后再次取号从 `start` 开始；已发号规则删除被拒。
- 并发覆盖不含“跨周期并发”（周期翻转由 `BillCodeGeneratorTests` 的假时钟覆盖；真实时钟跨日并发窗口无法在单测内稳定复现）。
- 计数器映射与 CAS 语句不含方言分支，不做 `ForUpdate` 方言快照；跨方言一致性以“标准 SQL 双键条件”保证。
- 环境变量 `MUDADMIN_TEST_MYSQL` 缺失时跳过，与现有集成用例一致并输出跳过原因。

### 6.3 契约与架构

- `ContractTests`：OpenAPI 基线、黄金报文（列表/详情/预览/错误体）、权限目录；
- `SeedPermissionCoverageTests`：控制器权限码与种子按钮双向一致；
- `ArchTests`：无 `DateTime.Now`、模块只引用 Contracts、映射完整性、配置消费（不新增配置节）。

### 6.4 工作流与前端

- `WorkflowFormBillCodeTests`：`billCode` 可保存（`ruleCode` 为空）、发布时为空被拒、子表单内被拒、`props` 非法键被拒、`children` 被拒；
- `FormControlManifestTests`：清单开放类型与服务端白名单一致（自动覆盖新控件）；
- `BillCodeSegmentManifestTests`：`docs/contracts/bill-code-segments.json` 的 kind/字段白名单与 `BillCodeTemplate`、前端常量一致；
- 前端：`rule-schema.test.ts` 追加 `billCode` 用例；`segments-manifest.test.ts` 断言双端分段清单相等；`pnpm lint && pnpm typecheck && pnpm test:unit`。

### 6.5 手工验收

1. 新建日重置规则，发起两张表单，单号为 `前缀+日期+0001/0002`；次日发起回到 `0001`。
2. 并发 20 次发起（脚本/压测），单号无重复。
3. 客户端伪造 `applyNo` 提交，落库仍为服务端生成值。
4. 停用规则后发起，返回“已停用”中文提示。
5. 有流水的规则删除被拒；停用后列表可见。
6. 重置后取号从 `start` 开始，操作日志可查。
7. 办理环节修改单号不生效。

---

## 7. 实施顺序与依赖

| 顺序 | 任务 | 依赖 | 产出 |
| --- | --- | --- | --- |
| 1 | 原语验证：CAS 双键更新语义 + SQLite 语义 + MySQL 并发 | 无 | 结论写入本文 §3.6/§8 |
| 2 | Domain 值对象 + 聚合 + 单测 | POC | 模板校验/渲染可独立验证 |
| 3 | 表/映射/唯一索引/仓储/单测 | 2 | 计数器原子性可验证（Sqlite） |
| 4 | Contracts 端口 + Application 实现 + 组合根注册 | 3 | 模块可注入端口 |
| 5 | 后台 CRUD + 权限 + 种子 + 契约基线 | 4 | 规则可维护 |
| 6 | 表单控件（后端白名单/发布/发起/办理） | 5 | 主场景闭环 |
| 7 | 前端系统页 + 设计器 + 运行时 | 5、6 | 可视可用 |
| 8 | 业务模块试点 + 并发集成用例 + 全量门禁 | 6 | 交付 |

---

## 8. 风险与对策

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| MySQL `REPEATABLE READ` 下事务内冲突重读仍读快照 | 事务内 CAS 可能连续 5 次空转，抛“取号并发冲突，请重试” | 冲突上抛而非静默重号；调用方整单重试（新事务拿新快照）；单规则热点吞吐不足时 P3 评估号段预取 |
| 不同方言对 `UPDATE ... WHERE` 的影响 | 理论一致 | 只用标准 SQL 双键条件；并发正确性由 MySQL 集成用例锁定，SQLite 只验证语义 |
| 单规则热点写行 | 高并发下单号吞吐受限于计数器行 | 不持行锁，冲突快速失败；P3 号段预取（允许跳号换吞吐） |
| SQLite 并发语义弱 | 并发测试假绿 | 并发用例只在 MySQL 跑；Sqlite 只验证语义 |
| 表单白名单四处漂移（源头清单 / 前端副本 / 后端常量 / 运行期注册） | 控件不可用 | 双端清单相等断言 + 服务端清单测试 + 运行期注册用例 |
| 规则编码被改 | 表单引用失效、缓存键漂移 | 编码不可改；保存时拒绝 |
| 已发布表单冻结 | 规则变更影响未来单号 | 规则变更不归零；限制项 + 显式重置 |
| 规则被删除但表单仍引用 | 发起报错 | 删除仅限从未发号；建议停用；文案明确 |
| 编号超列宽 | 落库截断/报错 | 模板最坏长度 ≤64；代码生成列宽取 `MaxLength` |
| 时区配置非法 | 周期错位 | 保存时校验 IANA；运行期回退 `DisplayOptions` 并记 Warning |
| SQL Server/PostgreSQL/Oracle 无运行环境 | 并发行为未经真库验证 | 只用标准 SQL；MySQL 并发用例作为主证据，其余方言上线前补冒烟 |
| 已发布表单引用被删规则 | 发起失败 | 删除前扫描 `flow_form.form_content` 引用；仍失败时文案明确 |
| 子表逐行取号 | 号码不可回收 | v1 明确拒绝；P3 再评估 |

---

## 9. 待确认决策

| # | 决策 | 建议默认 | 影响 |
| --- | --- | --- | --- |
| 1 | 单号展示时机 | 提交后生成（无跳号） | 若需打开即显示，需增加预占接口并接受跳号 |
| 2 | 是否作为 `business_id` | 否 | 是则需唯一索引 + 禁止重置 + 长度约束 |
| 3 | 发号台账（`rule_id + code` 唯一索引） | P3 启用 | 唯一性最终兜底与排障 |
| 4 | 多作用域计数器 | 暂不做 | 需加 `scope_key` 与规则作用域配置 |
| 5 | 代码生成自动取号 | P3 | 需改 `/tool/gen` 配置与模板 |
| 6 | 编号总长上限 | 64 | 影响列宽与前端校验 |
| 7 | Excel 导入规则 | 不做 | 多段模板无法用扁平行表达；导入模板 JSON 易错，维护成本高于收益 |

---

## 10. 附录

### 10.1 DTO 形状

```csharp
public sealed class SysBillRuleBo
{
    public long? Id { get; set; }
    public string? RuleCode { get; set; }
    public string? RuleName { get; set; }
    public string? Category { get; set; }
    public List<BillCodeSegmentBo>? Segments { get; set; }
    public string? UniqueFlag { get; set; }
    public string? TimeZone { get; set; }
    public string? Status { get; set; }
    public int? Sort { get; set; }
    public string? Remark { get; set; }
    public int? Version { get; set; }
}

public sealed class BillCodeSegmentBo
{
    public string? Kind { get; set; }      // literal|date|field|serial|random|uuid
    public string? Value { get; set; }     // literal 内容
    public string? Format { get; set; }    // date 格式（白名单）
    public string? Variable { get; set; }  // field 变量名
    public int? MaxLength { get; set; }    // field 最大长度
    public string? Case { get; set; }      // field: keep|upper|lower
    public int? Width { get; set; }        // serial
    public long? Start { get; set; }       // serial
    public int? Step { get; set; }         // serial
    public string? Reset { get; set; }     // serial: none|daily|monthly|yearly
    public int? Length { get; set; }       // random 位数
    public string? Charset { get; set; }   // random: numeric|alnum
}
```

> `segments` 列存服务端规范化 JSON：字段名与 Bo 相同、空值不落库、段顺序固定。

### 10.2 验收清单

- [ ] 规则可新增/修改/启停/删除，编码不可改，`version` 冲突有提示。
- [ ] 模板非法组合在保存时被拒，文案定位到段序号。
- [ ] 首次取号为 `start`，同周期 `+step`，跨周期重置，超上限失败且不落库。
- [ ] MySQL 并发 50 次取号无重复（集成用例）。
- [ ] 表单发起：客户端伪造单号被覆盖；办理：单号不可改；`business_id` 仍为 `{formCode}-{雪花}`。
- [ ] 规则被停用/删除后，已发布表单发起返回 §3.7 的中文提示；删除前引用检查生效。
- [ ] 重置需权限、原因与审计；唯一规则禁止重置。
- [ ] 预览不消耗号（重复预览结果不变）。
- [ ] 双端分段清单与控件清单相等断言通过。
- [ ] `ArchTests / ContractTests / UnitTests / Modules.Workflow.Tests / 离线 IntegrationTests` 全绿；前端 `lint + typecheck + test:unit` 全绿。

### 10.3 P4 门禁记录（2026-11-24）

| 门禁 | 结果 |
| --- | --- |
| `dotnet build MudAdmin.slnx` | 0 error（既有 warning 未处理） |
| `ArchTests` | 71 通过 |
| `ContractTests`（普通模式） | 81 通过 |
| `UnitTests` | 898 通过（复审补充 8 例：update_time 显式写入 2、事务回滚 1、模板校验 3、生成器异常 2） |
| `Modules.Workflow.Tests` | 423 通过 |
| `Modules.Demo.Tests` | 23 通过 |
| `IntegrationTests`（AGENTS.md 离线过滤集） | 210 通过 |
| 前端 `typecheck` / `test:unit` | 通过（60 文件 / 443 用例） |
| 前端 `lint` | 本方案触及文件 0 error（复审修复 `bill-rule/index.ts` 联合类型排序 1 处）；仓库既有 36 个 error 不在本次范围 |

> `BillRuleConcurrencyTests` 属于在线集成用例，需 Docker 或 `MUDADMIN_TEST_MYSQL`，未包含在离线过滤集内；无环境时自动跳过。手工验收（§6.5）需可运行的 Api + MySQL + 前端环境，未在本轮执行。

#### 10.3.1 复审修复（2026-11-24 全链路验收）

- **缺陷**：`fsql.Update<T>().Set(...)` 逐列更新不触发 AuditAop，导致取号推进与规则编辑不刷新 `update_time`（计数器视图“最后发号时间”恒为空）。已在 `SysBillRuleRepository` / `SysBillRuleSequenceRepository` 注入 `TimeProvider` 并显式 `Set(a => a.UpdateTime, ...)`；`ResetAsync` 保持不写（重置不改变“最后发号时间”语义）。
- **加固**：`WorkflowFormBillCodes.EnsurePublishableAsync` 同时捕获 `DomainException` 与 `ServiceException`，规则被停用（ServiceException）时也能给出带字段名的中文发布拦截提示；日志改用 `[LoggerMessage]` 源生成。
- **测试补齐**：`BillRuleUpdateTimeSqliteTests`、`BillCodeSequenceTransactionSqliteTests` 新增；模板白名单/起值位数/十八位上限/大小写、生成器计数器缺失/连续五次冲突、`bill-rule`/`bill-rule-sequence`/`bill-code-preview` 黄金报文补入。
- **说明**：前端 prettier 漂移（含本功能新增的契约 JSON 等 36 文件）在功能提交时即存在，属仓库存量，本轮不扩大 diff。
