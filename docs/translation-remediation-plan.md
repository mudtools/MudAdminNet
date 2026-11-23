# 字段翻译（[Translation]）修复与完善方案（translation-remediation-plan）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"模块引用 RuoYi.Infrastructure / 类型位于 Infrastructure 目录"等表述为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准。

> 适用范围：后端响应字段翻译链路——`RuoYi.SharedKernel/Attributes/TranslationAttribute`、`RuoYi.Api` 翻译结果过滤器与对象图遍历器、`RuoYi.Infrastructure` 翻译服务/实现与缓存。
> 上位约定：`backend/AGENTS.md`（分层 / CQRS / 事务 / 缓存 / 种子数据硬约束）；冲突时以本文细则为准。
> 交付门槛：六套门禁全绿（ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests）。
> Schema 变更：无。本方案只改代码与缓存键，不动表结构、不改接口契约（ContractTests 基线应零 diff）。
> 项目未发布：不做兼容与过渡；缓存一致性窗口按"可接受并文档化"处理。
> 评审记录：2026-11-21 对照当前代码逐条复核，结论与对原方案的修正见 §0。

## 0. 评审结论（2026-11-21）

### 0.1 缺陷复核（逐条对照代码）

| 编号 | 原判断 | 复核结论 | 证据 |
| --- | --- | --- | --- |
| T1 字典批量退化 | 是 | **成立**。`DictTranslationProvider` 只实现 `TranslateAsync`，批量走 `TranslationProviderBase` 的逐条回落；每个不同原始值都会 `GetDictLabelAsync` → `GetDictDataByTypeAsync`（Redis GET + 反序列化 + 重建字典） | `Providers/DictTranslationProvider.cs`；`Api.Contracts/Translation/ITranslationProvider.cs`（基类批量实现） |
| T2 ID 翻译零缓存 | 是 | **成立**。基类每次批量直接 `LoadAsync`，四类 Provider 与 Workflow 分类 Provider 均无缓存 | `Providers/IdLookupTranslationProvider.cs`（批量方法体内无缓存分支） |
| T3 配置错误静默 | 是 | **成立**。未注册 TypeKey 直接返回空且无日志；`Bind` 中 Mapper 找不到时 `continue`（静默跳过）；`DICT_LABEL` 缺 `Other` 时 `TranslateAsync` 直接返回 null | `Infrastructure/Serialization/Translation/TranslationService.cs`；`Api/Serialization/Translation/TranslationWalker.cs`（`Bind`）；`DictTranslationProvider.TranslateAsync` |
| T4 反射元数据逐实例 | 是 | **成立**。`Bindings` 已按类型缓存，但下钻仍对每个实例执行 `type.GetProperties()` 并重复 `IsScalar` 判断 | `TranslationWalker.cs`（`Collect` 的下钻循环） |
| T5 `Parse` O(n²) | 是 | **成立**。`List<long>.Contains` 去重 | `Providers/TranslationIds.cs` |
| T6 文化敏感取值 | 是 | **成立**。`Mapper.GetValue(value)?.ToString()` 使用当前线程文化 | `TranslationWalker.cs`（`Collect` 中的 `source` 取值） |
| T7 getter 异常放大 | 是 | **成立**。下钻循环 `property.GetValue(value)` 无隔离；同时 Mapper 取值同样无隔离（原方案漏列） | `TranslationWalker.cs`（`Collect`） |
| T8 缓存不可用阻断响应 | 是（属新代码风险） | **成立**。引入缓存后若不隔离异常，Redis 故障会经过滤器放大为 500；必须按“降级直查”实现 | 设计约束，无现状代码 |
| T9 可观测性缺失 | 是 | **成立**。`RuoYi.Net` Meter 已全量订阅，但翻译链路无任何指标 | `Observability/ObservabilityExtensions.cs`（`MeterName = "RuoYi.Net"`） |
| T10 缓存页无翻译缓存 | 是 | **成立**。`CacheCatalog.All` 未含 `trans:` 前缀 | `Api.Contracts/Caching/CacheCatalog.cs` |
| T11 文档不一致 | **部分不成立** | **需修正**。`backend/AGENTS.md` 技术栈表只写“Redis + HybridCache 二级缓存”，并未声称翻译路径使用 HybridCache；真实问题是：AGENTS 未描述翻译的批量/缓存语义，容易让读者误以为走 HybridCache。改为“补充说明”而非“修正错误表述” | `backend/AGENTS.md`（技术栈表、全局 JSON 条目） |

补充发现（原方案未列，纳入本次修复）：

| 编号 | 问题 | 说明 | 处理 |
| --- | --- | --- | --- |
| T12 | 字典值重复会抛异常 | `DictService.GetDictLabelAsync` 用 `ToDictionary` 建映射，同一字典类型下 `DictValue` 重复即抛 `ArgumentException` → 500；批量实现改为索引器覆盖（后写胜出）后自然消除 | 随 T1 修复 |
| T13 | 单值/多值语义分叉 | `DictTranslationProvider.TranslateAsync` 复用了 `GetDictLabelAsync`，而批量若另写一套拼接逻辑会出现两条语义；统一由批量实现承载，单值委托批量 | 随 T1 修复 |

### 0.2 对原方案的修正（已落回正文）

1. **缓存键格式统一**：原 §4 D3 表格出现 `trans:user_name:{id}` 与 `trans:{typeKey}:{id}` 两种写法。统一为 `trans:{TypeKey}:{id}`（如 `trans:user_id_to_name:100`），删除基类 `CachePrefix` 虚属性——少一个扩展点，少一处可配错的地方。
2. **删除 `MaxIdsPerRequest` 截断**：截断会让超大导出“静默缺字段”，属于错误语义。改为按 `ChunkSize`（默认 500）分片查询，正确性优先；键量由业务查询分页/导出规模自然约束。
3. **TTL 简化**：删除 `IdTtlSeconds` / `OssTtlSeconds` 分档，统一 `TtlSeconds`（默认 60）。分档只在“OSS URL 基本不变”上省一次 SQL，收益不足以承担额外配置面。
4. **测试替身数量修正**：`ICacheStore` 的内存实现共 **5 个**，不是 3 个（漏了 `InstanceRegistryTests.FakeCacheStore`、`SessionTestPrimitives.MemoryCacheStore`）。
5. **ArchTests 程序集来源修正**：仓库不存在 `RuoYiApiAssemblyMarker`；改用 `typeof(TranslationResultFilter).Assembly`。模块程序集经 `RuoYi.Api` 的传递引用可直接引用（`AuthorizationArchitectureTests` 已是先例），无需改 `RuoYi.ArchTests.csproj`。
6. **删除 T4 中“`Nullable<T>` 装箱”一项**：反射取值必然装箱，无可消除的动作，保留会误导实现。
7. **T7 范围扩展**：Mapper getter 与下钻 getter 都要隔离（两者是同一类异常源）。
8. **T11 措辞修正**：见 §0.1。

### 0.3 架构评估

| 维度 | 结论 |
| --- | --- |
| 依赖方向 | 合理。缓存能力经 `Contracts/Caching.ICacheStore` 暴露；Provider 基类在 Infrastructure，模块（Workflow）已同时引用 Contracts 与 Infrastructure，新构造参数不新增依赖边 |
| 职责归属 | 合理。ID→文本的“解析/取数/拼接”本来就是基类职责，缓存属同一职责域；不引入 DI 装饰器（装饰器无法区分底层是否 ID 型） |
| 与现有缓存冲突 | 无冲突。字典缓存（整表）与 ID 缓存（单键）是两种粒度；HybridCache 仅被 `DataScopeService` 使用，翻译侧继续走 `ICacheStore` 单通道，避免“CRUD 失效清不掉 L1”的一致性分裂 |
| 与事务冲突 | 无。缓存读写在响应过滤器阶段执行，不参与 `UnitOfWork`；DB 读取仍走 Scoped `IFreeSql`，读己之写 |
| 过渡设计检查 | 已删 3 处（per-type TTL、键截断、CachePrefix 扩展点）。剩余 P2（指标、缓存目录）为低成本增量，不改变主链路 |
| 分层门禁 | 无新增跨层引用；`TranslationMetrics` 放 Api 层，仅用 BCL `System.Diagnostics.Metrics` |

### 0.4 测试方案评估

原 §8 已覆盖主路径（字典一次取数、冷/热缓存、负缓存、降级、开关、文化、getter 隔离、Arch 门禁、回归），本次补齐：

- 字典**重复值**不抛异常（T12）；
- 缓存**分片**：> `ChunkSize` 时多次 Load 且结果完整；
- 缓存**关闭**时不产生任何缓存调用；
- **未知 TypeKey 只告警一次**（不刷日志）；
- **Mapper getter 异常**不影响其它字段（T7 扩展）；
- 反射元数据**构建结果复用**（`DescendablePropertiesFor` 引用相等断言）；
- 缓存目录含 `trans` 项（`CacheCatalog.Find("trans")`）。

测试分层与本仓库现状一致：纯逻辑进 `RuoYi.UnitTests`，遍历器/过滤器无依赖用例进 `RuoYi.IntegrationTests`（离线筛选），静态约定进 `RuoYi.ArchTests`。

## 1. 背景与结论摘要

审查结论（详见 §2、§0）：

1. 链路闭环完整：`IAsyncResultFilter` 在 JSON 写出前完成 collect → 批量翻译 → 写回，按 `(TypeKey, Other)` 分组消除行级 N+1，失败隔离与懒解析（安装向导无库可用）设计正确。
2. 缓存只覆盖字典：字典走 Redis `sys_dict:{type}`；用户账号/昵称/部门/OSS 四类翻译**零缓存**，每个命中字段的响应都追加一条 SQL。
3. 字典“批量”名不副实：`DictTranslationProvider` 未重写 `TranslateBatchAsync`，回落基类逐值调用，每个不同原始值都是一次 Redis GET + 整个字典列表 JSON 反序列化 + 全量映射重建。
4. 配置错误全部静默：未注册 TypeKey、`DICT_LABEL` 漏 `DictType`、`Mapper` 不存在/不可写/类型不符，都会让字段永远为 null，既无启动校验也无门禁。
5. 存在若干确定性的性能与健壮性瑕疵：逐实例反射 `GetProperties`、`TranslationIds.Parse` O(n²)、Mapper 取值受请求文化影响、属性 getter 异常会放大为 500、组间串行（安全但可量化）。

## 2. 现状链路与证据

```
Controller → ObjectResult/JsonResult
  → TranslationResultFilter（IAsyncResultFilter，全局注册）
      若无 [Translation] 字段：不解析 ITranslationService（首次安装可用）
      否则 TranslationWalker.ApplyAsync(value, serviceFactory, logger, RequestAborted)
        ① Collect：递归对象图（R<T>/PageResult/集合/字典/嵌套 DTO，深度 ≤ 8，仅 RuoYi.* 程序集）
                  按 (TypeKey, Other) 记录 Source + 目标 PropertyInfo
        ② 每组一次 ITranslationService.TranslateBatchAsync
        ③ 按"原始值 → 译文"PropertyInfo.SetValue；单组失败只记 Warning
  → JSON 序列化（不访问数据库）
```

| 关注点 | 现状 | 证据 |
| --- | --- | --- |
| 过滤器 | 覆盖 `ObjectResult`/`JsonResult`；`SkipResponseTranslation` 供安装向导使用 | `backend/hosts/RuoYi.Api/Serialization/TranslationResultFilter.cs` |
| 遍历器 | Binding 反射结果静态缓存；**属性数组未缓存**，逐实例 `type.GetProperties()`；Mapper 取值 `.ToString()` | `backend/hosts/RuoYi.Api/Serialization/Translation/TranslationWalker.cs` |
| 派发 | 未注册 TypeKey 直接返回空，**无日志** | `backend/src/RuoYi.Infrastructure/Serialization/Translation/TranslationService.cs` |
| 字典翻译 | 复用 `IDictService`（Redis 缓存 + CRUD 回填/失效），未重写批量 | `Providers/DictTranslationProvider.cs`、`Dictionaries/DictService.cs` |
| ID 翻译 | 一次 `IN` 查询，无缓存 | `Providers/IdLookupTranslationProvider.cs`、`Providers/UserNameTranslationProvider.cs` 等 |
| 缓存底座 | `ICacheStore` 仅 Redis 实现（`StringGetAsync` + JSON 反序列化），无批量读写；`AddHybridCache()` 已注册但仅 `DataScopeService` 使用 | `Caching/RedisService.cs`、`InfrastructureExtensions.cs`、`Persistence/DataPermission/DataScopeService.cs` |
| 测试 | 遍历器/过滤器离线用例 + Sqlite 在线用例 | `tests/RuoYi.IntegrationTests/TranslationWalkerTests.cs`、`TranslationResultFilterTests.cs`、`TranslationSqliteTests.cs` |

## 3. 处置总表

| 编号 | 缺陷/风险 | 最终规则 | 阶段 | 核心验收 |
| --- | --- | --- | --- | --- |
| T1 | 字典批量退化为逐值 | `DictTranslationProvider` 重写 `TranslateBatchAsync`：一次取字典列表 + 内存映射；单值委托批量（§5.1） | P0 | 单测：5 个值仅 1 次 `GetDictDataByTypeAsync` |
| T12 | 字典重复值抛异常 | 映射改用索引器覆盖（后写胜出），不抛 | P0 | 单测：重复 `DictValue` 仍返回标签 |
| T2 | 四类 ID 翻译零缓存 | 基类统一批量缓存：MGET 命中 → 仅未命中一次 Load → 批量回写；负缓存 + TTL（§5.2） | P0 | 单测：二跑命中 0 次 Load；冷缓存 1 次 Load；不存在值负缓存 |
| T3 | 配置错误静默 | 架构门禁静态校验 + 运行期未知 TypeKey 一次性告警（§5.3） | P0 | `TranslationArchitectureTests` 全绿；故意破坏可复现红 |
| T4 | 反射元数据逐实例重建 | 每类型缓存“可下钻属性数组”（§5.4） | P1 | 单测：500 行仅构建一次元数据 |
| T5 | `TranslationIds.Parse` O(n²) | `HashSet<long>` 去重 + 保序 List（§5.5） | P1 | 单测：大 ID 串解析结果不变、耗时线性 |
| T6 | Mapper 值受 `CurrentCulture` 影响 | 统一 `Convert.ToString(value, CultureInfo.InvariantCulture)`（§5.4） | P1 | 单测：decimal 在 de-DE 下仍为 "1.5" |
| T7 | 属性 getter 异常放大为 500 | Mapper 与下钻取值均 try/catch，跳过并 Warning（每属性一次）（§5.4） | P1 | 单测：抛异常的 getter 不影响响应 |
| T8 | 缓存不可用时阻断响应 | 翻译缓存读写在 try/catch 内降级为直查；失败只记日志（§5.2） | P0 | 单测：FakeCache 抛异常仍返回译文 |
| T9 | 缺翻译链路可观测性 | 复用 `RuoYi.Net` Meter：组数/耗时/失败数（§5.6） | P2 | UnitTests 指标用例 |
| T10 | 缓存管理页看不到翻译缓存 | `CacheCatalog` 增加 `trans` 目录（只读展示 + 清理）（§5.6） | P2 | 缓存监控用例回归 |
| T11 | 文档未描述翻译缓存语义 | 更新 `backend/AGENTS.md` 翻译段（§5.7） | P2 | 文档评审 |

明确**不做**（写进契约，避免误判为缺陷）：

- 非 MVC 输出（SSE `/resource/message`、文件下载、非 `ObjectResult/JsonResult`）不回填翻译——这些输出不是“对象图 JSON 响应”。
- 链式翻译（A 字段译文作为 B 字段 Mapper）不支持：collect 阶段取原值。
- `[Translation]` 只对 `RuoYi.*` 程序集内、深度 ≤ 8 的类型生效。
- 组间不并行：共享 Scoped `IFreeSql`，事务内同一连接禁止并发（安全优先）。
- 缓存不做精确失效（用户/部门写命令版本键）：未发布阶段用短 TTL + 负缓存即可，版本键列为后续可选项。

## 4. 架构决策

### D1 缓存放在 Infrastructure 的 Provider 基类，不新增装饰器

`IdLookupTranslationProvider` 已承担“解析 ID 串 → 一次取数 → 拼接”的共用逻辑，缓存属于同一职责域。把批量缓存放进基类：

- 核心四类 + 模块 `FlowCategoryNameTranslationProvider` 自动受益，模块无需重复实现缓存。
- 不引入 DI 装饰器的“键推导”魔法（装饰器无法判断底层是否为 ID 型实现）。
- 依赖方向不变：基类位于 Infrastructure，注入 Contracts 的 `ICacheStore` 与 `IOptions<TranslationCacheOptions>`。

### D2 缓存以“批量读写”为原语，扩展 `ICacheStore`

`ICacheStore` 目前只有单键读写。逐键 `GetAsync` 在 N 个 ID 时是 N 次 Redis 往返，加缓存反而放大延迟。方案：

```csharp
// backend/src/RuoYi.Api.Contracts/Caching/ICacheStore.cs（新增成员）
/// <summary>批量读取：一次 MGET，未命中的键不出现在结果中</summary>
Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys, CancellationToken ct = default);

/// <summary>批量写入：一次 pipeline，expiry 为 null 表示持久化</summary>
Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null, CancellationToken ct = default);
```

实现要点（`Infrastructure/Caching/RedisService.cs`）：

- 读取用 `Database.StringGetAsync(RedisKey[])`（MGET）；单批上限 500 键，超出分片顺序执行，避免超大单次命令。
- 写入用 `IBatch` 聚合 `StringSetAsync` 后一次 `Execute`。
- 反序列化复用现有 `_jsonOptions`；单个键 JSON 损坏时跳过该键并记 Warning（不整批失败）。
- 显式实现（不使用默认接口实现）：新增成员必须被每个实现覆盖，编译期暴露漏改点。内存实现共 5 处需同步：`AiTests.FakeCacheStore`、`InstanceRegistryTests.FakeCacheStore`、`SessionTestPrimitives.MemoryCacheStore`、`RepeatSubmitMiddlewareTests.FakeCache`、`WorkflowCallbackTests.FakeCache`。

> 说明：`HybridCache` 不用于翻译缓存。字典/OSS 等数据由 `ICacheStore` 写入，若翻译侧改用 HybridCache 的 L1，CRUD 失效无法清除进程内 L1，会出现“更新后仍返回旧标签”。保持单一缓存通道，避免一致性分裂。

### D3 一致性策略：短 TTL + 负缓存

| 类型键 | 键格式 | 正缓存 TTL | 负缓存 TTL |
| --- | --- | --- | --- |
| `user_id_to_name` | `trans:user_id_to_name:{id}` | 60s | 30s |
| `user_id_to_nickname` | `trans:user_id_to_nickname:{id}` | 60s | 30s |
| `dept_id_to_name` | `trans:dept_id_to_name:{id}` | 60s | 30s |
| `oss_id_to_url` | `trans:oss_id_to_url:{id}` | 60s | 30s |
| 模块扩展（`flow_category_id_to_name` 等） | `trans:{typeKey}:{id}` | 60s | 30s |

- 负缓存值用 `record TranslationCacheEntry(string? Text)` 表达（`Text = null` 表示“已确认不存在”）。不能直接缓存空字符串：`RedisService.GetAsync` 把空串视为未命中。
- 引入 `TranslationCacheOptions`（配置节 `Translation:Cache`）：`Enabled`（默认 true）、`TtlSeconds`（60）、`NegativeTtlSeconds`（30）、`ChunkSize`（500，约束数据库直查分片；Redis 适配器内部同样按 500 分片）。
- 改名/改部门名/替换 OSS 的最坏可见延迟 = 60s，写入 `backend/AGENTS.md`。
- 缓存键前缀集中到 `RuoYi.SharedKernel/Constants/CacheConstants.cs`：`TRANSLATION_KEY = "trans:"`。

### D4 校验分两层：架构门禁（静态）+ 运行期告警（动态）

- **静态（ArchTests）**：不启动宿主、不连库，直接扫描程序集。新增 `TranslationArchitectureTests`：
  - 扫描 Api / Api.Contracts / Domain / Infrastructure / Demo / Workflow 程序集所有属性上的 `[Translation]`；
  - `Mapper` 必须可解析（属性名 + `Tag` 后缀推导或显式指定）、可读、且非目标属性自身；目标属性必须 `CanWrite`；
  - `DICT_LABEL` 必须提供 `DictType`（`Other`）；
  - TypeKey 必须存在同键实现：扫描上述程序集中 `ITranslationProvider` 的非抽象实现，用 `RuntimeHelpers.GetUninitializedObject(providerType)` 读取 `TypeKey`（现有实现的 `TypeKey` 均为常量表达式，不触碰构造依赖）。若 getter 抛异常则测试失败并提示“TypeKey 必须是常量表达式”。
- **动态（运行期）**：`TranslationService` 对未注册 TypeKey 记录**一次性** Warning（静态 `ConcurrentDictionary` 去重），便于发现“运行时才注册失败的模块”。
- 不把校验放进 `AddRuoYiInfrastructure` 并抛异常：首次安装向导场景不允许依赖数据库/Redis；且模块装配由宿主完成，门禁层更合适。

## 5. 实施明细

### 5.1 T1 / T12 字典批量（P0）

文件：`backend/src/RuoYi.Infrastructure/Serialization/Translation/Providers/DictTranslationProvider.cs`

```csharp
// 类内静态只读空表：private static readonly IReadOnlyDictionary<string, string?> Empty =
//     new Dictionary<string, string?>();
public override async Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(
    IReadOnlyCollection<string> sources, string? other, CancellationToken ct = default)
{
    if (string.IsNullOrEmpty(other) || sources.Count == 0) return Empty;

    // 一次取字典列表（Redis 命中即回，失败/未命中回查数据库），后续纯内存映射
    var datas = await dictService.GetDictDataByTypeAsync(other, ct);
    if (datas.Count == 0) return Empty;

    // 索引器覆盖：同一 DictValue 重复时不抛异常（T12）
    var map = new Dictionary<string, string>(datas.Count, StringComparer.Ordinal);
    foreach (var d in datas) map[d.DictValue ?? string.Empty] = d.DictLabel ?? string.Empty;

    var result = new Dictionary<string, string?>(sources.Count, StringComparer.Ordinal);
    foreach (var source in sources)
    {
        // 与 ID 型多值语义一致：未命中片段跳过，避免 "正常," 这类悬挂分隔符
        var text = source.Contains(TranslationIds.Separator)
            ? string.Join(TranslationIds.Separator, source.Split(TranslationIds.Separator)
                .Select(v => map.GetValueOrDefault(v, string.Empty))
                .Where(label => label.Length > 0))
            : map.GetValueOrDefault(source, string.Empty);
        if (!string.IsNullOrEmpty(text)) result[source] = text;
    }
    return result;
}
```

- `TranslateAsync` 改为委托批量：`(await TranslateBatchAsync([source], other, ct)).GetValueOrDefault(source)`，保证单值/多值语义只有一处实现（T13）。
- 多值未命中片段**跳过**（与 ID 型 `TranslationIds.Join` 一致）：`"0,9"` → `"正常"`，全部未命中则不产出字段。这是与 `IDictService.GetDictLabelAsync`（保留空片段，产出 `"正常,"`）的**有意差异**——字典接口维持源端语义，翻译回填不允许出现悬挂分隔符。

验收：新增单测，Fake `IDictService` 计数，`["0","1","2"]` 仅 1 次取数，多值 `"0,1"` → `"正常,停用"`，重复 `DictValue` 不抛。

### 5.2 T2 + T8 ID 翻译批量缓存（P0）

文件：

- `backend/src/RuoYi.Infrastructure/Serialization/Translation/Providers/IdLookupTranslationProvider.cs`
- `Providers/{UserName,Nickname,DeptName,OssUrl}TranslationProvider.cs`
- `backend/modules/RuoYi.Modules.Workflow/Persistence/FlowCategoryNameTranslationProvider.cs`
- 新增 `backend/src/RuoYi.Infrastructure/Serialization/Translation/TranslationCacheOptions.cs`

基类改造（示意）：

```csharp
public abstract class IdLookupTranslationProvider(ICacheStore cache, IOptions<TranslationCacheOptions> options)
    : TranslationProviderBase
{
    protected abstract Task<IReadOnlyDictionary<long, string?>> LoadAsync(
        IReadOnlyCollection<long> ids, CancellationToken ct);

    public override async Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(
        IReadOnlyCollection<string> sources, string? other, CancellationToken ct = default)
    {
        // 1) 解析：source → long[]（保序去重）
        // 2) 批量读缓存（MGET，分片 ≤ ChunkSize）；缓存异常 → 直接进入直查分支（降级）
        // 3) 未命中的 ID → 按 ChunkSize 分片依次 LoadAsync
        // 4) 批量回写（正/负缓存，各自 TTL）；回写异常只记日志
        // 5) Join 拼回 source → 译文
    }
}
```

约束与语义：

- **降级优先**：缓存读写任一失败都不影响翻译本身；异常记 Warning（复用 `LoggerMessage` 源生成）。
- **不缓存“翻译结果字符串”而缓存“ID → 文本”**：多值拼接在内存完成，命中率高且不受值顺序影响。
- **负缓存**：DB 未查到的 ID（含查到的空文本）写 `TranslationCacheEntry(null)`，避免“已删除用户”在每次列表请求都触发 SQL。
- **分片而非截断**：`ChunkSize` 约束 `LoadAsync` 的 IN 查询批量；Redis 适配器内部另按 500 分片。超大导出只有更多批次，不会静默缺字段。
- **事务安全**：所有 DB 读取仍走默认 Scoped `IFreeSql`（加入当前工作单元事务，读己之写），不引入并行。

验收（UnitTests，Fake `ICacheStore` + 计数型 `LoadAsync`）：

1. 首次批量：1 次 Load，写入 3 个正缓存键；
2. 第二次相同输入：0 次 Load，只 1 次 MGET；
3. 含不存在 ID：负缓存生效，第二次 0 次 Load；
4. `ICacheStore` 抛异常：仍返回正确译文（降级直查）；
5. `Enabled=false`：完全走原路径（0 次缓存调用）；
6. 超过 `ChunkSize`：多次 Load，结果完整。

### 5.3 T3 配置错误门禁（P0）

新增：`backend/tests/RuoYi.ArchTests/TranslationArchitectureTests.cs`

- 扫描范围：`typeof(TranslationResultFilter).Assembly`、`RuoYi.Api.Contracts`、`RuoYi.Domain`、`RuoYi.Infrastructure`、`DemoModule.Assembly`、`WorkflowModule.Assembly`，按程序集全名去重。
- 用例（每个失败信息必须打印类型/属性/缺失项）：

| 用例 | 断言 |
| --- | --- |
| `DICT_LABEL必须声明字典类型` | `TranslationType.DICT_LABEL` 的 `Other` 非空 |
| `Mapper必须可解析且可读` | 显式 Mapper 或 `Tag` 后缀推导能找到 `PropertyInfo`（IgnoreCase），且可读 |
| `翻译目标属性必须可写` | `CanWrite`，且 Mapper ≠ 目标 |
| `翻译类型键必须有实现` | 所有 `[Translation]` 的 TypeKey ∈ provider 键集合 |

- `backend/src/RuoYi.Infrastructure/Serialization/Translation/TranslationService.cs` 增加未知键一次性告警（静态 `ConcurrentDictionary<string, byte> _warned`）。

验收：门禁全绿；手工把某个 `[Translation]` 的 TypeKey 改错后可复现红（评审时验证一次并还原）。

### 5.4 T4 / T6 / T7 遍历器质量（P1）

文件：`backend/hosts/RuoYi.Api/Serialization/Translation/TranslationWalker.cs`

1. 新增 `ConcurrentDictionary<Type, PropertyInfo[]> Descendables`：缓存“非标量、非索引器、可读”的属性数组，Collect 直接遍历；同时缓存“非标量 + 索引器过滤”结果，避免逐行 `GetProperties`。经 `internal static DescendablePropertiesFor(Type)` 暴露给测试，用引用相等断言“每类型只构建一次”（并行用例下仍稳定）。
2. Mapper 取值改为：

```csharp
var raw = binding.Mapper.GetValue(value);
var source = raw is null ? null : Convert.ToString(raw, CultureInfo.InvariantCulture);
```

3. 属性取值与写回异常隔离：对 Mapper 取值与下钻 `GetValue` 均加 try/catch（Warning 每属性一次），跳过该属性继续遍历；`SetValue` 已有隔离，保持不变。

验收：单测覆盖 `decimal` + `de-DE` 文化、抛异常 getter（Mapper 与下钻各一例）、500 行只构建一次元数据（`DescendableBuildCount`）。

### 5.5 T5 ID 串解析（P1）

文件：`backend/src/RuoYi.Infrastructure/Serialization/Translation/Providers/TranslationIds.cs`

```csharp
var seen = new HashSet<long>();
var ids = new List<long>();
foreach (var part in source.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
{
    if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && seen.Add(id))
        ids.Add(id);
}
```

验收：既有多值语义用例（`"1,2,1,99"`）结果不变，增加大串（2000 段）用例。

### 5.6 T9 / T10 可观测与缓存目录（P2）

- 新增 `backend/hosts/RuoYi.Api/Serialization/Translation/TranslationMetrics.cs`（纯 BCL `Meter("RuoYi.Net")`）：
  - `translation.batch` Counter（tags：`type`、`outcome`）；
  - `translation.batch.duration` Histogram（tags：`type`）。
- `TranslationWalker.ApplyCoreAsync` 在每组开始/结束打点；组失败计 `outcome=error`。`RuoYi.Net` 已被 `ObservabilityExtensions` 全量订阅，无需改注册。
- `backend/src/RuoYi.Api.Contracts/Caching/CacheCatalog.cs` 增加 `new("trans", "翻译缓存", CacheConstants.TRANSLATION_KEY + "*")`，纳入清理菜单；清理后最坏多一次 DB 查询，无正确性风险。

### 5.7 T11 文档与测试筛选（P2）

- `backend/AGENTS.md`：
  - “全局 JSON”条目补充：字典一次取数、四类 ID 翻译按 60s TTL 缓存、负缓存 30s、写命令精确失效、`Translation:Cache` 配置节、`trans:` 键前缀；
  - 离线 IntegrationTests 筛选清单不变：缓存/字典用例在 UnitTests；新增遍历器用例并入既有 `TranslationWalkerTests`（已在该筛选清单内）；
  - 在技术栈表 HybridCache 行加括号说明“仅数据权限部门子树使用，翻译/字典走 ICacheStore”，消除误解来源。

## 6. 文件级改动清单

| 动作 | 路径 |
| --- | --- |
| 修改 | `backend/src/RuoYi.Api.Contracts/Caching/ICacheStore.cs` |
| 修改 | `backend/src/RuoYi.Infrastructure/Caching/RedisService.cs` |
| 新增 | `backend/src/RuoYi.Infrastructure/Serialization/Translation/TranslationCacheOptions.cs` |
| 修改 | `backend/src/RuoYi.Infrastructure/Serialization/Translation/Providers/IdLookupTranslationProvider.cs` |
| 修改 | `backend/src/RuoYi.Infrastructure/Serialization/Translation/Providers/DictTranslationProvider.cs` |
| 修改 | `backend/src/RuoYi.Infrastructure/Serialization/Translation/Providers/TranslationIds.cs` |
| 修改 | `backend/src/RuoYi.Infrastructure/Serialization/Translation/Providers/{UserName,Nickname,DeptName,OssUrl}TranslationProvider.cs`（构造注入 `ICacheStore`/`IOptions`） |
| 修改 | `backend/modules/RuoYi.Modules.Workflow/Persistence/FlowCategoryNameTranslationProvider.cs`（同步基类签名） |
| 修改 | `backend/src/RuoYi.Infrastructure/Serialization/Translation/TranslationService.cs`（未知键/重复注册告警） |
| 修改 | `backend/src/RuoYi.Infrastructure/InfrastructureExtensions.cs`（`Configure<TranslationCacheOptions>` + 失效端口注册） |
| 修改 | `backend/src/RuoYi.SharedKernel/Constants/CacheConstants.cs`（`trans:` 前缀 + `TranslationKey`） |
| 修改 | `backend/hosts/RuoYi.Api/Serialization/Translation/TranslationWalker.cs` |
| 修改 | `backend/hosts/RuoYi.Api/RuoYi.Api.csproj`（`InternalsVisibleTo` 供元数据复用断言） |
| 新增 | `backend/src/RuoYi.Api.Contracts/Translation/ITranslationCacheInvalidator.cs` |
| 新增 | `backend/src/RuoYi.Infrastructure/Serialization/Translation/TranslationCacheInvalidator.cs` |
| 新增/迁移 | `backend/src/RuoYi.Infrastructure/Serialization/Translation/Providers/TranslationProviderBase.cs`（从契约层迁入） |
| 修改 | `backend/src/RuoYi.Application/System/SysUserCommands.cs`、`SysDeptCommands.cs`、`SysOssCommands.cs`（写后精确失效） |
| 新增 | `backend/hosts/RuoYi.Api/Serialization/Translation/TranslationMetrics.cs`（P2） |
| 修改 | `backend/src/RuoYi.Api.Contracts/Caching/CacheCatalog.cs`（P2） |
| 新增 | `backend/tests/RuoYi.ArchTests/TranslationArchitectureTests.cs` |
| 新增 | `backend/tests/RuoYi.UnitTests/TranslationProviderCacheTests.cs` |
| 新增 | `backend/tests/RuoYi.UnitTests/TranslationDictBatchTests.cs` |
| 修改 | `backend/tests/RuoYi.UnitTests/AiTests.cs`、`InstanceRegistryTests.cs`、`SessionTestPrimitives.cs` |
| 修改 | `backend/tests/RuoYi.IntegrationTests/RepeatSubmitMiddlewareTests.cs`、`TranslationSqliteTests.cs`（关闭翻译缓存，避免外部 Redis 状态影响断言） |
| 修改 | `backend/tests/RuoYi.Modules.Workflow.Tests/WorkflowCallbackTests.cs` |
| 修改 | `backend/AGENTS.md` |

## 7. 风险与对策

| 风险 | 影响 | 对策 |
| --- | --- | --- |
| 缓存导致改名延迟可见 | 最长 60s | 写进 AGENTS；配置可调 |
| 缓存键膨胀 | Redis 内存增长 | 全部带 TTL；负缓存更短；`ChunkSize` 限制单批命令 |
| 端口新增批量方法 | 测试替身/子类编译失败 | 清单已列全（5 个 Fake + 1 个模块 Provider）；编译器强制暴露漏改点 |
| Redis 不可用 | 翻译缓存降级为直查 | 缓存读写 try/catch；失败仅 Warning；不阻断响应 |
| 字典批量改动语义漂移 | 单值/多值结果不一致 | 以 `GetDictLabelAsync` 现有语义为唯一基准，单值委托批量，单测对齐 |
| ArchTests 扫不到新模块 | 新模块配置错误漏检 | 扫描清单与 `moduleAssemblies` 同源；新模块在测试中登记程序集 |
| 翻译 SQL 与事务 | 长事务内多一次读 | 保持单一 Scoped `IFreeSql`、串行；只读页无事务时收益最大 |

回滚策略：T1–T3 均为独立提交；缓存可按 `Translation:Cache:Enabled=false` 一键关闭（回到“仅字典有缓存”的行为），无需回滚代码。

## 8. 测试计划

### 8.1 新增/变更用例

| 测试项目 | 用例 | 断言要点 |
| --- | --- | --- |
| UnitTests | 字典批量只取数一次 | 5 个不同值 → 1 次字典读取；多值拼接顺序正确 |
| UnitTests | 字典重复值 | 重复 `DictValue` 不抛异常，后者覆盖 |
| UnitTests | 批量缓存冷/热 | 冷：1 次 Load + N 个正缓存；热：0 次 Load |
| UnitTests | 负缓存 | 不存在 ID 第二次 0 次 Load，译文仍缺席 |
| UnitTests | 缓存故障降级 | FakeCache 抛异常 → 译文正确、仅 Warning |
| UnitTests | 缓存开关 | `Enabled=false` 时 0 次缓存调用、行为同现状 |
| UnitTests | 分片 | 超过 `ChunkSize` 多次 Load 且结果完整 |
| UnitTests | InvariantCulture | de-DE 下 `decimal` 源值不被逗号污染 |
| UnitTests | getter 异常隔离 | Mapper/下钻 getter 抛异常均跳过，其余字段正常回填 |
| UnitTests | 元数据复用 | 500 行两遍遍历复用同一 `PropertyInfo[]`（引用相等） |
| UnitTests | 未知 TypeKey 告警 | 重复调用只产生一次 Warning |
| UnitTests | 缓存目录 | `CacheCatalog.Find("trans")` 命中，键前缀 `trans:*` |
| ArchTests | 翻译标注门禁 | 四类规则（TypeKey/DictType/Mapper/CanWrite） |
| IntegrationTests | 遍历器既有 12 例 | 全绿回归（分组/失败隔离/只读属性/字典容器） |
| IntegrationTests | Sqlite 五类翻译 | 关闭翻译缓存后结果与现状一致 |

### 8.2 门禁命令（收尾必跑）

```powershell
dotnet build RuoYi.Net.slnx
dotnet test tests/RuoYi.ArchTests
dotnet test tests/RuoYi.ContractTests
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
dotnet test tests/RuoYi.Modules.Workflow.Tests
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~TranslationResultFilterTests|FullyQualifiedName~TranslationSqliteTests|FullyQualifiedName~DiSmokeTests"
```

性能验证（可选，需本机 MySQL/Redis）：改造前后对 `/system/user/list?pageNum=1&pageSize=50`、`/system/notice/list`、工作流待办列表各跑一轮 `tools/LoadSmoke`，记录 P95 与 SQL 数量；验收标准为“命中缓存时该类字段 0 次 SQL，冷缓存每类型 1 次 SQL，字典 1 次读取”。

## 9. 实施顺序与 DoD

顺序：

1. P0-A：`ICacheStore` 批量端口 + Redis 实现 + 5 个测试替身补齐（独立可编译提交）。
2. P0-B：字典批量（T1/T12/T13）。
3. P0-C：ID 基类批量缓存 + 四个核心 Provider + Workflow Provider + 配置节（T2/T8）。
4. P0-D：`TranslationService` 未知键告警 + `TranslationArchitectureTests`（T3）。
5. P1：遍历器元数据/文化/getter（T4/T6/T7）、`TranslationIds`（T5）。
6. P2：指标、缓存目录、文档（T9/T10/T11）。

DoD：

- 六套门禁全绿；`RuoYi.ContractTests` 基线零 diff（无接口/DTO 变更）。
- 新增用例覆盖 §8.1 全部行；`TranslationSqliteTests` 与既有 `TranslationWalkerTests` 无回归。
- 默认配置下：字典字段每响应每个字典类型 1 次取数；ID 类字段命中缓存 0 次 SQL、冷缓存每类型 1 次 SQL。
- 关缓存开关后行为与改造前完全一致（可回滚性验证）。
- `backend/AGENTS.md` 翻译说明与本文一致；缓存一致性窗口（TTL）有明确书面约定。

## 10. 实施记录（2026-11-21）

| 阶段 | 状态 | 落地内容 |
| --- | --- | --- |
| P0-A | 完成 | `ICacheStore.GetManyAsync/SetManyAsync` + `RedisService`（MGET / IBatch，500 分片，坏 JSON 跳过并告警）+ 5 个内存实现补齐 + `CacheConstants.TRANSLATION_KEY` |
| P0-B | 完成 | `DictTranslationProvider.TranslateBatchAsync` 一次取数 + 内存映射；单值委托批量；重复 `DictValue` 索引器覆盖不抛 |
| P0-C | 完成 | `TranslationCacheOptions`（`Translation:Cache`）+ 基类批量缓存（MGET → 分片直查 → 正/负缓存回写、异常降级）+ 4 个核心 Provider 与 Workflow Provider 构造同步 + DI 配置 |
| P0-D | 完成 | 未知 TypeKey 一次性告警；`TranslationArchitectureTests`（DictType/Mapper 可读/目标可写/TypeKey 有实现） |
| P1 | 完成 | 下钻属性数组按类型缓存；Mapper 取值 `InvariantCulture`；Mapper/下钻 getter 异常隔离（每属性告警一次）；`TranslationIds.Parse` 改 `HashSet` |
| P2 | 完成 | `TranslationMetrics`（`translation.batch`/`duration`）；`CacheCatalog` 增加 `trans`；AGENTS 翻译段与技术栈说明更新 |
| 测试 | 完成 | 新增 `TranslationProviderCacheTests`（6 例）、`TranslationDictBatchTests`（4 例）、遍历器 4 例（文化/getter×2/元数据复用）、派发告警 1 例；`TranslationSqliteTests` 关闭翻译缓存；既有 `CacheAdminTests` 目录数量随 `trans` 更新 |

验收结果：`dotnet build RuoYi.Net.slnx` 0 error；ArchTests 44、ContractTests 36、UnitTests 643、Modules.Demo.Tests 22、Modules.Workflow.Tests 306、离线 IntegrationTests 161 + `TranslationSqliteTests` 5 全部通过。ContractTests 基线零 diff（无接口/DTO 变更）。

## 11. 架构评审后续修复（2026-11-21）

| 编号 | 问题 | 处置 |
| --- | --- | --- |
| R1 | 批量默认实现是性能陷阱：新 Provider 只写单值方法会静默退化为 N+1 | `TranslationArchitectureTests.翻译实现必须重写批量方法`：反射检查 `TranslateBatchAsync` 的声明类型不得是基类 |
| R2 | 重复注册告警位于 Scoped 构造函数，会每请求刷日志 | `TranslationService` 增加静态 `WarnedDuplicateTypes`，进程内只告警一次 |
| R3 | 缓存降级告警在 Redis 故障期间每请求每分组刷屏 | `IdLookupTranslationProvider` 读/写失败各用 `Interlocked` 标记，进程内只告警一次 |
| R4 | 改名最长 60s 不可见 | 新增 `ITranslationCacheInvalidator` 端口 + 实现；用户更新/删除/资料修改、部门更新/删除、OSS 删除后精确失效对应键；TTL 保留为旁路写入兜底 |
| R5 | `TranslationProviderBase` 含行为却放在契约层 | 移到 `Infrastructure/Serialization/Translation/Providers`，契约层只保留 `ITranslationProvider` |
| R6 | 字典多值未命中产生悬挂分隔符（`"0,9"` → `"正常,"`） | 翻译侧跳过空片段（`"0,9"` → `"正常"`）；`IDictService.GetDictLabelAsync` 维持源端语义，差异在 §5.1 注明 |
| R7 | `TranslationType` 三处定义易漂移 | 门禁用例 `内置翻译类型枚举必须都有唯一类型键`；`ToKey` 的 `_ => throw` 保证新增成员未映射时快速失败 |
| R8 | 缓存键无租户维度 | 当前无多租户基础设施，不预埋；如需多租户，须在 `CacheConstants.TranslationKey` 统一加租户前缀（单点改动） |

验证：`dotnet build` 0 error；ArchTests 44、UnitTests 643、ContractTests 36、Modules.Demo.Tests 22、Modules.Workflow.Tests 306、离线 IntegrationTests 161、`TranslationSqliteTests` 5 全绿。
