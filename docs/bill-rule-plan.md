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
| D1 | 取号为读改写，无行锁/CAS | 并发重号 | 锁定读 + CAS 兜底（§3.5） |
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
| D12 | 无任何唯一性最终防线 | 重号只能靠业务表碰运气 | `unique_flag` 构造性唯一；台账唯一索引列为 P3 |
| D13 | 子表逐行取号，行删除后号码不可回收 | 跳号 | v1 禁止在子表单/分组内使用 |
| D14 | 代码生成与运行时两套取号语义 | 线上线下不一致 | 统一走 `IBillCodeGenerator` |

### 0.3 四条不可动摇的设计决策

1. **单一来源**：规则只有系统级一种（`sys_bill_rule`），消费方按 `rule_code` 引用；不存在表单内联规则。
2. **构造性唯一**：流水单调递增、超上限失败、配置变更不归零；`unique_flag=1` 的规则禁止重置。
3. **服务端所有**：单号只在服务端写命令中生成，前端只能预览；表单办理阶段不允许改号。
4. **可移植原子性**：只用“锁定读 + CAS”与标准 SQL，不依赖数据库序列、`RETURNING` 或 Redis 自增。

### 0.4 交付批次与人日

| 批次 | 内容 | 人日 |
| --- | --- | --- |
| P0 | 跨库取号原语 POC（5 Provider）+ 领域模型 + 表/映射 + 后台 CRUD + 单元测试 | 3.0 |
| P1 | 在线表单 `billCode` 控件（四处白名单/注册 + 设计器 + 运行时 + 服务端取号） | 3.0 |
| P2 | 计数器视图/重置/停用治理、Excel 导入导出、首个业务模块试点（`TestLeave`） | 2.0 |
| P3 | 发号台账（唯一索引兜底）、代码生成联动、多作用域/号段预取评估 | 2.0 |
| P4 | 全量门禁、手工验收、文档回填 | 1.0 |
| **合计** | | **11.0** |

P0 的 POC 是闸门：任一 Provider 的锁定读不可用，改为“按方言切换锁定语句 + CAS”，不改变上层设计；若 MySQL 无法保证串行，则终止本方案并回到“业务表唯一键 + 失败重试”。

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
| `unique_flag` | char(1) NOT NULL | '1' 要求平台保证唯一（必须有流水段，禁止随机段） |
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
| `serial` | `width`(1–18)、`start`(≥1)、`step`(≥1)、`reset`(`none/daily/monthly/yearly`) | 最多一段；`unique_flag=1` 必须有 |
| `random` | `length`(4–32)、`charset`(`numeric/alnum`) | `RandomNumberGenerator`；`unique_flag=1` 禁止 |
| `uuid` | 无 | `Guid.NewGuid().ToString("N")`（32 位） |

保存时服务端**反序列化为强类型并规范化后**再落库（未知键拒绝、字段顺序固定），不保存前端原始 JSON。

### 3.4 不变量与校验

| 编号 | 不变量 | 失败文案（示例） |
| --- | --- | --- |
| R1 | 段数 1–20；渲染最坏长度 ≤ 64 | 模板总长度不能超过 64 个字符 |
| R2 | 至少一个非 `literal` 段 | 模板至少需要一个动态段 |
| R3 | `serial` 最多一段；`start` 位数 ≤ `width` | 流水起始值位数不能超过流水位数 |
| R4 | `unique_flag=1` → 有 `serial`、无 `random` | 唯一规则必须包含流水段，且不能使用随机段 |
| R5 | `rule_code` 唯一、归一为大写、创建后不可修改 | 编码创建后不允许修改 |
| R6 | 已发号后禁止：改 `reset`、缩小 `width`、`unique_flag=1` 时重置 | 规则已产生流水号，不能修改重置周期 |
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
if (rule.Status != SystemConstants.Normal)
    throw new ServiceException($"编码规则[{rule.RuleName}]已停用");

var template = BillCodeTemplate.Parse(rule.SegmentsJson);      // 解析即校验
var now = clock.GetUtcNow();
var zone = rule.ResolveTimeZone(displayOptions.Value);          // 规则时区 → Display → UTC
var period = template.ResolvePeriod(now, zone);                // none="" / daily=yyyyMMdd / ...

if (!template.HasSerial)
    return template.Render(0, request.Variables, now, zone);   // UUID/随机/字段模板

for (var attempt = 1; attempt <= MaxAttempts; attempt++)        // MaxAttempts = 5
{
    // 锁定读：事务内为 FOR UPDATE（MySQL/PG/Oracle）；SQL Server 分支不追加锁提示（§4.5）；
    // 自动提交下不持锁，靠下面的 CAS 兜底。
    var state = await sequences.GetForUpdateAsync(rule.Id, ct)
        ?? throw new ServiceException($"编码规则[{rule.RuleName}]计数器缺失，请执行规则修复");

    var samePeriod = string.Equals(state.CurrentPeriod, period, StringComparison.Ordinal);
    var next = samePeriod
        ? checked(state.CurrentValue + template.Step)
        : template.Start;
    if (next > template.MaxSerial)
        throw new ServiceException(
            $"编码规则[{rule.RuleName}]流水号已达 {template.SerialWidth} 位上限，请扩展位数或重置流水");

    var affected = await sequences.TryAdvanceAsync(rule.Id, state.CurrentValue, state.CurrentPeriod,
        next, period, now.UtcDateTime, ct);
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
| 事务内（正常业务写） | `SELECT ... FOR UPDATE` 持有行锁到提交，取号串行；同一事务内取多个号按 `rule_id` 升序，避免交叉死锁 |
| 事务外（误用/脚本） | 自动提交下锁立即释放，`UPDATE ... WHERE current_value=@expected` 的 CAS 0 行触发重试；最多 5 次后抛 `ConcurrencyConflictException` |
| 业务失败 | 事务回滚，计数器回到旧值，**不消耗号**（无跳号） |
| 长事务 | 行锁持有时间 = 业务事务剩余时间；因此取号应在字段权限/联动之后、`ValidateData` 之前、业务写库之前；单规则吞吐不足时再评估号段预取（P3） |
| SQLite | 无行级锁语义，退化为库级锁；并发正确性用例只在 MySQL 集成测试中执行 |

为什么不是其他方案：

- **纯 CAS（无锁定读）**：MySQL 默认 `REPEATABLE READ` 下，冲突后的普通重读仍读事务快照，会持续 0 行直至超时。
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

若业务坚持“可读单号 = 业务主键”，必须同时满足：`unique_flag=1`、禁止重置、`business_id` 建唯一索引、规则长度 ≤64，并作为独立变更评审（P3）。

---

## 4. 分层实现

### 4.1 文件清单

| 层 | 文件 | 动作 |
| --- | --- | --- |
| Domain | `backend/framework/MudAdmin.Domain/System/SysBillRule.cs` | 新增聚合 |
| Domain | `backend/framework/MudAdmin.Domain/System/BillCodeTemplate.cs` | 新增值对象（解析/校验/渲染，纯函数） |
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
| Persistence | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/SysBillRuleSequenceRepository.cs` | 新增（锁定读 + CAS） |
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
| 前端 | `frontend/admin/src/api/system/bill-rule/{index.ts,model.ts}` | 新增 |
| 前端 | `frontend/admin/src/views/system/bill-rule/{index.vue,components/*}` | 新增 |
| 前端 | `frontend/admin/src/views/workflow/components/form-controls/bill-code-field.vue` + `index.ts` | 新增运行期控件 |
| 前端 | `frontend/admin/src/views/workflow/form/components/{designer-controls.ts,rule-schema.ts}` | 设计器 + 校验 |
| 测试 | `backend/tests/MudAdmin.UnitTests/BillCodeTemplateTests.cs`、`BillCodeGeneratorTests.cs` | 新增 |
| 测试 | `backend/tests/MudAdmin.IntegrationTests/BillRuleConcurrencyTests.cs` | 新增（MySQL） |
| 测试 | `backend/tests/MudAdmin.Modules.Workflow.Tests/WorkflowFormBillCodeTests.cs` | 新增 |
| 测试 | `frontend/admin/src/views/workflow/form/components/__tests__/rule-schema.test.ts` | 追加用例 |

### 4.2 Domain

```csharp
public sealed class SysBillRule : ConcurrencyEntity, IAggregateRoot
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
        string segmentsJson, string? uniqueFlag, string? timeZone, string? status, int sort, string? remark);

    public void UpdateDetails(string? name, string? category, string segmentsJson, string? uniqueFlag,
        string? timeZone, string? status, int sort, string? remark);   // 编码不可改；不变量在此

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
    IReadOnlyDictionary<string, string?>? Variables = null,
    string? BusinessType = null,
    string? BusinessId = null);

public sealed record BillCodeResult(string Code, string RuleCode, string Period,
    long Serial, DateTimeOffset IssuedAtUtc);

public sealed record BillCodePreview(string Code, string RuleCode, string Period,
    long? Serial, IReadOnlyList<string> MissingVariables);
```

`BusinessType/BusinessId` 本期只透传、不落库，为 P3 发号台账预留。

### 4.4 Application

命令（除预览外均 `ITransactionalCommand`）：

| 命令 | 行为 |
| --- | --- |
| `AddSysBillRuleCommand` | 编码唯一 + 归一 -> 聚合工厂（解析/校验模板）-> 保存 -> 同事务创建计数器（有流水段时） |
| `UpdateSysBillRuleCommand` | 强 CAS（`MarkExpectedVersion`）-> 编码不可改 -> 已发号限制项 -> 保存 |
| `ChangeSysBillRuleStatusCommand` | 强 CAS -> 启停（停用后取号失败） |
| `DeleteSysBillRuleCommand` | 有流水段且已发号 -> 拒绝；否则逻辑删除并删除计数器 |
| `ResetSysBillRuleSequenceCommand` | 需 `system:billRule:reset`；`unique_flag=1` 拒绝；置 `current_value = start - step`、`current_period = ""`，写操作日志 |
| `PreviewSysBillRuleCommand` | 调 `IBillCodeGenerator.PreviewAsync`（非事务） |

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
    Task<SysBillRuleSequence?> GetAsync(long ruleId, CancellationToken ct = default);

    /// <summary>锁定读（FOR UPDATE）；行不存在返回 null</summary>
    Task<SysBillRuleSequence?> GetForUpdateAsync(long ruleId, CancellationToken ct = default);

    /// <summary>CAS：仅当 current_value/current_period 与期望一致时更新，返回影响行数</summary>
    Task<int> TryAdvanceAsync(long ruleId, long expectedValue, string expectedPeriod,
        long nextValue, string nextPeriod, DateTime nowUtc, CancellationToken ct = default);

    Task AddAsync(SysBillRuleSequence sequence, CancellationToken ct = default);
    Task<int> ResetAsync(long ruleId, long value, CancellationToken ct = default);
    Task<int> DeleteAsync(long ruleId, CancellationToken ct = default);
}
```

`TryAdvanceAsync` 实现要点：`fsql.Update<SysBillRuleSequence>()` 显式 `Set` 两列 + `update_time`，`Where(a => a.RuleId == ruleId && a.CurrentValue == expectedValue && a.CurrentPeriod == expectedPeriod)`，**不要**用实体整体更新（避免误改审计列）。

方言差异：MySQL/PostgreSQL/Oracle 追加 `FOR UPDATE`；SQL Server 不追加锁提示（改为纯 CAS，README 级注释说明依赖 READ COMMITTED）；SQLite 由 `ISelect.ForUpdate()` 自然退化。分支集中在 `GetForUpdateAsync` 一处，不向上泄漏。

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
| DELETE | `/system/billRule/{ids}` | `system:billRule:remove` | 逗号分隔；已发号拒绝 |
| POST | `/system/billRule/preview` | `system:billRule:query` | 试算，不消耗 |
| GET | `/system/billRule/{id:long}/sequence` | `system:billRule:query` | 计数器视图 |
| PUT | `/system/billRule/resetSequence` | `system:billRule:reset` | 显式重置（原因必填） |
| POST | `/system/billRule/export` | `system:billRule:export` | P2 |
| POST | `/system/billRule/import` | `system:billRule:import` | P2 |

约定：

- 业务 GET 也必须动作级 `[OperLog(..., BusinessType.Other, Action = "...")]`；
- 控制器只做绑定与转发，校验/唯一性/状态在 Application/Domain；
- 不提供任何“取号”端点。

### 4.7 种子数据

| 项 | 值 | 说明 |
| --- | --- | --- |
| 菜单 ID | `1761400000000000135` | 系统管理下，排序 14，`C`，`bill-rule`，组件 `system/bill-rule/index`，权限 `system:billRule:list` |
| 按钮 ID | `1066`–`1072` | 查询/新增/修改/删除/导出/重置/导入 |
| 字典类型 ID | `1761600000000000013` | `bill_rule_category`（单据规则分类） |
| 字典数据 | 追加到 `DictData` 末尾 | 业务单据 / 表单 / 系统编码（避免插入中部导致既有字典数据 ID 重排） |

> ID 已按当前 `InstallSeedData` 内容核对未占用；实施时仍以文件实际为准。新增后必须同步 `SeedPermissionCoverageTests` 与 `ContractTests` 权限目录。

### 4.8 前端系统页

- `src/api/system/bill-rule/index.ts`：`billRuleList / billRuleInfo / billRuleAdd / billRuleUpdate / billRuleChangeStatus / billRuleRemove / billRuleOptions / billRulePreview / billRuleSequence / billRuleResetSequence`，统一走 `alovaInstance`。
- `src/views/system/bill-rule/index.vue`：列表（名称/编码/分类/示例/当前流水/状态/修改时间）、搜索、启停、删除。
- `components/rule-editor.vue`：基础信息 + 分段构建器 + 校验提示；`version` 随详情回传。
- `components/segment-editor.vue`：sortablejs 拖拽排序（项目已依赖）；按 `kind` 切换字段；前端做形状校验，最终以服务端为准。
- `components/preview-panel.vue`：编辑变更后防抖调用预览接口；字段段支持填写示例值，缺失时展示占位。
- `components/sequence-panel.vue`：当前周期/当前值/最后发号时间；重置需二次确认 + 原因。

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

- `props` 仅允许 `ruleCode`、`placeholder`、`disabled`（与 `upload` 的受控属性同等对待）；
- `ruleCode` 在**保存草稿时允许为空**（保持清单“最小规则可保存”用例通过），**发布时**必须非空且 `EnsureUsableAsync` 通过；
- 禁止出现在 `group`/`subForm` 的 `props.rule` 内（服务端在 `ValidateNodes` 下钻时拒绝）；
- `TypeMatches` 增加 `"billCode" => string`；
- `ExtractFields` 结果新增 `ServerOwned`（`billCode` 为 true），字段权限面板据此禁止配置，服务端也无视其 `editable` 配置。

服务端流程：

| 入口 | 行为 |
| --- | --- |
| `PublishFlowFormCommand` | `ValidateSchema` 后对每个 `billCode` 字段调 `EnsureUsableAsync` |
| `StartOnlineFormFlowCommand` | 字段权限 -> 声明式联动 -> **取号填充** -> `ValidateData` -> 附件校验 -> 引擎发起 |
| `ExecuteFlowFormCommand` | 字段权限 -> 声明式联动 -> **强制沿用历史单号** -> `ValidateData`；历史缺失时补生成一次并记 Warning |

填充实现要求：

- 取号前 `formData.Remove(field)`，丢弃客户端值；
- 被声明式联动/字段权限隐藏的 `billCode` 字段**不取号**（避免空耗号）；
- 变量只取标量（字符串/数字/布尔/日期字符串）；数组/对象视为缺失；
- 生成结果写回 `formData`，随实例变量与 `flow_form_data.data` 落库；
- 取号在事务内、字段权限与联动之后、`ValidateData` 之前，并尽量靠近引擎写库以缩短计数器行锁持有时间。

运行期渲染：

- `form-controls/bill-code-field.vue`：禁用态 `Input`，占位“提交后自动生成”；不请求、不可编辑；
- `form-controls/index.ts` 注册 `billCode`；`designer-controls.ts` 增加拖拽项与“规则选择器”属性面板（弹窗调 `/system/billRule/options`，预览调 `/preview`）；
- 详情/打印直接展示 `formData` 中的值。

### 4.10 业务模块与代码生成

业务模块（只能引用 Contracts）：

```csharp
var code = await billCodes.NextAsync(new BillCodeRequest(
    "LEAVE_APPLY",
    new Dictionary<string, string?> { ["deptCode"] = deptCode },
    "test_leave"));
```

- 首个试点：`TestLeave.ApplyCode`（替换毫秒时间戳），验证“模块 -> Contracts -> 系统域”的完整链路。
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
2. `unique_flag=1` 直接拒绝（唯一规则只能新建）；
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

### 6.2 集成（`tests/MudAdmin.IntegrationTests`，MySQL）

- `BillRuleConcurrencyTests`：50 个并发 `NextAsync` 结果全部不重复、连续；跨周期并发（时钟跨越日界）不重号；
- 规则 CRUD + 计数器同事务创建；删除已发号规则被拒；重置后再次取号从 `start` 开始；
- 环境变量 `MUDADMIN_TEST_MYSQL` 缺失时跳过，与现有集成用例一致。

### 6.3 契约与架构

- `ContractTests`：OpenAPI 基线、黄金报文（列表/详情/预览/错误体）、权限目录；
- `SeedPermissionCoverageTests`：控制器权限码与种子按钮双向一致；
- `ArchTests`：无 `DateTime.Now`、模块只引用 Contracts、映射完整性、配置消费（不新增配置节）。

### 6.4 工作流与前端

- `WorkflowFormBillCodeTests`：`billCode` 可保存（`ruleCode` 为空）、发布时为空被拒、子表单内被拒、`props` 非法键被拒；
- `FormControlManifestTests`：清单开放类型与服务端白名单一致（自动覆盖新控件）；
- 前端：`rule-schema.test.ts` 追加 `billCode` 用例；`pnpm lint && pnpm typecheck && pnpm test:unit`。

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
| 1 | POC：`ForUpdate` + CAS 在 5 Provider 的 SQL 与行为 | 无 | 结论写入本文 §3.6，必要时切换方言分支 |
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
| MySQL `REPEATABLE READ` 下普通重读读快照 | CAS 空转 | 锁定读优先；POC 覆盖；必要时事务内显式 `FOR UPDATE` 语句 |
| SQL Server 无 `FOR UPDATE` 语法 | 锁定读失效 | 依赖 CAS（READ COMMITTED 可读到最新值）；Provider 差异在 POC 固化 |
| 长事务持锁 | 单规则吞吐下降 | 取号后置；文档标注；P3 号段预取（允许跳号换吞吐） |
| SQLite 并发语义弱 | 并发测试假绿 | 并发用例只在 MySQL 跑；Sqlite 只验证语义 |
| 表单白名单四处漂移（源头清单 / 前端副本 / 后端常量 / 运行期注册） | 控件不可用 | 双端清单相等断言 + 服务端清单测试 + 运行期注册用例 |
| 规则编码被改 | 表单引用失效、缓存键漂移 | 编码不可改；保存时拒绝 |
| 已发布表单冻结 | 规则变更影响未来单号 | 规则变更不归零；限制项 + 显式重置 |
| 规则被删除但表单仍引用 | 发起报错 | 删除仅限从未发号；建议停用；文案明确 |
| 编号超列宽 | 落库截断/报错 | 模板最坏长度 ≤64；代码生成列宽取 `MaxLength` |
| 时区配置非法 | 周期错位 | 保存时校验 IANA；运行期回退 `DisplayOptions` 并记 Warning |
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
    public string? Value { get; set; }     // literal 内容 / date 格式 / field 变量名
    public int? Width { get; set; }        // serial
    public long? Start { get; set; }       // serial
    public int? Step { get; set; }         // serial
    public string? Reset { get; set; }     // none|daily|monthly|yearly
    public int? Length { get; set; }       // random 位数 / field 最大长度
    public string? Charset { get; set; }   // numeric|alnum
    public string? Case { get; set; }      // keep|upper|lower
}
```

### 10.2 验收清单

- [ ] 规则可新增/修改/启停/删除，编码不可改，`version` 冲突有提示。
- [ ] 模板非法组合在保存时被拒，文案定位到段序号。
- [ ] 首次取号为 `start`，同周期 `+step`，跨周期重置，超上限失败且不落库。
- [ ] MySQL 并发 50 次取号无重复（集成用例）。
- [ ] 表单发起：客户端伪造单号被覆盖；办理：单号不可改。
- [ ] 规则停用/删除后，发起行为与文案符合 §3.7。
- [ ] 重置需权限、原因与审计；唯一规则禁止重置。
- [ ] `ArchTests / ContractTests / UnitTests / Modules.Workflow.Tests / 离线 IntegrationTests` 全绿；前端 `lint + typecheck + test:unit` 全绿。
