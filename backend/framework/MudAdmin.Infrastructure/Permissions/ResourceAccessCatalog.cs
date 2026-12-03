using MudAdmin.Api.Contracts.Security.ResourceAuthorization;

namespace MudAdmin.Infrastructure.Permissions;

/// <summary>资源访问描述符目录：从模块注册的 <see cref="ResourceAccessDescriptor"/> 单例构建。</summary>
public sealed class ResourceAccessCatalog : IResourceAccessCatalog
{
    public ResourceAccessCatalog(IEnumerable<ResourceAccessDescriptor> descriptors)
    {
        var map = new Dictionary<string, ResourceAccessDescriptor>(StringComparer.Ordinal);
        foreach (var descriptor in descriptors)
        {
            // 重复资源类型在启动校验阶段报错；此处保留首个，避免构造期抛异常导致 DI 诊断信息丢失。
            map.TryAdd(descriptor.ResourceType, descriptor);
        }
        Descriptors = map;
    }

    public IReadOnlyDictionary<string, ResourceAccessDescriptor> Descriptors { get; }

    public ResourceAccessDescriptor GetDescriptor(string resourceType)
        => Descriptors.TryGetValue(resourceType, out var descriptor)
            ? descriptor
            : throw new InvalidOperationException($"未注册的资源类型：{resourceType}");
}
