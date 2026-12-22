namespace MudAdmin.Platform.Scheduling.Persistence;

/// <summary>
/// AdoJobStore 连接解析：<c>Scheduling:ConnectionString</c> 优先；未配置时回落业务库
/// <c>FreeSql:ConnectionString</c>（调度与业务同库的常见部署形态），provider 同步回落。
/// </summary>
internal static class SchedulingAdoStore
{
    public static (string? ConnectionString, string Provider) Resolve(
        MudAdmin.SharedKernel.Options.SchedulingOptions scheduling, IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(scheduling.ConnectionString))
        {
            return (scheduling.ConnectionString, scheduling.AdoProvider);
        }

        var freeSql = configuration.GetSection("FreeSql").Get<FreeSqlOptions>();
        var provider = string.IsNullOrWhiteSpace(freeSql?.Provider) ? scheduling.AdoProvider : freeSql.Provider;
        return (freeSql?.ConnectionString, provider);
    }
}