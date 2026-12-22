using System.Reflection;
using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 源码卫生门禁：禁止 using 类型别名，禁止领域类型与所属模块命名空间段同名。
/// </summary>
public sealed class UsingAliasArchitectureTests
{
    private static readonly Regex UsingAlias = new(
        @"^\s*(?:global\s+)?using\s+[A-Za-z_]\w*\s*=",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex DomainModuleSegment = new(
        @"^MudAdmin\.Modules\.([^.]+)\.Domain(?:\.|$)",
        RegexOptions.Compiled);

    private static readonly string[] Roots = ["framework", "modules", "hosts", "tests", "tools"];

    [Fact]
    public void 零别名正则必须能区分违规与合法写法()
    {
        Assert.Matches(UsingAlias, "using Alias = Target;");
        Assert.Matches(UsingAlias, "global using Alias = Target;");
        Assert.Matches(UsingAlias, "using Persistence = MudAdmin.Api.Contracts.Persistence;");
        Assert.DoesNotMatch(UsingAlias, "using MudAdmin.Api.Contracts.Persistence;");
        Assert.DoesNotMatch(UsingAlias, "using static MudAdmin.SharedKernel.Options;");
    }

    [Fact]
    public void 后端源码不得出现using类型别名()
    {
        var snapshots = Roots
            .SelectMany(root => ArchScan.Snapshots(Path.Combine(ArchScan.BackendRoot, root)))
            .ToList();
        Assert.True(snapshots.Count > 300, $"源码快照仅 {snapshots.Count} 个，扫描范围异常");

        var offenders = snapshots.SelectMany(source =>
                source.Lines
                    .Select((line, index) => (line, index))
                    .Where(item => UsingAlias.IsMatch(item.line))
                    .Select(item =>
                        $"{Path.GetRelativePath(ArchScan.BackendRoot, source.Path)}:{item.index + 1} {item.line.Trim()}"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "禁止 using / global using 类型别名，违规清单：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 领域类型不得与模块命名空间段同名()
    {
        var offenders = DependencyTests.ModuleAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsVisible && type.Namespace is not null)
            .Select(type => (type, match: DomainModuleSegment.Match(type.Namespace!)))
            .Where(item => item.match.Success && item.type.Name == item.match.Groups[1].Value)
            .Select(item => item.type.FullName ?? item.type.Name)
            .ToList();

        Assert.True(offenders.Count == 0,
            "领域类型不得与模块命名空间段同名，违规清单：\n  " + string.Join("\n  ", offenders));
    }
}
