using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Filters;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 资源授权描述符查询：为前端统一授权组件（ResourceGrantEditor）提供渲染依据。
/// 只读、无敏感数据，登录即可访问；授权写路径保留在各模块端点。
/// </summary>
[ApiController]
[Route("system/resource-access")]
[Authorize]
public sealed class ResourceAccessCatalogController(IResourceAccessCatalog catalog) : ControllerBase
{
    /// <summary>按资源类型返回访问描述符（GET /system/resource-access/schema/{resourceType}）</summary>
    [OperLog("查询资源授权描述符", BusinessType.Query, Action = "查询", Target = "资源授权描述符")]
    [HttpGet("schema/{resourceType}")]
    public R<ResourceAccessSchemaVo> GetSchema(string resourceType)
    {
        if (!catalog.Descriptors.TryGetValue(resourceType, out var descriptor))
        {
            throw new ServiceException(HttpStatus.NotFound, $"资源类型 {resourceType} 未注册");
        }
        return R.Ok(ResourceAccessSchemaVo.From(descriptor));
    }
}
