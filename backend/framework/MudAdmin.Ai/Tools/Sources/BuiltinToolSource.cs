using Microsoft.Extensions.AI;

namespace MudAdmin.Ai.Tools;

/// <summary>内置只读工具来源：直接透传宿主注册的 <see cref="AIFunction"/>，不参与角色授权。</summary>
internal sealed class BuiltinToolSource(IEnumerable<AIFunction> functions) : IAiToolSource
{
    public string Key => "builtin";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        // 发布快照的 ToolNames 是内置/业务工具的白名单：声明空列表即本轮不挂载任何这类工具
        var selectedNames = context.Skills?.ToolNames;
        var items = functions
            .Where(function => function is not null)
            .Where(function => selectedNames is null || selectedNames.Contains(function.Name))
            .Select(function => new AiToolFunction(
                AiToolDescriptors.Builtin(function.Name, function.Description ?? string.Empty,
                    AiToolWriteNames.Names.Contains(function.Name)),
                function))
            .ToList();
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items);
    }
}
