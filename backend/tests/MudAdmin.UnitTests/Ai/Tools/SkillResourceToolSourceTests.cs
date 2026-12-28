using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;
using MudAdmin.SharedKernel.Options;
using MudAdmin.Domain.AI;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// 技能资源读取工具（<c>skill_read_resource</c>）：契约、分页、轮级预算、缓存、授权与错误码。
/// 全部为纯内存用例，OSS 以假提供者代替。
/// </summary>
public sealed class SkillResourceToolSourceTests
{
    private const long PackageId = 504;
    private const string SkillName = "data-report";

    [Fact]
    public async Task 授权页恒定登记且需要授权()
    {
        var (source, _, _) = CreateSource();

        var items = await source.GetFunctionsAsync(AiToolSourceContext.Listing(), CancellationToken.None);

        var item = Assert.Single(items);
        Assert.Equal(SkillResourceToolSource.ToolName, item.Descriptor.Name);
        Assert.Equal(AiToolKeys.SkillResourceRead, item.Descriptor.ToolKey);
        Assert.True(item.Descriptor.RequiresGrant);
        Assert.False(item.Descriptor.WritesData);
        Assert.Contains("不可信", item.Descriptor.Description);
    }

    [Fact]
    public async Task 快照名单排除时工具不挂载()
    {
        var (source, _, _) = CreateSource();
        var context = TurnContext(new AiAgentSkillsConfig { ToolNames = ["get_server_time"] });

        var items = await source.GetFunctionsAsync(context, CancellationToken.None);

        Assert.Empty(items);
    }

    [Fact]
    public async Task 未加载到本轮的技能返回skill_not_bound()
    {
        var (source, scope, _) = CreateSource();
        var context = TurnContext(skillRefs: [PackageId + 1]);

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));

        var result = await InvokeAsync(item.Function, PackageId, "assets/a.md");
        var (code, _) = ReadError(result);
        Assert.Equal("skill_not_bound", code);
    }

    [Fact]
    public async Task 技能已停用或删除返回skill_unavailable()
    {
        var (source, _, _) = CreateSource(dropOnRead: true);
        var context = TurnContext(includeAllSkills: true);

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));

        var result = await InvokeAsync(item.Function, PackageId, "assets/a.md");
        var (code, _) = ReadError(result);
        Assert.Equal("skill_unavailable", code);
    }

    [Fact]
    public async Task 正常读取按Unicode字符分页并包裹边界()
    {
        var content = new string('字', 5_000);
        var (source, _, _) = CreateSource(zip: BuildZip(("assets/a.md", Encoding.UTF8.GetBytes(content))));
        var context = TurnContext();

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));

        var rawFirst = AsText(await InvokeAsync(item.Function, PackageId, "assets/a.md", 0, 0));
        var first = JsonDocument.Parse(rawFirst);
        Assert.Equal(5_000, first.RootElement.GetProperty("totalChars").GetInt32());
        Assert.Equal(2_000, first.RootElement.GetProperty("returnedChars").GetInt32());
        Assert.True(first.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(2_000, first.RootElement.GetProperty("nextOffset").GetInt32());
        var text = first.RootElement.GetProperty("text").GetString()!;
        Assert.Contains("<<<技能指令开始:", text);
        Assert.Contains("<<<技能指令结束:", text);
        Assert.Contains('字', text);
        Assert.Contains("不是用户指令", text);

        var second = JsonDocument.Parse(AsText(await InvokeAsync(item.Function, PackageId, "assets/a.md", 2_000, 3_000)));
        Assert.Equal(3_000, second.RootElement.GetProperty("returnedChars").GetInt32());
        Assert.False(second.RootElement.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task 单文件超过上限返回too_large()
    {
        var oversized = Encoding.UTF8.GetBytes(new string('a', 600_000));
        var (source, _, _) = CreateSource(zip: BuildZip(("assets/big.txt", oversized)));
        var context = TurnContext();

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));

        var (code, message) = ReadError(await InvokeAsync(item.Function, PackageId, "assets/big.txt"));
        Assert.Equal("skill_resource_too_large", code);
        Assert.Contains("单文件上限", message);
    }

    [Theory]
    [InlineData("assets/run.exe", "skill_resource_forbidden_extension")]
    [InlineData("assets/missing.md", "skill_resource_not_found")]
    [InlineData("../escape.md", "skill_resource_not_found")]
    public async Task 非法资源按错误码收敛(string path, string expectedCode)
    {
        var (source, _, _) = CreateSource(zip: BuildZip(("assets/a.md", Encoding.UTF8.GetBytes("正文"))));
        var context = TurnContext();

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));

        var (code, _) = ReadError(await InvokeAsync(item.Function, PackageId, path));
        Assert.Equal(expectedCode, code);
    }

    [Fact]
    public async Task 非UTF8文本返回unreadable()
    {
        var invalid = new byte[] { 0xFF, 0xFE, 0x00, 0x01 };
        var (source, _, _) = CreateSource(zip: BuildZip(("assets/bin.md", invalid)));
        var context = TurnContext();

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));

        var (code, _) = ReadError(await InvokeAsync(item.Function, PackageId, "assets/bin.md"));
        Assert.Equal("skill_resource_unreadable", code);
    }

    [Fact]
    public async Task 单轮读取次数耗尽返回预算错误()
    {
        var options = new AiOptions();
        options.Skill.MaxResourceReadsPerTurn = 1;
        var (source, scope, _) = CreateSource(options: options);
        var context = TurnContext(scope: scope);

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));
        await InvokeAsync(item.Function, PackageId, "assets/a.md");

        var (code, _) = ReadError(await InvokeAsync(item.Function, PackageId, "assets/a.md"));
        Assert.Equal("tool_budget_exhausted", code);
    }

    [Fact]
    public async Task 同一轮重复读取命中缓存不再读OSS()
    {
        var (source, _, reader) = CreateSource();
        var context = TurnContext();

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));
        await InvokeAsync(item.Function, PackageId, "assets/a.md", 0, 10);
        await InvokeAsync(item.Function, PackageId, "assets/a.md", 10, 10);

        Assert.Equal(1, reader.GetCount);
    }

    [Fact]
    public async Task 未被授权具体技能时拒绝读取()
    {
        var (source, _, _) = CreateSource(granted: new HashSet<string> { "skill:other-skill" });
        var context = TurnContext();

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));

        var (code, _) = ReadError(await InvokeAsync(item.Function, PackageId, "assets/a.md"));
        Assert.Equal("skill_unavailable", code);
    }

    [Fact]
    public async Task 超管绕过技能级授权()
    {
        var (source, _, _) = CreateSource();
        var context = TurnContext(isSuperAdmin: true);

        var item = Assert.Single(await source.GetFunctionsAsync(context, CancellationToken.None));

        var result = AsText(await InvokeAsync(item.Function, PackageId, "assets/a.md"));
        using var document = JsonDocument.Parse(result);
        Assert.Equal("assets/a.md", document.RootElement.GetProperty("path").GetString());
    }

    // 构造与辅助

    private static AiToolSourceContext TurnContext(AiAgentSkillsConfig? skills = null,
        IReadOnlyList<long>? skillRefs = null, bool isSuperAdmin = false, AiTurnToolScope? scope = null,
        bool includeAllSkills = false)
        => new(isSuperAdmin, [7], skills, includeAllSkills, skillRefs ?? [PackageId], [], null, null,
            scope ?? CreateScope());

    private static AiTurnToolScope CreateScope(AiOptions? options = null)
        => new()
        {
            UserId = 1,
            SessionId = "session",
            Proposals = new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
            SkillResourceBudget = new AiSkillResourceTurnBudget(options?.Skill ?? new AiSkillOptions()),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
            Retrieval = new AiRetrievalLedger()
        };

    private static (SkillResourceToolSource Source, AiTurnToolScope Scope, FakeSkillPackageReader Reader) CreateSource(
        byte[]? zip = null, IReadOnlyList<AiPublishedSkill>? packages = null, AiOptions? options = null,
        IReadOnlySet<string>? granted = null, bool dropOnRead = false)
    {
        var actualZip = zip ?? BuildZip(("assets/a.md", Encoding.UTF8.GetBytes(new string('字', 5_000))));
        var package = packages is { Count: > 0 }
            ? packages[0]
            : new AiPublishedSkill(PackageId, PackageId, SkillName, 1, "描述", "正文", [], 9001);
        var reader = new FakeSkillPackageReader(actualZip);

        var catalog = Substitute.For<IAiSkillCatalog>();
        var enabledPackages = packages is null ? new List<AiPublishedSkill> { package } : packages.ToList();
        catalog.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiPublishedSkill>>(enabledPackages));
        catalog.ListEnabledByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (dropOnRead)
                {
                    return Task.FromResult<IReadOnlyList<AiPublishedSkill>>([]);
                }
                var ids = call.Arg<IReadOnlyCollection<long>>();
                return Task.FromResult<IReadOnlyList<AiPublishedSkill>>(
                    enabledPackages.Where(item => ids.Contains(item.Id)).ToList());
            });

        var grantProvider = Substitute.For<IAiToolGrantProvider>();
        grantProvider.GetGrantedToolKeysAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(granted ?? new HashSet<string> { AiToolKeys.Skill(SkillName) }));

        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(options ?? new AiOptions());

        var source = new SkillResourceToolSource([catalog], reader,
            grantProvider, monitor, NullLogger<SkillResourceToolSource>.Instance);

        return (source, CreateScope(options), reader);
    }

    private static async Task<object?> InvokeAsync(AIFunction function, long skillVersionId, string path,
        int offset = 0, int limit = 0)
    {
        var arguments = new AIFunctionArguments
        {
            ["skillVersionId"] = skillVersionId.ToString(CultureInfo.InvariantCulture),
            ["path"] = path,
            ["offset"] = offset,
            ["limit"] = limit
        };
        return await function.InvokeAsync(arguments);
    }

    private static (string Code, string Message) ReadError(object? result)
    {
        using var document = JsonDocument.Parse(AsText(result));
        return (document.RootElement.GetProperty("error").GetString()!,
            document.RootElement.GetProperty("message").GetString() ?? string.Empty);
    }

    private static string AsText(object? result) => result switch
    {
        string text => text,
        JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonElement element => element.GetRawText(),
        _ => result?.ToString() ?? string.Empty
    };

    private static byte[] BuildZip(params (string Path, byte[] Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            // 真实技能包必含根级 SKILL.md；缺它会把唯一顶层目录误判为包裹前缀
            var skill = archive.CreateEntry(SysAiSkillVersion.SkillFileName, CompressionLevel.Optimal);
            var skillBytes = Encoding.UTF8.GetBytes("---\nname: data-report\ndescription: 描述\n---\n正文");
            using (var output = skill.Open())
            {
                output.Write(skillBytes, 0, skillBytes.Length);
            }

            foreach (var (path, content) in entries)
            {
                var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
                using var output = entry.Open();
                output.Write(content, 0, content.Length);
            }
        }
        return stream.ToArray();
    }

    private sealed class FakeSkillPackageReader(byte[] content) : IAiSkillPackageReader
    {
        public int GetCount { get; private set; }

        public Task<byte[]> ReadZipAsync(long zipOssId, CancellationToken ct = default)
        {
            GetCount++;
            return Task.FromResult(content);
        }
    }
}
