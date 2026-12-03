namespace MudAdmin.Api.Contracts.Security.ResourceAuthorization;

/// <summary>资源访问描述符目录：按资源类型查找描述符（组合根构建，启动期校验）。</summary>
public interface IResourceAccessCatalog
{
    /// <summary>全部描述符（资源类型 → 描述符）。</summary>
    IReadOnlyDictionary<string, ResourceAccessDescriptor> Descriptors { get; }

    /// <summary>按资源类型取描述符；未注册直接抛异常（说明模块漏注册）。</summary>
    ResourceAccessDescriptor GetDescriptor(string resourceType);
}
