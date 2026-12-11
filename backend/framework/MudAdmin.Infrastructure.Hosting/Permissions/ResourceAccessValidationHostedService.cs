using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Contracts.Security.ResourceAuthorization;

namespace MudAdmin.Infrastructure.Permissions;

/// <summary>
/// 启动期校验资源访问描述符：重复资源类型/动作位/动作码、非法主体、管理权限码为空。
/// 失败直接拒绝启动；不在这里实例化模块服务，避免宿主在未配置数据库时被迫建立连接。
/// </summary>
public sealed class ResourceAccessValidationHostedService(IResourceAccessCatalog catalog) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var resourceTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var descriptor in catalog.Descriptors.Values)
        {
            if (string.IsNullOrWhiteSpace(descriptor.ResourceType) || !resourceTypes.Add(descriptor.ResourceType))
            {
                errors.Add($"资源类型为空或重复：{descriptor.ResourceType}");
            }
            if (string.IsNullOrWhiteSpace(descriptor.DisplayName))
            {
                errors.Add($"{descriptor.ResourceType}：DisplayName 不能为空");
            }
            if (string.IsNullOrWhiteSpace(descriptor.ManagePermissionCode))
            {
                errors.Add($"{descriptor.ResourceType}：ManagePermissionCode 不能为空");
            }
            if (descriptor.Actions.Count == 0)
            {
                errors.Add($"{descriptor.ResourceType}：至少声明一个动作");
            }

            var bits = new HashSet<long>();
            var codes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var action in descriptor.Actions)
            {
                if (action.Bit == 0 || !bits.Add(action.Bit))
                {
                    errors.Add($"{descriptor.ResourceType}：动作位非法或重复 {action.Bit}");
                }
                if (string.IsNullOrWhiteSpace(action.Code) || !codes.Add(action.Code))
                {
                    errors.Add($"{descriptor.ResourceType}：动作码为空或重复 {action.Code}");
                }
            }

            if (descriptor.AllowedSubjects.Count == 0
                || descriptor.AllowedSubjects.Any(subject => !ResourceGrantSubjects.IsValid(subject)))
            {
                errors.Add($"{descriptor.ResourceType}：AllowedSubjects 含非法主体类型");
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException("资源访问描述符校验失败：\n  " + string.Join("\n  ", errors));
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
