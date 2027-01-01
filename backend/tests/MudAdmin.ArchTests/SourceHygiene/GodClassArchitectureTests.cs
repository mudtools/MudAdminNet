using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Mediator;
using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.Application.System;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Print;
using MudAdmin.Hosting.Configuration;
using MudAdmin.Install;
using MudAdmin.Modules.AiKnowledge;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.ArchTests;

/// <summary>
/// 上帝类重构结构门禁：覆盖安装、文档、工作流与知识库切片，与后端总则的拆分形态、预算一致。
/// 每条规则附金丝雀用例，先证明判据能命中违规样本，再断言生产源码已达标。
/// </summary>
public sealed class GodClassArchitectureTests
{
    private const string InstallProjectDir = @"framework\MudAdmin.Install";
    private const string KnowledgeProjectDir = @"modules\AIKnowledge\Core";
    private const string KnowledgeTestsDir = @"tests\MudAdmin.Modules.AiKnowledge.Tests";
    private const string KnowledgeIndexingDir = @"modules\AIKnowledge\Core\Application\Indexing";
    private const string KnowledgeRetrievalDir = @"modules\AIKnowledge\Core\Application\Retrieval";
    private const string KnowledgePersistenceDir = @"modules\AIKnowledge\Core\Persistence";
    private const string KnowledgeChunkingDir = @"modules\AIKnowledge\Core\Application\Chunking";
    private const string PersistenceFreeSqlProjectDir = @"framework\MudAdmin.Persistence.FreeSql";

    private static readonly string[] KnowledgeTargetDirs = [KnowledgeIndexingDir, KnowledgeRetrievalDir];

    private static readonly string[] KnowledgeHelperFiles =
    [
        "AiVectorRrf.cs", "AiVectorWeightedFusion.cs", "RankFeature.cs", "MmrSelector.cs",
        "RedundancyFilter.cs", "ContextBudget.cs", "LostInTheMiddle.cs", "RetrievalByChildren.cs",
        "RetrievalTraceCollector.cs", "AiRerankInputBudget.cs", "AiRerankTermWeighting.cs",
        "AiRerankScoreNormalizer.cs", "AiKnowledgeKeywordSearch.cs", "AiSnippetHighlighter.cs",
        "MetadataFilterEvaluator.cs", "AiMetadataFilterValidator.cs", "AiCitationBinder.cs",
        "AiKnowledgePreviewExporter.cs"
    ];

    private static readonly string[] KnowledgeHelperTests =
    [
        @"VectorStores\AiVectorProviderTests.cs", @"Retrieval\AiVectorWeightedFusionTests.cs",
        @"Retrieval\RankFeatureTests.cs", @"Retrieval\RetrievalPostProcessTests.cs",
        @"Retrieval\RetrievalByChildrenTests.cs", @"Retrieval\RecallEvaluationTests.cs",
        @"Retrieval\AiRerankInputBudgetTests.cs", @"Retrieval\AiRerankScoreNormalizerTests.cs",
        @"Retrieval\AiRerankTermWeightingTests.cs", @"Retrieval\AiKnowledgeKeywordSearchTests.cs",
        @"Retrieval\AiSnippetHighlighterTests.cs", @"Retrieval\MetadataFilterEvaluatorTests.cs",
        @"Retrieval\AiMetadataFilterValidatorTests.cs", @"Retrieval\AiCitationBinderTests.cs",
        @"Retrieval\AiKnowledgePreviewExporterTests.cs"
    ];

    private const string DocumentsProjectDir = @"framework\MudAdmin.Documents";

    private const string HostingProjectDir = @"framework\MudAdmin.Hosting";
    private const string ConfigCheckRulesNamespace = "MudAdmin.Hosting.Configuration.Consistency.Rules";

    private const string DocumentsExtensionsFile = "DocumentsServiceCollectionExtensions.cs";

    private const string SystemSliceDir = @"framework\MudAdmin.Application\System";
    private const string AiAgentPublishDir = @"framework\MudAdmin.Application\System\AiAgentPublish";
    private const string AiAssetConfigDir = @"framework\MudAdmin.Application\System\AiAsset";
    private const string ApiMiddlewareDir = @"hosts\MudAdmin.Api\Middleware";
    private const string ApiSensitiveTermsDir = @"hosts\MudAdmin.Api\Serialization\SensitiveTerms";
    private const string ApplicationExtensionsFile = @"framework\MudAdmin.Application\ApplicationExtensions.cs";
    private const string WebPipelineExtensionsFile = @"hosts\MudAdmin.Api\Pipeline\WebPipelineExtensions.cs";

    private static readonly string[] SystemSliceSkillFiles =
    [
        @"AiSkills\SysAiSkillCommands.cs", @"AiSkills\SysAiSkillQueries.cs", @"AiSkills\SysAiSkillHandlers.cs",
        @"AiSkills\AiSkillCommandRules.cs", @"AiSkills\AiSkillPackageStore.cs", @"AiSkills\AiSkillReferenceGuard.cs",
        @"AiSkills\AiSkillVersionPublisher.cs", @"AiSkills\AiSkillZipEntryReader.cs", @"AiSkills\SkillFrontmatterParser.cs"
    ];

    private static readonly string[] ValidatorLegacyTokens =
    [
        "ResolvePromptAsync", "ResolveModelAsync", "ValidateKnowledgeAsync", "ValidateMcpAsync",
        "ValidateSubAgentsAsync", "ValidateSubAgentsCoreAsync", "ValidateSkillsAsync", "FindReferenceCycleAsync",
        "Blocking(", "Warning("
    ];

    private static readonly string[] SkillCommandLegacyTokens =
    [
        "NormalizeContent(", "NormalizeDescription(", "NormalizeRemark(", "EnsureCurrentBaseAsync(",
        "ReadZipBytesAsync(", "UploadZipObjectAsync("
    ];

    private static readonly string[] MiddlewareLegacyTokens =
    [
        "MaxRequestBytes", "MaxResponseBytes", "GuardRejectedMessage", "RequestTooLargeMessage",
        "ResponseTooLargeMessage", "SensitiveFormKeys", "RewriteRequestAsync", "RewriteFormAsync", "RewriteQuery",
        "InvokeWithResponseRewriteAsync", "ReadBodyAsync", "ReplaceBodyAsync", "RejectAsync", "RejectResponseAsync",
        "IsWriteMethod", "IsJsonContentType", "ShouldRewriteResponse", "private static partial class Log",
        "BufferedResponseStream"
    ];

    private static readonly string[] SliceApplicationTypeNames =
    [
        "AiAgentPublishValidator", "AiAgentPublishContextLoader", "PromptPublishRule", "ModelPublishRule",
        "KnowledgePublishRule", "McpPublishRule", "SubAgentPublishRule", "SkillPublishRule", "AiSkillPackageStore",
        "AiSkillReferenceGuard", "AiSkillVersionPublisher"
    ];

    private static readonly string[] SliceSensitiveTypeNames =
    [
        "SensitiveTermMatcherSelector", "SensitiveTermRequestRewriter", "SensitiveTermResponseRewriter",
        "SensitiveTermMiddleware"
    ];

    private static readonly Regex DiLifetimePattern = new(
        "Add(?<lifetime>Singleton|Scoped|Transient)<(?<args>[^>]+)>",
        RegexOptions.Compiled);

    /// <summary>门面文件中禁止出现的实现细节标记：出现即意味着解析/排版逻辑回流到门面。</summary>
    private static readonly string[] FacadeImplementationMarkers =
    [
        "ZipArchive", "XWPFDocument", "XSSFWorkbook", "MigraDoc", "DocumentObjectModel",
        "GeneratedRegex", "SKBitmap", "PdfDocument",
    ];

    /// <summary>文档模块算法辅助类型：只允许原样复用，不允许在重构中删除或内联。</summary>
    private static readonly string[] DocumentsPreservedHelpers =
    [
        "PdfGarbledTextDetector", "CrossPageSectionMerger", "HeadingGuards", "OcrImageSize",
        "TableGeometryGrid", "PdfFontResolver", "RegionOrderer", "PdfReadingOrder", "PdfTextLines",
    ];

    // 工作流切片常量

    private const string ModuleName = "Workflow";

    /// <summary>组合根：唯一允许出现服务定位的文件（装配职责本身）</summary>
    private const string CompositionRootPathSuffix = "/modules/Workflow/Core/WorkflowModule.cs";

    /// <summary>子流程端口的按需解析实现（构造期持有容器，调用期取同作用域服务，避免构造环）</summary>
    private const string DeferredSubProcessLauncherTypeName = "DeferredSubProcessLauncher";

    private const int FacadeMaxEffectiveLines = 120;

    /// <summary>Mediator Handler 由源生成器按程序集扫描注册（不经组合根），必须单独设依赖上限</summary>
    private const int HandlerMaxDependencies = 8;

    /// <summary>引擎协作者命名空间：这些类型必须逐一登记显式依赖预算，未登记即红</summary>
    private const string WorkflowEngineNamespace = "MudAdmin.Modules.Workflow.Application.Engine";

    /// <summary>拆分后协作类的依赖上限（工作流切片预算）</summary>
    private static readonly Dictionary<string, int> DependencyLimits = new(StringComparer.Ordinal)
    {
        ["WorkflowInstanceStarter"] = 4,
        ["WorkflowStartContextLoader"] = 5,
        ["WorkflowStartInstanceWriter"] = 6,
        ["WorkflowAutoStartService"] = 8,
        ["WorkflowTaskCompletionService"] = 6,
        ["WorkflowCompletionOutcomeWriter"] = 8,
        ["WorkflowTakeBackService"] = 7,
        ["WorkflowTaskAssignmentService"] = 7,
        ["WorkflowTaskVotingService"] = 6,
        ["WorkflowConnectorExecutor"] = 3,
        ["WorkflowConnectorConfigValidator"] = 1,
        ["WorkflowConnectorRequestFactory"] = 0,
        ["WorkflowConnectorHttpSender"] = 3,
        ["WorkflowConnectorOutboundPolicy"] = 1,
        // 引擎协作者：预算取当前实际依赖数，新增依赖即红
        ["AutomationNodeHandler"] = 1,
        ["CcNodeHandler"] = 7,
        ["DecisionNodeHandler"] = 1,
        ["NextTaskPlan"] = 0,
        ["WorkflowAdvancementService"] = 8,
        ["WorkflowEventWaitService"] = 10,
        ["WorkflowInstanceLifecycleService"] = 10,
        ["WorkflowInterventionService"] = 10,
        ["WorkflowMigrationValidator"] = 3,
        ["WorkflowMigrationApplier"] = 6,
        ["WorkflowNextTaskPlanner"] = 10,
        ["WorkflowNodeHandlerRegistry"] = 1,
        ["WorkflowNotifier"] = 5,
        ["WorkflowSubProcessService"] = 10,
        ["WorkflowTaskWriter"] = 3,
        ["WorkflowTimeoutPolicy"] = 7,
    };

    /// <summary>请求/任务态字段命名（防 Scoped 服务把单次请求状态存成实例字段）</summary>
    private static readonly string[] RequestStateNameParts =
    [
        "Request", "HttpContext", "HttpRequest", "CurrentTask", "CurrentInstance",
        "TaskState", "TaskContext", "Session"
    ];

    private static readonly string[] ServiceLocatorTokens = ["IServiceProvider", "GetRequiredService", "GetService<"];

    private static readonly string[] ControlFlowTokens = ["foreach (", "for (", "while (", "switch (", "catch ("];

    private static readonly string[] DocumentFacadeFiles = ["DocumentTextExtractor.cs", "PrintDocumentRenderer.cs"];

    /// <summary>应已删除的旧实现（上帝类残骸）</summary>
    private static readonly string[] ObsoleteFiles =
    [
        "Application/WorkflowTaskMutationService.cs",
        "Application/Forms/WorkflowFormRuleValidator.Calculation.cs",
        "Application/Forms/WorkflowFormRuleValidator.Control.cs",
        "Application/Forms/WorkflowFormRuleValidator.Data.cs",
        "Application/Forms/WorkflowFormRuleValidator.RemoteSources.cs",
        "Application/Forms/WorkflowFormRuleValidator.Schema.cs",
        "Application/Forms/WorkflowFormRuleValidator.Value.cs",
    ];

    // 安装切片规则

    /// <summary> ：旧上帝类 partial 文件名标记。</summary>
    [Fact]
    public void 安装模块不得保留旧上帝类实现文件()
    {
        var offenders = InstallSourceFiles()
            .Select(Path.GetFileName)
            .Where(IsOldGodClassFile)
            .ToList();
        Assert.True(offenders.Count == 0, "安装切片仍存在旧上帝类文件：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 旧上帝类标记命中金丝雀()
    {
        Assert.True(IsOldGodClassFile("InstallService.Probes.cs"));
        Assert.True(IsOldGodClassFile("InstallService.Seeding.cs"));
        Assert.True(IsOldGodClassFile("InstallService.VectorStore.cs"));
        Assert.True(IsOldGodClassFile("InstallService.Quartz.cs"));
        Assert.False(IsOldGodClassFile("InstallService.cs"));
        Assert.False(IsOldGodClassFile("InstallProbeModels.cs"));
    }

    /// <summary> ：服务定位仅允许出现在白名单文件；其他位置命中即红。</summary>
    [Fact]
    public void 服务定位调用点必须在白名单中()
    {
        var whiteList = new[] { "InstallRuntimeScope.cs", "DocumentRegionDescriberAdapter.cs", "InstallExtensions.cs" };
        var offenders = InstallSourceFiles()
            .Where(file => !whiteList.Contains(Path.GetFileName(file), StringComparer.Ordinal))
            .SelectMany(ServiceLocatorCallsInFile)
            .ToList();
        Assert.True(offenders.Count == 0, "服务定位只能出现在白名单文件：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 服务定位违规命中金丝雀()
    {
        var hits = ServiceLocatorCalls("var connection = services.GetRequiredService<IFreeSql>();");
        Assert.Single(hits);

        Assert.Single(ServiceLocatorCalls("var probe = provider.GetService(typeof(IDatabaseProbe));"));
        Assert.Single(ServiceLocatorCalls("private readonly IServiceProvider _services;"));
        // 普通服务引用不是服务定位
        Assert.Empty(ServiceLocatorCalls("services.AddSingleton<IInstallStateReader, InstallStateStore>();"));
    }

    /// <summary> ：被 DI 注册的安装编排类型不得持有实例可变字段。</summary>
    [Fact]
    public void 安装编排类不得保存请求级或执行级可变状态()
    {
        var offenders = InstallDiRegisteredTypes()
            .SelectMany(type => RuntimeMutableFields(
                type,
                InstallSourceFiles().Where(file => BelongsToType(file, type.Name)).ToArray()))
            .ToList();
        Assert.True(offenders.Count == 0, "安装编排类出现运行态可变字段：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 运行态可变字段命中金丝雀()
    {
        const string source = """
            private IFreeSql? _database;
            private InstallState? _currentState;
            private int _retryCount;
            private string? _lastToken;
            private static readonly ILogger Log = null!;
            private const string Prefix = "install";
            """;

        var fields = MutableInstanceFields(source);
        Assert.Equal(4, fields.Count());
        Assert.All(fields, field => Assert.DoesNotContain("static", field, StringComparison.Ordinal));
    }

    /// <summary>
    ///  ：构造依赖数量上限（门面 6 / 协调器与阶段 8），且无默认值、无可空引用参数。
    /// 依赖预算只统计业务协作者：ILogger/IOptions/IConfiguration/TimeProvider 属框架基础设施，不计入。
    /// </summary>
    [Fact]
    public void 安装模块构造依赖符合预算且均为必选()
    {
        var offenders = InstallDiRegisteredTypes()
            .SelectMany(type => ConstructorDependencyOffenses(type, type.Name == nameof(InstallService) ? 6 : 8))
            .ToList();
        Assert.True(offenders.Count == 0, "安装模块构造约束违规：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 构造依赖违规命中金丝雀()
    {
        var offenses = ConstructorDependencyOffenses(typeof(GodClassCanary), 8);
        Assert.Equal(2, offenses.Count);
        Assert.Contains(offenses, item => item.Contains("默认值", StringComparison.Ordinal));
        Assert.Contains(offenses, item => item.Contains("可空引用", StringComparison.Ordinal));

        // 超限判定不能被基础设施豁免掩盖：7 个业务协作者必须被抓住
        Assert.Contains(ConstructorDependencyOffenses(typeof(GodClassOverLimitCanary), 6),
            item => item.Contains("依赖 7 > 6", StringComparison.Ordinal));
    }

    /// <summary> ：按类别检查单类型有效代码行预算（合并同名 partial）。</summary>
    [Theory]
    [InlineData("InstallService", 200)]
    [InlineData("InstallAccessGate", 450)]
    [InlineData("InstallStatusService", 350)]
    [InlineData("InstallSpecNormalizer", 350)]
    [InlineData("InstallProbeService", 350)]
    [InlineData("InstallRunner", 350)]
    [InlineData("InstallJournal", 350)]
    [InlineData("InstallDatabaseProvisioner", 450)]
    [InlineData("InstallDataSeeder", 450)]
    [InlineData("InstallConfigPublisher", 450)]
    [InlineData("InstallVerifier", 450)]
    [InlineData("PgVectorProbe", 450)]
    [InlineData("QdrantProbe", 450)]
    [InlineData("RedisProbe", 450)]
    [InlineData("InstallStepCatalog", 350)]
    [InlineData("ValidateConfigStep", 450)]
    [InlineData("CreateDatabaseStep", 450)]
    [InlineData("ValidateVectorStoreStep", 450)]
    [InlineData("SynchronizeSchemaStep", 450)]
    [InlineData("SeedBaseDataStep", 450)]
    [InlineData("SeedAdminStep", 450)]
    [InlineData("PublishConfigStep", 450)]
    [InlineData("VerifyInstallStep", 450)]
    [InlineData("InstallConnectionString", 300)]
    [InlineData("InstallProbeSql", 300)]
    [InlineData("InstallStateEvaluator", 300)]
    [InlineData("InstallProbeErrorDescriber", 300)]
    [InlineData("InstallProbeModels", 600)]
    [InlineData("InstallModels", 600)]
    public void 单类型有效代码行不超过预算(string simpleName, int limit)
    {
        var lines = EffectiveCodeLines(simpleName);
        Assert.True(lines <= limit, $"类型 {simpleName} 有效代码行 {lines} 超过预算 {limit}");
    }

    // 配置自检切片规则（重构项 B）

    /// <summary>
    /// 配置自检薄门面与规则类的有效代码行预算。新增规则类必须同时：
    /// 1) 在本表登记预算，2) 实现 IConfigConsistencyRule 并登记进门面聚合数组（见金丝雀用例）。
    /// </summary>
    private static readonly Dictionary<string, int> ConfigCheckBudgets = new(StringComparer.Ordinal)
    {
        ["ConfigConsistencyValidator"] = 100,
        ["AuthConfigRules"] = 350,
        ["RuntimeConfigRules"] = 350,
        ["SchedulingConfigRules"] = 350,
        ["SecurityConfigRules"] = 350,
        ["AiPlatformConfigRules"] = 350,
        ["AiSkillConfigRules"] = 350,
        ["AiKnowledgeConfigRules"] = 350,
        ["AiKnowledgeOcrConfigRules"] = 350,
        ["AiKnowledgeLayoutConfigRules"] = 350,
        ["AiKnowledgeRetrievalConfigRules"] = 350,
        ["DeploymentConfigRules"] = 350
    };

    [Fact]
    public void 配置自检类型有效代码行不超过预算()
    {
        var files = HostingConfigurationSourceFiles();
        var offenders = ConfigCheckBudgets
            .Where(pair => EffectiveCodeLines(pair.Key, files) > pair.Value)
            .Select(pair => $"{pair.Key}: 有效代码行 > {pair.Value}")
            .ToList();

        Assert.True(offenders.Count == 0, "配置自检类型超预算：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// 金丝雀自证：Consistency/Rules 下每个规则类都必须实现规则契约、无状态，并登记进门面聚合数组。
    /// 防止“新增规则文件却忘记登记”导致的静默失效（规则永远不被执行），也防止新增文件绕开预算登记。
    /// </summary>
    [Fact]
    public void 配置自检规则类必须实现契约并无遗漏登记()
    {
        var validatorType = typeof(ConfigConsistencyValidator);
        var rulesField = validatorType.GetField("Rules",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(rulesField);

        var registered = ((System.Collections.IEnumerable)rulesField!.GetValue(null)!)
            .Cast<object>()
            .Select(rule => rule.GetType())
            .ToList();
        var registeredNames = registered.Select(type => type.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();

        // 编译器为 iterator/async 生成的状态机类型也在同一命名空间，需排除
        var ruleTypes = validatorType.Assembly.GetTypes()
            .Where(type => type.Namespace == ConfigCheckRulesNamespace)
            .Where(type => !type.IsNested && !type.IsDefined(typeof(CompilerGeneratedAttribute)))
            .ToList();
        var declaredNames = ruleTypes.Select(type => type.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();

        Assert.NotEmpty(ruleTypes);
        Assert.Equal(declaredNames, registeredNames);
        Assert.All(declaredNames,
            name => Assert.True(ConfigCheckBudgets.ContainsKey(name), $"规则类 {name} 未在 ConfigCheckBudgets 登记有效行预算"));
        Assert.All(ruleTypes,
            type => Assert.Contains("IConfigConsistencyRule", type.GetInterfaces().Select(item => item.Name)));
        Assert.All(ruleTypes, type => Assert.True(type.IsSealed, $"{type.Name} 应为 sealed（无状态规则类不得被继承）"));
    }

    // 文档切片规则

    /// <summary> （文档模块）：门面文件只做路由与组装，不得夹带 ZIP/NPOI/MigraDoc/解析实现。</summary>
    [Fact]
    public void 文档模块门面不得夹带格式解析与排版实现()
    {
        var offenders = DocumentFacadeFiles
            .SelectMany(FacadeImplementationOffenses)
            .ToList();
        Assert.True(offenders.Count == 0, "文档模块门面残留实现细节：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 文档模块门面实现标记命中金丝雀()
    {
        const string source = "public sealed class Facade { private void Parse() { using var zip = new ZipArchive(stream); } }";
        var hits = FacadeImplementationHits(source).ToList();
        Assert.Equal(["ZipArchive"], hits);
        Assert.Empty(FacadeImplementationHits("public sealed class Facade { public Task Go() => _dispatcher.ExtractAsync(); }"));
    }

    /// <summary> （文档模块）：服务定位只允许出现在作用域适配器与装配扩展文件。</summary>
    [Fact]
    public void 文档模块服务定位调用点必须在白名单文件中()
    {
        var whiteList = new[] { "DocumentRegionDescriberAdapter.cs", DocumentsExtensionsFile };
        var offenders = DocumentsSourceFiles()
            .Where(file => !whiteList.Contains(Path.GetFileName(file), StringComparer.Ordinal))
            .SelectMany(ServiceLocatorCallsInFile)
            .ToList();
        Assert.True(offenders.Count == 0, "文档模块服务定位只能出现在白名单文件：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary> （文档模块）：门面构造依赖 ≤6，其余协作者 ≤8，且全部必选无默认值。</summary>
    [Fact]
    public void 文档模块构造依赖符合预算且均为必选()
    {
        var facades = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(DocumentTextExtractor), nameof(PrintDocumentRenderer),
        };
        var offenders = DocumentsDiRegisteredTypes()
            .SelectMany(type => ConstructorDependencyOffenses(type, facades.Contains(type.Name) ? 6 : 8))
            .ToList();
        Assert.True(offenders.Count == 0, "文档模块构造约束违规：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// 文档模块类型有效行预算（CountEffectiveLines 口径，同名 partial 合并统计）。
    /// 既有类型沿用原预算；其余类型登记复核实测值。新增类型必须先登记，否则全量登记用例失败。
    /// </summary>
    private static readonly Dictionary<string, int> DocumentsTypeBudgets = new(StringComparer.Ordinal)
    {
        ["DocumentTextExtractor"] = 200,
        ["PrintDocumentRenderer"] = 200,
        ["DocumentExtractionDispatcher"] = 200,
        ["DocumentFormatExtractorRegistry"] = 300,
        ["PdfPageProcessor"] = 247,
        ["PdfMixedPageText"] = 82,
        ["PdfLayoutTablePipeline"] = 350,
        ["PdfOcrLadder"] = 350,
        ["PdfSealRecognizer"] = 110,
        ["SealAppendContext"] = 15,
        ["PdfRegionSemanticDescriber"] = 120,
        ["DocumentRegionDescriberAdapter"] = 300,
        ["PlainTextFormatExtractor"] = 450,
        ["WordFormatExtractor"] = 450,
        ["ExcelFormatExtractor"] = 130,
        ["ExcelHeaderDetector"] = 140,
        ["ExtractionAccumulator"] = 22,
        ["PowerPointFormatExtractor"] = 450,
        ["ImageFormatExtractor"] = 86,
        ["HtmlFormatExtractor"] = 200,
        ["JsonlFormatExtractor"] = 130,
        ["PdfFormatExtractor"] = 30,
        ["PdfPagePipeline"] = 119,
        ["PdfOutcomeMerger"] = 125,
        ["LayoutRegionDeduplicator"] = 210,
        ["LayoutDedupResult"] = 10,
        ["ColumnAssigner"] = 120,
        ["ColumnGutterLocator"] = 45,
        ["ColumnCenterClusterer"] = 60,
        ["HyphenLineMerger"] = 80,
        ["LayoutTextCleaner"] = 300,
        ["LayoutFilterAuditItem"] = 15,
        ["LayoutCleanNote"] = 60,
        ["PdfPipelineRun"] = 6,
        ["PrintRequestValidator"] = 300,
        ["PrintFieldValueResolver"] = 300,
        ["PrintFileNameBuilder"] = 300,
        ["HtmlPrintParser"] = 300,
        ["WordTemplateFiller"] = 350,
        ["WordPdfLayoutConverter"] = 450,
        ["WordPrintRenderer"] = 350,
        ["HtmlPrintRenderer"] = 450,
        ["PrintPdfDocumentWriter"] = 300,
        ["PdfExtractionBudget"] = 300,
        ["PdfPageTally"] = 300,
        ["PdfPageRun"] = 125,
        ["PageGeometry"] = 2,
        ["ExportNaming"] = 12,
        ["ExportValueResolver"] = 102,
        ["DocumentsServiceCollectionExtensions"] = 107,
        ["ExcelColumnMap"] = 23,
        ["ExcelDateFormat"] = 47,
        ["ExcelExporter"] = 237,
        ["ExcelImporter"] = 215,
        ["CellTypeConverter"] = 26,
        ["ExcelValueFormatter"] = 53,
        ["CachedDocumentTextExtractor"] = 120,
        ["CrossPageSectionMerger"] = 192,
        ["DocumentResultBuilder"] = 50,
        ["IDocumentFormatExtractor"] = 8,
        ["HeadingGuards"] = 55,
        ["HeadingGuardPatterns"] = 16,
        ["BitmapOps"] = 121,
        ["ConcurrencyGate"] = 60,
        ["DocumentLayoutAnalyzer"] = 115,
        ["LayoutLabelMapper"] = 52,
        ["LayoutLoad"] = 9,
        ["TableDetector"] = 175,
        ["TableDetectionContext"] = 24,
        ["PageNormalizer"] = 198,
        ["PageNumberGuard"] = 47,
        ["PdfReadingOrder"] = 95,
        ["PdfTextLines"] = 84,
        ["RegionOrderer"] = 120,
        ["TextSpan"] = 20,
        ["OcrImageSize"] = 20,
        ["PaddleOcrEngine"] = 176,
        ["LayoutModelRegistry"] = 73,
        ["OcrModelRegistry"] = 164,
        ["PdfRegionAssembler"] = 226,
        ["RegionAssemblyContext"] = 29,
        ["TableSectionAssembler"] = 97,
        ["SealSectionAssembler"] = 24,
        ["FigureCaptionBinder"] = 67,
        ["SectionOrderEmitter"] = 171,
        ["PdfGarbledTextDetector"] = 140,
        ["PdfGarbledTextPatterns"] = 10,
        ["PdfPageRenderer"] = 157,
        ["PdfParsingOptions"] = 7,
        ["IPdfRegionDescriber"] = 10,
        ["TableGeometryGrid"] = 117,
        ["TableHtmlText"] = 171,
        ["TableOfficialRenderer"] = 119,
        ["TableWirelessText"] = 128,
        ["OfficeDocumentDocxGenerator"] = 218,
        ["DocxMarkdownPatterns"] = 12,
        ["PdfExporter"] = 209,
        ["PdfFontResolver"] = 63,
        ["HtmlPrintBlocks"] = 3,
        ["EmailFormatExtractor"] = 294,
        ["EpubFormatExtractor"] = 281,
        ["ExternalDocumentParser"] = 200,
        ["ExternalDocumentResponseMapper"] = 237,
        ["MimeMessageParser"] = 453,
        ["MimeHtmlPatterns"] = 14,
        ["HtmlTagStripPatterns"] = 16,
        ["MsgPropertyReader"] = 154,
        ["OleCompoundFile"] = 259,
        ["MediaRefExtractor"] = 140,
        ["PdfSectionLines"] = 78,
        ["PdfScoredTextLines"] = 62,
        ["RegionAssemblyDraft"] = 23,
        ["RegionAssemblyResult"] = 6,
        ["CrossPageMergeRules"] = 44,
        ["PdfReadablePageStats"] = 15,
        ["PdfPageDegradation"] = 66,
    };

    /// <summary> （文档模块）：全部登记类型的有效代码行不超过预算。</summary>
    [Fact]
    public void 文档模块单类型有效代码行不超过预算()
    {
        foreach (var (simpleName, limit) in DocumentsTypeBudgets)
        {
            var lines = EffectiveCodeLines(simpleName, DocumentsSourceFiles());
            Assert.True(lines <= limit, $"类型 {simpleName} 有效代码行 {lines} 超过预算 {limit}");
        }
    }

    /// <summary>
    ///  （文档模块）：全程序集每个源码类型都必须显式登记行预算，
    /// 杜绝新增大类型只要不登记就逃逸（对齐知识库分块切片范式）。
    /// </summary>
    [Fact]
    public void 文档模块新增类型必须显式登记预算()
    {
        var names = DocumentsSourceFiles()
            .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Where(name => name != "GlobalUsings")
            .Select(name => name.Split('.')[0])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal);

        var missing = names.Where(name => !DocumentsTypeBudgets.ContainsKey(name)).ToList();
        Assert.True(missing.Count == 0, "文档模块新增类型须先登记行预算：\n  " + string.Join("\n  ", missing));
        // 金丝雀：证明判据能命中未登记名，避免规则退化为空跑
        Assert.False(DocumentsTypeBudgets.ContainsKey("DocumentsCanaryNotRegistered"));
    }

    /// <summary>单方法有效代码行上限；存量超限方法登记在白名单内且只减不增。</summary>
    private const int DocumentsMaxMethodLines = 120;

    /// <summary>
    /// 存量超长方法白名单（只减不增）：键为「文件相对路径#方法名」，值为登记时的有效行数。
    /// 方法降到上限内必须移除登记，防止白名单永久化。
    /// </summary>
    private static readonly Dictionary<string, int> DocumentsMethodLengthWhitelist = new(StringComparer.Ordinal)
    {
        // 存量超限方法已拆分降到上限内（Assemble/FromPdfAsync/TryConvert），当前无登记项
    };

    /// <summary> （文档模块）：全部登记方法的单方法有效行不超过上限或白名单登记值。</summary>
    [Fact]
    public void 文档模块单方法有效行数不超过上限且白名单只减不增()
    {
        var root = Path.Combine(LocateBackendRoot(), DocumentsProjectDir);
        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in DocumentsSourceFiles())
        {
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            foreach (var method in MethodLengthScan.OversizedInFile(file, DocumentsMaxMethodLines))
            {
                var key = $"{relative}#{method.Name}";
                if (DocumentsMethodLengthWhitelist.TryGetValue(key, out var registered))
                {
                    seen.Add(key);
                    if (method.EffectiveLines > registered)
                    {
                        offenders.Add($"{key}: {method.EffectiveLines} 行，超过白名单登记值 {registered}");
                    }
                    if (method.EffectiveLines <= DocumentsMaxMethodLines)
                    {
                        offenders.Add($"{key}: 已降到 {method.EffectiveLines} 行（上限 {DocumentsMaxMethodLines}），请从白名单移除");
                    }
                    continue;
                }

                offenders.Add($"{key}: {method.EffectiveLines} 行，超过上限 {DocumentsMaxMethodLines}，请拆分方法或登记白名单");
            }
        }

        foreach (var stale in DocumentsMethodLengthWhitelist.Keys.Where(key => !seen.Contains(key)))
        {
            offenders.Add($"{stale}: 白名单项已不存在（方法被删除或重命名），请清理白名单");
        }

        Assert.True(offenders.Count == 0,
            "文档模块单方法行数门禁未通过：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>金丝雀自证：方法行数判据能命中超长方法样本。</summary>
    [Fact]
    public void 文档模块单方法行数上限应命中超限样本()
    {
        var body = string.Join('\n', Enumerable.Repeat("    var x = 1;", DocumentsMaxMethodLines));
        var sample = $"public sealed class S\n{{\n    public void Big()\n    {{\n{body}\n    }}\n}}\n";

        var oversized = MethodLengthScan.OversizedInSource(sample, DocumentsMaxMethodLines);
        var hit = Assert.Single(oversized);
        Assert.Equal("Big", hit.Name);
        Assert.True(hit.EffectiveLines > DocumentsMaxMethodLines);
    }

    // 缓存适配器规则（Caching.Redis）

    private const string CachingRedisProjectDir = @"framework\MudAdmin.Caching.Redis";

    /// <summary>单方法有效代码行上限，与文档/工作流门禁同口径。</summary>
    private const int CachingRedisMaxMethodLines = 120;

    /// <summary>
    /// Redis 命令白名单：键枚举固定 SCAN、模式删除走批量 DEL；
    /// CONFIG/DEBUG/FLUSH* 等运维破坏性命令不得出现在缓存适配器源码中。
    /// </summary>
    private static readonly HashSet<string> CachingRedisAllowedCommands = new(StringComparer.Ordinal)
    {
        "Keys", "KeyDelete", "DatabaseSize", "Info", "KeyType",
        "StringGet", "StringSet", "StringIncrement", "KeyExists", "KeyExpire",
        "ScriptEvaluate", "SetAdd", "SetRemove", "SetMembers", "HashGetAll", "ListRange",
        "CreateBatch", "Execute", "LockTake", "LockRelease",
        // 非命令成员：用于获取扫描时的连接快照，不是 Redis 命令
        "Multiplexer"
    };

    /// <summary>命令调用形状：服务端/数据库对象调用 + GetDatabase(...) 链式调用。</summary>
    private static readonly Regex CachingRedisCommandPattern = new(
        @"(?:\b(?:server|database|Database|batch)\s*\.\s*|\bGetDatabase\s*\([^)]*\)\s*\.\s*)([A-Za-z_]\w*)",
        RegexOptions.Compiled);

    private static List<string> CachingRedisCommandFiles() => SourceFilesOf(CachingRedisProjectDir)
        .Where(file => Path.GetFileName(file) is "RedisCacheAdmin.cs" or "RedisService.cs" or "RedisKeyScan.cs")
        .ToList();

    private static List<string> CachingRedisCommandCalls(string source)
        => CachingRedisCommandPattern.Matches(source)
            .Select(match => match.Groups[1].Value)
            .Select(static name => name.EndsWith("Async", StringComparison.Ordinal) ? name[..^5] : name)
            .ToList();

    /// <summary> （缓存适配器）：命令调用（含 SCAN/批量删共享核心）必须落在白名单内。</summary>
    [Fact]
    public void 缓存适配器命令调用应落在白名单内()
    {
        var offenders = CachingRedisCommandFiles()
            .SelectMany(file =>
            {
                var name = Path.GetFileName(file);
                return CachingRedisCommandCalls(File.ReadAllText(file))
                    .Where(command => !CachingRedisAllowedCommands.Contains(command))
                    .Select(command => $"{name}: {command}");
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0,
            "缓存适配器出现白名单外的 Redis 命令（新增命令需先评审并登记）：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>金丝雀自证：命令判据能命中白名单外命令且不误伤正常命令。</summary>
    [Fact]
    public void 缓存适配器命令白名单应命中违规样本()
    {
        var calls = CachingRedisCommandCalls("IServer server;\nserver.ConfigGet();\ndatabase.StringGet(\"k\");");

        Assert.Contains("StringGet", calls);
        var offenders = calls.Where(static command => !CachingRedisAllowedCommands.Contains(command)).ToList();
        Assert.Equal(["ConfigGet"], offenders);
    }

    /// <summary> （缓存适配器）：全部类型的单方法有效行不超过上限。</summary>
    [Fact]
    public void 缓存适配器单方法有效行数不超过上限()
    {
        var root = Path.Combine(LocateBackendRoot(), CachingRedisProjectDir);
        var offenders = SourceFilesOf(CachingRedisProjectDir)
            .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .SelectMany(file =>
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                return MethodLengthScan.OversizedInFile(file, CachingRedisMaxMethodLines)
                    .Select(method => $"{relative}#{method.Name}: {method.EffectiveLines} 行，超过上限 "
                                       + CachingRedisMaxMethodLines + "，请拆分方法");
            })
            .ToList();

        Assert.True(offenders.Count == 0,
            "缓存适配器单方法行数门禁未通过：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>金丝雀自证：方法行数判据能命中超长方法样本。</summary>
    [Fact]
    public void 缓存适配器单方法行数上限应命中超限样本()
    {
        var body = string.Join('\n', Enumerable.Repeat("    var x = 1;", CachingRedisMaxMethodLines));
        var sample = $"public sealed class S\n{{\n    public void Big()\n    {{\n{body}\n    }}\n}}\n";

        var hit = Assert.Single(MethodLengthScan.OversizedInSource(sample, CachingRedisMaxMethodLines));
        Assert.Equal("Big", hit.Name);
    }

    /// <summary> （文档模块）：算法与常量辅助类型必须原样保留，不得被重构删除或内联。</summary>
    [Fact]
    public void 文档模块算法辅助类型应原样保留()
    {
        var missing = DocumentsPreservedHelpers.Where(name => !DocumentsTypeExists(name)).ToList();
        Assert.True(missing.Count == 0, "文档模块缺少应保留的算法辅助类型：\n  " + string.Join("\n  ", missing));
    }

    [Fact]
    public void 文档模块辅助类型缺失命中金丝雀()
    {
        Assert.True(DocumentsTypeExists("PdfGarbledTextDetector"));
        Assert.False(DocumentsTypeExists("MissingAlgorithmHelper"));
    }

    // 工作流切片规则

    [SkippableFact]
    public void G_GOD_W1_拆分后的服务构造应无默认值无可空参数且不超依赖上限()
    {
        var composition = ReadCompositionSource();
        Skip.If(composition is null, "Workflow 模块已被裁剪，服务构造门禁显式跳过");

        var index = BuildTypeIndex();
        var registered = ParseRegisteredImplementationNames(composition).ToList();
        var missing = registered.Where(name => !index.ContainsKey(name)).ToList();
        Assert.True(missing.Count == 0, "以下注册实现未在工作流核心程序集找到（改名/移动后未同步门禁）："
                                      + Environment.NewLine + string.Join(Environment.NewLine, missing));

        var offenders = registered
            .Where(name => index.TryGetValue(name, out var type) && type is not null)
            .SelectMany(name => CheckConstructor(index[name], LimitOf(name)))
            .ToList();

        Assert.True(offenders.Count == 0,
            "工作流服务构造约束未通过：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [SkippableFact]
    public void G_GOD_W2_旧实现与表单规则partial应已删除()
    {
        var core = Path.Combine(LocateBackendRoot(), "modules", ModuleName, "Core");
        Skip.If(!Directory.Exists(core), "Workflow 模块已被裁剪，旧实现清理门禁显式跳过");

        foreach (var relative in ObsoleteFiles)
        {
            Assert.False(File.Exists(Path.Combine(core, relative)),
                $"旧实现仍存在：{relative}（应整段迁入拆分后的协作者，不留兼容层/转发 partial）");
        }

        var facade = Path.Combine(core, "Application", "Forms", "WorkflowFormRuleValidator.cs");
        Assert.True(File.Exists(facade), "表单规则门面文件缺失：Application/Forms/WorkflowFormRuleValidator.cs");

        var lines = File.ReadAllLines(facade);
        var effective = CountEffectiveLines(lines);
        Assert.InRange(effective, 1, FacadeMaxEffectiveLines);

        var flows = ControlFlowTokens.Where(token => lines.Any(line => line.Contains(token, StringComparison.Ordinal))).ToList();
        Assert.True(flows.Count == 0,
            "表单规则门面重新承载了规则实现（禁止流程控制结构）：" + string.Join('、', flows));
    }

    [SkippableFact]
    public void G_GOD_W3_工作流源码不得出现服务定位与请求态实例字段()
    {
        var moduleRoot = Path.Combine(LocateBackendRoot(), "modules", ModuleName);
        Skip.If(!Directory.Exists(moduleRoot), "Workflow 模块已被裁剪，服务定位门禁显式跳过");

        var offenders = new List<string>();
        foreach (var sourceText in ArchScan.Snapshots(moduleRoot))
        {
            var source = string.Join('\n', sourceText.Lines);
            offenders.AddRange(FindServiceLocatorHits(sourceText.Path, source));
        }

        Assert.True(offenders.Count == 0,
            "服务定位必须收拢到组合根 " + CompositionRootPathSuffix + "："
            + Environment.NewLine + string.Join(Environment.NewLine, offenders));

        var composition = ReadCompositionSource();
        Skip.If(composition is null, "Workflow 组合根缺失，请求态字段门禁显式跳过");

        // 只查被 DI 注册的服务类型：数据载体（上下文/记录）与静态 helper 本就不持有作用域状态
        var index = BuildTypeIndex();
        var targetTypes = ParseRegisteredImplementationNames(composition)
            .Where(name => index.TryGetValue(name, out _))
            .Select(name => index[name])
            .ToList();
        var fields = targetTypes
            .Where(HasInstanceState)
            .SelectMany(CheckRequestStateFields)
            .ToList();

        Assert.True(fields.Count == 0,
            "Scoped 服务不得持有请求/任务态实例字段：" + Environment.NewLine + string.Join(Environment.NewLine, fields));
    }

    [Fact]
    public void G_GOD_W1_金丝雀_构造判据应命中默认值可空与超依赖()
    {
        var defaults = CheckConstructor(typeof(CanaryDefaults), 8);
        Assert.Contains(defaults, item => item.Contains("默认值", StringComparison.Ordinal));
        Assert.Contains(defaults, item => item.Contains("可空", StringComparison.Ordinal));

        var nullable = CheckConstructor(typeof(CanaryNullable), 8);
        Assert.Contains(nullable, item => item.Contains("可空", StringComparison.Ordinal));

        var tooMany = CheckConstructor(typeof(CanaryTooManyDependencies), 8);
        Assert.Contains(tooMany, item => item.Contains("超过上限", StringComparison.Ordinal));
        // 未登记上限的类型不做依赖数判定，仅守默认值/可空约束
        Assert.Empty(CheckConstructor(typeof(CanaryTooManyDependencies), null));

        var optional = CheckConstructor(typeof(CanaryOptionalPort), 8);
        Assert.DoesNotContain(optional, item => item.Contains("可空", StringComparison.Ordinal));

        Assert.Empty(CheckConstructor(typeof(CanaryClean), 8));

        var sample =
            "services.AddScoped<IFooRepository, FooRepository>();" + Environment.NewLine +
            "services.AddScoped<IWorkflowSubProcessLauncher>(sp => new DeferredSubProcessLauncher(sp));" + Environment.NewLine +
            "services.AddScoped<Lazy<IResourceGrantInheritanceResolver>>(sp =>" + Environment.NewLine +
            "    sp.GetRequiredService<FooRepository>());" + Environment.NewLine +
            "services.AddValidatorsFromAssembly(Assembly);";
        var parsed = ParseRegisteredImplementationNames(sample);
        Assert.Equal(["DeferredSubProcessLauncher", "FooRepository"], parsed);
        Assert.DoesNotContain("IWorkflowSubProcessLauncher", parsed);
        Assert.False(IsInterfaceName("WorkflowEngine"));
        Assert.True(IsInterfaceName("IFooRepository"));
    }

    [Fact]
    public void G_GOD_W2_金丝雀_规则实现判据应命中伪旧样本()
    {
        var legacy = new[]
        {
            "public static class WorkflowFormRuleValidator {",
            "",
            "    private static bool ValidateNodes(JsonElement nodes)",
            "    {",
            "        foreach (var node in nodes.EnumerateArray())",
            "        {",
            "            switch (node.ValueKind)",
            "            {",
            "                case JsonValueKind.Object: return true;",
            "            }",
            "        }",
            "        return false;",
            "    }",
            "}"
        };
        Assert.True(CountEffectiveLines(legacy) > 1);
        var hits = ControlFlowTokens.Where(token => legacy.Any(line => line.Contains(token, StringComparison.Ordinal))).ToList();
        Assert.Contains("foreach (", hits);
        Assert.Contains("switch (", hits);

        var facade = new[]
        {
            "/// <summary>表单规则门面。</summary>",
            "public static class WorkflowFormRuleValidator",
            "{",
            "    public static void ValidateSchema(string? json) => WorkflowFormSchemaValidator.ValidateSchema(json);",
            "}",
            "",
            "    // 说明：规则已迁出。"
        };
        var clean = ControlFlowTokens.Where(token => facade.Any(line => line.Contains(token, StringComparison.Ordinal))).ToList();
        Assert.Empty(clean);
        Assert.InRange(CountEffectiveLines(facade), 1, FacadeMaxEffectiveLines);

        // 旧文件清单必须覆盖重构前的六个 partial 与任务变更上帝类
        Assert.Equal(7, ObsoleteFiles.Length);
        Assert.Contains("Application/WorkflowTaskMutationService.cs", ObsoleteFiles);
        Assert.Contains("Application/Forms/WorkflowFormRuleValidator.Control.cs", ObsoleteFiles);
    }

    [Fact]
    public void G_GOD_W3_金丝雀_服务定位与请求态字段判据应命中样本()
    {
        Assert.Single(FindServiceLocatorHits("/modules/Workflow/Core/Application/WorkflowNotifier.cs",
            "private Task Inner => _provider.GetRequiredService<WorkflowSubProcessService>();"));

        Assert.Empty(FindServiceLocatorHits(CompositionRootPathSuffix,
            "private WorkflowSubProcessService Inner => provider.GetRequiredService<WorkflowSubProcessService>();"));

        Assert.True(IsRequestStateField("_currentRequest"));
        Assert.True(IsRequestStateField("_taskContext"));
        Assert.False(IsRequestStateField("_logger"));
        Assert.False(IsRequestStateField("_taskWriter"));

        var fields = CheckRequestStateFields(typeof(CanaryRequestState));
        Assert.Contains(fields, item => item.Contains("Request"));
    }

    /// <summary>
    ///  ：Command/Query Handler 由 Mediator 源生成器按程序集扫描注册，
    /// 不经过组合根解析，故 G_GOD_W1 覆盖不到；此处补齐构造依赖上限与必选约束。
    /// </summary>
    [SkippableFact]
    public void G_GOD_W4_命令与查询处理器构造依赖不得超过预算且均为必选()
    {
        var assembly = FindWorkflowCoreAssembly();
        Skip.If(assembly is null, "Workflow 模块已被裁剪，处理器构造门禁显式跳过");

        var handlers = assembly.GetTypes().Where(IsMediatorHandler).ToList();
        Assert.True(handlers.Count > 0, "未发现任何 Mediator Handler，判据失效");

        var offenders = handlers.SelectMany(type => CheckConstructor(type, HandlerMaxDependencies)).ToList();
        Assert.True(offenders.Count == 0,
            "处理器构造约束违规：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void G_GOD_W4_金丝雀_处理器识别与预算判据应命中样本()
    {
        Assert.True(IsMediatorHandler(typeof(CanaryHandler)));
        Assert.False(IsMediatorHandler(typeof(CanaryClean)));

        var offenses = CheckConstructor(typeof(CanaryHandler), HandlerMaxDependencies);
        Assert.Contains(offenses, item => item.Contains("超过上限", StringComparison.Ordinal));
        Assert.Empty(CheckConstructor(typeof(CanaryHandler), null));
    }

    /// <summary> ：Engine 协作者必须全部登记显式依赖预算，未登记或超支即红。</summary>
    [SkippableFact]
    public void G_GOD_W5_引擎协作者必须登记依赖预算且不超支()
    {
        var assembly = FindWorkflowCoreAssembly();
        Skip.If(assembly is null, "Workflow 模块已被裁剪，引擎协作者门禁显式跳过");

        var collaborators = assembly.GetTypes()
            .Where(type => string.Equals(type.Namespace, WorkflowEngineNamespace, StringComparison.Ordinal))
            .Where(type => type.IsClass && !type.IsAbstract && !IsRecord(type) && !IsCompilerGenerated(type))
            .ToList();
        Assert.True(collaborators.Count > 0, "未发现引擎协作者，判据失效");

        var unregistered = collaborators
            .Where(type => LimitOf(type.Name) is null)
            .Select(type => type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        Assert.True(unregistered.Count == 0,
            "以下引擎协作者未登记依赖预算：" + Environment.NewLine + string.Join(Environment.NewLine, unregistered));

        var offenders = collaborators
            .SelectMany(type => CheckConstructor(type, LimitOf(type.Name)))
            .ToList();
        Assert.True(offenders.Count == 0,
            "引擎协作者构造约束违规：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void G_GOD_W5_金丝雀_登记缺失判据应可判定()
    {
        Assert.Null(LimitOf("WorkflowNotRegisteredCollaborator"));
        Assert.Equal(10, LimitOf("WorkflowNextTaskPlanner"));
        Assert.Equal(0, LimitOf("NextTaskPlan"));
        Assert.All(DependencyLimits.Values, budget => Assert.True(budget >= 0));
    }

    // AiOrchestration 切片规则（上帝类治理 P0：先把模块纳入既有门禁）

    private const string AiOrchestrationProjectDir = @"modules\AiOrchestration\Core";

    /// <summary>单方法有效代码行上限，与文档/缓存门禁同口径。</summary>
    private const int AiOrchestrationMaxMethodLines = 120;

    /// <summary>
    /// 编排入口/协调类构造依赖预算（框架基础设施参数不计入，口径同 IsCountedDependency）。
    /// 其余未登记类型不做依赖数判定，但仍受“必选无默认值无可空”约束。
    /// </summary>
    private static readonly Dictionary<string, int?> AiOrchestrationConstructorBudgets = new(StringComparer.Ordinal)
    {
        ["AiWorkflowCompiler"] = 8,
        ["AiWorkflowRunner"] = 8,
        ["AiEvalService"] = 8,
        ["AiOrchestrationRunner"] = 8,
        ["AiCheckpointForkService"] = 8,
        ["AiWorkflowRunLifecycle"] = 8,
        ["AiWorkflowRunRecorderFactory"] = 8,
        ["AiReplayService"] = 8,
    };

    /// <summary>
    /// 可空/默认依赖白名单（只减不增）：键为「类型.参数」，值为处置说明。
    /// P2 阶段把可选端口改为必选注入或补 Null 实现后必须移除对应条目。
    /// </summary>
    private static readonly Dictionary<string, string> AiOrchestrationConstructorWhitelist = new(StringComparer.Ordinal)
    {

    };

    /// <summary>
    /// 编排核心类型有效行预算（CountEffectiveLines 口径，同名 partial 合并统计）。
    /// 存量值即重构前复核实测值；P1/P2 拆分后必须同步下调，不得上调。
    /// </summary>
    private static readonly Dictionary<string, int> AiOrchestrationTypeBudgets = new(StringComparer.Ordinal)
    {
        ["AiWorkflowRunSession"] = 413,
        ["AiWorkflowRunCommands"] = 47,
        ["AiMacroSubgraph"] = 213,
        ["AiNodeAttemptExecutor"] = 194,
        ["AiWorkflowRunSupport"] = 190,
        ["AiMacroRuntime"] = 136,
        ["ParallelMacroExecutor"] = 121,
        ["AiWorkflowRunner"] = 109,
        ["AiWorkflowRunLifecycle"] = 140,
        ["LoopMacroExecutor"] = 80,
        ["AiMacroExecutorBase"] = 60,
        ["BranchExecution"] = 47,
        ["AiBranchRouter"] = 31,
        ["IAiMacroExecutor"] = 30,
        ["AiWorkflowCompiler"] = 158,
        ["TopologyRule"] = 158,
        ["ScopeRule"] = 126,
        ["BranchRule"] = 115,
        ["TemplateReferenceRule"] = 99,
        ["AiCompileRuleSupport"] = 84,
        ["NodeIdentityRule"] = 76,
        ["InputMapRule"] = 45,
        ["InputBindingRule"] = 66,
        ["RetryPolicyRule"] = 44,
        ["EdgeRule"] = 42,
        ["VariableRule"] = 33,
        ["GraphReachability"] = 27,
        ["CompileContext"] = 16,
        ["IAiCompileRule"] = 5,
        ["AiEvalSetBuilder"] = 66,
        ["AiEvalBatchRunner"] = 130,
        ["AiEvalBatchSupport"] = 133,
        ["AiEvalJudge"] = 103,
        ["AiEvalReportComposer"] = 91,
        ["AiEvalJsonCodec"] = 82,
        ["AiEvalService"] = 50,
        ["AiEvalLog"] = 13,
        ["AiEvalTraceSupport"] = 81,
        ["AiEvalRegression"] = 41,
        ["AiEvalRegressionLog"] = 14,
        ["AiEvalAutoRegressionOptions"] = 15,
        ["AiEvalFromRunDtos"] = 2,
        ["AiEvalFromRunService"] = 73,
        ["AiEvalAutoRegressionService"] = 72,
        ["AiWorkflowRunFailureSupport"] = 30,
        ["AiCheckpointForkService"] = 323,
        ["AiCompiledWorkflowGuard"] = 38,
        ["AiWorkflowRunRecorderFactory"] = 21,
        ["AiOrchestrationRunner"] = 286,
        ["AiEventRecordingPorts"] = 372,
        ["AiExpressionParser"] = 341,
        ["AiAgentTemplateSeeds"] = 49,
        ["AiAgentTemplateResearchSeeds"] = 186,
        ["AiAgentTemplateDataSeeds"] = 257,
        ["AiCanvasState"] = 257,
        ["AiWorkflowRunRecorder"] = 237,
        ["AiCanvasValueResolver"] = 216,
        ["AiNodeParamSchema"] = 215,
        ["AiExpressionEvaluator"] = 201,
        ["AiNodeComponentRegistry"] = 217,
        ["LlmNodeHandler"] = 148,
        ["AiOrchestrationEntityMappings"] = 205,
        ["AiReplayService"] = 174,
        ["AiWorkflowRunStore"] = 176,
        ["AiBranchGateEvaluator"] = 155,
        ["AiWorkflowRunModels"] = 141,
        ["AiWorkflowDslCodec"] = 135,
        ["AiNodeParams"] = 130,
    ["AiNodeStreamPump"] = 34,
    ["AiNodeModelParameters"] = 20,
    ["AiJsonValue"] = 34,
        ["AgentNodeHandler"] = 88,
        ["AiReplayStateBuilder"] = 123,
        ["AiNodeExecutionContext"] = 112,
        ["AiAgentTemplateApplier"] = 97,
        ["AiNodeUiWidgets"] = 29,
        ["AiOrchestrationStreamObserver"] = 99,
        ["AiEvalRunStore"] = 94,
        ["RetryPolicy"] = 94,
        ["AiOrchestrationInstallSeedContributor"] = 92,
        ["AiGateConditions"] = 84,
        ["AiRunObserverPipeline"] = 89,
        ["AiExpressionFunctions"] = 78,
        ["AiVariableTemplateRenderer"] = 77,
        ["AiOrchestrationModule"] = 86,
        ["SysAiWorkflowRun"] = 73,
        ["ApprovalNodeHandler"] = 73,
        ["MessageNodeHandler"] = 69,
        ["RetrievalNodeHandler"] = 64,
        ["ToolNodeHandler"] = 62,
        ["UserFillUpNodeHandler"] = 57,
        ["AiExecutionEventStore"] = 51,
        ["AiAgentTemplateReadModel"] = 50,
        ["AiEvalSetStore"] = 48,
        ["AiOrchestrationOptions"] = 45,
        ["AiCompiledWorkflow"] = 43,
        ["AiEvalModels"] = 41,
        ["AiWorkflowCheckpointStore"] = 40,
        ["IAiReplayEventSink"] = 38,
        ["CodeNodeHandler"] = 34,
        ["AiEvalCaseStore"] = 32,
        ["IAiNodeHandler"] = 31,
        ["VariableNodeHandler"] = 28,
        ["AiAgentTemplateStore"] = 25,
        ["AiReplayContracts"] = 24,
        ["SysAiEvalRun"] = 23,
        ["IAiWorkflowRunStore"] = 23,
        ["AiReplayOptions"] = 22,
        ["AiEvalDtos"] = 47,
        ["AiWorkflowRunViews"] = 23,
        ["BeginNodeHandler"] = 21,
        ["AiGraphBenefitOptions"] = 20,
        ["SysAiAgentTemplate"] = 18,
        ["SysAiWorkflowCheckpoint"] = 16,
        ["SysAiEvalCase"] = 15,
        ["SysAiExecutionEvent"] = 14,
        ["SysAiEvalSet"] = 14,
        ["IAiEvalRunStore"] = 13,
        ["IAiWorkflowRunOpsQueries"] = 12,
        ["IAiEvalRunOpsQueries"] = 12,
        ["AiWorkflowRunOpsQueries"] = 75,
        ["AiEvalRunOpsQueries"] = 95,
        ["AiRunRecordOpsDtos"] = 50,
        ["AiRunRecordViews"] = 55,
        ["AiExpressionNode"] = 11,
        ["IAiEvalSetStore"] = 10,
        ["UnavailableAiEvalExecutionPort"] = 10,
        ["ConditionNodeHandler"] = 10,
        ["CategorizeNodeHandler"] = 9,
        ["ScoredNodeHandler"] = 9,
        ["SwitchNodeHandler"] = 9,
        ["IAiWorkflowCheckpointStore"] = 8,
        ["IAiEvalCaseStore"] = 8,
        ["IAiAgentTemplateStore"] = 7,
    };

    /// <summary>
    /// 存量超长方法白名单（只减不增）：键为「文件相对路径#方法名」，值为登记时的有效行数。
    /// 方法降到上限内必须移除登记，防止白名单永久化。
    /// </summary>
    private static readonly Dictionary<string, int> AiOrchestrationMethodLengthWhitelist = new(StringComparer.Ordinal);

    /// <summary>（AiOrchestration）：全部登记类型的有效代码行不超过预算。</summary>
    [Fact]
    public void G_GOD_A2_AiOrchestration_单类型有效代码行不超过预算()
    {
        var files = AiOrchestrationSourceFiles();
        foreach (var (simpleName, limit) in AiOrchestrationTypeBudgets)
        {
            var lines = EffectiveCodeLines(simpleName, files);
            Assert.True(lines <= limit, $"类型 {simpleName} 有效代码行 {lines} 超过预算 {limit}");
        }
    }

    /// <summary>（AiOrchestration）：源码中出现的类型文件必须显式登记行预算，杜绝新增大类型逃逸。</summary>
    [Fact]
    public void G_GOD_A3_AiOrchestration_新增类型必须登记预算()
    {
        var names = AiOrchestrationSourceFiles()
            .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Where(name => name != "GlobalUsings")
            .Select(name => name.Split('.')[0])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal);

        var missing = names.Where(name => !AiOrchestrationTypeBudgets.ContainsKey(name)).ToList();
        Assert.True(missing.Count == 0, "AiOrchestration 新增类型须先登记行预算：\n  " + string.Join("\n  ", missing));
        Assert.False(AiOrchestrationTypeBudgets.ContainsKey("AiOrchestrationCanaryNotRegistered"));
        Assert.True(AiOrchestrationTypeBudgets.ContainsKey("AiWorkflowCompiler"));
    }

    /// <summary>（AiOrchestration）：单方法有效行不超过上限或白名单登记值，白名单只减不增。</summary>
    [Fact]
    public void G_GOD_A4_AiOrchestration_单方法有效行数不超过上限且白名单只减不增()
    {
        var root = Path.Combine(LocateBackendRoot(), AiOrchestrationProjectDir);
        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in AiOrchestrationSourceFiles())
        {
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            foreach (var method in MethodLengthScan.OversizedInFile(file, AiOrchestrationMaxMethodLines))
            {
                var key = $"{relative}#{method.Name}";
                if (AiOrchestrationMethodLengthWhitelist.TryGetValue(key, out var registered))
                {
                    seen.Add(key);
                    if (method.EffectiveLines > registered)
                    {
                        offenders.Add($"{key}: {method.EffectiveLines} 行，超过白名单登记值 {registered}");
                    }

                    if (method.EffectiveLines <= AiOrchestrationMaxMethodLines)
                    {
                        offenders.Add($"{key}: 已降到 {method.EffectiveLines} 行（上限 {AiOrchestrationMaxMethodLines}），请从白名单移除");
                    }

                    continue;
                }

                offenders.Add($"{key}: {method.EffectiveLines} 行，超过上限 {AiOrchestrationMaxMethodLines}，请拆分方法或登记白名单");
            }
        }

        foreach (var stale in AiOrchestrationMethodLengthWhitelist.Keys.Where(key => !seen.Contains(key)))
        {
            offenders.Add($"{stale}: 白名单项已不存在（方法被删除或重命名），请清理白名单");
        }

        Assert.True(offenders.Count == 0,
            "AiOrchestration 单方法行数门禁未通过：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// （AiOrchestration）：DI 注册实现的构造依赖不超预算、必选无默认值无可空；
    /// 已知可选端口先登记白名单（只减不增），修复后移除。
    /// </summary>
    [SkippableFact]
    public void G_GOD_A1_AiOrchestration_构造依赖符合预算且均为必选()
    {
        var types = AiOrchestrationDiRegisteredTypes();
        Skip.If(types.Count == 0, "AiOrchestration 模块已被裁剪，构造门禁显式跳过");

        var offenders = new List<string>();
        foreach (var type in types)
        {
            var offenses = AiOrchestrationConstructorOffenses(type,
                AiOrchestrationConstructorBudgets.GetValueOrDefault(type.Name));
            foreach (var offense in offenses)
            {
                // offense 形如「类型: 依赖 N > M」或「类型.参数: 存在默认值 / 可空引用依赖」；
                // 只有白名单登记的可选端口依赖可豁免，依赖数超限与其他构造违规一律拦截。
                var segments = offense.Split(':');
                if (segments.Length == 2 && AiOrchestrationConstructorWhitelist.ContainsKey(segments[0].Trim()))
                {
                    continue;
                }

                offenders.Add(offense);
            }
        }

        Assert.True(offenders.Count == 0,
            "AiOrchestration 构造约束违规：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
        // 可选端口依赖已全部改为必选注入，白名单须保持清空（只减不增）
        Assert.Empty(AiOrchestrationConstructorWhitelist);
    }

    /// <summary>（AiOrchestration）：源码不得出现服务定位；DI 注册实现不得持有请求/运行态实例字段。</summary>
    [SkippableFact]
    public void G_GOD_A5_AiOrchestration_不得出现服务定位与请求态实例字段()
    {
        var moduleRoot = Path.Combine(LocateBackendRoot(), AiOrchestrationProjectDir);
        Skip.If(!Directory.Exists(moduleRoot), "AiOrchestration 模块已被裁剪，服务定位门禁显式跳过");

        var offenders = new List<string>();
        foreach (var sourceText in ArchScan.Snapshots(moduleRoot))
        {
            if (sourceText.Path.Replace('\\', '/').EndsWith("/AiOrchestrationModule.cs", StringComparison.OrdinalIgnoreCase))
            {
                continue; // 组合根是服务定位的唯一合法位置
            }

            var source = string.Join('\n', sourceText.Lines);
            offenders.AddRange(FindServiceLocatorHits(sourceText.Path, source));
        }

        Assert.True(offenders.Count == 0,
            "AiOrchestration 服务定位只能收拢到模块组合根：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));

        var fields = AiOrchestrationDiRegisteredTypes()
            .Where(HasInstanceState)
            .SelectMany(CheckRequestStateFields)
            .ToList();
        Assert.True(fields.Count == 0,
            "Scoped 服务不得持有请求/运行态实例字段：" + Environment.NewLine + string.Join(Environment.NewLine, fields));
    }

    /// <summary>金丝雀自证：AiOrchestration 判据能命中未登记类型与组合根解析。</summary>
    [Fact]
    public void G_GOD_A6_金丝雀_登记缺失与组合根解析判据应可判定()
    {
        Assert.Null(AiOrchestrationConstructorBudgets.GetValueOrDefault("AiOrchestrationNotRegistered"));
        Assert.Equal(8, AiOrchestrationConstructorBudgets.GetValueOrDefault("AiWorkflowRunner"));
        Assert.All(AiOrchestrationTypeBudgets.Values, budget => Assert.True(budget >= 0));

        var composition = ReadAiOrchestrationComposition();
        Assert.False(string.IsNullOrEmpty(composition));
        var registered = AiOrchestrationCompositionTypeNames(composition!);
        Assert.Contains("AiWorkflowCompiler", registered);
        Assert.Contains("AiWorkflowRunner", registered);
        Assert.Contains("AiEvalService", registered);
        Assert.Contains("AiOrchestrationRunner", registered);
    }

    /// <summary>
    /// 模块组合根注册的实现类型短名：通用 Add* 解析之外，补 ServiceDescriptor.Scoped&lt;TService, TImpl&gt;()
    /// 变量 + Replace 形态（编排入口即此形态），避免入口类逃逸出构造门禁。
    /// </summary>
    private static List<string> AiOrchestrationCompositionTypeNames(string composition)
    {
        var names = ParseRegisteredImplementationNames(composition).ToList();
        foreach (Match match in Regex.Matches(composition,
                     @"ServiceDescriptor\.(?:Scoped|Transient|Singleton)<(?<args>[^>]+)>"))
        {
            var parts = match.Groups["args"].Value.Split(',');
            names.Add(parts[^1].Trim().Split('.')[^1]);
        }

        return names.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>未登记预算的类型只做“必选无默认值无可空”判定，不限制依赖数。</summary>
    private static List<string> AiOrchestrationConstructorOffenses(Type type, int? limit)
        => limit is null
            ? ConstructorDependencyOffenses(type, int.MaxValue)
            : ConstructorDependencyOffenses(type, limit.Value);

    private static List<string> AiOrchestrationSourceFiles() => SourceFilesOf(AiOrchestrationProjectDir);

    private static string? ReadAiOrchestrationComposition()
    {
        var path = Path.Combine(LocateBackendRoot(), AiOrchestrationProjectDir, "AiOrchestrationModule.cs");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    private static List<Type> AiOrchestrationDiRegisteredTypes()
    {
        var composition = ReadAiOrchestrationComposition();
        if (composition is null)
        {
            return [];
        }

        var assembly = FindAiOrchestrationCoreAssembly();
        if (assembly is null)
        {
            return [];
        }

        return AiOrchestrationCompositionTypeNames(composition)
            .Select(name => assembly.GetTypes().FirstOrDefault(candidate => candidate.Name == name))
            .OfType<Type>()
            .Where(type => type.IsClass && !type.IsAbstract)
            .ToList();
    }

    private static Assembly? FindAiOrchestrationCoreAssembly()
        => DependencyTests.ModuleAssemblies.FirstOrDefault(
            candidate => string.Equals(candidate.GetName().Name, "MudAdmin.Modules.AiOrchestration.Core",
                StringComparison.Ordinal));

    // 条件表达式切片规则（重构项 H）

    private const string WorkflowCoreDir = @"modules\Workflow\Core";

    /// <summary>旧静态大工具类的 partial 分片：逻辑已整段迁入 Domain/Conditions 协作者。</summary>
    private static readonly string[] WorkflowConditionObsoleteFiles =
    [
        "Domain/WorkflowCondition.Expression.cs",
        "Domain/WorkflowCondition.ExpressionLexer.cs",
    ];

    /// <summary>条件表达式门面与协作者的有效代码行预算（同名 partial 合并统计）。</summary>
    private static readonly Dictionary<string, int> WorkflowConditionBudgets = new(StringComparer.Ordinal)
    {
        ["WorkflowCondition"] = FacadeMaxEffectiveLines,
        ["WorkflowConditionDsl"] = 300,
        ["WorkflowConditionExpressionLexer"] = 300,
        ["WorkflowConditionExpressionParser"] = 300,
        ["WorkflowConditionExpressionEvaluator"] = 300,
        ["WorkflowConditionTemplate"] = 300,
        ["WorkflowConditionSyntaxValidator"] = 300,
        ["WorkflowConditionReferenceExtractor"] = 300,
        ["WorkflowConditionValueConverter"] = 300,
    };

    [SkippableFact]
    public void 条件表达式旧partial分片应已删除且门面只委托()
    {
        var core = Path.Combine(LocateBackendRoot(), "modules", ModuleName, "Core");
        Skip.If(!Directory.Exists(core), "Workflow 模块已被裁剪，条件表达式门面门禁显式跳过");

        foreach (var relative in WorkflowConditionObsoleteFiles)
        {
            Assert.False(File.Exists(Path.Combine(core, relative)), $"旧条件表达式分片仍存在：{relative}");
        }

        var facade = Path.Combine(core, "Domain", "WorkflowCondition.cs");
        Assert.True(File.Exists(facade), "条件表达式门面文件缺失：Domain/WorkflowCondition.cs");

        var lines = File.ReadAllLines(facade);
        Assert.InRange(CountEffectiveLines(lines), 1, FacadeMaxEffectiveLines);
        var flows = ControlFlowTokens
            .Where(token => lines.Any(line => line.Contains(token, StringComparison.Ordinal)))
            .ToList();
        Assert.True(flows.Count == 0,
            "条件表达式门面重新承载了流程控制：" + string.Join('、', flows));
    }

    [Fact]
    public void 条件表达式门面与协作者有效代码行不超过预算()
    {
        var files = SourceFilesOf(WorkflowCoreDir);
        var offenders = WorkflowConditionBudgets
            .Where(pair => EffectiveCodeLines(pair.Key, files) > pair.Value)
            .Select(pair => $"{pair.Key}: 有效代码行 > {pair.Value}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "条件表达式类型超预算：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// 金丝雀自证：Domain/Conditions 下新增的 WorkflowCondition* 协作者必须登记预算，
    /// 防止"新增文件绕开预算登记"导致门禁静默失效。既有 AST/路径/值对象与公共门面不在本表口径内。
    /// </summary>
    [Fact]
    public void 条件表达式新增协作者必须登记预算()
    {
        var files = SourceFilesOf(WorkflowCoreDir)
            .Where(file => file.Contains(
                $"{Path.DirectorySeparatorChar}Domain{Path.DirectorySeparatorChar}Conditions{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal))
            .ToList();

        var declared = files
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name is not null && name.StartsWith("WorkflowCondition", StringComparison.Ordinal))
            .Where(name => name is not ("WorkflowConditionAst" or "WorkflowConditionPath"
                or "WorkflowConditionValue"))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(declared);
        Assert.Equal(
            WorkflowConditionBudgets.Keys
                .Where(name => name != "WorkflowCondition")
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray(),
            declared);
    }

    /// <summary>表单校验目录：六类职责边界清楚的纯函数校验器，新增类型必须登记预算。</summary>
    private const string WorkflowFormValidationDir = @"modules\Workflow\Core\Application\Forms\Validation";

    /// <summary>
    /// 表单校验六类的有效代码行预算（同名 partial 合并统计）。
    /// 预算取当前实测值的少量余量：超预算即说明职责在膨胀，需先拆协作者再放行。
    /// </summary>
    private static readonly Dictionary<string, int> WorkflowFormValidationBudgets = new(StringComparer.Ordinal)
    {
        ["WorkflowFormSchemaValidator"] = 560,
        ["WorkflowFormControlRules"] = 540,
        ["WorkflowFormDataValidator"] = 520,
        ["WorkflowFormFieldAccessor"] = 390,
        ["WorkflowFormValueRules"] = 290,
        ["WorkflowFormCalculationEngine"] = 305,
    };

    [Fact]
    public void 表单校验六类有效代码行不超过预算()
    {
        var files = SourceFilesOf(WorkflowCoreDir);
        var offenders = WorkflowFormValidationBudgets
            .Where(pair => EffectiveCodeLines(pair.Key, files) > pair.Value)
            .Select(pair => $"{pair.Key}: 有效代码行 > {pair.Value}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "表单校验类型超预算：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// 金丝雀自证：Validation 目录下新增的 WorkflowForm* 类型必须登记预算，
    /// 防止"新增分片绕开预算登记"导致门禁静默失效。
    /// </summary>
    [SkippableFact]
    public void 表单校验新增类型必须登记预算()
    {
        var dir = Path.Combine(LocateBackendRoot(), WorkflowFormValidationDir);
        Skip.If(!Directory.Exists(dir), "Workflow 表单校验目录不存在，预算登记门禁显式跳过");

        var declared = Directory.EnumerateFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)
            .Where(file => !IsBuildOutput(file))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Select(name => name.Split('.')[0])
            .Where(name => name.StartsWith("WorkflowForm", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(declared);
        Assert.Equal(
            WorkflowFormValidationBudgets.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
            declared);
    }

    // 切片共用判据实现

    internal static bool IsOldGodClassFile(string? fileName)
        => fileName is "InstallService.Probes.cs" or "InstallService.Seeding.cs"
               or "InstallService.VectorStore.cs" or "InstallService.Quartz.cs";

    /// <summary>文档模块源码文件绝对路径（排除 obj/bin）。</summary>
    internal static IReadOnlyList<string> DocumentsSourceFiles()
        => SourceFilesOf(DocumentsProjectDir);

    internal static bool DocumentsTypeExists(string simpleName)
        => typeof(DocumentTextExtractor).Assembly.GetTypes().Any(type => type.Name == simpleName);

    /// <summary> ：知识库切片不得保留旧上帝类分片文件，门面文件行数受预算约束。</summary>
    [Fact]
    public void 知识库模块不得保留旧上帝类实现文件()
    {
        var offenders = KnowledgeStageSourceFiles()
            .Select(Path.GetFileName)
            .Where(name => name is not null
                && name is not ("AiKnowledgeIndexer.cs" or "AiKnowledgeRetriever.cs" or "AiKnowledgePreviewer.cs")
                && (name.StartsWith("AiKnowledgeIndexer.", StringComparison.Ordinal)
                    || name.StartsWith("AiKnowledgeRetriever.", StringComparison.Ordinal)
                    || name.StartsWith("AiKnowledgePreviewer.", StringComparison.Ordinal)))
            .ToList();
        Assert.True(offenders.Count == 0, "知识库切片仍存在旧上帝类分片文件：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary> ：知识库 DI 类型构造无默认值、无可空引用，门面 ≤6、阶段/协调器 ≤8（不设类型豁免）。</summary>
    [Fact]
    public void 知识库模块构造依赖符合预算且均为必选()
    {
        var types = KnowledgeDiRegisteredTypes();
        Assert.Contains(types, type => type.Name == "AiKnowledgeIndexer");
        Assert.Contains(types, type => type.Name == "AiKnowledgeRetriever");
        Assert.Contains(types, type => type.Name == "AiKnowledgePreviewer");
        var facadeNames = new HashSet<string>(["AiKnowledgeIndexer", "AiKnowledgeRetriever", "AiKnowledgePreviewer"],
            StringComparer.Ordinal);
        var offenders = types
            .SelectMany(type => ConstructorDependencyOffensesStrict(type, facadeNames.Contains(type.Name) ? 6 : 8))
            .ToList();
        Assert.True(offenders.Count == 0, "知识库模块构造约束违规：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 严格构造依赖计数命中金丝雀()
    {
        var offenses = ConstructorDependencyOffensesStrict(typeof(GodClassFrameworkOnlyCanary), 6);
        Assert.Contains(offenses, item => item.Contains("依赖 7 > 6", StringComparison.Ordinal));
        var nullableOffenses = ConstructorDependencyOffensesStrict(typeof(GodClassCanary), 8);
        Assert.Contains(nullableOffenses, item => item.Contains("默认值", StringComparison.Ordinal));
        Assert.Contains(nullableOffenses, item => item.Contains("可空引用", StringComparison.Ordinal));
    }

    /// <summary> ：知识库拆分目录（Indexing/Retrieval）内不得出现服务定位调用。</summary>
    [Fact]
    public void 知识库拆分目录不得出现服务定位()
    {
        var offenders = KnowledgeStageSourceFiles().SelectMany(ServiceLocatorCallsInFile).ToList();
        Assert.True(offenders.Count == 0, "知识库拆分目录出现服务定位：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// 知识库切片类型有效行预算（同名 partial 合并统计）。
    /// 旧 AiKnowledgeRepository 已拆为下列端口实现与检索读者，全部按单类 ≤450 约束。
    /// </summary>
    private static readonly Dictionary<string, int> KnowledgeTypeBudgets = new(StringComparer.Ordinal)
    {
        ["AiKnowledgeIndexer"] = 80,
        ["AiKnowledgeRetriever"] = 80,
        ["AiKnowledgePreviewer"] = 180,
        ["AiKnowledgeStore"] = 450,
        ["AiKnowledgeDocumentStore"] = 450,
        ["AiKnowledgeIndexLeaseStore"] = 450,
        ["AiKnowledgeIndexPublicationStore"] = 450,
        ["AiKnowledgeVectorOutboxStore"] = 450,
        ["AiKnowledgeRetrievalReadStore"] = 450,
        ["AiKnowledgeKeywordSearchReader"] = 450,
        ["PgVectorVectorStore"] = 520,
        // 分块切片：门面只做编排，预设算法/区域语义/坐标回填各自受预算约束（新增类型必须登记）
        ["KnowledgeChunker"] = 210,
        ["KnowledgeChunkingStrategies"] = 110,
        ["KnowledgeChunkPostProcessor"] = 40,
        ["AiKnowledgeChunkPipelineDsl"] = 380,
        ["AiKnowledgeChunkPipelineExecution"] = 170,
        ["AiKnowledgeChunkPipelineInterpreter"] = 315,
        ["AiKnowledgeChunkPipelineTransforms"] = 117,
        ["AiKnowledgeManualChunkBoundaries"] = 160,
        ["ParentChildChunker"] = 200,
        ["RegionSemanticApplier"] = 140,
        ["TablePresetChunker"] = 110,
        ["PresentationChunker"] = 110,
        ["ChunkCoordinateFiller"] = 70,
        // qa 门控由扩展名白名单改为内容形态判定，新增信号识别约 15 行（docx/pdf 抽取文本同享该入口）
        ["QaChunkParser"] = 340,
        ["TableRowGrouper"] = 220,
        ["RecursiveChunkingStrategy"] = 200,
        ["SemanticChunker"] = 180,
        ["SemanticChunkingStrategy"] = 110,
        ["HierarchicalMergerChunkingStrategy"] = 100,
        ["NaiveChunkMerger"] = 90,
        ["TokenWindowSplitter"] = 80,
        ["TokenAwareChunkingStrategy"] = 80,
        ["ChunkCoordinateContract"] = 70,
        ["SectionRegions"] = 70,
        ["TextSpan"] = 60,
        ["TextChunk"] = 60,
        ["ChunkingOptions"] = 60,
        ["RuneBoundary"] = 60,
        ["IChunkingStrategy"] = 60,
        ["ChunkRequest"] = 60,
        ["ChunkPolicy"] = 60,
        ["ChunkSizingOverride"] = 60,
        ["PrecedingText"] = 60,
        ["ChunkingNoteCodes"] = 40,
        ["EffectiveChunkingSpec"] = 260
    };

    /// <summary>
    ///  ：分块切片每个类型都必须显式登记行预算，新增协作者不得落回默认值而绕过门禁。
    /// </summary>
    [Fact]
    public void 知识库分块切片类型必须显式登记预算()
    {
        var names = SourceFilesOf(KnowledgeChunkingDir)
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Select(name => name.Split('.')[0])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal);

        var missing = names.Where(name => !KnowledgeTypeBudgets.ContainsKey(name)).ToList();
        Assert.True(missing.Count == 0, "知识库分块切片新增类型须先登记行预算：\n  " + string.Join("\n  ", missing));
        // 金丝雀：证明判据能命中未登记名，避免规则退化为空跑
        Assert.False(KnowledgeTypeBudgets.ContainsKey("KnowledgeChunkingCanaryNotRegistered"));
    }

    /// <summary> ：知识库切片（Indexing/Retrieval/Persistence/Chunking）单类型有效代码行不超过预算。</summary>
    [Fact]
    public void 知识库单类型有效代码行不超过预算()
    {
        var files = KnowledgeSliceBudgetSourceFiles();
        var typeNames = files
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Select(name => name.Split('.')[0])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal);

        foreach (var typeName in typeNames)
        {
            var limit = KnowledgeTypeBudgets.GetValueOrDefault(typeName, 450);
            var lines = EffectiveCodeLines(typeName, files);
            Assert.True(lines <= limit, $"类型 {typeName} 有效代码行 {lines} 超过预算 {limit}");
        }
    }

    /// <summary>
    ///  ：端口实现只注入自身职责所需依赖；禁止注入其它端口（防止把上帝仓储包回一个门面）。
    /// </summary>
    [Fact]
    public void 知识库端口实现不得注入其它端口且构造依赖不超预算()
    {
        var ports = KnowledgePortInterfaces();
        var expected = new[]
        {
            "IAiKnowledgeStore", "IAiKnowledgeDocumentStore", "IAiKnowledgeIndexLeaseStore",
            "IAiKnowledgeIndexPublicationStore", "IAiKnowledgeVectorOutboxStore",
            "IAiKnowledgeRetrievalReadStore", "IAiKnowledgeKeywordSearch"
        };
        foreach (var name in expected)
        {
            Assert.Contains(ports, type => type.Name == name);
        }

        var offenders = new List<string>();
        foreach (var port in ports)
        {
            var implementations = KnowledgePersistenceTypes()
                .Where(type => port.IsAssignableFrom(type))
                .ToList();
            Assert.True(implementations.Count > 0, $"端口缺少实现：{port.Name}");

            foreach (var implementation in implementations)
            {
                offenders.AddRange(ConstructorDependencyOffensesStrict(implementation, 6));
                var injectedPorts = implementation
                    .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .SelectMany(constructor => constructor.GetParameters())
                    .Select(parameter => parameter.ParameterType)
                    .Where(type => type != port && ports.Contains(type))
                    .Select(type => type.Name);
                offenders.AddRange(injectedPorts.Select(name => $"{implementation.Name}: 注入其它端口 {name}"));
            }
        }

        Assert.True(offenders.Count == 0, "知识库端口实现依赖违规：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary> ：知识库端口接口方法数 ≤12，避免拆分后出现新的宽接口。</summary>
    [Fact]
    public void 知识库端口接口方法数不超过十二()
    {
        var ports = KnowledgePortInterfaces();
        Assert.NotEmpty(ports);
        foreach (var port in ports)
        {
            var methods = port.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            Assert.True(methods.Length > 0, $"端口没有方法：{port.Name}");
            Assert.True(methods.Length <= 12, $"{port.Name} 方法数 {methods.Length} 超过预算 12");
        }
    }

    /// <summary> ：旧上帝仓储文件必须删除，且不得用聚合门面把端口包回宽接口。</summary>
    [Fact]
    public void 知识库旧仓储文件与聚合门面不得存在()
    {
        var persistenceFiles = SourceFilesOf(KnowledgePersistenceDir).Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(persistenceFiles,
            name => name!.StartsWith("AiKnowledgeRepository", StringComparison.Ordinal));

        var portsDir = Path.Combine(LocateBackendRoot(), KnowledgeProjectDir, "Application", "Ports");
        Assert.False(File.Exists(Path.Combine(portsDir, "IAiKnowledgeRepository.cs")),
            "旧端口接口仍存在：IAiKnowledgeRepository.cs");

        var facade = typeof(AiKnowledgeModule).Assembly.GetTypes().Any(type =>
            type.Namespace is not null
            && type.Namespace.StartsWith("MudAdmin.Modules.AiKnowledge", StringComparison.Ordinal)
            && type.Name.Contains("Facade", StringComparison.Ordinal));
        Assert.False(facade, "知识库模块出现聚合门面类型");
    }

    /// <summary>
    ///  （持久化适配）：实体映射贡献者按文件计预算；
    /// 新增贡献者若超预算必须在同一变更集里调低，不得先合入后再补测试。
    /// </summary>
    [Fact]
    public void 实体映射贡献者有效代码行不超过预算()
    {
        var files = EntityMappingsSourceFiles();
        Assert.NotEmpty(files);
        var offenders = files
            .Where(file => File.ReadAllText(file).Split('\n')
                .Select(line => line.TrimEnd('\r'))
                .Count(line => line.Length > 0 && !line.TrimStart().StartsWith("//", StringComparison.Ordinal)) > 350)
            .Select(Path.GetFileName)
            .ToList();

        Assert.True(offenders.Count == 0, "实体映射贡献者超预算：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary> ：知识库 DI 拆分类型不得持有实例可变字段（请求态只能放运行上下文）。</summary>
    [Fact]
    public void 知识库模块不得保存运行态可变字段()
    {
        var files = KnowledgeStageSourceFiles();
        var offenders = KnowledgeDiRegisteredTypes()
            .SelectMany(type => RuntimeMutableFields(type, files.Where(file =>
                BelongsToType(file, type.Name)).ToArray()))
            .ToList();
        Assert.True(offenders.Count == 0, "知识库模块出现运行态可变字段：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary> ：知识库纯算法 helper 与既有测试必须保留，不得复制一套简化算法。</summary>
    [Fact]
    public void 知识库纯算法helper与测试应保留()
    {
        var root = LocateBackendRoot();
        var missing = KnowledgeHelperFiles
            .Where(name => !File.Exists(Path.Combine(root, KnowledgeRetrievalDir, name)))
            .Concat(KnowledgeHelperTests
                .Where(relative => !File.Exists(Path.Combine(root, KnowledgeTestsDir, relative))))
            .ToList();
        Assert.True(missing.Count == 0, "知识库 helper 或测试缺失：\n  " + string.Join("\n  ", missing));
    }

    /// <summary> ：系统应用与宿主切片的组件构造必选且依赖数受预算约束。</summary>
    [Fact]
    public void 系统应用与宿主切片构造依赖符合预算且均为必选()
    {
        var facades = new HashSet<string>(["AiAgentPublishValidator", "SensitiveTermMiddleware"],
            StringComparer.Ordinal);
        var types = ApplicationSliceTypes().Concat(SensitiveSliceTypes()).ToList();
        var offenders = types
            .SelectMany(type => ConstructorDependencyOffensesStrict(type, facades.Contains(type.Name) ? 6 : 8))
            .ToList();
        Assert.True(offenders.Count == 0, "系统应用与宿主切片构造约束违规：\n  " + string.Join("\n  ", offenders));

        var selectorCtor = Assert.Single(typeof(SensitiveTermMatcherSelector).GetConstructors());
        Assert.Equal([typeof(TimeProvider)], selectorCtor.GetParameters().Select(item => item.ParameterType));
        Assert.All(new[]
        {
            typeof(SensitiveTermRequestRewriter), typeof(SensitiveTermResponseRewriter)
        }, type =>
        {
            var parameter = Assert.Single(Assert.Single(type.GetConstructors()).GetParameters());
            Assert.Equal(typeof(ILogger<>), parameter.ParameterType.GetGenericTypeDefinition());
        });
    }

    /// <summary> ：系统应用与宿主切片组件在装配扩展中按预期生命周期注册。</summary>
    [Fact]
    public void 系统应用与宿主切片组件注册与生命周期符合预期()
    {
        var root = LocateBackendRoot();
        var applicationSource = File.ReadAllText(Path.Combine(root, ApplicationExtensionsFile));
        var pipelineSource = File.ReadAllText(Path.Combine(root, WebPipelineExtensionsFile));
        var applicationLifetimes = DiRegisteredLifetimes(applicationSource,
            typeof(MudAdmin.Application.ApplicationExtensions).Assembly);
        var sensitiveLifetimes = DiRegisteredLifetimes(pipelineSource,
            typeof(SensitiveTermMiddleware).Assembly);

        foreach (var name in SliceApplicationTypeNames.Where(name => name != "AiAgentPublishValidator"))
        {
            Assert.True(applicationLifetimes.TryGetValue(name, out var lifetime),
                $"ApplicationExtensions 未注册 {name}");
            Assert.Equal("Scoped", lifetime);
        }
        Assert.Contains("new AiAgentPublishValidator(", applicationSource, StringComparison.Ordinal);

        foreach (var name in SliceSensitiveTypeNames.Where(name => name != "SensitiveTermMiddleware"))
        {
            Assert.True(sensitiveLifetimes.TryGetValue(name, out var lifetime),
                $"WebPipelineExtensions 未注册 {name}");
            Assert.Equal("Singleton", lifetime);
        }
    }

    /// <summary> ：系统应用与宿主拆分源码不得出现服务定位调用。</summary>
    [Fact]
    public void 系统应用与宿主切片拆分源码不得出现服务定位()
    {
        var offenders = SliceSourceFiles().SelectMany(ServiceLocatorCallsInFile).ToList();
        Assert.True(offenders.Count == 0, "系统应用与宿主切片出现服务定位：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary> ：系统应用与宿主切片旧上帝类实现已清除。</summary>
    [Fact]
    public void 系统应用与宿主切片不得保留旧实现()
    {
        var validator = ReadSliceFile(@"framework\MudAdmin.Application\System\AiAsset\AiAgentPublishValidator.cs");
        var validatorOffenders = LegacyTokenHits(validator, ValidatorLegacyTokens);
        Assert.True(validatorOffenders.Count == 0, "发布校验门面残留旧实现：\n  "
            + string.Join("\n  ", validatorOffenders));

        var commands = ReadSliceFile(@"framework\MudAdmin.Application\System\AiSkills\SysAiSkillCommands.cs");
        var commandOffenders = SkillCommandLegacyHits(commands);
        Assert.True(commandOffenders.Count == 0, "技能命令文件残留已迁出实现：\n  "
            + string.Join("\n  ", commandOffenders));

        var middleware = ReadSliceFile(@"hosts\MudAdmin.Api\Middleware\SensitiveTermMiddleware.cs");
        var middlewareOffenders = LegacyTokenHits(middleware, MiddlewareLegacyTokens);
        Assert.True(middlewareOffenders.Count == 0, "敏感词中间件残留已迁出实现：\n  "
            + string.Join("\n  ", middlewareOffenders));
    }

    [Fact]
    public void 系统应用与宿主切片旧实现判据命中金丝雀()
    {
        const string validatorLegacy =
            "private async Task ResolvePromptAsync() { await Blocking(\"x\", \"y\"); }";
        Assert.Contains("ResolvePromptAsync", LegacyTokenHits(validatorLegacy, ValidatorLegacyTokens));
        Assert.Contains("Blocking(", LegacyTokenHits(validatorLegacy, ValidatorLegacyTokens));
        Assert.Empty(LegacyTokenHits(
            "public async Task ValidateAsync(SysAiAgent agent, SysAiAgentVersion version, CancellationToken ct)",
            ValidatorLegacyTokens));

        const string skillLegacy =
            "private static async Task GuardActiveReferencesAsync(IReadOnlyCollection<long> ids, string action, " +
            "CancellationToken ct) { }";
        Assert.Contains(SkillCommandLegacyHits(skillLegacy), item => item.Contains("GuardActiveReferencesAsync",
            StringComparison.Ordinal));
        Assert.Contains("NormalizeContent(",
            SkillCommandLegacyHits("private static string NormalizeContent(string? content) => content!;"));
        Assert.Empty(SkillCommandLegacyHits(
            "await referenceGuard.GuardActiveReferencesAsync([version.Id], \"删除\", cancellationToken);"));

        Assert.Contains("BufferedResponseStream",
            LegacyTokenHits("private sealed class BufferedResponseStream(Stream inner, int limit) : Stream { }",
                MiddlewareLegacyTokens));
        Assert.Contains("private static partial class Log",
            LegacyTokenHits("private static partial class Log { }", MiddlewareLegacyTokens));
        Assert.Empty(LegacyTokenHits(
            "public async Task InvokeAsync(HttpContext context, ISensitiveTermRuleSetProvider provider)",
            MiddlewareLegacyTokens));

        Assert.NotEmpty(ServiceLocatorCalls("var service = provider.GetRequiredService<IFoo>();"));
        Assert.True(CountEffectiveLines(["public sealed class X", "{", "    // 注释", "}"]) == 3);
    }

    /// <summary> ：系统应用与宿主切片单类型有效代码行预算。</summary>
    [Fact]
    public void 系统应用与宿主切片单类型有效代码行不超过预算()
    {
        var files = SliceSourceFiles();
        foreach (var typeName in SliceBudgetTypeNames())
        {
            var limit = typeName switch
            {
                "AiAgentPublishValidator" => 80,
                "SensitiveTermMiddleware" => 120,
                _ => 450
            };
            var lines = EffectiveCodeLines(typeName, files);
            Assert.True(lines <= limit, $"类型 {typeName} 有效代码行 {lines} 超过预算 {limit}");
        }
    }

    /// <summary> ：系统应用与宿主切片保留项与公开契约不变。</summary>
    [Fact]
    public void 系统应用与宿主切片保留项与公开契约不变()
    {
        var root = LocateBackendRoot();
        string[] preserved =
        [
            Path.Combine(SystemSliceDir, "AiSkills", "AiSkillZipValidator.cs"),
            Path.Combine(ApiSensitiveTermsDir, "SensitiveTermJsonRewriter.cs"),
            Path.Combine(ApiSensitiveTermsDir, "TermAliasMatcher.cs"),
            Path.Combine(ApiSensitiveTermsDir, "SensitiveTermRuleSet.cs")
        ];
        var missing = preserved.Where(relative => !File.Exists(Path.Combine(root, relative))).ToList();
        Assert.True(missing.Count == 0, "系统应用与宿主切片缺少保留项：\n  " + string.Join("\n  ", missing));

        var keyField = typeof(SensitiveTermMiddleware).GetField("RequestRejectedItemKey",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(keyField);
        Assert.True(keyField!.IsLiteral);
        Assert.True(keyField.IsAssembly);
        Assert.Equal(typeof(string), keyField.FieldType);
        Assert.Equal("SensitiveTerm.RequestRejected", keyField.GetRawConstantValue());

        var toVersion = typeof(SysAiSkillHandlers).GetMethod("ToVersionDetail",
            BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(toVersion);
        Assert.Equal(typeof(AiSkillVersionDetailVo), toVersion!.ReturnType);
        Assert.Equal(
            ["SysAiSkill", "SysAiSkillVersion", "Boolean", "Int32", "AiSkillDependencyDiagnosticsDto"],
            toVersion.GetParameters().Select(item => item.ParameterType.Name));
        Assert.True(toVersion.GetParameters()[4].HasDefaultValue);

        var validate = typeof(AiAgentPublishValidator).GetMethod("ValidateAsync",
            BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(validate);
        Assert.Equal(typeof(Task<>), validate!.ReturnType.GetGenericTypeDefinition());
        Assert.Equal("AiAgentPublishValidation", validate.ReturnType.GetGenericArguments()[0].Name);
        Assert.Equal(
            ["SysAiAgent", "SysAiAgentVersion", "CancellationToken"],
            validate.GetParameters().Select(item => item.ParameterType.Name));
        Assert.True(validate.GetParameters()[2].HasDefaultValue);
        var constructor = Assert.Single(typeof(AiAgentPublishValidator).GetConstructors(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
        Assert.True(constructor.IsAssembly);
    }

    private static Type[] ApplicationSliceTypes()
        => ResolveNamedTypes(typeof(MudAdmin.Application.ApplicationExtensions).Assembly, SliceApplicationTypeNames);

    private static Type[] SensitiveSliceTypes()
        => ResolveNamedTypes(typeof(SensitiveTermMiddleware).Assembly, SliceSensitiveTypeNames);

    private static Type[] ResolveNamedTypes(Assembly assembly, IReadOnlyCollection<string> names)
    {
        var all = assembly.GetTypes();
        var missing = names.Where(name => !all.Any(type => string.Equals(type.Name, name, StringComparison.Ordinal)))
            .ToList();
        Assert.True(missing.Count == 0, "架构门禁登记的类型不存在：\n  " + string.Join("\n  ", missing));
        return names.Select(name => all.First(type => string.Equals(type.Name, name, StringComparison.Ordinal)))
            .ToArray();
    }

    private static Dictionary<string, string> DiRegisteredLifetimes(string source, Assembly assembly)
    {
        var all = assembly.GetTypes();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in DiLifetimePattern.Matches(source))
        {
            var raw = match.Groups["args"].Value.Split(',')[^1].Trim();
            if (raw.StartsWith("typeof(", StringComparison.Ordinal))
            {
                raw = raw["typeof(".Length..^1];
            }

            var resolved = all.FirstOrDefault(candidate =>
                string.Equals(candidate.FullName, raw, StringComparison.Ordinal)
                || string.Equals(candidate.Name, raw, StringComparison.Ordinal)
                || (candidate.FullName?.EndsWith("." + raw, StringComparison.Ordinal) ?? false));
            if (resolved is not null)
            {
                result[resolved.Name] = match.Groups["lifetime"].Value;
            }
        }
        return result;
    }

    private static List<string> SliceSourceFiles()
        => ApplicationSliceSourceFiles().Concat(SensitiveSliceSourceFiles()).ToList();

    private static List<string> ApplicationSliceSourceFiles()
    {
        var root = LocateBackendRoot();
        var directory = Path.Combine(root, AiAgentPublishDir);
        Assert.True(Directory.Exists(directory), $"未找到发布校验拆分目录：{directory}");
        var files = Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file))
            .ToList();
        foreach (var name in SystemSliceSkillFiles)
        {
            var path = Path.Combine(root, SystemSliceDir, name);
            Assert.True(File.Exists(path), $"未找到系统应用切片文件：{path}");
            files.Add(path);
        }

        var assetDirectory = Path.Combine(root, AiAssetConfigDir);
        Assert.True(Directory.Exists(assetDirectory), $"未找到智能体配置口径件目录：{assetDirectory}");
        files.AddRange(ArchScan.Files(assetDirectory)
            .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)));
        return files;
    }

    private static List<string> SensitiveSliceSourceFiles()
    {
        var root = LocateBackendRoot();
        var middlewareDirectory = Path.Combine(root, ApiMiddlewareDir);
        Assert.True(Directory.Exists(middlewareDirectory), $"未找到宿主中间件目录：{middlewareDirectory}");
        var files = ArchScan.Files(middlewareDirectory)
            .Where(file => Path.GetFileName(file).StartsWith("SensitiveTerm", StringComparison.Ordinal)
                           && file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var selector = Path.Combine(root, ApiSensitiveTermsDir, "SensitiveTermMatcherSelector.cs");
        Assert.True(File.Exists(selector), $"未找到敏感词匹配器选择器：{selector}");
        files.Add(selector);
        return files;
    }

    private static string[] SliceBudgetTypeNames()
        => SliceSourceFiles()
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

    private static string ReadSliceFile(string relativePath)
    {
        var path = Path.Combine(LocateBackendRoot(), relativePath);
        Assert.True(File.Exists(path), $"未找到切片源码文件：{path}");
        return File.ReadAllText(path);
    }

    private static List<string> LegacyTokenHits(string source, IReadOnlyCollection<string> tokens)
        => tokens.Where(token => source.Contains(token, StringComparison.Ordinal)).ToList();

    private static List<string> SkillCommandLegacyHits(string source)
    {
        var hits = LegacyTokenHits(source, SkillCommandLegacyTokens).ToList();
        if (Regex.IsMatch(source, @"\bstatic\s+async\s+Task\s+GuardActiveReferencesAsync\s*\("))
        {
            hits.Add("GuardActiveReferencesAsync");
        }
        return hits;
    }

    /// <summary>安装模块源码文件绝对路径（排除 obj/bin）。</summary>
    internal static IReadOnlyList<string> InstallSourceFiles()
        => SourceFilesOf(InstallProjectDir);

    /// <summary>Hosting 配置自检源码文件绝对路径（排除 obj/bin）。</summary>
    private static List<string> HostingConfigurationSourceFiles()
        => SourceFilesOf(HostingProjectDir)
            .Where(file => file.Contains($"{Path.DirectorySeparatorChar}Configuration{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal))
            .ToList();

    private static List<string> SourceFilesOf(string projectDir)
    {
        var dir = Path.Combine(LocateBackendRoot(), projectDir);
        Assert.True(Directory.Exists(dir), $"未找到模块目录：{dir}");
        return ArchScan.Files(dir).ToList();
    }

    private static IEnumerable<string> FacadeImplementationOffenses(string fileName)
    {
        var file = DocumentsSourceFiles()
            .FirstOrDefault(path => string.Equals(Path.GetFileName(path), fileName, StringComparison.Ordinal));
        Assert.NotNull(file);
        return FacadeImplementationHits(File.ReadAllText(file!)).Select(marker => $"{fileName}: {marker}");
    }

    private static IEnumerable<string> FacadeImplementationHits(string source)
        => FacadeImplementationMarkers.Where(marker => source.Contains(marker, StringComparison.Ordinal));

    /// <summary>从文档装配扩展提取 DI 注册类型（含工厂构造的门面与缓存装饰器）。</summary>
    private static List<Type> DocumentsDiRegisteredTypes()
    {
        var file = Path.Combine(LocateBackendRoot(), DocumentsProjectDir, DocumentsExtensionsFile);
        var text = File.ReadAllText(file);
        var assembly = typeof(DocumentTextExtractor).Assembly;
        var allTypes = assembly.GetTypes();
        var types = new List<Type>();

        foreach (Match match in RegistrationCallPattern.Matches(text))
        {
            var raw = match.Groups["args"].Value.Split(',')[^1].Trim();
            var resolved = allTypes.FirstOrDefault(candidate => candidate.FullName == raw || candidate.Name == raw);
            if (resolved is null || resolved.IsInterface || resolved.IsAbstract)
            {
                continue;
            }

            if (!types.Contains(resolved))
            {
                types.Add(resolved);
            }
        }

        foreach (var name in new[] { nameof(DocumentTextExtractor), nameof(PrintDocumentRenderer), nameof(CachedDocumentTextExtractor) })
        {
            var resolved = allTypes.FirstOrDefault(candidate => candidate.Name == name);
            Assert.NotNull(resolved);
            if (!types.Contains(resolved!))
            {
                types.Add(resolved!);
            }
        }

        Assert.NotEmpty(types);
        return types;
    }

    private static IEnumerable<string> ServiceLocatorCalls(string source)
    {
        var lines = source.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Contains("GetRequiredService", StringComparison.Ordinal) ||
                line.Contains("GetService<", StringComparison.Ordinal) ||
                line.Contains(".GetService(", StringComparison.Ordinal) ||
                line.Contains("IServiceProvider", StringComparison.Ordinal))
            {
                yield return $"{index + 1}: {line.Trim()}";
            }
        }
    }

    private static IEnumerable<string> ServiceLocatorCallsInFile(string filePath)
    {
        foreach (var hit in ServiceLocatorCalls(File.ReadAllText(filePath)))
        {
            yield return $"{Path.GetFileName(filePath)}:{hit}";
        }
    }

    /// <summary>实例可变字段：非 static/const 的字段声明（常量与静态缓存不计）。</summary>
    private static IEnumerable<string> MutableInstanceFields(string source)
        => source.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => FieldDeclarationPattern.IsMatch(line))
            .Select(line => line.Trim());

    private static readonly Regex FieldDeclarationPattern = new(
        "^\\s*(?:private|internal|protected)\\s+(?!static\\b|const\\b|readonly\\b)[A-Za-z_][A-Za-z0-9_<>,\\.\\?\\[\\] ]*\\s+[A-Za-z_][A-Za-z0-9_]*;",
        RegexOptions.Compiled);

    private static IEnumerable<string> RuntimeMutableFields(Type type, string[] files)
        => files.Select(file => File.ReadAllText(file)).SelectMany(text => MutableInstanceFields(text))
            .Select(field => $"{type.Name}.{field}");

    private static bool BelongsToType(string file, string typeName)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        return name.Equals(typeName, StringComparison.Ordinal) || name.StartsWith(typeName + ".", StringComparison.Ordinal);
    }

    /// <summary>解析程序集内类型的构造签名，返回违规描述。</summary>
    private static List<string> ConstructorDependencyOffenses(Type type, int maxDependencies)
        => ConstructorDependencyOffenses(type, maxDependencies, IsCountedDependency);

    /// <summary>知识库切片严格口径：框架基础设施同样计入依赖数，不设类型豁免。</summary>
    private static List<string> ConstructorDependencyOffensesStrict(Type type, int maxDependencies)
        => ConstructorDependencyOffenses(type, maxDependencies, static _ => true);

    private static List<string> ConstructorDependencyOffenses(Type type, int maxDependencies,
        Func<ParameterInfo, bool> countParameter)
    {
        var ctor = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .OrderByDescending(item => item.GetParameters().Length)
            .FirstOrDefault();
        if (ctor is null)
        {
            return [$"{type.Name}: 缺少公共构造函数"];
        }

        var parameters = ctor.GetParameters();
        var counted = parameters.Where(countParameter).ToArray();
        var result = new List<string>();
        if (counted.Length > maxDependencies)
        {
            result.Add($"{type.Name}: 依赖 {counted.Length} > {maxDependencies}");
        }

        var nullability = new NullabilityInfoContext();
        foreach (var parameter in parameters)
        {
            if (parameter.HasDefaultValue)
            {
                result.Add($"{type.Name}.{parameter.Name}: 存在默认值");
            }

            if (nullability.Create(parameter).ReadState == NullabilityState.Nullable)
            {
                result.Add($"{type.Name}.{parameter.Name}: 可空引用依赖");
            }
        }

        return result;
    }

    /// <summary>框架基础设施参数不计入依赖预算（日志/选项/配置/时钟由宿主统一提供）。</summary>
    private static bool IsCountedDependency(ParameterInfo parameter)
    {
        var name = parameter.ParameterType.FullName ?? string.Empty;
        return !name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
               && !name.Equals("System.Threading.TimeProvider", StringComparison.Ordinal);
    }

    /// <summary>DI 注册类型：从安装扩展源码提取注册的类型名并反射到实现程序集。</summary>
    private static List<Type> InstallDiRegisteredTypes()
    {
        var file = Path.Combine(LocateBackendRoot(), InstallProjectDir, "InstallExtensions.cs");
        var text = File.ReadAllText(file);
        var assembly = typeof(InstallService).Assembly;
        return ResolveRegisteredTypes(text, assembly);
    }

    /// <summary>知识库 DI 注册类型：仅保留拆分目录 Indexing/Retrieval 下的实现类型。</summary>
    private static List<Type> KnowledgeDiRegisteredTypes()
    {
        var file = Path.Combine(LocateBackendRoot(), KnowledgeProjectDir, "AiKnowledgeModule.cs");
        var text = File.ReadAllText(file);
        var assembly = typeof(AiKnowledgeModule).Assembly;
        var types = new List<Type>();
        foreach (Match match in RegistrationCallPattern.Matches(text))
        {
            var arguments = match.Groups["args"].Value.Split(',');
            var raw = arguments[^1].Trim();
            if (raw.StartsWith("typeof(", StringComparison.Ordinal))
            {
                raw = raw["typeof(".Length..^1];
            }

            var resolved = assembly.GetTypes()
                .FirstOrDefault(candidate => candidate.FullName == raw || candidate.Name == raw);
            if (resolved is null || resolved.IsInterface || resolved.IsAbstract || !IsKnowledgeTargetType(resolved))
            {
                continue;
            }

            types.Add(resolved);
        }

        Assert.NotEmpty(types);
        return types;
    }

    private static bool IsKnowledgeTargetType(Type type)
        => type.Namespace is "MudAdmin.Modules.AiKnowledge.Application.Indexing"
            or "MudAdmin.Modules.AiKnowledge.Application.Retrieval";

    /// <summary>知识库端口接口：Application/Ports 下 IAiKnowledge* 接口。</summary>
    private static Type[] KnowledgePortInterfaces()
        => typeof(AiKnowledgeModule).Assembly.GetTypes()
            .Where(type => type.IsInterface
                && type.Namespace == "MudAdmin.Modules.AiKnowledge.Application.Ports"
                && type.Name.StartsWith("IAiKnowledge", StringComparison.Ordinal))
            .ToArray();

    /// <summary>知识库持久化实现类型（含各持久化子域与 Search 方言目录）。</summary>
    private static Type[] KnowledgePersistenceTypes()
        => typeof(AiKnowledgeModule).Assembly.GetTypes()
            .Where(type => type.Namespace is "MudAdmin.Modules.AiKnowledge.Persistence"
                or "MudAdmin.Modules.AiKnowledge.Persistence.Compile"
                or "MudAdmin.Modules.AiKnowledge.Persistence.Indexing"
                or "MudAdmin.Modules.AiKnowledge.Persistence.MemoryStores"
                or "MudAdmin.Modules.AiKnowledge.Persistence.Retrieval"
                or "MudAdmin.Modules.AiKnowledge.Persistence.Search"
                or "MudAdmin.Modules.AiKnowledge.Persistence.Stores"
                or "MudAdmin.Modules.AiKnowledge.Persistence.VectorStores")
            .Where(type => !type.IsInterface && !type.IsAbstract)
            .ToArray();

    private static List<Type> ResolveRegisteredTypes(string text, Assembly assembly)
    {
        var types = new List<Type>();
        foreach (Match match in RegistrationCallPattern.Matches(text))
        {
            // 多参重载取最后一个类型参数（实现类型），单参重载即服务/实现同体
            var arguments = match.Groups["args"].Value.Split(',');
            var raw = arguments[^1].Trim();
            if (raw.StartsWith("typeof(", StringComparison.Ordinal))
            {
                raw = raw["typeof(".Length..^1];
            }

            var resolved = assembly.GetTypes()
                .FirstOrDefault(candidate => candidate.FullName == raw || candidate.Name == raw);
            if (resolved is null || resolved.IsInterface || resolved.IsAbstract)
            {
                continue;
            }

            types.Add(resolved);
        }

        Assert.NotEmpty(types);
        return types;
    }

    /// <summary>知识库切片预算扫描范围（Indexing/Retrieval/Persistence/Chunking，排除 obj/bin）。
    /// 与 <see cref="KnowledgeStageSourceFiles"/> 分开：服务定位门禁仍只覆盖阶段目录，避免把持久化装配误伤为违规。</summary>
    private static List<string> KnowledgeSliceBudgetSourceFiles()
        => SourceFilesOf(KnowledgeIndexingDir)
            .Concat(SourceFilesOf(KnowledgeRetrievalDir))
            .Concat(SourceFilesOf(KnowledgePersistenceDir))
            .Concat(SourceFilesOf(KnowledgeChunkingDir))
            .ToList();

    /// <summary>实体映射目录源码文件绝对路径（排除 obj/bin）。</summary>
    private static List<string> EntityMappingsSourceFiles()
        => SourceFilesOf(PersistenceFreeSqlProjectDir)
            .Where(file => file.Contains($"{Path.DirectorySeparatorChar}EntityMappings{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal))
            .ToList();

    /// <summary>知识库拆分目录（Indexing/Retrieval）源码文件绝对路径（排除 obj/bin）。</summary>
    private static List<string> KnowledgeStageSourceFiles()
    {
        var root = LocateBackendRoot();
        var files = new List<string>();
        foreach (var relative in KnowledgeTargetDirs)
        {
            var dir = Path.Combine(root, relative);
            Assert.True(Directory.Exists(dir), $"未找到知识库拆分目录：{dir}");
            files.AddRange(Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal))
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal)));
        }

        return files;
    }

    /// <summary>匹配 services.AddSingleton&lt;T&gt;() / TryAddSingleton&lt;TService, TImpl&gt;() / AddHostedService&lt;T&gt;() 形态。</summary>
    private static readonly Regex RegistrationCallPattern = new(
        "(?:Try)?Add(?:Singleton|Scoped|HostedService)<(?<args>[A-Za-z_][A-Za-z0-9_\\.]+([ ]*,[ ]*[A-Za-z_][A-Za-z0-9_\\.]+)*)>",
        RegexOptions.Compiled);

    private static int EffectiveCodeLines(string simpleName)
        => EffectiveCodeLines(simpleName, InstallSourceFiles());

    private static int EffectiveCodeLines(string simpleName, IReadOnlyList<string> sourceFiles)
    {
        var files = sourceFiles.Where(file => BelongsToType(file, simpleName)).ToList();
        Assert.True(files.Count > 0, $"未找到类型源码：{simpleName}");

        var total = 0;
        foreach (var file in files)
        {
            // 与 CountEffectiveLines 同口径（剔除块注释与整行注释），避免类型级/方法级预算各算一套
            total += CountEffectiveLines(File.ReadAllText(file).Split('\n')
                .Select(line => line.TrimEnd('\r')).ToArray());
        }

        return total;
    }

    /// <summary>从组合根源码解析出被 DI 注册的实现类型短名（接口注册取实现侧，工厂 lambda 取解析目标）</summary>
    internal static IReadOnlyList<string> ParseRegisteredImplementationNames(string compositionSource)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in Regex.Matches(compositionSource, @"AddScoped<(?<generic>[^>]*)>\s*\("))
        {
            var parts = match.Groups["generic"].Value
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var candidate = parts.Length >= 2 ? parts[^1] : parts[0];
            if (candidate.IndexOfAny(['<', '>', '[', ']']) >= 0)
            {
                continue; // 开放泛型/泛型包装注册由具体构造覆盖，不做类型级判定
            }
            var name = candidate.Split('.')[^1];
            if (parts.Length == 1 && IsInterfaceName(name))
            {
                continue; // 接口的自解析注册不是实现，改由工厂表达式或成对注册给出实现
            }
            names.Add(name);
        }

        foreach (Match match in Regex.Matches(compositionSource, @"GetRequiredService<([A-Za-z0-9_]+)>"))
        {
            names.Add(match.Groups[1].Value);
        }

        foreach (Match match in Regex.Matches(compositionSource, @"new\s+([A-Za-z0-9_]+)\s*\("))
        {
            names.Add(match.Groups[1].Value);
        }

        return names.Where(name => char.IsLetter(name[0]))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 单类型构造约束：默认值 / 非可选的可空引用参数 / 依赖数上限（DI 取参数最多的构造）。
    /// <paramref name="maxDependencies"/> 为 null 表示该类型无登记上限，不做依赖数判定。
    /// 可空参数若存在省略它的另一构造（有意的可选端口依赖）则不算违规。
    /// </summary>
    internal static IReadOnlyList<string> CheckConstructor(Type type, int? maxDependencies)
    {
        var violations = new List<string>();
        if (type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition)
        {
            return violations;
        }
        if (IsStaticClass(type) || IsRecord(type) || IsCompilerGenerated(type) || IsLogPartial(type))
        {
            return violations;
        }

        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .OrderByDescending(ctor => ctor.GetParameters().Length)
            .ToArray();
        var constructor = constructors.FirstOrDefault();
        if (constructor is null)
        {
            violations.Add($"{type.Name}: 缺少实例构造函数");
            return violations;
        }

        var parameters = constructor.GetParameters();
        if (maxDependencies is { } limit && parameters.Length > limit)
        {
            violations.Add($"{type.Name}: 构造依赖 {parameters.Length} 个，超过上限 {limit}");
        }

        var nullability = new NullabilityInfoContext();
        foreach (var parameter in parameters)
        {
            if (parameter.HasDefaultValue)
            {
                violations.Add($"{type.Name}({parameter.Name}): 参数带默认值（禁止可选依赖）");
            }
            var info = nullability.Create(parameter);
            if (info.ReadState != NullabilityState.Nullable && info.WriteState != NullabilityState.Nullable)
            {
                continue;
            }
            if (HasAlternativeWithoutParameter(constructors, constructor, parameter))
            {
                continue; // 显式提供省略该端口的构造，属于有意的可选依赖而非隐藏必填项
            }
            violations.Add($"{type.Name}({parameter.Name}): 参数声明为可空（禁止可空构造依赖）");
        }

        return violations;
    }

    private static bool HasAlternativeWithoutParameter(ConstructorInfo[] constructors, ConstructorInfo selected,
        ParameterInfo parameter)
        => constructors.Any(candidate => candidate != selected
            && candidate.GetParameters().All(item => !string.Equals(item.Name, parameter.Name, StringComparison.Ordinal)));

    /// <summary>服务定位命中：组合根文件整体豁免（其白名单类型为 DeferredSubProcessLauncher）</summary>
    internal static IReadOnlyList<string> FindServiceLocatorHits(string filePath, string source)
    {
        var normalized = filePath.Replace('\\', '/');
        var lines = source.Split('\n');
        var hits = new List<string>();
        for (var index = 0; index < lines.Length; index++)
        {
            if (!ServiceLocatorTokens.Any(token => lines[index].Contains(token, StringComparison.Ordinal)))
            {
                continue;
            }
            if (normalized.EndsWith(CompositionRootPathSuffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            hits.Add($"{normalized}:{index + 1} {lines[index].Trim()}");
        }
        return hits;
    }

    /// <summary>请求/任务态实例字段（去掉前导下划线后按词根判定）</summary>
    internal static IReadOnlyList<string> CheckRequestStateFields(Type type)
    {
        var offenders = new List<string>();
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                                            | BindingFlags.DeclaredOnly))
        {
            // 主构造参数捕获由编译器生成，字段名不可控（如 <requestFactory>P），不作为命名违规
            if (field.IsDefined(typeof(CompilerGeneratedAttribute)) || field.Name.Contains('<'))
            {
                continue;
            }
            var name = field.Name.TrimStart('_');
            if (RequestStateNameParts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase)))
            {
                offenders.Add($"{type.Name}.{field.Name}");
            }
        }
        return offenders;
    }

    /// <summary>有效代码行：剔除空行、整行注释与 XML 文档注释（尾注释不剔除，宁多计不漏判）</summary>
    internal static int CountEffectiveLines(IReadOnlyList<string> lines)
    {
        var count = 0;
        var inBlockComment = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }
            if (inBlockComment)
            {
                if (line.Contains("*/", StringComparison.Ordinal))
                {
                    inBlockComment = false;
                }
                continue;
            }
            if (line.StartsWith("/*", StringComparison.Ordinal))
            {
                if (!line.Contains("*/", StringComparison.Ordinal))
                {
                    inBlockComment = true;
                }
                continue;
            }
            if (line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }
            count++;
        }
        return count;
    }

    private static bool HasInstanceState(Type type)
    {
        return type is { IsAbstract: false, IsClass: true }
               && !IsStaticClass(type)
               && !IsRecord(type)
               && !IsCompilerGenerated(type)
               && !IsLogPartial(type);
    }

    internal static bool IsRequestStateField(string fieldName)
    {
        var name = fieldName.TrimStart('_');
        return RequestStateNameParts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>接口命名约定：I + 大写字母开头（仅用于识别单参数注册里的接口类型，不是类型合法性判定）</summary>
    internal static bool IsInterfaceName(string name)
        => name.Length >= 2 && name[0] == 'I' && char.IsUpper(name[1]);

    private static bool IsStaticClass(Type type) => type.IsAbstract && type.IsSealed;

    private static bool IsRecord(Type type)
        => type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is not null
           || type.BaseType?.Name == "Record";

    private static bool IsCompilerGenerated(Type type)
        => type.GetCustomAttribute<CompilerGeneratedAttribute>() is not null || type.Name.Contains('<');

    private static bool IsLogPartial(Type type) => type.IsNested && string.Equals(type.Name, "Log", StringComparison.Ordinal);

    /// <summary>登记上限表未覆盖的类型不做依赖数判定（其预算不在本切片范围）</summary>
    private static int? LimitOf(string typeName)
        => DependencyLimits.TryGetValue(typeName, out var limit) ? limit : null;

    /// <summary>Mediator 命令/查询处理器识别：源生成器按接口实现扫描注册，独立于组合根</summary>
    internal static bool IsMediatorHandler(Type type)
        => type.IsClass
           && !type.IsAbstract
           && !IsCompilerGenerated(type)
           && type.GetInterfaces().Any(item => item.Name.StartsWith("ICommandHandler", StringComparison.Ordinal)
                                            || item.Name.StartsWith("IQueryHandler", StringComparison.Ordinal));

    private static Assembly? FindWorkflowCoreAssembly()
        => DependencyTests.ModuleAssemblies.FirstOrDefault(
            candidate => string.Equals(candidate.GetName().Name, "MudAdmin.Modules." + ModuleName + ".Core",
                StringComparison.Ordinal));

    private static Dictionary<string, Type> BuildTypeIndex()
    {
        var coreAssemblyName = "MudAdmin.Modules." + ModuleName + ".Core";
        var assembly = DependencyTests.ModuleAssemblies.FirstOrDefault(
            candidate => string.Equals(candidate.GetName().Name, coreAssemblyName, StringComparison.Ordinal));
        if (assembly is null)
        {
            return [];
        }

        return assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsGenericTypeDefinition)
            .GroupBy(type => type.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
    }

    private static string? ReadCompositionSource()
    {
        var path = Path.Combine(LocateBackendRoot(), "modules", ModuleName, "Core", "WorkflowModule.cs");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    private static bool IsBuildOutput(string path) => ArchScan.IsBuildOutput(path);

    // AI 切片规则（framework/MudAdmin.AI）

    private const string AiProjectDir = @"framework\MudAdmin.AI";

    private static readonly string[] AiBudgetTargetDirs =
    [
        @"framework\MudAdmin.AI\Chat\Turns",
        @"framework\MudAdmin.AI\Tools\Sources",
    ];

    /// <summary>AI 切片单类型有效代码行上限（与文档/知识库同口径）。</summary>
    private const int AiMaxTypeLines = 600;

    /// <summary>AI 切片单方法有效代码行上限。</summary>
    private const int AiMaxMethodLines = 100;

    /// <summary>
    /// 存量超限类型白名单（只减不增）：键为类型短名，值为登记时的有效行数。
    /// 类型降到上限内必须移除登记，防止白名单永久化。
    /// </summary>
    private static readonly Dictionary<string, int> AiTypeLineWhitelist = new(StringComparer.Ordinal);

    /// <summary>
    /// 存量超限方法白名单（只减不增）：键为「相对 AI 根目录路径#方法名」，值为登记时的有效行数。
    /// 方法降到上限内必须移除登记，防止白名单永久化。
    /// </summary>
    private static readonly Dictionary<string, int> AiMethodLengthWhitelist = new(StringComparer.Ordinal)
    {
        [@"Chat/Turns/AiCompiledProbeRunner.cs#TryRunAsync"] = 123,
        [@"Chat/Turns/AiKnowledgeAugmenter.cs#AugmentAsync"] = 125,
        [@"Chat/Turns/AiTurnToolsetBuilder.cs#BuildAsync"] = 153,
        [@"Tools/Sources/GraphToolSource.cs#NavigateTreeAsync"] = 125,
        [@"Tools/Sources/GraphToolSource.cs#GraphExploreAsync"] = 109,
        [@"Tools/Sources/SchedulingToolSource.cs#GetFunctionsAsync"] = 198,
    };

    private static List<string> AiBudgetSourceFiles()
        => AiBudgetTargetDirs.SelectMany(SourceFilesOf).ToList();

    /// <summary>AI 切片单类型有效行不超过预算；超限类型必须登记白名单且只减不增。</summary>
    [Fact]
    public void AI切片单类型有效代码行不超过预算且白名单只减不增()
    {
        var files = AiBudgetSourceFiles();
        var typeNames = files
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Select(name => name.Split('.')[0])
            .Where(name => name != "GlobalUsings")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var offenders = new List<string>();
        foreach (var typeName in typeNames)
        {
            var lines = EffectiveCodeLines(typeName, files);
            if (lines <= AiMaxTypeLines)
            {
                if (AiTypeLineWhitelist.ContainsKey(typeName))
                {
                    offenders.Add($"{typeName}: 已降到 {lines} 行（上限 {AiMaxTypeLines}），请从类型白名单移除");
                }

                continue;
            }

            if (AiTypeLineWhitelist.TryGetValue(typeName, out var registered) && lines <= registered)
            {
                continue;
            }

            offenders.Add($"{typeName}: {lines} 行，超过上限 {AiMaxTypeLines}，请拆分类型或登记白名单");
        }

        foreach (var stale in AiTypeLineWhitelist.Keys
                     .Where(name => !typeNames.Contains(name, StringComparer.Ordinal)))
        {
            offenders.Add($"{stale}: 类型白名单项已不存在（类型被删除或重命名），请清理白名单");
        }

        Assert.True(offenders.Count == 0,
            "AI 切片类型行数门禁未通过：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>金丝雀：AI 切片类型行数判据可自证并可识别未登记项。</summary>
    [Fact]
    public void AI切片类型行数判据应可自证()
    {
        Assert.True(AiMaxTypeLines < 1000);
        Assert.DoesNotContain(AiTypeLineWhitelist, pair => pair.Value <= AiMaxTypeLines);
        Assert.False(AiTypeLineWhitelist.ContainsKey("AiCanaryNotRegistered"));
    }

    /// <summary>AI 切片单方法有效行不超过上限；超限方法必须登记白名单且只减不增。</summary>
    [Fact]
    public void AI切片单方法有效行不超过上限且白名单只减不增()
    {
        var root = Path.Combine(LocateBackendRoot(), AiProjectDir);
        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in AiBudgetSourceFiles())
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            foreach (var method in MethodLengthScan.OversizedInFile(file, AiMaxMethodLines))
            {
                var key = $"{relative}#{method.Name}";
                if (AiMethodLengthWhitelist.TryGetValue(key, out var registered))
                {
                    seen.Add(key);
                    if (method.EffectiveLines > registered)
                    {
                        offenders.Add($"{key}: {method.EffectiveLines} 行，超过白名单登记值 {registered}");
                    }

                    if (method.EffectiveLines <= AiMaxMethodLines)
                    {
                        offenders.Add($"{key}: 已降到 {method.EffectiveLines} 行（上限 {AiMaxMethodLines}），请从白名单移除");
                    }

                    continue;
                }

                offenders.Add($"{key}: {method.EffectiveLines} 行，超过上限 {AiMaxMethodLines}，请拆分方法或登记白名单");
            }
        }

        foreach (var stale in AiMethodLengthWhitelist.Keys.Where(key => !seen.Contains(key)))
        {
            offenders.Add($"{stale}: 方法白名单项已不存在（方法被删除或重命名），请清理白名单");
        }

        Assert.True(offenders.Count == 0,
            "AI 切片方法行数门禁未通过：" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>金丝雀：AI 切片方法行数判据能命中超长方法样本。</summary>
    [Fact]
    public void AI切片方法行数判据应命中超限样本()
    {
        var body = string.Join('\n', Enumerable.Repeat("    var x = 1;", AiMaxMethodLines));
        var sample = $"public sealed class S\n{{\n    public void Big()\n    {{\n{body}\n    }}\n}}\n";
        var hit = Assert.Single(MethodLengthScan.OversizedInSource(sample, AiMaxMethodLines));
        Assert.Equal("Big", hit.Name);
    }

    /// <summary>统一以 ArchScan 的 slnx 锚点定位 backend/，目录深度变化不影响。</summary>
    private static string LocateBackendRoot() => ArchScan.BackendRoot;

    private sealed class CanaryDefaults
    {
        public CanaryDefaults(ILoggerFactory? logger = null)
        {
            _ = logger;
        }
    }

    private sealed class CanaryNullable
    {
        public CanaryNullable(string? text)
        {
            _ = text;
        }
    }

    private sealed class CanaryTooManyDependencies
    {
        public CanaryTooManyDependencies(
            ILogger one, ILogger two, ILogger three, ILogger four, ILogger five,
            ILogger six, ILogger seven, ILogger eight, ILogger nine)
        {
            _ = one;
            _ = two;
            _ = three;
            _ = four;
            _ = five;
            _ = six;
            _ = seven;
            _ = eight;
            _ = nine;
        }
    }

    private sealed class CanaryClean
    {
        public CanaryClean(ILogger logger, TimeProvider timeProvider)
        {
            _ = logger;
            _ = timeProvider;
        }
    }

    private sealed class CanaryOptionalPort
    {
        public CanaryOptionalPort(ILogger logger, ICanaryBean? beans)
        {
            _ = logger;
            _ = beans;
        }

        public CanaryOptionalPort(ILogger logger) : this(logger, null)
        {
        }
    }

    private interface ICanaryBean;

    private sealed class CanaryRequestState
    {
        private readonly object _currentRequest = new();
        private readonly object _taskWriter = new();
    }

    private sealed record CanaryHandlerRequest : ICommand<bool>;

    private sealed class CanaryHandler : ICommandHandler<CanaryHandlerRequest, bool>
    {
        public CanaryHandler(
            ILogger one, ILogger two, ILogger three, ILogger four, ILogger five,
            ILogger six, ILogger seven, ILogger eight, ILogger nine)
        {
            _ = one;
            _ = two;
            _ = three;
            _ = four;
            _ = five;
            _ = six;
            _ = seven;
            _ = eight;
            _ = nine;
        }

        public ValueTask<bool> Handle(CanaryHandlerRequest request, CancellationToken cancellationToken)
            => ValueTask.FromResult(true);
    }
}

/// <summary>依赖超限判定的自证样本（不参与 DI，不进入生产程序集）。</summary>
file sealed class GodClassOverLimitCanary
{
    public GodClassOverLimitCanary(
        InstallStateStore first,
        InstallStateStore second,
        InstallStateStore third,
        InstallStateStore fourth,
        InstallStateStore fifth,
        InstallStateStore sixth,
        InstallStateStore seventh)
    {
        _ = first;
        _ = second;
        _ = third;
        _ = fourth;
        _ = fifth;
        _ = sixth;
        _ = seventh;
    }
}

file sealed class GodClassFrameworkOnlyCanary
{
    public GodClassFrameworkOnlyCanary(
        Microsoft.Extensions.Options.IOptions<InstallOptions> first,
        Microsoft.Extensions.Options.IOptions<InstallOptions> second,
        Microsoft.Extensions.Options.IOptions<InstallOptions> third,
        Microsoft.Extensions.Options.IOptions<InstallOptions> fourth,
        Microsoft.Extensions.Options.IOptions<InstallOptions> fifth,
        Microsoft.Extensions.Options.IOptions<InstallOptions> sixth,
        Microsoft.Extensions.Options.IOptions<InstallOptions> seventh)
    {
        _ = first;
        _ = second;
        _ = third;
        _ = fourth;
        _ = fifth;
        _ = sixth;
        _ = seventh;
    }
}

/// <summary>规则自证用合成类型（不参与 DI，不进入生产程序集）。</summary>
file sealed class GodClassCanary
{
    public GodClassCanary(
        InstallStateStore store,
        Microsoft.Extensions.Options.IOptions<InstallOptions> options,
        Microsoft.Extensions.Configuration.IConfiguration configuration,
        Microsoft.Extensions.Logging.ILogger<GodClassCanary> logger,
        TimeProvider timeProvider,
        InstallStateStore secondStore,
        Microsoft.Extensions.Logging.ILoggerFactory loggerFactory,
        IServiceProvider? locator = null)
    {
        _ = store;
        _ = options;
        _ = configuration;
        _ = logger;
        _ = timeProvider;
        _ = secondStore;
        _ = loggerFactory;
        _ = locator;
    }
}
