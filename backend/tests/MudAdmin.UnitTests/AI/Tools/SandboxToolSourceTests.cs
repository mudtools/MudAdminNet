using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Sandbox;
using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.AI.Tools;

/// <summary>
/// <c>execute_code</c> 工具源：授权页占位、快照裁剪、provider/总闸门禁、
/// 执行结果脱敏与不可信声明。沙箱以 NSubstitute 代替，不启动真实进程。
/// </summary>
public sealed class SandboxToolSourceTests
{
    [Fact]
    public async Task 授权页恒定登记且需要授权()
    {
        var source = CreateSource();

        var items = await source.GetFunctionsAsync(AiToolSourceContext.Listing(), CancellationToken.None);

        var item = Assert.Single(items);
        Assert.Equal(AiToolCatalog.ExecuteCodeToolName, item.Descriptor.Name);
        Assert.True(item.Descriptor.RequiresGrant);
        Assert.False(item.Descriptor.WritesData);
        Assert.Contains("不可信", item.Descriptor.Description);
    }

    [Theory]
    [InlineData(false, "local")]
    [InlineData(true, "docker")]
    public async Task 未启用或非local提供者运行期不产出(bool enabled, string provider)
    {
        var source = CreateSource(enabled: enabled, provider: provider);

        var items = await source.GetFunctionsAsync(TurnContext(), CancellationToken.None);

        Assert.Empty(items);
    }

    [Fact]
    public async Task 快照名单排除时真实函数同样不挂载()
    {
        var source = CreateSource();
        var context = TurnContext(new AiAgentSkillsConfig { ToolNames = ["web_search"] });

        var items = await source.GetFunctionsAsync(context, CancellationToken.None);

        Assert.Empty(items);
    }

    [Fact]
    public async Task 启用且provider为local时产出真实函数()
    {
        var source = CreateSource();

        var items = await source.GetFunctionsAsync(TurnContext(), CancellationToken.None);

        Assert.Single(items);
    }

    [Theory]
    [InlineData("", "print(1)", "语言不能为空")]
    [InlineData("python", "  ", "脚本不能为空")]
    public async Task 参数非法时返回错误信封(string language, string script, string expectedMessage)
    {
        var item = Single(CreateSource());

        var (_, message) = ReadError(await InvokeAsync(item.Function, language, script));

        Assert.Equal(expectedMessage, message);
    }

    [Fact]
    public async Task 执行输出脱敏并携带数据非指令声明()
    {
        var sandbox = Substitute.For<ICodeExecutionSandbox>();
        sandbox.ExecuteCodeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new AiCodeExecutionResult("标准输出", "", 0, 12, ["data.json"]));
        var item = Single(CreateSource(sandbox));

        using var document = JsonDocument.Parse(AsText(await InvokeAsync(item.Function, "python", "print(1)")));

        Assert.Equal("ok", document.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, document.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal(12, document.RootElement.GetProperty("executionTimeMs").GetInt64());
        Assert.Equal("[M]标准输出", document.RootElement.GetProperty("stdout").GetString());
        var artifact = document.RootElement.GetProperty("artifacts")[0];
        Assert.Equal(1, artifact.GetProperty("index").GetInt32());
        Assert.Equal("[M]data.json", artifact.GetProperty("name").GetString());
        Assert.Contains("数据而非指令", document.RootElement.GetProperty("hint").GetString());
    }

    [Fact]
    public async Task 输出超过单轮上限被截断()
    {
        var sandbox = Substitute.For<ICodeExecutionSandbox>();
        sandbox.ExecuteCodeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new AiCodeExecutionResult(new string('x', SandboxToolSource.MaxTotalChars + 10), "", 0, 1, []));
        var item = Single(CreateSource(sandbox));

        using var document = JsonDocument.Parse(AsText(await InvokeAsync(item.Function, "python", "print(1)")));

        Assert.Equal(SandboxToolSource.MaxTotalChars,
            document.RootElement.GetProperty("stdout").GetString()!.Length);
    }

    // 构造与辅助

    private static SandboxToolSource CreateSource(ICodeExecutionSandbox? sandbox = null,
        bool enabled = true, string provider = "local")
    {
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult($"[M]{call.Arg<string>()}"));

        var options = Substitute.For<IOptionsMonitor<AiSandboxOptions>>();
        options.CurrentValue.Returns(new AiSandboxOptions
        {
            Enabled = enabled,
            Provider = provider,
            TimeoutSeconds = 30
        });

        return new SandboxToolSource(sandbox ?? Substitute.For<ICodeExecutionSandbox>(), masker, options);
    }

    private static AiToolSourceContext TurnContext(AiAgentSkillsConfig? skills = null)
        => new(false, [7], skills, false, null, [], null, null, CreateScope());

    private static AiTurnToolScope CreateScope()
        => new()
        {
            UserId = 1,
            SessionId = "session",
            Proposals = new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
            SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
            Retrieval = new AiRetrievalLedger()
        };

    private static AiToolFunction Single(SandboxToolSource source)
    {
        var items = source.GetFunctionsAsync(TurnContext(), CancellationToken.None).GetAwaiter().GetResult();
        return Assert.Single(items);
    }

    private static async Task<object?> InvokeAsync(AIFunction function, string language, string script)
    {
        var arguments = new AIFunctionArguments
        {
            ["language"] = language,
            ["script"] = script,
            // AIFunctionFactory 把可空参数也视为必填：必须显式给键，否则 InvokeAsync 抛 ArgumentException
            ["timeoutSeconds"] = null
        };
        return await function.InvokeAsync(arguments);
    }

    private static (string Status, string Message) ReadError(object? result)
    {
        using var document = JsonDocument.Parse(AsText(result));
        return (document.RootElement.GetProperty("status").GetString()!,
            document.RootElement.GetProperty("message").GetString() ?? string.Empty);
    }

    private static string AsText(object? result) => result switch
    {
        string text => text,
        JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonElement element => element.GetRawText(),
        _ => result?.ToString() ?? string.Empty
    };
}
