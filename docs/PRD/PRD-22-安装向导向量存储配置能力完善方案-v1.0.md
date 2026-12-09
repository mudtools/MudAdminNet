# 安装向导向量存储配置能力完善方案

| 项目     | 内容                                                                 |
| -------- | -------------------------------------------------------------------- |
| 文档版本 | v1.0                                                                 |
| 编制日期 | 2026-12-09                                                           |
| 文档定位 | 把「PG 向量扩展检测」与「向量存储选型」并入首次安装向导的实施方案      |
| 适用阶段 | 项目未发布；不兼容旧数据、不保留过渡代码，允许一次到位重构            |
| 目标读者 | 产品经理、后端、前端、测试、架构评审                                  |
| 关联基线 | `backend/AGENTS.md`、`docs/需求说明-01-系统基础设施.md`（FR-1.3/1.4/1.9/1.13）、`docs/需求说明-06-AI知识库.md`（§7 可扩展）、`AiOptions.cs`、`config.manifest.json`、ContractTests |

* * *

## 摘要

- **问题**：用户已在 PostgreSQL 安装 `vector` 扩展，但库中向量仍以 `bytea` 存储——根因是部署配置 `Ai:VectorStore:Provider` 仍为默认 `BuiltIn`，原生 `vector(dim)` 列只存在于 PgVector 集合表；同时安装向导既不检测扩展、也不提供向量存储选型，用户只能手改配置文件。
- **方案**：安装向导由四步改为五步，新增第 2 步「向量存储」。该步**只做检测与选型，绝不自动执行 `CREATE EXTENSION`**：扩展缺失时给出可执行的手动 SQL、权限前提与影响说明。
- **支持范围**：`BuiltIn`（默认、零依赖）/ `PgVector`（需扩展，连接串默认从主库派生）/ `Qdrant`（需预置服务，提供连通性测试）。
- **生效语义**：向量配置写入 `appsettings.Install.json` 的 `Ai:VectorStore` 节，**必须重启 Api / JobWorker 后生效**；完成页与安装报告需分区展示「连接类无需重启 / 向量存储需重启」，并提示切换 Provider 后旧向量目标失效、需重建索引。
- **交付节奏**：三个批次（T1 后端契约与探测 → T2 安装编排与写配置 → T3 前端五步改造与 i18n），每批以既定门禁全绿为出口。

---

## 一、背景与目标

### 1.1 背景

| 编号 | 现象 | 根因 |
| ---- | ---- | ---- |
| B1 | 库中 `ai_knowledge_chunk.vector` 为 `bytea`，全库无 `vector` 类型列 | `Ai:VectorStore:Provider=BuiltIn` 生效（共享配置默认值，发布目录无覆盖），走 `BuiltInVectorStore` 把 float 向量编码成字节写 ORM 表 |
| B2 | 「装了插件却没生效」难以自查 | 原生 `vector(dim)` 列只在 PgVector 的集合表 `{CollectionPrefix}_knowledge_{知识库ID}`；安装向导不提供任何扩展/选型信息 |
| B3 | 扩展可能装在别的库 | 扩展是**库级**对象；探测若只查实例会误判 |
| B4 | 配置靠手改文件 + 重启，无引导 | `config.manifest.json` 已登记相关键，但安装链路无入口 |

### 1.2 目标

1. 安装向导新增「向量存储」步骤，支持 `BuiltIn` / `PgVector` / `Qdrant` 三种部署级提供程序。
2. 对 `PgVector` 场景提供**目标库扩展检测**（存在性 + 版本 + 是否已有 vector 列），缺失时给出手动处理指引，**不自动安装**。
3. 向导选型结果写入部署配置（`Ai:VectorStore`），并由安装自检保证"写进去的确实可用"。
4. 明确生效语义与后续动作（重启、重建索引），避免"配了以为就生效"。

### 1.3 非目标

- 不做扩展自动安装 / 升级（`CREATE EXTENSION` / `ALTER EXTENSION ... UPDATE` 一律不进入应用链路）。
- 不做运行期切换：已安装系统切换 Provider 仍走部署配置 + 重启 + 重建索引，安装向导不提供二次入口（FR-1.1）。
- 不改动 `Ai:Rag:*` 调优参数（`PgVectorEnableHnsw` / `PgVectorHnswDimensionLimit` 等保持部署注入，不进向导）。
- 不改写既有 `BuiltIn` 落库行为与 `AiKnowledgeChunk.Vector` 映射。
- 不做 Qdrant 集合的生命周期管理（集合由首次写入按需创建，与现状一致）。

* * *

## 二、关键产品决策（本方案默认口径）

| 编号 | 决策 | 理由 |
| ---- | ---- | ---- |
| D1 | 向导由四步改为五步：**数据库 → 向量存储 → 缓存 → 管理员 → 执行**；步骤条、进度、摘要、失败回退同步调整。PRD `需求说明-01` FR-1.3 同步修订。 | 向量存储依赖主库（PgVector）或独立服务（Qdrant），放在数据库之后符合依赖顺序；独立成步保证曝光，避免用户漏配。 |
| D2 | 应用**只检测、不安装**扩展。未装时在向量步骤与预检中展示：`CREATE EXTENSION IF NOT EXISTS vector;`、权限前提（超级用户，或 PG 13+ 且 `trusted` 时由库属主执行）、可选技巧（装入 `template1` 使新建库自带）、以及"未装不影响本次安装，内置向量仍可用"。 | `CREATE EXTENSION` 属实例级高权限动作，安装账号通常无此权限；demo 成功、生产失败是最坏分布。职责应归运维。 |
| D3 | 检测必须针对**当前目标库**，并回报：扩展是否存在、`extversion`、`pg_available_extensions` 是否可用、目标库是否已有 `vector(dim)` 列。 | 直接消除 B3（装错库）与 B1（以为装了就用上了）两类误判。 |
| D4 | 选型与校验规则：`BuiltIn` 默认选中且零依赖；选 `PgVector` 要求扩展已就绪，否则**在选择/测试阶段阻断**并给出手动指引；`Qdrant` 需通过 `GET /readyz` 连通性测试。第 2 步整体**不阻断**"下一步"（未选 PgVector 时）。 | 让错误暴露在点击"下一步"之前，而不是装完才发现；同时不让可选增强拖垮安装。 |
| D5 | 三种提供程序在向导中**同级展示但分级标注**：`BuiltIn` 标"零依赖·单库上限 5000 分段"；`PgVector` 标"需 PG 扩展·推荐中大型知识库"；`Qdrant` 标"需预置独立服务·适合大规模/多租户"。 | 三者成熟度与依赖差异巨大，平铺会让用户误以为可随意互换；标注降低选型成本。 |
| D6 | PgVector 连接串默认从第 1 步主库连接**派生**（同库），允许手工修改；Qdrant 填 `Endpoint` + `API Key`。密钥写入 `appsettings.Install.json`，与 JWT 签名密钥/字段加密口令同等对待（备份提示、日志与报告脱敏）。 | 减少重复输入；同时不降低密钥治理标准。 |
| D7 | 配置写入点唯一：`WriteConfigFileAsync` 扩展 `Ai:VectorStore` 覆盖节，其余子键由 `InstallConfigWriter.DeepMerge` 原样保留。`useCurrentConfig`（托管/复用部署配置）时不写文件、不可改本步，仅展示当前值（FR-1.13）。 | 与既有配置写入/合并语义一致，不抹掉运维在同节添加的调优键。 |
| D8 | 新增安装步骤 `vector`（位于 `database` 之后、`schema` 之前）：只做"向量存储可用性校验"，**不写文件、不做 DDL**；写配置统一由 `config` 步骤完成。 | 扩展检测需要目标库已建好；写文件单点化，失败面更小、重试语义更清晰。 |
| D9 | 生效语义显式化：`Ai:VectorStore` 变更后**必须重启** Api / JobWorker（`RuntimeConfigurationReloader` 只热加载 FreeSql/Redis，`IOptions<AiVectorStoreOptions>` 为启动快照且 `ValidateOnStart`）。安装完成时若本次写入值与运行期当前值不同，则 `RequiresRestart=true` 并给出分区提示。 | 避免沿用"无需重启即可登录"的话术造成误解。 |
| D10 | 切换 Provider 必须在完成页与安装报告中提示"旧向量目标将失效，需重新索引"（`AiVectorStoreResolver` 强校验 `target.Provider` 与部署配置一致）。 | 安装场景通常无数据，但升级/重装场景必须可见，防止静默不可用。 |
| D11 | 配置指纹纳入向量配置；`InstallExecuteBo` 新增 `VectorStore`，状态 VO 暴露 `VectorStoreProvider` 供摘要与完成页回显。 | 改了向量配置重试时必须重跑对应步骤，不能被"同一指纹"跳过。 |

> 备选分支（已否决）：把向量存储折叠进第 1 步。优点是结构不动；缺点是 Qdrant 与主库无关会稀释"数据库"步语义，且曝光度低，无法承载"扩展缺失指引"这类需要显著位置的内容。本方案不采用。

* * *

## 三、方案详述

### 3.1 后端契约（`MudAdmin.Api.Contracts/Dtos/Install/InstallDtos.cs`）

```csharp
/// <summary>向量存储配置（安装向导第 2 步）。</summary>
public sealed class InstallVectorStoreBo
{
    /// <summary>提供程序：BuiltIn（默认）/ PgVector / Qdrant</summary>
    public string? Provider { get; set; }

    /// <summary>PgVector 连接串；留空时由主库连接派生</summary>
    public string? PgVectorConnectionString { get; set; }

    /// <summary>Qdrant 服务地址（http/https，绝对地址）</summary>
    public string? QdrantEndpoint { get; set; }

    /// <summary>Qdrant API Key（可空；仅用于连接，不落日志）</summary>
    public string? QdrantApiKey { get; set; }
}

/// <summary>向量存储探测结果。</summary>
public sealed record InstallVectorTestResultVo(
    bool Success,
    string Message,
    string? Detail,
    string? Advice,
    string Provider,
    bool ExtensionDetected,
    string? ExtensionVersion);
```

- `InstallExecuteBo` 增加 `VectorStore`（可空，缺省按 `BuiltIn` 处理）。
- `InstallStatusVo` 增加 `VectorStoreProvider`（当前生效/本次选择的提供程序），用于摘要与完成页回显。
- 新增端点 `POST /install/vector/test`，请求体 `{ database?: InstallDatabaseBo, vectorStore: InstallVectorStoreBo }`，返回 `InstallVectorTestResultVo`。令牌与本机免令牌规则与其它安装端点一致。

### 3.2 探测实现（`InstallService.Probes.cs` / 新增 `InstallService.VectorStore.cs`）

| 能力 | 实现要点 |
| ---- | -------- |
| 扩展检测 | 连目标库执行 `SELECT extversion FROM pg_extension WHERE extname='vector'`；再查 `pg_available_extensions` 判断"可装但未装"；统计 `information_schema.columns` 中 `udt_name='vector'` 的列数。 |
| PgVector 校验 | 扩展就绪 → 用**临时 Npgsql 连接**（不复用 DI，DI 绑定的是部署当前值）执行 `SELECT 1` 与 `SELECT extversion()`；失败转中文分类提示。 |
| Qdrant 校验 | `HttpClient` `GET {endpoint}/readyz`，30s 超时；失败转中文分类提示。 |
| BuiltIn 校验 | 无需外部依赖，仅在 `schema` 步骤后确认 `ai_knowledge_chunk` 可用（由自检覆盖）。 |

错误分类沿用现有风格（`network` / `auth` / `permission` / `data` / `internal`），全部转中文建议。

### 3.3 编排（`InstallService.cs` / `InstallService.Seeding.cs`）

- `InstallSpec` 增加 `VectorStoreSpec`（`Provider` / `PgVectorConnectionString` / `QdrantEndpoint` / `QdrantApiKey`）；`NormalizeSpec` 与 `BuildConfiguredSpec`（读部署配置）分别构造。
- `Fingerprint` 纳入向量配置四个字段。
- `InstallSteps` 增加 `VectorStore = "vectorstore"`（名称"校验向量存储"），插入 `Database` 与 `Schema` 之间。
- `RunInstallAsync`：`vector` 步骤调用探测；`PgVector` 失败（目标库连不上或扩展缺失）抛 `InstallStepException("vector", ...)` 阻断安装，其余提供程序（BuiltIn/Qdrant）仅记录步骤消息与日志、不阻断（与边界矩阵一致）。
- `WriteConfigFileAsync`：非 `useCurrentConfig` 时追加 `Ai:VectorStore` 覆盖（`Provider` / `PgVectorConnectionString` / `QdrantEndpoint` / `QdrantApiKey`；`CollectionPrefix` 不写，沿用默认或既有值）。
- `VerifyDataAsync`：仅当本次选择 `PgVector` 而扩展缺失 / 目标库不可达时报错（`InstallStepException("verify", ...)`）；`Qdrant` 不可达按边界矩阵不阻断安装，由完成页与步骤消息提示服务就绪后需重启复验。
- 完成语义：`RequiresRestart` 叠加"向量配置发生变化"；`RestartHint` 分区文案（连接 / 向量）。
- 安装报告 `BuildReport` 增加 `vectorStore` 摘要（不含密钥）。

### 3.4 前端（`frontend/admin`）

- `src/api/install/index.ts`：新增 `VectorStoreProvider` / `VectorStoreConfig` / `VectorTestResult` 类型与 `testInstallVectorApi()`。
- `src/views/_core/install/index.vue`：4 步 → 5 步；第 2 步面板包含：
  - 三选一单选（默认 BuiltIn），各带一句话定位标注；
  - PgVector：扩展状态徽标（未检测/未安装/已装 + 版本）+ 手动处理指引卡（SQL / 权限前提 / template1 技巧）+ 连接串输入 + 测试按钮；
  - Qdrant：Endpoint / API Key + 测试按钮 + "需预置服务"说明；
  - 摘要行、`canNext`、失败回退索引同步。
- i18n：`zh-CN` / `en-US` 的 `pages/core/install.json` 增加 `nav.stepTitleVector` / `stepNameVector` / `stepDescVector` 与 `vector.*` 分组。

* * *

## 四、边界与降级矩阵

| 场景 | 向导行为 |
| ---- | -------- |
| 非 PostgreSQL 主库 | 向量步骤仍展示三选一（BuiltIn/Qdrant 可选；PgVector 需 PostgreSQL，禁用并说明） |
| 容器 / `MUDADMIN_INSTALL_MODE=managed` | 本步只读展示部署来源，不允许修改（FR-1.13） |
| 复用部署配置（`useCurrentConfig`） | 同上，仅展示 |
| PG 未装扩展 | 允许安装（内置默认可用）；选 PgVector 时阻断并给手动指引 |
| 扩展版本 < 0.8 | 提示 HNSW 迭代扫描不可用、检索可能退化，不阻断 |
| Qdrant 不可达 | 测试失败并可重试；允许保存配置但在完成页告警（不阻断安装） |
| 安装中断后重试 | 已成功步骤跳过；配置指纹变化时重置步骤 |

* * *

## 五、验收条款

- **FR-1.3（修订）**：安装向导为五步：数据库 → 向量存储 → 缓存 → 管理员 → 执行；步骤条常驻、可回退。
- **FR-1.9（修订）**：完成页除安全提示与报告下载外，须展示向量存储提供程序、是否需要重启、以及"切换 Provider 需重建索引"的引导。
- **FR-1.14（新增）**：向量存储选型：支持 `BuiltIn` / `PgVector` / `Qdrant`；PgVector 场景检测目标库扩展并在缺失时给出手动 SQL 与权限前提；检测只读，不执行 DDL。
- **FR-1.15（新增）**：向量存储配置写入 `Ai:VectorStore`，运行环境变量优先；安装自检校验声明提供程序真实可用；配置变更需重启后生效。
- 契约门禁：OpenAPI 基线允许新增端点/字段；权限基线不变。

---

## 六、改动清单与批次

**T1 后端契约与探测**
- `InstallDtos.cs`、`InstallController.cs`
- `InstallService.VectorStore.cs`（规范化 + 探针）
- `InstallService.Probes.cs`（扩展检测辅助）

**T2 安装编排**
- `InstallStateStore.cs`（`InstallSteps`）、`InstallService.cs`、`InstallService.Seeding.cs`
- `InstallExtensions.cs` 无需改动（探测用临时连接，不新增 DI）

**T3 前端**
- `api/install/index.ts`、`views/_core/install/index.vue`、两份 i18n

**T4 文档与门禁**
- `docs/需求说明-01-系统基础设施.md`（FR-1.3/1.9 + 新增 FR）
- `config.manifest.json` consumer 说明微调（键不变）
- 重生成 OpenAPI 基线（`MUDADMIN_CONTRACT_UPDATE=1`），审查 diff
- 跑 ArchTests / ContractTests / UnitTests / 离线 IntegrationTests 与前端 lint / typecheck / test:unit

---

## 七、风险

| 风险 | 缓解 |
| ---- | ---- |
| 用户在 PG 无扩展时强行选 PgVector | 选择/测试阶段阻断 + 明确手动指引 |
| Qdrant API Key 明文落盘 | 与既有部署密钥同等待遇：备份提示、报告脱敏、日志不打印 |
| 生效语义被误解为"立即生效" | 完成页/报告/重启提示三重说明；`RequiresRestart` 由配置差异驱动 |
| 扩展检测在"库尚未创建"时无法进行 | 检测放在 `database` 步骤（建库）之后；`validate` 阶段不检测 |
