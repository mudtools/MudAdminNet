using Microsoft.Extensions.AI;

using MudAdmin.AI.Memory;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>记忆工具来源：仅在部署开启记忆时登记读写四项，默认需角色授权。</summary>
internal sealed class MemoryToolSource(IEnumerable<AiMemoryToolService> memoryToolServices) : IAiToolSource
{
    public string Key => "memory";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var service = memoryToolServices.FirstOrDefault(item => item.Enabled);
        if (service is null)
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>([]);
        }

        var items = new List<AiToolFunction>
        {
            new(AiToolDescriptors.Business(AiToolCatalog.SaveMemoryToolName,
                "保存一条长期记忆（用户偏好、稳定事实、任务约束或一次性短期事实）；同一类型与关键词会自动更新已有记忆。"
                + "memoryType 取值：preference/fact/task/other/short_term/feedback；"
                + "写 short_term 必须同时给出 expireTime（ISO 8601，1 小时到 7 天内），否则会被拒绝",
                writesData: true),
                AIFunctionFactory.Create((Func<string, string?, string?, int?, DateTime?, CancellationToken, Task<string>>)
                    service.SaveMemoryJsonAsync, AiToolCatalog.SaveMemoryToolName,
                    "保存一条长期记忆（用户偏好、稳定事实、任务约束或一次性短期事实）；同一类型与关键词会自动更新已有记忆。"
                    + "memoryType 取值：preference/fact/task/other/short_term/feedback；"
                    + "写 short_term 必须同时给出 expireTime（ISO 8601，1 小时到 7 天内），否则会被拒绝")),
            new(AiToolDescriptors.Business(AiToolCatalog.SearchMemoryToolName,
                "检索当前用户已保存的长期记忆，返回与查询相关的内容"),
                AIFunctionFactory.Create((Func<string, int?, CancellationToken, Task<string>>)
                    service.SearchMemoryJsonAsync, AiToolCatalog.SearchMemoryToolName,
                    "检索当前用户已保存的长期记忆，返回与查询相关的内容")),
            new(AiToolDescriptors.Business(AiToolCatalog.UpdateMemoryToolName,
                "按记忆 Id 更正内容、关键词或重要度", writesData: true),
                AIFunctionFactory.Create((Func<long, string, string?, int?, CancellationToken, Task<string>>)
                    service.UpdateMemoryJsonAsync, AiToolCatalog.UpdateMemoryToolName,
                    "按记忆 Id 更正内容、关键词或重要度")),
            new(AiToolDescriptors.Business(AiToolCatalog.DeleteMemoryToolName,
                "按记忆 Id 遗忘一条长期记忆", writesData: true),
                AIFunctionFactory.Create((Func<long, CancellationToken, Task<string>>)
                    service.DeleteMemoryJsonAsync, AiToolCatalog.DeleteMemoryToolName,
                    "按记忆 Id 遗忘一条长期记忆")),
        };

        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items
            .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
            .ToList());
    }
}
