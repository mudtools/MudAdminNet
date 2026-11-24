using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>绑定快照 → 视图字段（在线表单 Y/表单 id、业务表单 N/路由、未绑定为空）。</summary>
internal static class FormBindingView
{
    public static (string? FormCustom, string? FormPath) Of(string? storageJson)
    {
        var binding = WorkflowFormBinding.FromStorage(storageJson);
        return (binding.FormCustomText, binding.FormPathText);
    }
}
