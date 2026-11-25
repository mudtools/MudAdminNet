using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Install;
using MudAdmin.Domain.System;

namespace MudAdmin.Infrastructure.Install;

/// <summary>模块种子管理实现：手工触发缺补同步 + 查询注册表。</summary>
public sealed partial class ModuleSeedService(
    IFreeSql fsql,
    ModuleSeedSynchronizer synchronizer,
    ILogger<ModuleSeedService> logger) : IModuleSeedService
{
    public async Task<ModuleSeedSyncResultVo> SyncAsync(CancellationToken cancellationToken)
    {
        var result = await synchronizer.SyncAsync(fsql, new ModuleSeedSyncOptions(Trigger: "manual"), cancellationToken);
        if (result.Errors.Count > 0)
        {
            Log.LogWarning1(logger, string.Join("；", result.Errors));
        }

        return new ModuleSeedSyncResultVo(
            result.SeedVersion,
            result.Trigger,
            result.Modules
                .Select(module => new ModuleSeedSyncModuleVo(
                    module.ModuleName,
                    module.SeedVersion,
                    module.Menus,
                    module.DictTypes,
                    module.DictData,
                    module.Configs,
                    module.Message,
                    module.Applied))
                .ToList(),
            result.MenuInserted,
            result.MenuUpdated,
            result.DictTypeInserted,
            result.DictDataInserted,
            result.ConfigInserted,
            result.RoleMenuInserted,
            result.Warnings,
            result.Errors,
            result.DisabledModules,
            result.ElapsedMs);
    }

    public async Task<IReadOnlyList<ModuleSeedVo>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await fsql.Select<SysModuleSeed>().ToListAsync(cancellationToken);
        return rows
            .OrderBy(row => string.Equals(row.ModuleName, InstallSeedCatalog.CoreModuleName, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(row => row.ModuleName, StringComparer.OrdinalIgnoreCase)
            .Select(row =>
            {
                var counts = ReadCounts(row.Detail);
                return new ModuleSeedVo(row.ModuleName, row.SeedVersion, row.AppliedAt,
                    counts.Menus, counts.DictTypes, counts.DictData, counts.Configs);
            })
            .ToList();
    }

    private static (int Menus, int DictTypes, int DictData, int Configs) ReadCounts(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return (0, 0, 0, 0);
        }

        try
        {
            using var document = JsonDocument.Parse(detail);
            var root = document.RootElement;
            return (ReadInt(root, "menuCount"), ReadInt(root, "dictTypeCount"),
                ReadInt(root, "dictDataCount"), ReadInt(root, "configCount"));
        }
        catch (JsonException)
        {
            return (0, 0, 0, 0);
        }
    }

    private static int ReadInt(JsonElement root, string property)
        => root.TryGetProperty(property, out var value) && value.TryGetInt32(out var number) ? number : 0;

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "手工同步模块数据存在错误：{Errors}")]
        public static partial void LogWarning1(ILogger logger, string errors);

    }
}
