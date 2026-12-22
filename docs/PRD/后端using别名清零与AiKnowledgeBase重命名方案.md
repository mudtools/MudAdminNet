# 后端 `using` 类型别名清零与 `AiKnowledgeBase` 重命名方案

| 项 | 内容 |
|---|---|
| 文档版本 | v1.0（实施基线，决策已确认） |
| 状态 | 已实施（WP1 → WP5 全部落地）；本文件保留为实施基线 |
| 适用代码 | `backend/modules/AIKnowledge`、`backend/modules/Demo`、`backend/modules/Workflow`、`backend/framework/*/GlobalUsings.cs`、`backend/framework/MudAdmin.Documents`、`backend/framework/MudAdmin.Persistence.FreeSql`、`backend/framework/MudAdmin.Platform.Scheduling`、`backend/framework/MudAdmin.Seeding`、全部 `backend/tests/*`、架构门禁与文档 |
| 前置依据 | 根 `AGENTS.md` §4 / §8；`backend/AGENTS.md` §5 / §13.3 / §14.3；`docs/需求说明-06-AI知识库.md`；`docs/Question/AI知识库Core-代码审查报告.md` |
| 约束前提 | **项目未发布**：不保留兼容层、不做旧数据迁移、不维护类型别名过渡；允许一次性重构到目标形态 |
| 已确认决策 | ① 领域实体 `AiKnowledge` 重命名为 **`AiKnowledgeBase`**；② **8 处 `global using` 别名一并清零**，目标为后端零 `using` 类型别名 |
| 交付边界 | 仅后端 C# 源码、架构门禁与治理文档；不改数据库表名与列、不改 OpenAPI/JSON 契约、不改前端、不新增配置键、不扩大无关 diff |

---

## 0. 现状盘点与根因

### 0.1 全量盘点

全仓扫描 `backend/**/*.cs`（排除 `bin`/`obj`）匹配 `^\s*(global\s+)?using\s+[A-Za-z_]\w*\s*=`，共 **99 处声明、94 个文件**：

| 类别 | 声明数 | 文件数 | 别名与目标 | 成因 |
| --- | --- | --- | --- | --- |
| A. 知识库实体别名 | **63** | 63（生产 27、测试 36） | `AiKnowledgeRow`×50、`AiKnowledgeEntity`×12、`KnowledgeRow`×1 → `MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge` | 实体名与模块命名空间段重名，共 260 处标识符引用；另有 3 处限定名规避 |
| B1. 嵌套类型别名 | 6 | 5 | `TokenKind`×3、`Token`×1 → `WorkflowConditionExpressionLexer.*`；`FormValidationContext`×2 → `WorkflowFormRuleValidator.FormValidationContext` | 未使用 `using static`，逐文件起别名 |
| B2. 第三方同名冲突（文件级） | 6 | 4 | `MigraDocDocument`×2、`MigraDocParagraphAlignment`×2、`NpoiParagraphAlignment`×1、`FreeSqlUow`×1 | MigraDoc 与 NPOI 的 `Document`/`ParagraphAlignment` 同名；`FreeSql.IUnitOfWork` 与端口同名 |
| B3. 同名冲突的逐文件重复别名 | 9 | 9 | `IUnitOfWork`×7（测试）、`SchedulingOptions`×2（Demo Job 与单测） | 与 `FreeSql.IUnitOfWork`、`Quartz.SchedulingOptions` 冲突 |
| B4. 其余测试别名 | 7 | 7 | `RetentionOptions`×4、`JobScheduleOptions`×1、`LoginUser`×1、`DomainException`×1 | 历史遗留/防御性别名 |
| C. `global using` 别名 | **8** | 7 | `IUnitOfWork`×7、`SchedulingOptions`×1 | 集中消解 `FreeSql.IUnitOfWork`、`Quartz.SchedulingOptions` 冲突 |

A + B = **91 处文件级别名**，C = **8 处全局别名**。

A 类的 63 个文件之外，还有 3 处直接以限定名规避同一冲突，同样需要随重命名同步：

- `backend/modules/AIKnowledge/Core/Application/Indexing/IndexDigest.cs:51`：`MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge knowledge`
- `backend/modules/AIKnowledge/Api/Controllers/AiKnowledgeController.cs:327`、`:329`：`Domain.AiKnowledge.MaxModelKeyLength`

### 0.2 根因分析

1. **自造命名冲突（主因，A 类）**：`backend/modules/AIKnowledge/Core/Domain/AiKnowledge.cs:8` 声明的领域类 `AiKnowledge` 与模块根命名空间 `MudAdmin.Modules.AiKnowledge` 的最后一段同名。在 `Application.*` / `Persistence` / `ReadModels` 等子命名空间中，C# 名称解析优先命中外层命名空间，裸名 `AiKnowledge` 不能指代实体，只能靠别名绕开。后果是同一个聚合被叫成 `AiKnowledgeRow`、`AiKnowledgeEntity`、`KnowledgeRow` 三个名字，且 `Row`/`Entity` 把聚合降级为数据行，污染领域语言并增加认知成本。
2. **外部库同名冲突（C 类与部分 B 类）**：`FreeSql` 定义 `IUnitOfWork`、`Quartz` 定义 `SchedulingOptions`、MigraDoc 与 NPOI 各自定义 `Document` / `ParagraphAlignment`；仓库此前用 `global using` 或文件级 alias 统一指向自有类型。
3. **嵌套类型未用 `using static`（B1）与历史遗留（B3/B4）**：并非必须别名，删除后可直接编译或改为使用点限定名。

### 0.3 目标形态

**后端零 `using` 类型别名**（既无文件级 `using X = Y;`，也无 `global using X = Y;`）：

- 领域模型命名不与所在模块命名空间段同名，业务代码直接写真实类型名；
- 第三方库与自有类型同名时，在使用点写完全限定名，或只引入实际需要的命名空间、避免宽泛 `using`；
- 嵌套类型用 `using static` 导入；
- 以架构门禁固化零别名与命名空间/类型同名禁令，防止回流。

---

## 1. 关键架构决策（ADR）

### AD-1 领域实体 `AiKnowledge` → `AiKnowledgeBase`

**决策**：将 `backend/modules/AIKnowledge/Core/Domain/AiKnowledge.cs:8` 的 `public sealed class AiKnowledge : ConcurrencyEntity, IAggregateRoot` 更名为 `AiKnowledgeBase`，保留 `AiKnowledgeDocument`、`AiKnowledgeChunk`、`IAiKnowledgeStore` 等周边命名不变。

**理由**：

- `AiKnowledgeBase` 与模块命名空间 `MudAdmin.Modules.AiKnowledge` 不再同名，且沿用 `AiKnowledge` 前缀，与同域 `AiKnowledgeDocument` / `AiKnowledgeChunk` 并列，语义清晰（知识库聚合）；
- 相比把模块命名空间改为 `MudAdmin.Modules.Knowledge`，重命名单个实体不动程序集名、根命名空间、宿主 `ModuleAssemblies`、配置键、文档与测试工程目录，改动面最小；
- 相比全仓写 `MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge` 全限定名，消除 260 处冗长路径，从根因消除别名需求。

**契约与存储不变**：

- `backend/modules/AIKnowledge/Core/Persistence/AiKnowledgeEntityMappings.cs:15` 仅替换映射泛型参数，表名仍为 `ai_knowledge`、列名与索引不变；
- 无反射字符串或事件类型名依赖该 CLR 类名（已核查 `docs/contracts/*.json` 与 `tests/MudAdmin.ArchTests/**` 白名单，均无该类型名锁定）；
- OpenAPI、DTO、JSON 字段、前端接口与种子数据不受影响。

### AD-2 零 `using` 别名策略

**决策**：禁止一切 `using <标识符> = <类型或命名空间>;` 与 `global using <标识符> = <类型或命名空间>;`，不设豁免名单；只有编译期确实无法通过常规 `using` 消解的同名冲突，才允许在使用点写完全限定名。

**替代手法优先级**：

1. 删除多余别名后直接编译（多数 B4 属此类）；
2. 嵌套类型用 `using static <外层类型>;` 导入嵌套成员类型；
3. 收窄宽泛 `using`（如去掉 `using MigraDoc.DocumentObjectModel;`），仅在使用点限定冲突类型；
4. 使用点写完全限定名：`MudAdmin.Api.Contracts.Persistence.IUnitOfWork`、`MudAdmin.SharedKernel.Options.SchedulingOptions`、`FreeSql.IUnitOfWork`、`Quartz.SchedulingOptions` 等。

**禁止**以「命名空间别名」（如 `using Persistence = MudAdmin.Api.Contracts.Persistence;`）变相绕过，因为同样匹配 `using X = Y;` 门禁且可读性不优于限定名。

### AD-3 外部库同名冲突的落点（清零 8 处 `global using`）

| 项目 | 原全局别名 | 实际裸名使用 | 清零做法 |
| --- | --- | --- | --- |
| `MudAdmin.Hosting` | `IUnitOfWork` | 0 处 | 直接删行与注释 |
| `MudAdmin.Identity` | `IUnitOfWork` | 0 处 | 直接删行与注释 |
| `MudAdmin.Install` | `IUnitOfWork` | 0 处 | 直接删行与注释 |
| `MudAdmin.Platform` | `IUnitOfWork` | 0 处 | 直接删行与注释 |
| `MudAdmin.Persistence.FreeSql` | `IUnitOfWork` | 4 文件：`Inbox/IdempotentNotificationPublisher.cs`、`Repositories/AiGovernance/AiAssetSeedService.cs`、`UnitOfWork/FreeSqlUnitOfWork.cs`、`PersistenceServiceCollectionExtensions.cs` | 4 文件补 `using MudAdmin.Api.Contracts.Persistence;`；`FreeSqlUnitOfWork.cs` 同步删 `FreeSqlUow` 别名并改用 `FreeSql.IUnitOfWork` 全名 |
| `MudAdmin.Seeding` | `IUnitOfWork` | 1 文件：`DemoDataService.cs` | 补 `using MudAdmin.Api.Contracts.Persistence;` |
| `MudAdmin.Platform.Scheduling` | `IUnitOfWork`、`SchedulingOptions` | `IUnitOfWork` 0 处；`SchedulingOptions` 分布在 20 余文件，其中 12 文件同时使用 Quartz 符号 | 删两行别名及其说明注释；对 12 个同时引入 `Quartz` 的文件，把 `SchedulingOptions` 限定为 `MudAdmin.SharedKernel.Options.SchedulingOptions`（或从这些文件移除 `using Quartz;` 并限定 Quartz 类型）；其余文件因已有 `global using MudAdmin.SharedKernel.Options;` 直接通过 |

`MudAdmin.Platform.Scheduling/GlobalUsings.cs:39-44` 与 `MudAdmin.Seeding/GlobalUsings.cs:14` 中解释全局别名的中文注释一并删除；全仓无 `Quartz.SchedulingOptions` 实际使用，仅 `SchedulingOptions` 自身受遮蔽影响。

### AD-4 门禁策略（零豁免 + 根因防御）

新增 `backend/tests/MudAdmin.ArchTests/SourceHygiene/UsingAliasArchitectureTests.cs`，基于既有 `ArchScan.Snapshots` 扫描源码，设两道检查：

1. **零类型别名**：扫描 `framework` / `modules` / `hosts` / `tests` / `tools` 下全部 `.cs`，正则 `^\s*(global\s+)?using\s+[A-Za-z_]\w*\s*=` 命中即失败，无白名单、无豁免；
2. **命名空间/类型同名防御**：反射检查所有 `MudAdmin.Modules.*.Domain` 命名空间中的公开类型，其简单名不得等于所属模块命名空间段（如模块 `AiKnowledge` 下不得再有 `Domain.AiKnowledge`），避免同类冲突再次催生别名。

---

## 2. 工作包拆分

### WP1：`AiKnowledgeBase` 重命名与 A 类 63 处别名清零

| 步骤 | 范围 | 动作 |
| --- | --- | --- |
| 1 | `backend/modules/AIKnowledge/Core/Domain/AiKnowledge.cs:8` | `class AiKnowledge` → `class AiKnowledgeBase`；XML 文档同步口径 |
| 2 | `backend/modules/AIKnowledge/Core/Persistence/AiKnowledgeEntityMappings.cs:4,15-73` | 删别名，`Map<AiKnowledgeBase>("ai_knowledge", ...)`、常量引用同步改 `AiKnowledgeBase.Max*Length`；表名与列定义一字不动 |
| 3 | `backend/modules/AIKnowledge/Core/**` 其余 26 个生产文件 | 删 `using AiKnowledgeRow/AiKnowledgeEntity = ...;` 行，标识符按全词匹配替换为 `AiKnowledgeBase` |
| 4 | `backend/tests/MudAdmin.Modules.AiKnowledge.Tests/**` 36 个测试文件 | 同上（含 `KnowledgeRow`×1） |
| 5 | `IndexDigest.cs:51`、`AiKnowledgeController.cs:327,329` | 全限定/相对限定引用改 `AiKnowledgeBase`；`AiKnowledgeController.cs` 可补 `using MudAdmin.Modules.AiKnowledge.Domain;` 后直接写 `AiKnowledgeBase.MaxModelKeyLength` |

**验收**：`grep -rE '\b(AiKnowledgeRow|AiKnowledgeEntity|KnowledgeRow)\b' backend` 为 0；`MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge` 类型不存在，仅有 `AiKnowledgeBase`。

### WP2：8 处 `global using` 别名清零

按 AD-3 表逐项目执行：删除 7 个 `GlobalUsings.cs` 中的 8 行别名与相关注释；在 `MudAdmin.Persistence.FreeSql`（4 文件）和 `MudAdmin.Seeding`（1 文件）补 `using MudAdmin.Api.Contracts.Persistence;`；在 `MudAdmin.Platform.Scheduling` 中对同时出现 Quartz 符号的 12 个文件限定 `MudAdmin.SharedKernel.Options.SchedulingOptions`。

**验收**：`grep -rE '^\s*global\s+using\s+[A-Za-z_]\w*\s*=' backend` 为 0；四宿主与各测试工程编译通过，无 CS0104 歧义。

### WP3：B1 嵌套类型别名 6 处 → `using static`

| 文件 | 现别名 | 改法 |
| --- | --- | --- |
| `WorkflowConditionExpressionParser.cs` | `TokenKind`、`Token` | `using static MudAdmin.Modules.Workflow.Domain.Conditions.WorkflowConditionExpressionLexer;` |
| `WorkflowConditionExpressionEvaluator.cs` | `TokenKind` | 同上 |
| `WorkflowConditionReferenceExtractor.cs` | `TokenKind` | 同上 |
| `WorkflowFormRuleValidatorTests.cs`、`WorkflowFormDeclarativeControlTests.cs` | `FormValidationContext` | `using static MudAdmin.Modules.Workflow.Application.WorkflowFormRuleValidator;` |

若同一文件还有同名成员冲突，则在使用点写 `WorkflowConditionExpressionLexer.TokenKind` / `WorkflowFormRuleValidator.FormValidationContext`。

### WP4：B2 / B3 / B4 文件级别名 22 处

| 分组 | 文件 | 改法 |
| --- | --- | --- |
| B2 MigraDoc/NPOI（5 处 / 3 文件） | `MudAdmin.Documents/Print/WordPdfLayoutConverter.cs`、`HtmlPrintRenderer.cs`、`PrintPdfDocumentWriter.cs` | 去掉别名与宽泛 `using`，在使用点写 `MigraDoc.DocumentObjectModel.Document` / `MigraDoc.DocumentObjectModel.ParagraphAlignment` / `NPOI.XWPF.UserModel.ParagraphAlignment` |
| B2 `FreeSqlUow`（1 处） | `MudAdmin.Persistence.FreeSql/Persistence/UnitOfWork/FreeSqlUnitOfWork.cs:7` | 随 WP2 删除，改用 `FreeSql.IUnitOfWork` |
| B3 `IUnitOfWork`（7 处 / 7 文件） | `tests/.../TransactionScopeTests.cs`、`TransactionEventDispatchTests.cs`、`FlowEngineSqliteTests.Integration.cs`、`TestLeaveTests.cs`、`DemoDataSeederTests.cs`、`EventInboxTests.cs`、`AmbientTransactionTests.cs` | 先删别名试编译；因 `FreeSql` 同时引入而报 CS0104 的文件，把使用点限定为 `MudAdmin.Api.Contracts.Persistence.IUnitOfWork`，并移除仅用于 `IUnitOfWork` 的 `using FreeSql;`（如测试无需其他 FreeSql 类型） |
| B3 `SchedulingOptions`（2 处 / 2 文件） | `modules/Demo/Jobs/TestStaticShardingJob.cs`、`tests/MudAdmin.UnitTests/Platform/Scheduling/SchedulingConfigValidationTests.cs` | 删别名；通过 `using MudAdmin.SharedKernel.Options;` 解析，若引入的 `Quartz` 造成 CS0104 则限定 `MudAdmin.SharedKernel.Options.SchedulingOptions` |
| B4 其余（7 处 / 7 文件） | `AiAgentRuntimeTests.cs`、`FlowEngineSqliteTests.Migrate.cs`、`AiChatSessionCleanJobTests.cs`、`JobLogQueryTests.cs`、`SchedulingConfigValidationTests.cs`、`LoginInfoCleanJobTests.cs`、`OperLogCleanJobTests.cs` | 先删别名试编译；确属 CS0104 的按实际冲突方在使用点限定名 |

> 说明：`SchedulingConfigValidationTests.cs` 同时含 B3 与 B4 两类别名，在 WP4 中一次性处理。

### WP5：架构门禁与文档同步

1. **新增门禁文件** `backend/tests/MudAdmin.ArchTests/SourceHygiene/UsingAliasArchitectureTests.cs`：

```csharp
using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 类型别名门禁：禁止文件级/全局 using 类型别名，禁止领域类型与模块命名空间段同名。
/// </summary>
public class UsingAliasArchitectureTests
{
    private static readonly Regex UsingAlias = new(
        @"^\s*(?:global\s+)?using\s+[A-Za-z_]\w*\s*=",
        RegexOptions.Compiled | RegexOptions.Multiline);

    [Fact]
    public void 后端源码不得出现using类型别名()
    {
        var offenders = new List<string>();
        foreach (var root in new[]
                 {
                     Path.Combine(ArchScan.BackendRoot, "framework"),
                     Path.Combine(ArchScan.BackendRoot, "modules"),
                     Path.Combine(ArchScan.BackendRoot, "hosts"),
                     Path.Combine(ArchScan.BackendRoot, "tests"),
                     Path.Combine(ArchScan.BackendRoot, "tools"),
                 })
        {
            foreach (var source in ArchScan.Snapshots(root))
            {
                foreach (var line in source.Lines)
                {
                    if (UsingAlias.IsMatch(line))
                    {
                        offenders.Add($"{source.Path}: {line.Trim()}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0, "禁止 using 类型别名，违规清单：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 领域类型不得与模块命名空间段同名()
    {
        // 反射扫描模块 Domain 命名空间下公开类型，简单名 != 模块段名（AiKnowledge 等）
    }
}
```

  实际落地时以 `ArchScanSupport.cs` 的 `SourceText` 真实成员名与 `GodClassArchitectureTests` 的模块程序集清单为准；反射用例可复用 `InfrastructureBoundaryTests` 中的模块程序集集合，避免另起清单。门禁需包含自检样本（命中违规样本、放行正常 `using`/`using static`），并断言扫描文件数 > 300，防止「扫不到文件 = 通过」。

2. **文档同步**：

- `backend/AGENTS.md` §14.3 增加「禁止 `using X = Y;` 与 `global using X = Y;` 类型别名，第三方同名冲突用使用点限定名，`using static` 导入嵌套类型」；§13.3 门禁速查表增加 `SourceHygiene/UsingAliasArchitectureTests` 行；§5 与 §10.4 涉及知识库实体处注明 `AiKnowledgeBase`。
- 根 `AGENTS.md` §4 后端硬约束增加一条「禁止使用 `using`/`global using` 类型别名，领域类型不得与模块命名空间段同名；违反后 `UsingAliasArchitectureTests` 红」。
- `docs/需求说明-06-AI知识库.md` 中若出现 C# 实体类名 `AiKnowledge`，同步为 `AiKnowledgeBase`（表 `ai_knowledge` 名称不变）。
- 本方案文档保留为实施基线；`docs/Question/AI知识库Core-代码审查报告.md` 中的 `AiKnowledgeRow` 属历史审查证据，不修改。

---

## 3. 门禁设计要点

| 项 | 口径 |
|---|---|
| 扫描范围 | `framework` / `modules` / `hosts` / `tests` / `tools` 全部 `.cs`，经 `ArchScan.Snapshots` 剪枝 `bin`/`obj` 等产物 |
| 违规判据 | `^\s*(?:global\s+)?using\s+[A-Za-z_]\w*\s*=`，覆盖文件级别名、全局别名、命名空间别名；不误伤 `using MudAdmin.X;` 与 `using static X;` |
| 白名单 | **零豁免**；新增例外必须改门禁并说明理由，原则上不接受 |
| 根因防御 | 反射检查模块 `Domain` 下公开类型简单名与模块命名空间段不相等，防止重命名冲突以别名形式回流 |
| 自检 | 正则对违规样本命中、对合规写法放行；扫描文件数阈值 > 300 |

---

## 4. 验收口径

### 4.1 静态与编译验收

1. `grep -rE '^\s*(global\s+)?using\s+[A-Za-z_]\w*\s*=' --include='*.cs' backend` 结果为空（`bin`/`obj` 除外）。
2. `grep -rE '\b(AiKnowledgeRow|AiKnowledgeEntity|KnowledgeRow|FreeSqlUow)\b' --include='*.cs' backend` 结果为空。
3. `dotnet build MudAdmin.slnx` 零 error；`net10.0` / `net11.0` 双 TFM 均通过（`./tools/gate.ps1 -AllFrameworks` 复核）。
4. 无 CS0104 歧义、无因删除全局别名导致的 `IUnitOfWork` / `SchedulingOptions` 解析漂移；业务代码引用的 `IUnitOfWork` 一律为 `MudAdmin.Api.Contracts.Persistence.IUnitOfWork`。

### 4.2 门禁与测试验收

- `dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~UsingAliasArchitectureTests"` 全绿；
- `./tools/gate.ps1` 全绿（构建 + 全测试工程 + 离线集成）；发布前追加 `./tools/gate.ps1 -Profile Full`；
- 知识库模块全部既有测试通过，索引/检索/向量同步/权限行为无回归。

### 4.3 契约与存储验收

- `ai_knowledge` 表名、列名、索引与 CodeFirst 映射一致，未产生多余表结构变更；
- `./tools/contract-gate.ps1` 通过，OpenAPI 6 分组、黄金报文、权限目录与种子对账基线无需重写；
- `config.manifest.json` 无配置键变化。

### 4.4 文档验收

- 根 `AGENTS.md` 与 `backend/AGENTS.md` 已按 WP5 同步；`docs/需求说明-06-AI知识库.md` 实体类名口径一致；
- 未修改 `docs/contracts/*.json` 与历史审查报告。

---

## 5. 风险与实施注意事项

| 风险 | 影响 | 应对 |
|---|---|---|
| 工作区存在未提交改动（可观测性重构相关 30+ 文件） | 直接重置或切基线会丢失用户改动 | 在当前工作树状态上叠加 WP1~WP5，不执行 `git checkout`/`reset`；每个 WP 独立提交便于定位 |
| 全局别名删除引发 CS0104 | `FreeSql.IUnitOfWork`、`Quartz.SchedulingOptions` 与自有类型冲突 | 按 AD-3 逐项目补 `using MudAdmin.Api.Contracts.Persistence;` 或限定 `MudAdmin.SharedKernel.Options.SchedulingOptions`；编译期全部暴露，风险可控 |
| WP1 替换范围大（63 文件 / 260 处） | 整词替换可能误伤字符串或注释 | 仅替换 `AiKnowledgeRow`/`AiKnowledgeEntity`/`KnowledgeRow` 三个唯一别名标识符，不做模糊替换；映射表名 `ai_knowledge` 与注释文案保留 |
| `AiKnowledgeController.cs` 使用 `Domain.AiKnowledge` 相对限定 | 重命名后编译失败 | 与 WP1 一并改为 `AiKnowledgeBase`，不遗漏 |
| `CommentHygieneArchitectureTests` | 删除 `GlobalUsings.cs` 别名注释时若引入新注释可能触犯章节号/装饰线规则 | 直接删除旧注释，不新增 |
| 覆盖率棘轮 | 纯重命名不改分支，覆盖率不应变化 | `./tools/gate.ps1 -Coverage` 复核，不降阈值 |
| 门禁误伤合法 `using` | 正常命名空间导入或 `using static` 被拦截 | 正则仅匹配 `using <单标识符> =`，并加自检样本验证放行；零豁免 |

**实施顺序建议**：WP1（主重构，消除 63 处别名）→ WP2（8 处全局别名清零）→ WP3/WP4（剩余 28 处文件级别名清零）→ WP5（新增门禁与文档同步）。每步完成后跑 `dotnet build MudAdmin.slnx`，最后完整跑 `./tools/gate.ps1` 与 `./tools/gate.ps1 -Profile Full` 收口。
