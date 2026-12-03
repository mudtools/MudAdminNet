using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Infrastructure.Install;

/// <summary>模块种子同步选项。</summary>
/// <param name="Trigger">触发来源（install / startup / manual / demo），用于日志与报告。</param>
/// <param name="DisableOrphanedMenus">模块被裁剪后，是否把其已登记菜单停用（默认是，不删除）。</param>
/// <param name="RunModuleTables">是否执行模块自有表种子（分类/表达式等）。</param>
/// <param name="RecordRegistry">是否写入 <c>sys_module_seed</c> 注册表。</param>
/// <param name="RunDemoData">
/// 是否写入演示数据（<c>Demo</c> 标记的菜单/字典与各模块 <c>SeedDemoAsync</c>）。
/// 仅安装勾选演示或管理端手工导入时为 true；启动自动补种与手工"同步模块数据"恒为 false，避免复活用户已删除的演示数据。
/// </param>
public sealed record ModuleSeedSyncOptions(
    string Trigger = "manual",
    bool DisableOrphanedMenus = true,
    bool RunModuleTables = true,
    bool RecordRegistry = true,
    bool RunDemoData = false);

/// <summary>单个模块的同步结果。</summary>
public sealed record ModuleSeedSyncModule(
    string ModuleName,
    string SeedVersion,
    int Menus,
    int DictTypes,
    int DictData,
    int Configs,
    string? Message,
    bool Applied);

/// <summary>模块种子同步结果（安装报告与“同步模块数据”接口共用）。</summary>
public sealed record ModuleSeedSyncResult(
    string SeedVersion,
    string Trigger,
    IReadOnlyList<ModuleSeedSyncModule> Modules,
    int MenuInserted,
    int MenuUpdated,
    int DictTypeInserted,
    int DictDataInserted,
    int ConfigInserted,
    int RoleMenuInserted,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> DisabledModules,
    long ElapsedMs);

/// <summary>
/// 模块种子同步：收集“核心 + 已启用模块”的声明式数据，校验后只补缺落库，
/// 再执行模块自有表种子并写入 <c>sys_module_seed</c>。
/// 安装向导的 seed 步骤与运行期自动/手工同步共用本实现，保证行为一致。
/// </summary>
public sealed partial class ModuleSeedSynchronizer
{
    private static readonly JsonSerializerOptions DetailJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IReadOnlyList<IInstallSeedContributor> _contributors;
    private readonly InstallOptions _options;
    private readonly ILogger<ModuleSeedSynchronizer> _logger;

    public ModuleSeedSynchronizer(
        IEnumerable<IInstallSeedContributor> contributors,
        IOptions<InstallOptions> options,
        ILogger<ModuleSeedSynchronizer> logger)
    {
        _contributors = contributors.OrderBy(contributor => contributor.Order).ToList();
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>按当前程序集清单组装核心与模块种子包（含演示数据声明）。</summary>
    public IReadOnlyList<SeedBundle> BuildBundles()
        => InstallSeedCatalog.BuildBundles(_contributors, _options.ModuleAssemblies);

    /// <summary>
    /// 按演示数据开关组装种子包：关闭时剔除 <c>Demo</c> 标记的菜单/字典。
    /// 供安装自检与需要"只关心会落库的行"的调用方使用；落库本身在 <see cref="SyncAsync(IFreeSql, IReadOnlyList{SeedBundle}, ModuleSeedSyncOptions, CancellationToken)"/>
    /// 内按 <see cref="ModuleSeedSyncOptions.RunDemoData"/> 过滤，注册表详情仍记录完整声明。
    /// </summary>
    public IReadOnlyList<SeedBundle> BuildBundles(bool includeDemo)
    {
        var bundles = BuildBundles();
        return includeDemo ? bundles : StripDemo(bundles);
    }

    private static List<SeedBundle> StripDemo(IReadOnlyList<SeedBundle> bundles)
        => bundles
            .Select(bundle =>
            {
                var menus = bundle.Data.Menus.Where(menu => !menu.Demo).ToList();
                var menuIds = menus.Select(menu => menu.Id).ToHashSet();
                return new SeedBundle(bundle.ModuleName, new ModuleSeedData(
                    menus,
                    bundle.Data.DictTypes.Where(dictType => !dictType.Demo).ToList(),
                    bundle.Data.DictData.Where(dictData => !dictData.Demo).ToList(),
                    bundle.Data.Configs,
                    bundle.Data.SelfServiceMenuIds.Where(menuIds.Contains).Distinct().ToList()), bundle.IdRange);
            })
            .ToList();

    /// <summary>同步全部已启用模块（默认选项）。</summary>
    public Task<ModuleSeedSyncResult> SyncAsync(IFreeSql fsql, CancellationToken cancellationToken)
        => SyncAsync(fsql, BuildBundles(), new ModuleSeedSyncOptions(), cancellationToken);

    /// <summary>同步全部已启用模块。</summary>
    public Task<ModuleSeedSyncResult> SyncAsync(IFreeSql fsql, ModuleSeedSyncOptions options,
        CancellationToken cancellationToken)
        => SyncAsync(fsql, BuildBundles(), options, cancellationToken);

    /// <summary>按指定种子包同步（供测试与对账工具复用）。</summary>
    public async Task<ModuleSeedSyncResult> SyncAsync(IFreeSql fsql, IReadOnlyList<SeedBundle> bundles,
        ModuleSeedSyncOptions options, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var warnings = new List<string>();
        var errors = new List<string>();

        var validation = InstallSeedValidator.Validate(bundles);
        warnings.AddRange(validation.Warnings);
        errors.AddRange(validation.Errors);
        foreach (var warning in validation.Warnings)
        {
            Log.LogWarning1(_logger, options.Trigger, warning);
        }
        if (errors.Count > 0)
        {
            stopwatch.Stop();
            Log.LogError2(_logger, options.Trigger, string.Join("；", errors));
            return BuildResult(bundles, options, 0, 0, 0, 0, 0, 0, warnings, errors, [],
                stopwatch.ElapsedMilliseconds, moduleOutcomes: null, blocked: true);
        }

        var now = DateTime.UtcNow;
        // 演示数据只在本轮明确要求时落库；注册表详情仍用完整声明（模块裁剪治理要覆盖演示菜单）
        var menus = bundles.SelectMany(bundle => bundle.Data.Menus)
            .Where(menu => options.RunDemoData || !menu.Demo)
            .ToList();
        var dictTypes = bundles.SelectMany(bundle => bundle.Data.DictTypes)
            .Where(dictType => options.RunDemoData || !dictType.Demo)
            .ToList();
        var dictData = bundles.SelectMany(bundle => bundle.Data.DictData)
            .Where(data => options.RunDemoData || !data.Demo)
            .ToList();
        var menuIds = menus.Select(menu => menu.Id).ToHashSet();
        var selfServiceMenuIds = bundles
            .SelectMany(bundle => bundle.Data.SelfServiceMenuIds)
            .Where(menuIds.Contains)
            .Distinct()
            .ToList();

        var menuWrite = await InstallSeedWriter.EnsureMenusAsync(fsql, menus, now, cancellationToken);
        var roleMenuInserted = await InstallSeedWriter.EnsureRoleGrantsAsync(fsql, menus, selfServiceMenuIds, cancellationToken);
        var dictTypeInserted = await InstallSeedWriter.EnsureDictTypesAsync(fsql, dictTypes, now, cancellationToken);
        var dictDataInserted = await InstallSeedWriter.EnsureDictDataAsync(fsql, dictData, now, cancellationToken);
        var configInserted = await InstallSeedWriter.EnsureConfigsAsync(fsql,
            bundles.SelectMany(bundle => bundle.Data.Configs).ToList(), now, cancellationToken);

        var moduleOutcomes = new Dictionary<string, ModuleSeedOutcome>(StringComparer.OrdinalIgnoreCase);
        if (options.RunModuleTables)
        {
            foreach (var contributor in _contributors.OrderBy(contributor => contributor.Order))
            {
                if (!bundles.Any(bundle => string.Equals(bundle.ModuleName, contributor.ModuleName,
                        StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                try
                {
                    var seedData = new FreeSqlSeedDataAccess(fsql);
                    var message = await contributor.SeedAsync(seedData, cancellationToken);
                    if (options.RunDemoData)
                    {
                        // 模块自有表的演示数据（示例流程、演示单据规则）只在明确要求时写入
                        var demoMessage = await contributor.SeedDemoAsync(seedData, cancellationToken);
                        message = string.Join("；", new[] { message, demoMessage }
                            .Where(item => !string.IsNullOrWhiteSpace(item)));
                    }
                    moduleOutcomes[contributor.ModuleName] = new ModuleSeedOutcome(message, null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.LogError3(_logger, ex, contributor.ModuleName, options.Trigger);
                    var failure = $"模块 {contributor.ModuleName} 自有表种子失败：{ex.Message}";
                    errors.Add(failure);
                    moduleOutcomes[contributor.ModuleName] = new ModuleSeedOutcome(null, failure);
                }
            }
        }

        if (options.RecordRegistry)
        {
            var registry = await fsql.Select<SysModuleSeed>().ToListAsync(cancellationToken);
            var registered = registry.ToDictionary(row => row.ModuleName, StringComparer.OrdinalIgnoreCase);
            foreach (var bundle in bundles)
            {
                // 模块重新启用：把上次治理停用的菜单恢复为正常状态，避免“启用后菜单永久不可见”
                if (registered.TryGetValue(bundle.ModuleName, out var row) && row.Disabled)
                {
                    var restored = await RestoreModuleMenusAsync(fsql, bundle, now, cancellationToken);
                    warnings.Add(restored > 0
                        ? $"模块 {bundle.ModuleName} 重新启用，已恢复 {restored} 项菜单为正常状态"
                        : $"模块 {bundle.ModuleName} 重新启用，其登记菜单已恢复为正常状态");
                    Log.LogInformation4(_logger, bundle.ModuleName, restored);
                }

                await UpsertRegistryAsync(fsql, bundle, ResolveSeedVersion(bundle.ModuleName), now, cancellationToken);
            }
        }

        var disabledModules = new List<string>();
        if (options.DisableOrphanedMenus)
        {
            disabledModules = await DisableOrphanedMenusAsync(fsql, bundles, now, cancellationToken);
            warnings.AddRange(disabledModules.Select(module => $"模块 {module} 已不再启用，其菜单已停用（未删除）"));
        }

        stopwatch.Stop();
        var result = BuildResult(bundles, options, menuWrite.Inserted, menuWrite.Updated, dictTypeInserted,
            dictDataInserted, configInserted, roleMenuInserted, warnings, errors, disabledModules,
            stopwatch.ElapsedMilliseconds, moduleOutcomes, false);
        Log.LogInformation5(_logger, options.Trigger, result.Modules.Count, menuWrite.Inserted, menuWrite.Updated,
            dictTypeInserted, dictDataInserted, configInserted, roleMenuInserted, result.ElapsedMs);
        return result;
    }

    private string ResolveSeedVersion(string moduleName)
        => string.Equals(moduleName, InstallSeedCatalog.CoreModuleName, StringComparison.OrdinalIgnoreCase)
            ? InstallSeedCatalog.CoreSeedVersion
            : _contributors.FirstOrDefault(contributor =>
                    string.Equals(contributor.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase))
                ?.SeedVersion ?? InstallSeedCatalog.CoreSeedVersion;

    private static async Task UpsertRegistryAsync(IFreeSql fsql, SeedBundle bundle, string seedVersion,
        DateTime appliedAt, CancellationToken cancellationToken)
    {
        var detail = JsonSerializer.Serialize(new
        {
            menuCount = bundle.Data.Menus.Count,
            dictTypeCount = bundle.Data.DictTypes.Count,
            dictDataCount = bundle.Data.DictData.Count,
            configCount = bundle.Data.Configs.Count,
            menuIds = bundle.Data.Menus.Select(menu => menu.Id).ToArray(),
            dictTypeNames = bundle.Data.DictTypes.Select(dictType => dictType.Type).ToArray(),
            configKeys = bundle.Data.Configs.Select(config => config.Key).ToArray(),
            selfServiceMenuIds = bundle.Data.SelfServiceMenuIds.ToArray(),
            syncedAt = appliedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        }, DetailJsonOptions);

        var exists = await fsql.Select<SysModuleSeed>()
            .Where(seed => seed.ModuleName == bundle.ModuleName)
            .AnyAsync(cancellationToken);
        if (!exists)
        {
            await fsql.Insert(new SysModuleSeed
            {
                ModuleName = bundle.ModuleName,
                SeedVersion = seedVersion,
                AppliedAt = appliedAt,
                Detail = detail,
                Disabled = false
            }).ExecuteAffrowsAsync(cancellationToken);
            return;
        }

        await fsql.Update<SysModuleSeed>()
            .Set(seed => seed.SeedVersion, seedVersion)
            .Set(seed => seed.AppliedAt, appliedAt)
            .Set(seed => seed.Detail, detail)
            .Where(seed => seed.ModuleName == bundle.ModuleName)
            .ExecuteAffrowsAsync(cancellationToken);
    }

    /// <summary>
    /// 模块重新启用后恢复菜单：只恢复该模块本次声明的菜单（种子数据），
    /// 不触碰其他模块与用户自建菜单。返回恢复的行数。
    /// </summary>
    private static async Task<int> RestoreModuleMenusAsync(IFreeSql fsql, SeedBundle bundle, DateTime now,
        CancellationToken cancellationToken)
    {
        var menuIds = bundle.Data.Menus.Select(menu => menu.Id).ToArray();
        var restored = 0;
        if (menuIds.Length > 0)
        {
            restored = await fsql.Update<SysMenu>()
                .Set(menu => menu.Status, SystemConstants.Normal)
                .Set(menu => menu.UpdateTime, now)
                .Where(menu => menuIds.Contains(menu.MenuId) && menu.Status != SystemConstants.Normal)
                .ExecuteAffrowsAsync(cancellationToken);
        }

        await fsql.Update<SysModuleSeed>()
            .Set(seed => seed.Disabled, false)
            .Where(seed => seed.ModuleName == bundle.ModuleName)
            .ExecuteAffrowsAsync(cancellationToken);
        return restored;
    }

    /// <summary>
    /// 模块裁剪治理：注册表中存在、但本次未启用的模块，其登记菜单统一停用而非删除，
    /// 保留历史数据与用户改动；重新启用模块后由 <see cref="RestoreModuleMenusAsync"/> 恢复。
    /// </summary>
    private async Task<List<string>> DisableOrphanedMenusAsync(IFreeSql fsql, IReadOnlyList<SeedBundle> bundles,
        DateTime now, CancellationToken cancellationToken)
    {
        var enabled = bundles
            .Select(bundle => bundle.ModuleName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registry = await fsql.Select<SysModuleSeed>().ToListAsync(cancellationToken);
        var disabled = new List<string>();
        foreach (var row in registry)
        {
            if (enabled.Contains(row.ModuleName)
                || string.Equals(row.ModuleName, InstallSeedCatalog.CoreModuleName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var menuIds = ParseMenuIds(row.Detail);
            if (menuIds.Count == 0)
            {
                continue;
            }

            var affected = await fsql.Update<SysMenu>()
                .Set(menu => menu.Status, "1")
                .Set(menu => menu.UpdateTime, now)
                .Where(menu => menuIds.Contains(menu.MenuId) && menu.Status != "1")
                .ExecuteAffrowsAsync(cancellationToken);
            if (!row.Disabled)
            {
                // 标记“由种子治理停用”，模块重新启用时据此恢复，避免误动用户手工停用的菜单
                await fsql.Update<SysModuleSeed>()
                    .Set(seed => seed.Disabled, true)
                    .Where(seed => seed.ModuleName == row.ModuleName)
                    .ExecuteAffrowsAsync(cancellationToken);
            }

            if (affected > 0)
            {
                disabled.Add(row.ModuleName);
                Log.LogWarning6(_logger, row.ModuleName, affected);
            }
        }

        return disabled;
    }

    private static List<long> ParseMenuIds(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(detail);
            if (!document.RootElement.TryGetProperty("menuIds", out var menuIds)
                || menuIds.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return menuIds.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out _))
                .Select(item => item.GetInt64())
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private ModuleSeedSyncResult BuildResult(IReadOnlyList<SeedBundle> bundles, ModuleSeedSyncOptions options,
        int menuInserted, int menuUpdated, int dictTypeInserted, int dictDataInserted, int configInserted,
        int roleMenuInserted, IReadOnlyList<string> warnings, IReadOnlyList<string> errors,
        IReadOnlyList<string> disabledModules, long elapsedMs,
        IReadOnlyDictionary<string, ModuleSeedOutcome>? moduleOutcomes, bool blocked)
    {
        IReadOnlyDictionary<string, ModuleSeedOutcome> outcomes =
            moduleOutcomes ?? new Dictionary<string, ModuleSeedOutcome>(StringComparer.OrdinalIgnoreCase);
        var modules = bundles.Select(bundle =>
        {
            outcomes.TryGetValue(bundle.ModuleName, out var outcome);
            return new ModuleSeedSyncModule(
                bundle.ModuleName,
                ResolveSeedVersion(bundle.ModuleName),
                bundle.Data.Menus.Count(menu => options.RunDemoData || !menu.Demo),
                bundle.Data.DictTypes.Count(dictType => options.RunDemoData || !dictType.Demo),
                bundle.Data.DictData.Count(dictData => options.RunDemoData || !dictData.Demo),
                bundle.Data.Configs.Count,
                outcome?.Message,
                !blocked && outcome?.Error is null);
        }).ToList();

        return new ModuleSeedSyncResult(
            InstallSeedCatalog.CoreSeedVersion,
            options.Trigger,
            modules,
            menuInserted,
            menuUpdated,
            dictTypeInserted,
            dictDataInserted,
            configInserted,
            roleMenuInserted,
            warnings,
            errors,
            disabledModules,
            elapsedMs);
    }

    /// <summary>单个模块的自有表种子执行结果（消息与失败原因，用于分模块报告）。</summary>
    private sealed record ModuleSeedOutcome(string? Message, string? Error);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "种子同步告警（{Trigger}）：{Warning}")]
        public static partial void LogWarning1(ILogger logger, string trigger, string warning);

        [LoggerMessage(Level = LogLevel.Error, Message = "种子同步校验失败（{Trigger}）：{Errors}")]
        public static partial void LogError2(ILogger logger, string trigger, string errors);

        [LoggerMessage(Level = LogLevel.Error, Message = "模块 {Module} 种子同步失败（{Trigger}）")]
        public static partial void LogError3(ILogger logger, Exception exception, string module, string trigger);

        [LoggerMessage(Level = LogLevel.Information, Message = "模块 {Module} 重新启用，恢复菜单 {Count} 项")]
        public static partial void LogInformation4(ILogger logger, string module, int count);

        [LoggerMessage(Level = LogLevel.Information, Message = "种子同步完成（{Trigger}）：模块 {Modules} 个，新增菜单 {Menus}、更新菜单 {MenuUpdated}、字典类型 {DictTypes}、字典数据 {DictData}、参数 {Configs}、授权 {Grants}，耗时 {Elapsed} ms")]
        public static partial void LogInformation5(ILogger logger, string trigger, int modules, int menus, int menuUpdated, int dictTypes, int dictData, int configs, int grants, long elapsed);

        [LoggerMessage(Level = LogLevel.Warning, Message = "模块 {Module} 未启用，已停用其菜单 {Count} 项（未删除）")]
        public static partial void LogWarning6(ILogger logger, string module, int count);

    }
}
