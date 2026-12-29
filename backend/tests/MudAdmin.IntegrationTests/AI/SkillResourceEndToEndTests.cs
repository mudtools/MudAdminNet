using System.IO.Compression;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System;
using MudAdmin.AI;
using MudAdmin.AI.Tools;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 技能资源读取全链路（真实 ZIP）：上传产物 → 发布快照 → 会话绑定 → 工具读取资源 →
/// 停用技能后不可读；并验证文本缓存生命周期严格等于轮次。
/// </summary>
[Trait("Category", "Component")]
public sealed class SkillResourceEndToEndTests
{
    private const long VersionId = 504;
    private const string SkillName = "data-report";
    private const string ResourcePath = "assets/guide.md";

    [Fact]
    public async Task 真实ZIP发布绑定后读取资源且停用后不可读()
    {
        var zip = await BuildRealSkillZip();
        var catalog = new MutableSkillCatalog();
        var reader = new CountingPackageReader(zip);

        // 轮次一：会话绑定技能版本，装配出技能工具并首次读取资源
        var firstScope = AiToolTestBootstrap.CreateScope(sessionId: "session-e2e");
        var firstTools = await new SkillToolSource([catalog], [],
                AiToolTestBootstrap.OptionsMonitor(), AiToolTestBootstrap.NullLog<SkillToolSource>())
            .GetFunctionsAsync(TurnContext(firstScope), CancellationToken.None);
        Assert.Contains(firstTools, tool => tool.Descriptor.Name == AiSkillToolBuilder.ToolName(SkillName));

        var resourceTool = await MountResourceToolAsync(catalog, reader, firstScope);
        var firstPage = JsonDocument.Parse(AsText(await InvokeAsync(resourceTool, ResourcePath, 0, 5)));
        Assert.Contains("第一段内容", firstPage.RootElement.GetProperty("text").GetString(),
            StringComparison.Ordinal);
        var secondPage = JsonDocument.Parse(AsText(await InvokeAsync(resourceTool, ResourcePath, 5, 20)));
        Assert.Contains("第二段内容", secondPage.RootElement.GetProperty("text").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(1, reader.ReadCount);

        // 轮次二：新作用域的缓存必须独立，同一轮内再次装配不共享上一轮缓存
        var secondScope = AiToolTestBootstrap.CreateScope(sessionId: "session-e2e");
        var nextTool = await MountResourceToolAsync(catalog, reader, secondScope);
        _ = JsonDocument.Parse(AsText(await InvokeAsync(nextTool, ResourcePath, 0, 6)));
        Assert.Equal(2, reader.ReadCount);

        // 停用技能：目录不再返回该版本，装配不再挂载，资源读取被拒
        catalog.Disable();
        var disabledTools = await new SkillToolSource([catalog], [],
                AiToolTestBootstrap.OptionsMonitor(), AiToolTestBootstrap.NullLog<SkillToolSource>())
            .GetFunctionsAsync(TurnContext(secondScope), CancellationToken.None);
        Assert.DoesNotContain(disabledTools, tool => tool.Descriptor.Name.Contains(SkillName,
            StringComparison.Ordinal));

        var disabledTool = await MountResourceToolAsync(catalog, reader, secondScope);
        var (code, _) = ReadError(await InvokeAsync(disabledTool, ResourcePath));
        Assert.Equal("skill_unavailable", code);
    }

    private static async Task<AIFunction> MountResourceToolAsync(IAiSkillCatalog catalog,
        IAiSkillPackageReader reader, AiTurnToolScope scope)
    {
        var granted = Substitute.For<IAiToolGrantProvider>();
        granted.GetGrantedToolKeysAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(
                new HashSet<string>([AiToolKeys.Skill(SkillName)], StringComparer.Ordinal)));
        var source = new SkillResourceToolSource([catalog], reader, granted,
            AiToolTestBootstrap.OptionsMonitor(), NullLogger<SkillResourceToolSource>.Instance);
        var item = Assert.Single(await source.GetFunctionsAsync(TurnContext(scope), CancellationToken.None));
        return item.Function;
    }

    private static AiToolSourceContext TurnContext(AiTurnToolScope scope)
        => new(false, [7], null, false, [VersionId], [], null, null, scope);

    private static async Task<object?> InvokeAsync(AIFunction function, string path, int offset = 0, int limit = 0)
    {
        var arguments = new AIFunctionArguments
        {
            ["skillVersionId"] = VersionId.ToString(System.Globalization.CultureInfo.InvariantCulture),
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

    /// <summary>真实技能 ZIP：经 <see cref="AiSkillZipValidator"/> 校验通过后才交给运行期。</summary>
    private static async Task<byte[]> BuildRealSkillZip()
    {
        var rebuild = AiSkillZipValidator.RebuildZip(
            PlainZip("---\nname: data-report\ndescription: 描述\n---\n正文"),
            SkillName, "描述", "正文", new AiSkillOptions());
        // 追加资源条目后仍需通过校验器，保证交给运行期的是合法包
        using var stream = new MemoryStream();
        stream.Write(rebuild, 0, rebuild.Length);
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry(ResourcePath, CompressionLevel.Optimal);
            using var output = entry.Open();
            var bytes = Encoding.UTF8.GetBytes("第一段内容\n第二段内容");
            output.Write(bytes, 0, bytes.Length);
        }
        var withResource = stream.ToArray();

        var (model, _) = await AiSkillZipValidator.ValidateAsync(
            new MemoryStream(withResource, writable: false), withResource.LongLength, new AiSkillOptions());
        Assert.NotNull(model.ResourceManifestJson);
        return withResource;
    }

    private static byte[] PlainZip(string skillMd)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry(SysAiSkillVersion.SkillFileName, CompressionLevel.Optimal);
            using var output = entry.Open();
            var bytes = Encoding.UTF8.GetBytes(skillMd);
            output.Write(bytes, 0, bytes.Length);
        }
        return stream.ToArray();
    }

    /// <summary>可变目录桩：可切换启用 / 停用口径，模拟技能状态变更后的运行期可见性。</summary>
    private sealed class MutableSkillCatalog : IAiSkillCatalog
    {
        private readonly AiPublishedSkill _package =
            new(VersionId, VersionId, SkillName, 1, "描述", "正文", [], 9001);

        public bool Enabled { get; private set; } = true;

        public void Disable() => Enabled = false;

        public Task<IReadOnlyList<AiPublishedSkill>> ListEnabledAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiPublishedSkill>>(Enabled ? [_package] : []);

        public Task<IReadOnlyList<AiPublishedSkill>> ListEnabledByIdsAsync(
            IReadOnlyCollection<long> ids, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiPublishedSkill>>(
                Enabled && ids.Contains(VersionId) ? [_package] : []);

        public Task InvalidateAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class CountingPackageReader(byte[] content) : IAiSkillPackageReader
    {
        public int ReadCount { get; private set; }

        public Task<byte[]> ReadZipAsync(long zipOssId, CancellationToken ct = default)
        {
            ReadCount++;
            return Task.FromResult(content);
        }
    }
}
