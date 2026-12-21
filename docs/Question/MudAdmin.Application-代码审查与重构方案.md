# MudAdmin.Application 代码审查与重构方案

> 审查日期：2026-12-18
> 审查范围：`backend/framework/MudAdmin.Application`（212 个 `.cs` 文件，15,567 行，不含 `bin/`、`obj/`；155 个 Command/Query Handler）
> 审查维度：上帝类 / 模块化幻象 / 无架构意识 / 代码膨胀 / 架构腐化
> 审查方式：静态阅读 + 结合 `backend/AGENTS.md` 分层与硬约束交叉核对。**本次只读审查，未修改任何代码，未执行构建/测试。**
> 结论定位：这是一次「审查 + 重构方案」交付，问题清单给出证据（`file:line`），第三部分给出可落地的分层解决方案。
> **复核状态：2026-12-18 已按高级程序员 / 系统架构师 / 质量保障三视角复核，结论与修正见「七、八」两章；正文数字偏差已在原处订正。**

---

## 一、总体结论

`MudAdmin.Application` 是 CQRS 用例层，整体工程素养**明显高于典型的"贫血 Service 堆砌"**，五个维度中的多数硬指标保持良好：

- **分层干净**：`MudAdmin.Application.csproj` 仅引用 `MudAdmin.Domain` / `MudAdmin.Api.Contracts` / `MudAdmin.SharedKernel` + `Mediator.Abstractions` / `FluentValidation`，无 ORM/Redis/ASP.NET Core，与 `backend/AGENTS.md` 分层表一致。
- **时间 / JSON / 日志合规**：全目录 **0 处** `DateTime.Now/Today`、`DateTimeOffset.Now`、`new JsonSerializerOptions(...)`、`logger.LogXxx(...)`；唯一出现的 `ISelect<>` 位于 `Tool/Templates/GenTemplates.cs`（代码生成模板字符串，豁免）。约束未被新增代码破坏。
- **控制流克制**：`else if` 密度极低（单文件最多 2 处），大量使用 `switch` / 策略/守卫类，**"代码膨胀"不是本层的系统性问题**。
- **既有策略化传统成熟**：`System/AiAgentPublish/` 把发布校验拆成 6 个 `IAiAgentPublishRule` + `ContextLoader` + `Validator`（编排 + 聚合），是标准的策略模式实现，可读性与可扩展性俱佳。

但存在**四类结构性隐患**，集中在 **AI 资产子域** 的演进上：AI 智能体/技能/模型/提示词相关的应用逻辑，以"大静态工具类 + 长参数方法"的形态，堆进了本已臃肿的 `System/` 目录，并与 `Ai/` 运行时目录形成语义裂缝：

1. **上帝类**：`AiAgentConfigCodec`（450 行/17 方法）承接解析、序列化、发布冻结、关系引用剥离、8 段子配置归一与校验，方法过多、同时操作多类数据结构；目录级上，`System/` 76 个文件里约 20+ 为 AI 资产，成了"上帝目录"。
2. **模块化幻象**：引用 ID 的"去重+排序+>0 过滤"归一口径在 `AiAgentConfigCodec` 与 `AiAgentConfigComparer` 两处各自实现，需双写同步；"可选端口"存在两套互不兼容的装配风格。
3. **无架构意识**：`SaveVersionAsync`（11 参）、`CompareVersions`（10 参）等把 4 类引用集合塞进位置参数，跨职责数据靠长参数传递而非参数对象；`Action<Func<Task>> setCompensation` 跨层传回调。
4. **架构腐化（结构连贯性）**：AI 资产子域分裂在 `System/` 与 `Ai/` 两处、命名 `SysAi*` 与 `Ai*` 混用；用 `nullable 可选构造参数` 表达"模块是否装配"，与项目既有的 Null 兜底端口方向相反，且使 Handler 内出现隐式 `if (dep is null)` 分支。

| 维度       | 风险等级 | 概况                                                                                                                                                                                                                                       |
| ---------- | -------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 上帝类     | 🟠 中高  | `AiAgentConfigCodec` 450 行 17 方法多职责；`System/` 目录 AI 资产 20+ 混杂；`SysAiSkillCommands` 341 行 27 类型；`AiSkillZipValidator` 466 行偏大。`SysUserCommands`/`SysRoleCommands` 长但为多小 Handler 聚合 + Guard，非上帝类（需澄清） |
| 模块化幻象 | 🟡 中    | 引用集合归一口径双写（Codec vs Comparer）；可选端口装配两套风格（`IEnumerable+SingleOrNone` vs `nullable 参数`）；AI 资产与业务命令同目录平铺                                                                                              |
| 无架构意识 | 🟠 中高  | `SaveVersionAsync` 11 参、`CompareVersions` 10 参、`CreateVersionAsync` 8 参；`Action<Func<Task>>` 跨层回调；可选语义靠注释约定                                                                                                            |
| 代码膨胀   | 🟡 低-中 | 整体 else-if 极稀、switch 使用到位；仅 `NormalizeOrchestration` 三层来源判定、`SaveVersionAsync` 多处 `is not null` 可收敛                                                                                                                 |
| 架构腐化   | 🟡 中    | 无依赖/时间/JSON/日志违规（依赖面本身干净）；但 AI 资产跨目录分散、可选端口 nullable 风格与既有 Null 兜底冲突                                                                                                                              |

---

## 二、逐项问题清单

### 1. 上帝类（职责过载 / 方法过多 / 分支过密 / 同时操作多类数据）

#### 1.1 【高】`AiAgentConfigCodec` —— 450 行、18 个方法的"智能体配置总口径"

`System/AiAgentConfigCodec.cs:13-450` 是一个 `static class`，同时承担五组能力：

- **草稿解析**：`Parse`（20）、`DeserializeDraft`（137，含对已冻结快照剥离 `prompt.content` 的特判）
- **序列化 / 哈希**：`SerializeDraft` 两个重载（38、44）、`Freeze` 两个重载（65、68）
- **快照读取**：`GetFrozenPrompt`（85）、`TryGetPromptReference`（102）
- **关系引用剥离**：`WithoutReferences`（155，把知识/技能/子智能体 ID 从持久化 JSON 中抹掉）
- **8 段子配置归一 + 校验**：`Normalize`（168）、`NormalizeParameters`（273）、`NormalizeKnowledge`（290）、`NormalizeSkills`（338）、`NormalizeSkillVersionIds`（347）、`NormalizeMcpServerIds`（376）、`NormalizeNames`（400）、`NormalizeBasic`（422）、`NormalizeOrchestration`（210）、`NormalizeGovernance`（266）

它在一处同时操作 `AiAgentDraftConfig`、`AiAgentSnapshot`、`AiAgentModelParameters`、`AiAgentKnowledgeConfig`、`AiAgentSkillsConfig`、`AiAgentOrchestrationConfig`、`AiAgentBasicConfig`、`AiAgentGovernanceConfig` 8 类数据，既做"序列化口径"又做"取值范围校验"又做"关系引用剥离策略"。任何人想改"知识库 TopK 范围"或"编排模式规则"，都要在 450 行里定位对应私有方法；新增一段配置必然继续膨胀本类。

**建议**：见解决方案 P0-2，拆为「序列化编解码器（JsonCodec）」+「分域归一整器（Normalizer，多 partial/多类）」+「对外门面（Codec 保持 Parse/Serialize/Freeze 签名不变）」。

> 复核补充（见 §7.1）：`NormalizeParameters` 是该类的 **public 跨程序集 API**（`MudAdmin.AI/Chat/Turns/AiAgentTurnResolver.cs:194` 调用），P0-2 的"签名不变"清单必须包含它；另 `TryGetPromptReference` 被 `Persistence.FreeSql/ReadModels/System/AiPromptReferenceReader.cs:99` 调用，同属不可变契约。

#### 1.2 【高·目录级】`System/` 目录成为"上帝目录"：AI 资产与系统域平铺

`System/` 共 76 个 `.cs`，其中 AI 资产相关约 20+ 个与系统域 `Sys*` 混放：`SysAiAgentCommands`、`SysAiSkillCommands`、`SysAiModelCommands`、`SysAiPromptCommands`、`SysAiMcpServerCommands/Queries`、`AiSkillZipValidator`、`AiSkillVersionPublisher`、`AiSkillReferenceGuard`、`AiSkillPackageStore`、`AiSkillCommandRules`、`AiAgentConfigCodec`、`AiAgentConfigComparer`、`AiAgentPublishValidator`、`AiAssetQueries`、`AiAssetValidators`、`AiAgentPublish/*` 等。与此同时 AI **运行时**逻辑（会话/配额/工具/记忆/自动化）在 `Ai/`（50 个文件）。结果是：AI 资产「写在哪、算哪一层」从目录上看不出，`System/` 既承载 RBAC/字典/菜单/日志，又承载整个 AI 资产管理。

**建议**：见解决方案 P1-5，将 AI 资产命令归入 `System/Ai/`（或独立 `AiAsset/`）命名空间并与 `Ai/` 运行时刻意分界，补一条 ArchTest 约束"AI 资产命令不得引用运行时装配端口"。

#### 1.3 【中】`SysAiSkillCommands.cs` —— 386 行、27 个类型声明的单文件（复核订正：原书 341 行与现状不符）

`System/SysAiSkillCommands.cs` 一个文件里混放 7 个 `Handler` 内嵌类 + 13 个 `record`（Command/Query/Bo/Result）+ 若干内部类型，共 27 个类型声明。虽然"一模块命令聚合一个文件"是本仓库 CQRS 的既有约定，但命令/查询/Handler 三者混在同一文件、且类型数达 27，已超出可维护阈值。

**建议**：见解决方案 P2-6，按"命令 / 查询 / Handler / 内部类型"拆为 3~4 个文件，保持命名空间与 Handler 不变。

#### 1.4 【中】`AiSkillZipValidator.cs` —— 466 行、5 个公开方法的技能包工具类

`System/AiSkillZipValidator.cs` 职责上单一（ZIP 安全校验/重建/读取），但 5 个公开方法（`ValidateAsync`/`RebuildZip`/`ReadTextResource`/`ParseSkillMd`/`NormalizeEntryPath`）+ 十余个私有 helper（路径归一、包裹目录识别、限流读取、UTF-8 解码、frontmatter 解析）体量偏大，且 `ReadEntryAsync`（383）与 `ReadEntry`（413）是两份几乎相同的"带上限读取"同步/异步拷贝。

**建议**：见解决方案 P2-6，把"ZIP 条目读取/解码"下沉为内部 `ZipEntryReader`，`ParseSkillMd` 独立为 frontmatter 解析器；不影响对外静态 API。

> **澄清（避免误判）**：`SysUserCommands.cs`（516 行）、`SysRoleCommands.cs`（509 行）虽然行数最大，但它们是"多个小 Handler 聚合在一个文件 + 公共 `SysUserGuards`/`SysRoleGuards` 已抽离"的合理组织，**每个 Handler 只做一条用例、职责单一**，不属于上帝类。审查中不将其列为问题。

### 2. 模块化幻象（拆分真实性 / 语义内聚）

#### 2.1 【中】引用 ID 归一口径在两处各自实现，需双写同步

- `AiAgentConfigCodec.NormalizeKnowledge`（290）：`Distinct().Order()` + `>0` 过滤 + 上限校验
- `AiAgentConfigCodec.NormalizeSkillVersionIds`（347）、`NormalizeMcpServerIds`（376）：同样的"过滤 >0 → Distinct → Order"
- `AiAgentConfigComparer.SetKnowledgeIds`（66）、`SetMcpServerIds`（74）、`SetSubAgentIds`（83）、`SetSkillVersionIds`（100）：**又各自实现了一遍**"过滤空/`>0` → `Distinct` → `Order` → 序列化为字符串数组"

同一份"引用集合归一"语义散落在两个类、至少 6 个方法中。任一处口径调整（如排序规则、空值语义、字符串化时机）都必须同步另一处，否则**"保存的配置"与"Diff 显示的配置"会出现不一致**——这是典型的"拆了文件、职责却没内聚"。

**建议**：见解决方案 P1-3，抽取共享的引用集合归一值对象/扩展方法，两处统一复用。

#### 2.2 【中】"可选端口"存在两套互不兼容的装配风格

- **风格 A（`IEnumerable<TPort>` + `SingleOrNone`）**：`AiAgentPublishContextLoader`（8-17）、`SubAgentPublishRule`（11-16）通过 `IEnumerable<IAiAgentSubAgentStore>` + `AiAgentPublishOptionalPorts.SingleOrNone(...)` 判定"是否装配"。
- **风格 B（`nullable 构造函数可选参数`）**：`SysAiAgentDraftCommandHandler`（129-131）、`PublishSysAiAgentCommandHandler`（273）、`Rollback`/`Discard` 等用 `IAiKnowledgeBindingAuthorizer? x = null`，Handler 内再 `if (x is null) throw`。

两者表达的是同一件事（某端口在特定宿主未装配），却用了两套机制，且风格 B 把"未装配"的判断散进了每个 Handler 业务分支。这既削弱内聚，又让"这个 Handler 到底依赖什么"从签名上不可判定。

**建议**：见解决方案 P1-4，统一为一种机制（推荐 Null 兜底端口，与 `ApplicationExtensions` 既有 `TryAddScoped<…, NullXxx>` 方向一致），写入团队约定。

#### 2.3 【低】AI 资产"归一口径类"与业务命令类平铺混放

`AiAgentConfigCodec` / `AiAgentConfigComparer` / `AiAgentPublishValidator` / `AiAgentPublishContextLoader` 属于"AI 配置口径"能力件，却与 `SysUserCommands` 等业务命令同层平铺在 `System/`，语义不内聚（与 1.2 同源）。

**建议**：随 P1-5 一并归入 AI 资产子目录。

### 3. 无架构意识（方法签名冗长 / 跨模块长参数传递）

#### 3.1 【高】`SysAiAgentCommands.SaveVersionAsync` —— 11 个参数

`System/SysAiAgentCommands.cs:227-230`：

```csharp
private async ValueTask<SysAiAgentDraftResult> SaveVersionAsync(
    SysAiAgentDraftBo body, SysAiAgent agent, SysAiAgentVersion? version,
    string json, string hash, IReadOnlyList<long> knowledgeIds,
    IReadOnlyList<string> mcpServerIds, IReadOnlyList<long> subAgentIds,
    IReadOnlyList<long> skillVersionIds, CancellationToken cancellationToken)
```

`body / agent / version / json / hash` 之外的 4 个 `IReadOnlyList` 全部是"同一版本行的关系引用"，却按位置平铺。调用方 `Handle`（135/159）每次都要重复 `config.Knowledge?.Ids ?? []`、`config.Skills?.McpServerIds ?? []`、`config.Orchestration?.SubAgentIds ?? []`、`config.Skills?.SkillVersionIds ?? []` 四段表达式各两遍——**一旦引用种类再增加（如"文档引用"），签名与所有调用点都要改**。

#### 3.2 【高】`AiAgentConfigComparer.CompareVersions` —— 10 个参数

`System/AiAgentConfigComparer.cs:29-33`：

```csharp
public static IReadOnlyList<SysAiAgentConfigDiff> CompareVersions(string baseJson, string targetJson,
    IReadOnlyList<long> baseKnowledgeIds, IReadOnlyList<long> targetKnowledgeIds,
    IReadOnlyList<string> baseMcpServerIds, IReadOnlyList<string> targetMcpServerIds,
    IReadOnlyList<long>? baseSubAgentIds = null, IReadOnlyList<long>? targetSubAgentIds = null,
    IReadOnlyList<long>? baseSkillVersionIds = null, IReadOnlyList<long>? targetSkillVersionIds = null)
```

4 组"before/after 引用集合"靠命名与位置区分，`base*` 与 `target*` 相邻极易错位；可选参数叠加让调用点更难自证正确。

#### 3.3 【中】`AiSkillVersionPublisher` 的长签名 + `Action<Func<Task>>` 跨层回调

`System/AiSkillVersionPublisher.cs`：`CreateVersionAsync`（8 参，82）、`RollbackAsync`（7 参，137）、`UploadAsync`（5 参，21），均携带 `Action<Func<Task>> setCompensation`。把"OSS 补偿动作的注册"以裸委托跨层透传，调用方需要理解并正确构造"能登记异步补偿"的回调，属于把适配层事务细节泄漏进了用例签名。

**建议**：见解决方案 P0-1 / P0-3，引入参数对象与补偿登记端口/封装。

#### 3.4 【低】可选参数语义靠注释约定

`AiAgentConfigCodec.Parse`（20）的 `subAgentIds / skillVersionIds` 是否为 null 代表"草稿入参"还是"关系表回填"，全靠注释（16-18）约定；调用方（`AiAgentPublishContextLoader.LoadAsync:32`）必须记住"回填时传值、草稿时不传"。语义隐晦、易误用。

**建议**：随 P1-3 用显式参数对象（`ParseSource`）区分"草稿入参"与"快照回填"。

### 4. 代码膨胀（冗长 if-else / 深层嵌套）

> **总体判断**：本层此维度**整体良好**，`else if` 密度极低、`switch` 使用到位、深缩进多为 lambda/多行表达式而非嵌套 `if`。以下仅为局部可优化点，**不列为高优**。

#### 4.1 【低】`AiAgentConfigCodec.NormalizeOrchestration` 的"来源三分支"

`AiAgentConfigCodec.cs:226-256`：`if (externalSubAgentIds is not null) … else if (orchestration.SubAgentIds is {Count:>0}) … else throw`，用过程式分支区分"关系表回填 / 草稿已配置 / 皆空"三种来源，并交织范围校验。可用"来源枚举 + 策略"使"允许为空/必须非空"的差异显式化（见 P2-7）。

#### 4.2 【低】多个 Handler 中的 `if (store is not null)` 散点分支

`SysAiAgentCommands` 的 `SaveVersionAsync`/`Rollback`/`Discard`/`Publish` 中反复出现 `if (subAgentStore is not null) { await subAgentStore… }`、`if (skillStore is not null)`，本质是 2.2 的可选端口问题在控制流上的投影，随 P1-4 一并消除。

#### 4.3 【低】`UpdateSysMenuCommandHandler.Handle` 的多重条件分支

`System/SysMenuCommands.cs:178-267` 中 domain 解析、businessApp 归属、子域边界传播的条件较多，但语句线性、可读，仅作为"若要进一步提纯，可把域/归属判定抽为 `MenuDomainResolver`"备选。

### 5. 架构腐化（破坏结构连贯性 / 冲突依赖）

> **总体判断**：依赖方向、时间/JSON/日志硬约束均**未破坏**（见总体结论），无"新增即违规"的严重腐化。以下为"结构连贯性"层面的中期风险。

#### 5.1 【中】AI 资产子域跨 `System/` 与 `Ai/` 分散，命名双轨

资产管理命令用 `SysAiAgent*` / `SysAiSkill*`（在 `System/`），运行时用 `Ai*`（在 `Ai/`），且 `AiAgentConfigCodec` 等"资产口径件"又无 `Sys` 前缀地躺在 `System/`。命名与目录不再是"一处真相"，新人无法仅凭目录判断 AI 能力的归属层。继续把新 AI 能力堆进 `System/` 会加剧漂移（与 AGENTS "重复即漂移"同义）。

#### 5.2 【中】用 `nullable 可选构造参数` 表达"模块是否装配"，与既有 Null 兜底方向冲突

项目在 `ApplicationExtensions`（64-66，复核订正：原书 88-91 为旧版行号）已确立"未装配的 AI 增强端口由 `NullXxx` 空实现兜底"的范式；而 `SysAiAgentDraftCommandHandler`、`Publish/Rollback/Discard` 却用 `nullable` 可选参数 + Handler 内 `if (null) throw` 自行判断。两种"缺失端口"策略并存，属结构性不一致——应统一到 Null 兜底，让用例代码里不再出现"端口是否为空"的分支。

#### 5.3 【低】既有良好策略结构（`AiAgentPublish`）未被新代码延续

`AiAgentPublish/` 已把校验拆成多策略；但后来新增的 `AiAgentConfigCodec` 又把多段归一写成"一个过程式大静态类"，没有跟随同域既有的策略化结构。这本身是"新代码未保持结构连贯性"的迹象，随 P0-2 拆分即可修复。

---

## 三、解决方案（分层、可落地）

> 总原则：**对外契约（Command/Query/Handler 签名、`ITransactionalCommand` 标注、Controller 依赖）保持不变**；重构全部在 Application 内部进行，迁移后以 `dotnet build` + `ArchTests` + `UnitTests` 收尾。所有改动遵守 AGENTS 注释规范（中文、无工单号/章节号、`[LoggerMessage]`）。

### P0 · 高优先（消除"上帝类核心 + 最长签名"，收益最大）

#### P0-1 引入"版本引用集合"参数对象，收敛 `SaveVersionAsync` 与相关方法

**问题**：3.1（`SaveVersionAsync` 11 参）与调用点 4 段 `?? []` 重复。

**设计**：在 `System/AiAgentConfigCodec`（或新 `AiAgentVersionRefs`）定义不可变引用聚合：

```csharp
/// <summary>一个智能体版本行的关系引用集合：知识库 / MCP / 子智能体 / 技能版本，关系表为唯一真相。</summary>
public sealed record AiAgentVersionRefs(
    IReadOnlyList<long> KnowledgeIds,
    IReadOnlyList<string> McpServerIds,
    IReadOnlyList<long> SubAgentIds,
    IReadOnlyList<long> SkillVersionIds)
{
    public static AiAgentVersionRefs From(AiAgentDraftConfig config) => new(
        config.Knowledge?.Ids ?? [],
        config.Skills?.McpServerIds ?? [],
        config.Orchestration?.SubAgentIds ?? [],
        config.Skills?.SkillVersionIds ?? []);
}
```

`SaveVersionAsync` 收敛为：

```csharp
private async ValueTask<SysAiAgentDraftResult> SaveVersionAsync(
    SysAiAgentDraftBo body, SysAiAgent agent, SysAiAgentVersion? version,
    (string Json, string Hash) serialized, AiAgentVersionRefs refs, CancellationToken ct)
```

调用点 `Handle` 只写 `var refs = AiAgentVersionRefs.From(config);` 一次，4 段 `?? []` 消失。

**涉及文件**：`System/SysAiAgentCommands.cs`（`SaveVersionAsync:227`、两处 `Handle:154/186`）、可新增 `System/AiAgentVersionRefs.cs`。
**迁移步骤**：① 新增 record；② 改 `SaveVersionAsync` 签名并按 `refs.X` 取值；③ 替换两处调用；④ 编译。
**验证**：`SysAiAgentDraftCommandHandler` 相关单测（草稿新增/更新、引用替换）全绿。

#### P0-2 拆分 `AiAgentConfigCodec` 为「编解码器 / 分域归一整器 / 门面」

**问题**：1.1（450 行 17 方法、8 类数据、多职责）。

**设计**（保持对外 `AiAgentConfigCodec.Parse/SerializeDraft/Freeze/GetFrozenPrompt/TryGetPromptReference` 签名不变，内部委派）：

```
System/Ai/
├─ AiAgentConfigCodec.cs          // 门面：Parse / SerializeDraft / Freeze / GetFrozenPrompt / TryGetPromptReference（仅编排）
├─ AiAgentConfigJsonCodec.cs      // 纯 JSON：DeserializeDraft / WithoutReferences / ComputeHash / 快照读写
└─ Normalize/
   ├─ AiAgentConfigNormalizer.cs          // 顶层 Normalize：串起 6 段
   ├─ AiAgentParametersNormalizer.cs      // NormalizeParameters
   ├─ AiAgentKnowledgeNormalizer.cs       // NormalizeKnowledge
   ├─ AiAgentSkillsNormalizer.cs          // NormalizeSkills / SkillVersionIds / McpServerIds / Names
   ├─ AiAgentOrchestrationNormalizer.cs   // NormalizeOrchestration
   └─ AiAgentBasicNormalizer.cs           // NormalizeBasic / Governance
```

每段 normalizer 为 `static` 无状态纯函数（输入 config 段 + 来源 → 输出归一结果），可单测、可复用。门面类行数预期从 450 降至约 120（仅组装与公开 API）。

**涉及文件**：`System/AiAgentConfigCodec.cs` 及新文件；无外部调用点改动（门面签名不变）。
**迁移步骤**：① 抽出纯 JSON 方法与 `WithoutReferences`；② 按段把 `NormalizeXxx` 搬到对应 normalizer（方法体基本平移，尽量不改逻辑）；③ 门面方法改为委派；④ 全量编译 + 现有 `AiAgentConfigCodec` 单测回归（行为零变化是验收红线）。
**验证**：现有针对 `Parse/Freeze/SerializeDraft/TryGetPromptReference` 的单测必须逐条通过（**行为完全等价**）。

#### P0-3 消除 `Action<Func<Task>> setCompensation` 跨层回调，引入补偿登记端口

**问题**：3.3（`AiSkillVersionPublisher` 长签名 + 裸委托）。

**设计**：将"OSS 上传失败补偿"抽象为 `IAiSkillUploadCompensation`（或沿用现有端口，仅把 `Action<Func<Task>>` 换成强类型 `ICompensationScope`）：

```csharp
/// <summary>技能包上传的补偿作用域：登记"删除已上传对象"的清理动作，由上层事务/请求作用域统一执行。</summary>
public interface IAiSkillCompensationScope
{
    void RegisterRollback(Func<CancellationToken, Task> cleanup);
}
```

`UploadAsync/CreateVersionAsync/RollbackAsync` 的 `setCompensation` 参数替换为注入的 `IAiSkillCompensationScope`（Scoped），同时把 `(string description, string content, string? remark)` 等打包为 `AiSkillEditInput` 记录，方法参数从 8/7 降到 4~5。

**涉及文件**：`System/AiSkillVersionPublisher.cs`、`System/AiSkillPackageStore.cs`、`SysAiSkillCommands.cs` 各 Handler、`ApplicationExtensions.cs`（注册 Scope）。
**迁移步骤**：① 定义接口与默认实现（内部复用原 `Action<Func<Task>>` 语义）；② 改 publisher 三方法；③ 改 7 个 Handler 调用；④ 注册 DI。
**验证**：技能上传/编辑/回滚的现有单测 + `AiSkill` 相关用例。

### P1 · 中优先（消除重复口径 / 统一可选端口 / 划分子域边界）

#### P1-3 抽取共享"引用集合归一"口径，消除 Codec 与 Comparer 双写

**问题**：2.1。**设计**：新增轻量值对象/扩展：

```csharp
public static class AiAgentRefNormalizer
{
    public static long[] Ids(IEnumerable<long>? source)           // 过滤 >0 → Distinct → Order
    public static string[] StrIds(IEnumerable<string>? source)    // Trim → RemoveEmpty → Distinct → Order
}
```

`AiAgentConfigCodec.NormalizeKnowledge/Skills` 与 `AiAgentConfigComparer.SetXxxIds` 全部改为调用它，"排序/去重/空值语义"单一来源。**验证**：补一条"保存的 Draft JSON 与 Comparer 回填后的 JSON 对同一引用集合等价"的单测。

#### P1-4 统一"可选端口"装配：以 Null 兜底替代 nullable 可选参数

**问题**：2.2 / 5.2。**设计**：沿用 `ApplicationExtensions` 既有 `TryAddScoped<IAiMemoryEmbeddingProvider, NullAiMemoryEmbeddingProvider>()` 范式，为 AI 资产可选端口补 `NullAiKnowledgeBindingAuthorizer` / `NullAiAgentSubAgentStore` / `NullAiAgentSkillStore`（或在 `AiAgentPublishOptionalPorts` 已有 `SingleOrNone` 基础上收敛为一套）。Handler 构造注入改为**非空接口**，删除全部 `if (store is null) throw` / `!= null` 分支；由 Null 实现返回"空结果/无引用"，或在真正需要时报出统一错误。

**约束**：Null 实现必须"无副作用且可安全调用"，不可把"未装配"静默成"业务成功"。对必须失败的场景（如 hierarchical 发布要求子智能体存储），由 `Null` 实现抛出与现状一致的 `ServiceException`。

**涉及文件**：`System/AiAgentPublish/AiAgentPublishOptionalPorts.cs`、`SysAiAgentCommands.cs`、`System/Ports/*`、`ApplicationExtensions.cs`。
**验证**：`AiAgentPublish`、`SysAiAgentDraft` 相关单测；`AppHost`/执行端 DI 冒烟（容器可解析）。

#### P1-5 AI 资产子域目录化 + 边界门禁

**问题**：1.2 / 5.1。**设计**：将 `System/` 下 AI 资产相关文件迁入 `System/Ai/` 子命名空间（如 `MudAdmin.Application.System.Ai`），与 `Ai/`（运行时）明确分界；文件顶部 `<summary>` 写明归属。补一条 ArchTest：

```
[Fact] AI 资产命令（System.Ai.*）不得引用 Ai 运行时端口（如 IAiChatSessionStore 等），
       反之运行时不得直接依赖资产命令；违反即红。
```

**迁移步骤**：① 新建 `System/Ai/` 目录；② `git mv` 相关文件并调整命名空间；③ 修 `using`；④ 加 ArchTest；⑤ 跑 `dotnet build` + `MudAdmin.ArchTests`。
**影响面**：仅命名空间/文件位置，命令契约不变；需同步 `ApplicationExtensions` 的 `using` 与 DI 注册处。
**风险**：一次迁移文件较多，建议按"技能 / 智能体 / 模型 / 提示词 / MCP"分 PR 小步迁移。

### P2 · 低优先（局部控制流 / 文件瘦身 / 测试补强）

#### P2-6 拆分 `SysAiSkillCommands.cs` 与 `AiSkillZipValidator.cs`

- `SysAiSkillCommands.cs`：拆为 `SysAiSkillCommands.cs`（Command 记录）/ `SysAiSkillQueries.cs`（Query 记录）/ `SysAiSkillHandlers.cs`（Handler），命名空间与原 Handler 全名不变。
- `AiSkillZipValidator.cs`：抽出内部 `ZipEntryReader`（合并 `ReadEntry`/`ReadEntryAsync` 的两份拷贝为一份泛型/共享实现）与 `SkillFrontmatterParser`，对外静态 API 不变。

#### P2-7 `NormalizeOrchestration` 来源策略化 + `Parse` 来源显式化

- 用 `enum ConfigSource { Draft, SnapshotBackfill }` + 小策略表，把"允许为空/必须非空"差异显式化，替换 226-256 的 `if/else if/else`。
- `Parse` 的 `subAgentIds/skillVersionIds` 可选参数改为 `ParseSource`（携带来源 + 回填集合），消除注释约定。

#### P2-8 补强归一口径单测（贯穿 P0/P1）

新增/补充 `AiAgentConfigCodec`（各段归一上下界、引用去重排序、空语义）、`AiAgentConfigComparer`（前后集合等价、add/remove/changed 判定）、`AiAgentRefNormalizer` 的边界用例，纳入 `MudAdmin.UnitTests`。

---

## 四、落地路线图

| 阶段    | 内容                               | 建议 PR 粒度         | 关键验证                         |
| ------- | ---------------------------------- | -------------------- | -------------------------------- |
| 第 1 步 | P0-1 `AiAgentVersionRefs` 参数对象 | 1 PR                 | build + 草稿单测                 |
| 第 2 步 | P0-2 拆 `AiAgentConfigCodec`       | 1 PR（保持行为等价） | build + Codec 全量单测「零差异」 |
| 第 3 步 | P0-3 补偿端口 + P1-3 引用归一口径  | 1 PR                 | build + publisher 单测           |
| 第 4 步 | P1-4 可选端口 Null 兜底            | 1~2 PR               | build + DI 冒烟                  |
| 第 5 步 | P1-5 AI 子域目录化 + ArchTest      | 分域小步多 PR        | build + ArchTests                |
| 第 6 步 | P2-6/7/8 文件瘦身 + 策略化 + 测试  | 视情况合并           | build + UnitTests + gate         |

**门禁要求**：每步收尾执行 `./tools/gate.ps1`（Fast）全绿；涉及模块边界再跑 `dotnet test tests/MudAdmin.ArchTests`；行为等价重构（P0-2）以"现有单测不改、全绿"为红线。

## 五、风险与约束

- **行为等价性**：P0-2 是大范围搬移，必须"只搬不改逻辑"，用现有单测作回归网；任何逻辑优化（P2-7）单独成 PR，避免混在搬移里。
- **DI 契约**：P1-4/P1-5 改动注册点，务必同时验证 AppHost/JobWorker/AiWorker 各宿主容器可解析（`registerValidators=false` 分支也要覆盖）。
- **契约零变化**：Command/Query/Handler 公开签名、Controller 依赖、OpenAPI 分组保持不变，避免触发 `ContractTests` 黄金报文 diff。
- **注释合规**：新增 summary 遵循 G-1~G-5（无工单号/章节号/装饰线，`[LoggerMessage]` 源生成）。
- **小步提交**：AI 子域迁移按"技能→智能体→模型/提示词→MCP"拆分，每步可独立回滚。

## 六、验收标准

1. `AiAgentConfigCodec` 拆分后对外 API 不变，现有单测**逐条通过且未改动断言**（行为等价）。
2. `SaveVersionAsync`、`CompareVersions`、`CreateVersionAsync/RollbackAsync` 参数数量降至 ≤5 且以参数对象承载多类数据。
3. 引用集合"去重+排序+空语义"仅一处实现（`AiAgentRefNormalizer`），Codec 与 Comparer 均复用。
4. 用例层不再出现 `if (dep is null) throw` 形式的"可选端口"判断；缺失端口一律由 Null 兜底实现承担，且有 ArchTest 守护 AI 资产/运行时的边界。
5. `./tools/gate.ps1` 全绿；`dotnet test tests/MudAdmin.ArchTests` 无回归；新增/补充单测覆盖上述归一口径边界。

---

## 七、三视角评审复核（2026-12-18）

> 复核方式：对问题清单逐条回到源码核对 `file:line`、方法签名、调用点与 `tests/MudAdmin.ArchTests` 现状，并确认前端管理端 AI 资产页面的闭环关系。以下结论与修正即为本方案的定稿依据；正文数字偏差已在原处订正。

### 7.1 高级程序员视角（真实性 / 必要性 / 业务完整性 / 重复与冗余）

**事实核查**（原书 → 复核 → 处置）：

| 项                                                                                         | 原书             | 复核结果                                                                                                                                                             | 处置                               |
| ------------------------------------------------------------------------------------------ | ---------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------- |
| `AiAgentConfigCodec`                                                                       | 450 行 / 17 方法 | 450 行 / **18** 方法；`NormalizeParameters` 为 **public**，被 `MudAdmin.AI/Chat/Turns/AiAgentTurnResolver.cs:194` 跨程序集调用                                       | 标题订正；补入 P0-2 不可变契约清单 |
| `SysAiSkillCommands`                                                                       | 341 行           | **386** 行（27 类型声明属实，其中 `SysAiSkillHandlers` 已独立成 `partial class`）                                                                                    | 标题订正                           |
| `ApplicationExtensions` Null 兜底行号                                                      | 88-91            | **64-66**（旧版行号）                                                                                                                                                | 原处订正                           |
| `System/` 76 文件、`SysUserCommands` 516、`SysRoleCommands` 509、`AiSkillZipValidator` 466 | —                | 全部一致；`Ai/` 顶层 18 个 `.cs`（含子目录共 50，与原文"50 个文件"相符）                                                                                             | 无需改动                           |
| `SaveVersionAsync` 11 参 / `CompareVersions` 10 参 / publisher 5·8·7 参                    | —                | 签名逐字一致；`CompareVersions` 实际调用点仅 **2 处**（`AiAssetQueryHandlers.cs:211`、`AiAgentRuntimeReader.cs:249`）                                                | 参数对象化影响面比预想更小         |
| 可选端口实现数                                                                             | 未说明           | 每端口恰 **1 个**实现（`IAiAgentMcpStore`/`IAiAgentSubAgentStore`/`IAiAgentSkillStore` 在 Persistence.FreeSql；`IAiKnowledgeBindingAuthorizer` 在 AIKnowledge 模块） | Null 兜底方案成立                  |

**问题真实性**：上帝类、长签名、引用归一双写、可选端口两套风格均属实，证据可复现，未发现虚构问题。

**功能重复与冗余排查（方案层面）**：

1. **P0-3 与既有补偿机制重复**。`Api.Contracts/Commands/ICompensatingCommand.cs` 已定义补偿契约，`TransactionPipelineBehavior.cs:51` 在事务回滚时统一调用 `CompensateAsync()`；三个技能命令均已实现该接口并自持补偿委托，Handler 传入的 `Action<Func<Task>>` 实质是"往命令上登记清理动作"的适配器。若按原方案再引入 Scoped 的 `IAiSkillCompensationScope`，会形成**两套并存的补偿语义**（命令自持 vs 请求作用域），且新 Scope 拿不到当前命令，无法复用既有回滚触发点。**修正**：P0-3 只保留"参数对象打包降参"（`CreateVersionAsync` 8 参、`RollbackAsync` 7 参），补偿链路维持 `ICompensatingCommand` 单轨，不新增端口。
2. **P1-3 不能简单合并写属性策略**。`AiAgentConfigComparer.SetSubAgentIds/SetSkillVersionIds` 有"空引用移除属性"的特殊语义（避免首次挂载被误报 `changed`），而 Codec 侧是"空 → null"。可共享的是**集合归一算法**（过滤 >0 → Distinct → Order / Trim → RemoveEmpty → Distinct → Order），不是"是否落属性"。`AiAgentRefNormalizer` 需提供该差异开关，或在 Comparer 侧保留 omit 分支。
3. **P1-5 与既有门禁冲突（原方案遗漏的关键影响面）**。`GodClassArchitectureTests` 硬编码了 `framework\MudAdmin.Application\System\SysAiSkillCommands.cs`、`...\AiSkillZipValidator.cs`（G-GOD-3、G-GOD-6 保留项）以及 `System\AiAgentPublish\` 目录（`SliceSourceFiles()` 枚举源）。直接迁移会让这些用例失败。同时该门禁的预算覆盖范围是"`AiAgentPublish/**` + 6 个固定顶层文件"，**`AiAgentConfigCodec`/`AiAgentConfigComparer`/`SysAiAgentCommands` 并不在 450 行预算内**——拆分后若只搬不登记，新文件将落入门禁盲区。**修正**：迁移必须与门禁同步修改；口径件新目录采用 **`System/AiAsset/`**（而非 `System/Ai/`），与 `Ai/`（运行时）形成 Asset / Runtime 的清晰分界，避免同名后缀导致的导航漂移。
4. **P2-6 前提已部分完成**。`SysAiSkillCommands` 已拆出 `SysAiSkillHandlers`（同文件 partial）与 `AiSkillCommandRules`（独立文件），门禁 G-GOD-3 还禁止该文件残留 `NormalizeContent(` 等迁出实现。剩余可做的只是"按命令/查询/Handler 物理拆文件 + ZIP 读取合并"，收益有限，排在最后。

**最优解判断**：P0-1、P0-2 是当前能力下的最优解，必要性充分；P0-3 收敛为参数打包；P1-4 采纳 Null 兜底；P1-5 降级为收尾步骤并改用 `AiAsset/` 命名与门禁同步方案。

### 7.2 系统架构师视角（前后端闭环 / 架构兼容性）

- **分层与依赖方向**：Codec / Comparer 位于 `Application/System`，消费方为 `Persistence.FreeSql/ReadModels`（`AiPromptReferenceReader`、`AiAssetQueryHandlers`、`AiAgentRuntimeReader`）与 `MudAdmin.AI` 适配器，方向合法（Application 不引用适配器）。全部重构封闭在 Application 内部，不触碰 `InfrastructureBoundaryTests` 白名单。
- **前后端闭环**：管理端 `frontend/admin/src/views/ai/agent/**` + `src/api/ai/agent/**` 已完整存在（草稿、版本对比、发布、子智能体）。本次重构**零契约变更**：不改 Command/Query record 成员、不改 DTO、不改 Controller 依赖，故 `ContractTests` 的 OpenAPI 基线、黄金报文与权限目录不受影响。
- **与既有结构的兼容性**：
  - `AiAgentConfigJson` / `AiAgentDraftConfig` / `AiAgentSnapshot` 均定义在 `Api.Contracts/Ai/AiAgentContracts.cs`。Codec 中"纯 JSON"能力（`Serialize`/`ComputeHash`/`Deserialize<T>`）已存在，拆出的内部 JsonCodec 只承载 Application 私有的 `DeserializeDraft`（冻结正文剥离特判）与 `WithoutReferences`，**不得下沉到 Contracts**，以免契约层承载校验策略。
  - `AiAgentPublishValidator` 已是干净的编排门面（44 行，策略数组 + ContextLoader），P0-2 拆分不得改变其公开签名（门禁 G-GOD-6 锁死 `ValidateAsync` 与构造可见性）。
  - 可选端口改 Null 兜底后，须确认 `TryAddScoped<Null>`（ApplicationExtensions）与真实实现的注册先后顺序，并以 `DiSmokeTests`（Api/JobWorker/AiWorker/Merged）验证容器可解析。
  - 命名空间迁移不影响 Mediator 源生成器（按类型发现），但 `ApplicationExtensions` 中形如 `System.AiAgentPublish.IAiAgentPublishRule` 的全限定注册字符串需同步。

### 7.3 质量保障视角（可落地测试方案）

**可直接用作回归网的既有资产**：`AiAgentConfigComparerTests`（9 例：属性无序无关、数组整体比较、知识/MCP/子智能体/技能回填、long 字符串化、损坏 JSON）、`AiAgentConfigSchemaTests`（schema 边界与归一一致、引用剥离、冻结正文保留、未知字段拒绝）、`AiAgentVersionOperationTests`、`AiAgentSkillGrantValidationTests`、`AiSkillGovernanceTests`、`SysAiSkillCommandTests`、`AiAgentPublishSplitTests`、`AiSkillCommandSplitTests`。

**必须补齐的缺口（并入对应阶段验收，而非仅 P2-8）**：

1. `AiAgentRefNormalizer` 等价性用例：同一引用集合经 `AiAgentConfigCodec.SerializeDraft` 与 `AiAgentConfigComparer.CompareVersions` 回填后，产出 JSON 的引用段完全一致（P1-3 的验收红线）。
2. `SaveVersionAsync` 四类关系引用"覆盖替换"用例（新增 / 更新 / 发布 / 丢弃路径各一）。
3. 补偿链路用例：技能上传或建版失败后 OSS 清理动作确实被触发（复用 `ICompensatingCommand` 现有链路，若无既有用例则新增）。
4. 各 Normalizer 段的边界矩阵（Temperature 0/2、TopP 开区间、MaxOutputTokens 1–1e6、TopK 1–50、MaxMessages 1–200、MaxContextChars 1000–1e6、ReferenceDepth 1–8、知识 100、技能 50、MCP 100、工具 100 项×100 字符、开场问题 20×500 等），并确认 `AiAgentConfigSchemaTests` 已覆盖的部分不重复造。

**结论**：方案可测、门禁齐全（`gate.ps1` + ArchTests + UnitTests），但原验收标准未落到上述用例；已并入第八章阶段验收。

### 7.4 方案修正汇总

| 编号     | 原方案                                       | 定稿修正                                                                                                                                              |
| -------- | -------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------- |
| P0-1     | `AiAgentVersionRefs` 收敛 `SaveVersionAsync` | 维持；并把 `CompareVersions` 的 4 组 before/after 一并收敛为 refs 对（10 → 4 参）                                                                     |
| P0-2     | 拆 Codec 为门面 / JsonCodec / Normalizer     | 维持；**不可变契约补充 `NormalizeParameters`（public）与 `TryGetPromptReference`**；新文件必须登记进 `GodClassArchitectureTests` 切片清单并给出行预算 |
| P0-3     | 引入 `IAiSkillCompensationScope` 消除裸委托  | **改为仅做参数对象打包**；补偿沿用 `ICompensatingCommand`，不新增第二套机制                                                                           |
| P1-3     | 抽 `AiAgentRefNormalizer`                    | 维持；明确"集合归一"与"空集合是否省略属性"是两个层次，后者由调用方控制                                                                                |
| P1-4     | 统一 Null 兜底                               | 维持；删除 `AiAgentPublishOptionalPorts.SingleOrNone` 与全部 `if (dep is null)` 分支；新增 ArchTest 断言 Null 实现在必须失败场景抛 `ServiceException` |
| P1-5     | 迁入 `System/Ai/`                            | 改为 **`System/AiAsset/`**；**必须同步修改 `GodClassArchitectureTests`** 的硬编码路径与保留项；只迁口径件，命令文件保持原位                           |
| P2-6/7/8 | 拆文件 / 策略化 / 补测                       | 维持，并入最后阶段；补测项按 §7.3 清单执行                                                                                                            |

---

## 八、定稿实施计划（一步到位，分 6 阶段）

**总约束**：项目未发布，无存量数据与兼容负担，不设过渡期、不留双写；对外 Command/Query/DTO/Controller 契约零变化；每阶段独立可编译、可单独回滚；全部注释遵循 G-1~G-5（中文、无工单号/章节号/装饰线、`[LoggerMessage]`）。

| 阶段 | 内容                                                                                         | 涉及文件                                                                                                                                                                                                                           | 验证                                                                               |
| ---- | -------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------- |
| 1    | 引入 `AiAgentVersionRefs`，收敛 `SaveVersionAsync`（11→6 参）与 `CompareVersions`（10→4 参） | `System/SysAiAgentCommands.cs`、`System/AiAgentConfigComparer.cs`、`System/AiAgentVersionRefs.cs`（新增）、`AiAssetQueryHandlers.cs:211`、`AiAgentRuntimeReader.cs:249`                                                            | build + `AiAgentConfigComparerTests` + `AiAgentVersionOperationTests`              |
| 2    | 拆 `AiAgentConfigCodec` 为「门面 + 分域 Normalizer + 内部 JsonCodec」，行为等价              | `System/AiAgentConfigCodec.cs`、`System/AiAsset/Normalize/*.cs`（新增）、`System/AiAsset/AiAgentConfigJsonCodec.cs`（新增，仅私有口径）；`GodClassArchitectureTests` 登记新文件预算                                                | build + Codec/Schema 全量单测**逐条通过且断言不改**（等价红线）                    |
| 3    | 抽 `AiAgentRefNormalizer`，Codec 与 Comparer 共用归一口径                                    | `System/AiAsset/AiAgentRefNormalizer.cs`（新增）及阶段 2 各 Normalizer、Comparer                                                                                                                                                   | build + 新增等价性用例（§7.3-1）                                                   |
| 4    | 可选端口 Null 兜底，删除 Handler 内 null 分支                                                | `System/Ports/*` 新增 `Null*` 实现、`SysAiAgentCommands.cs`、`System/AiAgentPublish/AiAgentPublishContextLoader.cs`、`SubAgentPublishRule.cs`、`AiAgentPublishOptionalPorts.cs`（删除）、`ApplicationExtensions.cs`；新增 ArchTest | build + ArchTests + `DiSmokeTests`（四宿主容器可解析）                             |
| 5    | publisher 参数打包降参 + 技能/ZIP 文件瘦身                                                   | `System/AiSkillVersionPublisher.cs`、`System/AiSkillPackageStore.cs`、`System/SysAiSkillCommands.cs`、`System/AiSkillZipValidator.cs`                                                                                              | build + `AiSkillGovernanceTests`、`SysAiSkillCommandTests`、补偿链路用例（§7.3-3） |
| 6    | 口径件归位 `System/AiAsset/` + 同步门禁 + `NormalizeOrchestration` 来源显式化 + 补测         | `System/AiAgentConfigCodec.cs`（迁移）、`AiAgentConfigComparer.cs`、`AiAgentVersionRefs.cs`、`AiAgentPublishValidator.cs` 等；`GodClassArchitectureTests` 同步                                                                     | build + 全量 UnitTests + `./tools/gate.ps1` 全绿                                   |

**每阶段收尾**：`dotnet build MudAdmin.slnx` 零 error；涉及分层/装配的阶段跑 `dotnet test tests/MudAdmin.ArchTests`；最终阶段跑 `./tools/gate.ps1`（Fast）全绿作为交付门禁。

**验收标准（定稿）**：

1. `AiAgentConfigCodec` 对外 API（含 `NormalizeParameters`、`TryGetPromptReference`）签名不变，现有单测逐条通过且断言未改。
2. `SaveVersionAsync`、`CompareVersions` 参数降至 ≤6，多类数据一律由参数对象承载。
3. 引用集合归一仅一处实现，Codec 与 Comparer 共用，并有等价性单测。
4. 用例层不再出现 `if (dep is null)` 形式的可选端口判断；缺失端口由 Null 兜底承担，必须失败场景抛 `ServiceException`，由 ArchTest 守护。
5. 拆分产生的新文件已登记进 `GodClassArchitectureTests` 切片清单并满足行预算。
6. `./tools/gate.ps1` 全绿；前端零改动（契约不变可不跑前端门禁）。

---

## 附录：量化数据（本层快照）

| 指标                         | 数值                                                    |
| ---------------------------- | ------------------------------------------------------- |
| `.cs` 文件数（排除 bin/obj） | 212                                                     |
| 总行数                       | 15,567                                                  |
| `System/` 目录文件数         | 76（其中 AI/Knowledge/Document/Push/Bill 相关约 26）    |
| `Ai/` 目录文件数             | 50                                                      |
| Command/Query Handler 数     | 155                                                     |
| `else if` 单文件峰值         | 2（多数为 0~1）                                         |
| 时间/JSON/日志违规           | 0                                                       |
| `ISelect<>` 出现             | 仅 `Tool/Templates/GenTemplates.cs`（模板字符串，豁免） |

> 本报告为审查与方案文档，**未改动任何源码**；方案落地请按第四节路线图分 PR 执行。
