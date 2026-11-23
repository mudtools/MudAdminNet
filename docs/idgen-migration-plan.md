# 雪花 ID 组件迁移方案：Yitter.IdGenerator → IdGen

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

状态：已实施。本文是主键 ID 生成的研发要求基线，后续改动须遵守本文约束。

## 1. 背景与结论

原实现基于 Yitter.IdGenerator 1.0.15，审计发现以下缺陷（均已随本次迁移修复）：

| # | 缺陷 | 后果 |
| --- | --- | --- |
| 1 | 设置 `RUOYI_WORKER_ID` 后每次 `NextId()` 都新建生成器，序列号每次从 0 起算 | 同一毫秒内两次调用产生重复主键，多实例分段路径不可用 |
| 2 | `Initialize()` 不读环境变量而 `NextId()` 读；环境变量解析失败静默回退默认 workerId | 初始化与生成语义不一致；非法配置导致多实例撞段 |
| 3 | 环境变量路径硬编码 6 位 workerId，忽略 `workerIdBits` 参数；越界无校验 | 配置失真 |
| 4 | 主/从库每次 Build 重复初始化，重置全局生成器状态 | 同毫秒跨重置存在理论重复风险 |
| 5 | 主键回填 AOP 只覆盖 `Insert`，不覆盖 `InsertOrUpdate` | 潜伏缺口（当前无业务调用） |
| 6 | `SnowflakeId` 无专属单元测试；主键回填无显式断言 | 核心链路无回归保障 |

替换为 [IdGen](https://www.nuget.org/packages/IdGen) 3.0.7（MIT、netstandard2.0 零依赖）：线程安全单例、`DefaultTimeSource` 基于 Stopwatch 单调计数（时钟回拨不产生重复 ID）、位结构与纪元可定制、序列溢出策略可选。

## 2. ID 位结构（生产冻结，禁止变更）

```
| 1 bit 符号（恒 0） | 45 bit 时间戳(ms) | 6 bit workerId | 12 bit 序列 |
```

- **纪元：2020-01-01 00:00:00 UTC**（与原 Yitter 基准一致）。
- `IdStructure(45, 6, 12)`，`SequenceOverflowStrategy.SpinWait`（单 worker 4096 ID/ms）。
- workerId 段 0~63，默认 1 号实例；`RUOYI_WORKER_ID` 环境变量优先。
- 新 ID 量级（时间戳 <<18）高于全部存量 Yitter ID（时间戳 <<12）：**不与存量数据冲突、时间排序不回退**。
- 双跑期与 Java 端防冲突依赖纪元 + 位布局差异（Java MP 雪花为 2010 纪元、<<22 布局，量级不重叠）；workerId 分段仅在同布局内有效。更换纪元或位结构前必须重新评估双跑冲突。
- 出口保障不变：全局 JSON `long → string`（`LongToStringConverter`），前端禁止 `Number()` 转换雪花 ID。

## 3. 实现要求（Infrastructure/Persistence/SnowflakeId.cs）

1. **进程级单例**：`IdGenerator` 实例全进程缓存，禁止按调用新建。
2. **初始化幂等**：相同有效 workerId 重复 `Initialize()` 不重置序列状态；workerId 变化时整体替换生成器。
3. **环境变量一次性解析**：`RUOYI_WORKER_ID` 在 `Initialize()` 时解析并优先于入参；非法值或越界（≥ 2^workerIdBits）**立即抛异常**（中文文案），禁止静默回退。
4. `workerIdBits` 全程生效（时间戳固定 45 位，序列 = 18 − workerIdBits，三段合计 63 位）。
5. `NextId()` 未初始化时按默认参数懒初始化，保持与旧 Yitter 静态助手一致的容错。
6. 环境变量读取经 internal 委托接缝暴露给单元测试（`InternalsVisibleTo`），测试不得修改进程级真实环境变量（避免并行测试相互污染）。
7. Yitter 触点仅此一处；Domain 层禁依赖清单同步为 `IdGen`（ArchTests）。

## 4. 主键回填要求（AuditAop）

- `Insert` 与 `InsertOrUpdate` 均回填：long 主键且值为 0 时填充 `SnowflakeId.NextId()`；非零预设值（种子数据、发件箱显式赋值）一律保留。
- 非 long 主键不回填（当前全部实体为 long 主键，无自增列）。
- 发件箱 `DomainEventOutboxWriter` 继续显式赋值，与 AOP 不冲突。

## 5. 测试要求（RuoYi.UnitTests）

- `SnowflakeIdTests`：
  - 并发批量生成唯一性（含同毫秒高频路径）；
  - 单 worker 单调递增；
  - workerId 分段隔离（不同 workerId 的 ID 高位段不同，解码断言 `(id >> 12) & 63`）；
  - 环境变量优先、非法值/越界值抛异常（经接缝模拟）；
  - 幂等初始化不重置序列。
- `AuditAopPrimaryKeyTests`（Sqlite 离线）：
  - Insert 主键 0 → 自动回填非零雪花 ID；
  - 预设主键保留不覆盖；
  - InsertOrUpdate 主键 0 → 同样回填。

## 6. 涉及文件

- `backend/Directory.Packages.props`、`backend/src/RuoYi.Infrastructure/RuoYi.Infrastructure.csproj`（CPM 换包）
- `backend/src/RuoYi.Infrastructure/Persistence/SnowflakeId.cs`（重写）
- `backend/src/RuoYi.Infrastructure/Persistence/FreeSqlConfigurator.cs`（AuditAop 回填条件 + 注释）
- `backend/tests/RuoYi.ArchTests/DependencyTests.cs`（禁依赖清单）
- `backend/tests/RuoYi.UnitTests/SnowflakeIdTests.cs`、`AuditAopPrimaryKeyTests.cs`（新增）
- `docs/dotnet10-migration-plan.md`（组件表述同步）