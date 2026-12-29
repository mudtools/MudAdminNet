using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>业务只读工具来源：部门树 / 用户搜索 / 字典项，稳定授权键为 business:{name}。</summary>
internal sealed class BusinessToolSource(IAiBusinessToolService businessToolService) : IAiToolSource
{
    public string Key => "business";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var items = new List<AiToolFunction>
        {
            new(AiToolDescriptors.Business(AiToolCatalog.DepartmentTreeToolName,
                "查询系统部门树（部门 id、名称与上下级关系），仅返回当前使用者数据权限范围内的部门，可用于回答组织架构相关问题"),
                AIFunctionFactory.Create((Func<CancellationToken, Task<string>>)businessToolService
                    .GetDepartmentTreeJsonAsync, AiToolCatalog.DepartmentTreeToolName,
                    "查询系统部门树（部门 id、名称与上下级关系），仅返回当前使用者数据权限范围内的部门，可用于回答组织架构相关问题")),
            new(AiToolDescriptors.Business(AiToolCatalog.SearchUsersToolName,
                "按昵称或账号搜索系统用户（最多 20 条），仅返回当前使用者数据权限范围内的用户，返回用户 id、账号与昵称"),
                AIFunctionFactory.Create((Func<string?, int, CancellationToken, Task<string>>)businessToolService
                    .SearchUsersJsonAsync, AiToolCatalog.SearchUsersToolName,
                    "按昵称或账号搜索系统用户（最多 20 条），仅返回当前使用者数据权限范围内的用户，返回用户 id、账号与昵称")),
            new(AiToolDescriptors.Business(AiToolCatalog.DictItemsToolName,
                "按字典类型查询系统字典项（如 sys_user_gender），返回键值与标签，用于解释枚举含义"),
                AIFunctionFactory.Create((Func<string, CancellationToken, Task<string>>)businessToolService
                    .GetDictItemsJsonAsync, AiToolCatalog.DictItemsToolName,
                    "按字典类型查询系统字典项（如 sys_user_gender），返回键值与标签，用于解释枚举含义")),
        };
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items
            .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
            .ToList());
    }
}
