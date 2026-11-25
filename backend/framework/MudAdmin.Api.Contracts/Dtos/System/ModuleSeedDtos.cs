namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>模块种子登记（sys_module_seed）。</summary>
public sealed record ModuleSeedVo(
    string ModuleName,
    string SeedVersion,
    DateTime AppliedAt,
    int MenuCount,
    int DictTypeCount,
    int DictDataCount,
    int ConfigCount);

/// <summary>单模块同步结果。</summary>
public sealed record ModuleSeedSyncModuleVo(
    string ModuleName,
    string SeedVersion,
    int Menus,
    int DictTypes,
    int DictData,
    int Configs,
    string? Message,
    bool Applied);

/// <summary>模块种子同步结果（与安装报告同构）。</summary>
public sealed record ModuleSeedSyncResultVo(
    string SeedVersion,
    string Trigger,
    IReadOnlyList<ModuleSeedSyncModuleVo> Modules,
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
