using Microsoft.AspNetCore.OpenApi;

using Microsoft.OpenApi;

namespace MudAdmin.Api.OpenApi;

/// <summary>
/// OpenAPI 文档分组（对应源 springdoc 的 5 个 GroupedOpenApi，docs/需求说明-01-系统基础设施.md）：
/// 在保留全量 <c>v1</c> 文档（契约基线 / 前端全量抓取）的前提下，额外提供 5 份按路由前缀裁剪的分组文档，
/// 供 plus-ui 与网关按分组抓取，避免控制器逐个标注 <c>ApiExplorerSettings</c>。
/// </summary>
public static class OpenApiGroupExtensions
{
    /// <summary>分组定义（Name 即 /openapi/{Name}.json 的文档名）</summary>
    public sealed record Group(string Name, string Title, string Description, string[] PathPrefixes);

    /// <summary>与源端对齐的分组（认证 / 系统 / 资源与演示 / 工作流 / 文档中心 / 工具）</summary>
    public static readonly Group[] All =
    [
        new("auth", "认证授权", "登录、登出、验证码与第三方登录（源 /auth/*）", ["/auth"]),
        new("system", "系统管理", "系统管理与系统监控（源 /system/*、/monitor/*；含安装向导与探活）",
            ["/system", "/monitor", "/install", "/health"]),
        new("resource", "资源与演示", "对象存储、消息、验证码、AI 与演示端点（源 /resource/*、/demo/*）",
            ["/resource", "/demo", "/swagger", "/ai", "/mcp"]),
        new("workflow", "工作流", "流程定义/实例/任务与设计器后端（/workflow/*）",
            ["/workflow"]),
        new("document", "文档中心", "文档、分类、标签、授权、分享、回收站与统计（/document/*）",
            ["/document"]),
        new("tool", "系统工具", "代码生成（源 /tool/*）", ["/tool"])
    ];

    /// <summary>登记 5 份分组文档（全量 v1 文档由宿主另行登记，保持既有契约基线不变）</summary>
    public static IServiceCollection AddMudAdminOpenApiGroups(this IServiceCollection services)
    {
        foreach (var group in All)
        {
            services.AddOpenApi(group.Name,
                options => options.AddDocumentTransformer(new PathPrefixDocumentTransformer(group)));
        }

        return services;
    }

    /// <summary>判断路径是否属于该分组（精确前缀，避免 /system 误匹配 /systematic）</summary>
    public static bool BelongsTo(this Group group, string path)
        => group.PathPrefixes.Any(prefix =>
            path.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// 按路由前缀裁剪文档路径并写入分组标题；非该分组的端点不出现在本分组文档中。
/// </summary>
public sealed class PathPrefixDocumentTransformer(OpenApiGroupExtensions.Group group) : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Info.Title = group.Title;
        document.Info.Description = group.Description;

        var removed = document.Paths.Keys.Where(path => !group.BelongsTo(path)).ToList();
        foreach (var path in removed)
        {
            document.Paths.Remove(path);
        }

        return Task.CompletedTask;
    }
}
