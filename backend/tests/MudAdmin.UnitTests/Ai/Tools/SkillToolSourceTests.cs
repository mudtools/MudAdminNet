using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// 技能工具来源装配：轮级预算裁剪、参数化变量解析、依赖声明行注入与列举口径。
/// </summary>
public sealed class SkillToolSourceTests
{
    private static AiPublishedSkill Package(long id, string name, string content,
        AiSkillMetadata? metadata = null)
        => new(id, id, name, 1, $"{name} 描述", content, [], Metadata: metadata);

    private static AiSkillMetadata Metadata(
        IReadOnlyList<string>? boundTools = null,
        IReadOnlyList<string>? variables = null,
        int priority = 0)
        => new()
        {
            Priority = priority,
            BoundTools = boundTools ?? [],
            Variables = variables ?? []
        };

    private static IOptionsMonitor<AiOptions> Options(int maxSkills = 5, int maxTotalChars = 24_000,
        int maxInjectChars = 8_000)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions
        {
            Skill = new AiSkillOptions
            {
                Enabled = true,
                MaxSkillsPerTurn = maxSkills,
                MaxTotalInjectCharsPerTurn = maxTotalChars,
                MaxInjectChars = maxInjectChars
            }
        });
        return monitor;
    }

    private static IAiSkillCatalog Catalog(params AiPublishedSkill[] packages)
    {
        var catalog = Substitute.For<IAiSkillCatalog>();
        catalog.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiPublishedSkill>>(packages));
        catalog.ListEnabledByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiPublishedSkill>>(packages));
        return catalog;
    }

    private static AiToolSourceContext TurnContext(long skillRef, AiTurnToolScope scope,
        IReadOnlyList<long>? skillVersionIds = null, bool includeAllSkills = false,
        IReadOnlyCollection<long>? roleIds = null)
        => new(false, roleIds ?? [],
            skillVersionIds is null ? null : new AiAgentSkillsConfig(null, null, skillVersionIds),
            false, skillRef > 0 ? [skillRef] : [], [], null, null, scope, false, includeAllSkills);

    private static AiTurnToolScope Scope(long userId = 7, AiSkillGuidanceTracker? guidance = null,
        bool preview = false) => new()
        {
            UserId = userId,
            SessionId = "session",
            Preview = preview,
            Proposals = new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
            SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
            SkillGuidance = guidance,
            Retrieval = new AiRetrievalLedger()
        };

    private static async Task<string> InvokeAsync(AiToolFunction tool) =>
        (await tool.Function.InvokeAsync())?.ToString() ?? string.Empty;

    /// <summary>捕获日志的最小实现：只记录级别与格式化后的消息，用于断言诊断口径。</summary>
    private sealed class CapturingLogger : ILogger<SkillToolSource>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task 超数量预算时只装载优先级在前的技能()
    {
        var low = Package(1, "低优先级", "低优先级正文", Metadata(priority: 1));
        var high = Package(2, "高优先级", "高优先级正文", Metadata(priority: 9));
        var source = new SkillToolSource([Catalog(low, high)], [], Options(maxSkills: 1),
            NullLogger<SkillToolSource>.Instance);

        // 全量装载口径：无显式引用，按优先级装配，高优先级先装载并占用唯一槽位
        var functions = await source.GetFunctionsAsync(
            TurnContext(0, Scope(), includeAllSkills: true), CancellationToken.None);

        var item = Assert.Single(functions);
        Assert.Equal(AiSkillToolBuilder.ToolName("高优先级"), item.Descriptor.Name);
        Assert.Contains("高优先级正文", await InvokeAsync(item), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 真实对话构建按登录态与时间端口替换参数化变量()
    {
        var package = Package(1, "demo", "你好 {{user_name}}（{{dept_name}}），今天 {{current_date}}。",
            Metadata(variables: ["user_name", "dept_name", "current_date"]));
        var directory = Substitute.For<IAiSkillUserDirectory>();
        directory.FindAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiSkillUserIdentity?>(new("张三", "财务部")));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 19, 1, 0, 0, TimeSpan.FromHours(8)));
        var source = new SkillToolSource([Catalog(package)], [directory], Options(),
            NullLogger<SkillToolSource>.Instance, clock);

        var functions = await source.GetFunctionsAsync(TurnContext(1, Scope()), CancellationToken.None);

        var item = Assert.Single(functions);
        var content = await InvokeAsync(item);
        Assert.Contains("你好 张三（财务部），今天 2026-12-19。", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 未知变量原样保留且不影响其余替换()
    {
        var package = Package(1, "demo", "{{user_name}} 的 {{report_title}}",
            Metadata(variables: ["user_name"]));
        var directory = Substitute.For<IAiSkillUserDirectory>();
        directory.FindAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiSkillUserIdentity?>(new("张三", "财务部")));
        var source = new SkillToolSource([Catalog(package)], [directory], Options(),
            NullLogger<SkillToolSource>.Instance);

        var functions = await source.GetFunctionsAsync(TurnContext(1, Scope()), CancellationToken.None);

        var content = await InvokeAsync(Assert.Single(functions));
        Assert.Contains("张三 的 {{report_title}}", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 依赖声明行随注入内容一并交付且计入预算()
    {
        var package = Package(1, "demo", "正文", Metadata(boundTools: ["doc:search"]));
        var source = new SkillToolSource([Catalog(package)], [], Options(),
            NullLogger<SkillToolSource>.Instance);

        var functions = await source.GetFunctionsAsync(TurnContext(1, Scope()), CancellationToken.None);

        var content = await InvokeAsync(Assert.Single(functions));
        Assert.Contains("依赖工具：doc:search", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 列举口径不解析身份变量占位符保持原样()
    {
        var package = Package(1, "demo", "你好 {{user_name}}", Metadata(variables: ["user_name"]));
        var directory = Substitute.For<IAiSkillUserDirectory>();
        directory.FindAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiSkillUserIdentity?>(new("张三", "财务部")));
        var source = new SkillToolSource([Catalog(package)], [directory], Options(),
            NullLogger<SkillToolSource>.Instance);

        var functions = await source.GetFunctionsAsync(AiToolSourceContext.Listing(), CancellationToken.None);

        var content = await InvokeAsync(Assert.Single(functions));
        Assert.Contains("你好 {{user_name}}", content, StringComparison.Ordinal);
        await directory.DidNotReceiveWithAnyArgs().FindAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 真实对话装配写入装载与裁剪事件并登记引导归因()
    {
        var low = Package(1, "低优先级", "低优先级正文", Metadata(priority: 1));
        var high = Package(2, "高优先级", "高优先级正文", Metadata(priority: 9, boundTools: ["doc:search"]));
        var recorder = Substitute.For<IAiSkillEventRecorder>();
        var tracker = new AiSkillGuidanceTracker(recorder, "session", 7);
        var scope = Scope(guidance: tracker);
        var source = new SkillToolSource([Catalog(low, high)], [], Options(maxSkills: 1),
            NullLogger<SkillToolSource>.Instance, skillEventRecorders: [recorder]);

        var functions = await source.GetFunctionsAsync(
            TurnContext(0, scope, includeAllSkills: true), CancellationToken.None);

        Assert.Single(functions);
        await recorder.Received(1).RecordAsync(
            Arg.Is<AiSkillEventEntry>(entry => entry.EventType == SysAiSkillEvent.TypeLoad
                && entry.SkillVersionId == 2 && entry.SessionId == "session" && entry.Chars > 0),
            Arg.Any<CancellationToken>());
        await recorder.Received(1).RecordAsync(
            Arg.Is<AiSkillEventEntry>(entry => entry.EventType == SysAiSkillEvent.TypeTrimmed
                && entry.SkillVersionId == 1),
            Arg.Any<CancellationToken>());

        // 装配期登记的依赖工具由护栏在成功调用时回写引导事件
        await tracker.MarkSuccessAsync("doc:search");
        await recorder.Received(1).RecordAsync(
            Arg.Is<AiSkillEventEntry>(entry => entry.EventType == SysAiSkillEvent.TypeGuidedTool
                && entry.ToolName == "doc:search"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 预览轮与降级重投不重复计数且不带会话标识()
    {
        var low = Package(1, "低优先级", "低优先级正文", Metadata(priority: 1));
        var high = Package(2, "高优先级", "高优先级正文", Metadata(priority: 9));
        var recorder = Substitute.For<IAiSkillEventRecorder>();
        var scope = Scope(guidance: new AiSkillGuidanceTracker(recorder, "session", 7), preview: true);
        var source = new SkillToolSource([Catalog(low, high)], [], Options(maxSkills: 1),
            NullLogger<SkillToolSource>.Instance, skillEventRecorders: [recorder]);

        await source.GetFunctionsAsync(TurnContext(0, scope, includeAllSkills: true), CancellationToken.None);
        // 同一轮第二次模型尝试（降级重投）复用同一作用域：装载 / 裁剪都不得再计一次
        await source.GetFunctionsAsync(TurnContext(0, scope, includeAllSkills: true), CancellationToken.None);

        await recorder.Received(1).RecordAsync(
            Arg.Is<AiSkillEventEntry>(entry => entry.EventType == SysAiSkillEvent.TypeLoad
                && entry.SkillVersionId == 2 && entry.SessionId == null),
            Arg.Any<CancellationToken>());
        await recorder.Received(1).RecordAsync(
            Arg.Is<AiSkillEventEntry>(entry => entry.EventType == SysAiSkillEvent.TypeTrimmed
                && entry.SkillVersionId == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 声明依赖工具本轮不可用时记信息日志()
    {
        var package = Package(1, "demo", "正文", Metadata(boundTools: ["doc:search", "doc:read"]));
        var granted = Substitute.For<IAiToolGrantProvider>();
        granted.GetGrantedToolKeysAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(
                new HashSet<string>(["doc:search"], StringComparer.Ordinal)));
        var logger = new CapturingLogger();
        var source = new SkillToolSource([Catalog(package)], [], Options(), logger,
            grantProvider: granted);

        await source.GetFunctionsAsync(TurnContext(1, Scope(), roleIds: [9]), CancellationToken.None);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains("demo", entry.Message, StringComparison.Ordinal);
        Assert.Contains("doc:read", entry.Message, StringComparison.Ordinal);
        // 已授权的 doc:search 不应列入不可用清单
        Assert.DoesNotContain("doc:search", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 列举口径不写技能运行事件()
    {
        var package = Package(1, "demo", "正文");
        var recorder = Substitute.For<IAiSkillEventRecorder>();
        var source = new SkillToolSource([Catalog(package)], [], Options(),
            NullLogger<SkillToolSource>.Instance, skillEventRecorders: [recorder]);

        await source.GetFunctionsAsync(AiToolSourceContext.Listing(), CancellationToken.None);

        await recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }
}
