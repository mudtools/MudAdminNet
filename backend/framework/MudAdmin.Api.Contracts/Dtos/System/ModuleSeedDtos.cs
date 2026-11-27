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

/// <summary>演示数据导入结果（管理端「模块数据 → 导入演示数据」）。</summary>
/// <param name="Depts">本次新增的演示部门数</param>
/// <param name="Posts">本次新增的演示岗位数</param>
/// <param name="Roles">本次新增的演示角色数</param>
/// <param name="BillRules">本次新增的示例单据规则数</param>
/// <param name="Users">本次新增的演示账号数</param>
/// <param name="MenuInserted">本次新增的演示菜单/按钮数</param>
/// <param name="DictTypeInserted">本次新增的演示字典类型数</param>
/// <param name="DictDataInserted">本次新增的演示字典数据数</param>
/// <param name="RoleMenuInserted">本次新增的角色菜单授权数</param>
/// <param name="AlreadyInstalled">调用前是否已导入过演示数据（false 表示首次导入）</param>
/// <param name="Messages">各模块演示数据摘要（如示例流程创建结果）</param>
public sealed record DemoDataResultVo(
    int Depts,
    int Posts,
    int Roles,
    int BillRules,
    int Users,
    int MenuInserted,
    int DictTypeInserted,
    int DictDataInserted,
    int RoleMenuInserted,
    bool AlreadyInstalled,
    IReadOnlyList<string> Messages);
