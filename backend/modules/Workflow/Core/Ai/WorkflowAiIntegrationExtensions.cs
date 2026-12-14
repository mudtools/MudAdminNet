using Microsoft.Extensions.DependencyInjection;

namespace MudAdmin.Modules.Workflow.Ai;

/// <summary>
/// 工作流 AI 工具宿主接线：只由 Web 宿主调用。执行端没有对话与提案确认入口，
/// 不装配本组服务，避免其依赖（如翻译）拖入 Worker 容器。
/// </summary>
public static class WorkflowAiIntegrationExtensions
{
    public static IServiceCollection AddMudAdminWorkflowAiTools(this IServiceCollection services)
    {
        services.AddScoped<MudAdmin.Api.Contracts.Workflow.IWorkflowAiToolFacade, WorkflowAiToolFacade>();
        services.AddScoped<WorkflowStartProposalService>();
        services.AddScoped<WorkflowCompleteProposalService>();
        services.AddScoped<MudAdmin.Api.Contracts.Ai.IAiToolActionExecutor, StartProcessActionExecutor>();
        services.AddScoped<MudAdmin.Api.Contracts.Ai.IAiToolActionExecutor, CompleteTaskActionExecutor>();
        return services;
    }
}
