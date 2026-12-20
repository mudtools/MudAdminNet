using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;

using NSubstitute;

namespace MudAdmin.UnitTests.Testing.TestDoubles;

/// <summary>技能依赖校验器的测试替身：三个可选端口默认返回空目录（仅结构校验通过）。</summary>
internal sealed class AiSkillDependencyValidatorDouble
{
    public AiSkillDependencyValidatorDouble()
    {
        ToolCatalog = Substitute.For<IAiToolCatalog>();
        ToolCatalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolDescriptor>>([]));
        MenuRepository = Substitute.For<ISysMenuRepository>();
        MenuRepository.ListPermissionsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string>()));
        McpDirectory = Substitute.For<IAiMcpServerDirectory>();
        McpDirectory.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiMcpServerConnection>>([]));
        Validator = new AiSkillDependencyValidator([ToolCatalog], [MenuRepository], [McpDirectory]);
    }

    public IAiToolCatalog ToolCatalog { get; }

    public ISysMenuRepository MenuRepository { get; }

    public IAiMcpServerDirectory McpDirectory { get; }

    public AiSkillDependencyValidator Validator { get; }
}
