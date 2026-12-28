using Microsoft.Extensions.AI;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>内置只读工具来源：直接透传宿主注册的 <see cref="AIFunction"/>，不参与角色授权。</summary>
internal sealed class BuiltinToolSource(IEnumerable<AIFunction> functions) : IAiToolSource
{
    public string Key => "builtin";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var items = functions
            .Where(function => function is not null)
            .Where(function => AiToolSnapshotNames.IsSelected(context.Skills, function.Name))
            .Select(function => new AiToolFunction(
                AiToolDescriptors.Builtin(function.Name, function.Description ?? string.Empty,
                    AiToolWriteNames.Names.Contains(function.Name)),
                function))
            .ToList();
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items);
    }
}
