using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 导出用例（对应源各模块 POST /export）：筛选条件与列表一致、不分页（PageQuery 默认查全部）。
// 实现复用各模块分页 Handler，保证数据权限/排序语义只有一份。

/// <summary>角色导出（GET 筛选条件同列表）</summary>
public sealed record GetSysRoleExportQuery(long? RoleId, string? RoleName, string? RoleKey, string? Status,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<IReadOnlyList<SysRoleExportVo>>;

/// <summary>岗位导出</summary>
public sealed record GetSysPostExportQuery(string? PostCode, string? PostCategory, string? PostName,
    string? Status, long? DeptId, long? BelongDeptId, DateTime? BeginTime, DateTime? EndTime, string? Keyword)
    : IQuery<IReadOnlyList<SysPostExportVo>>;

/// <summary>参数配置导出</summary>
public sealed record GetSysConfigExportQuery(string? ConfigName, string? ConfigType, string? ConfigKey,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<IReadOnlyList<SysConfigExportVo>>;

/// <summary>字典类型导出</summary>
public sealed record GetSysDictTypeExportQuery(string? DictName, string? DictType, string? Keyword)
    : IQuery<IReadOnlyList<SysDictTypeExportVo>>;

/// <summary>字典数据导出</summary>
public sealed record GetSysDictDataExportQuery(int? DictSort, string? DictLabel, string? DictType, string? Keyword)
    : IQuery<IReadOnlyList<SysDictDataExportVo>>;

/// <summary>客户端导出</summary>
public sealed record GetSysClientExportQuery(string? ClientId, string? ClientKey, string? DeviceType,
    string? Status, string? Keyword) : IQuery<IReadOnlyList<SysClientExportVo>>;

/// <summary>操作日志导出</summary>
public sealed record GetSysOperLogExportQuery(string? Title, int? BusinessType, int[]? BusinessTypes,
    string? OperName, string? OperIp, int? Status, DateTime? BeginTime, DateTime? EndTime, string? Keyword,
    string? Action = null, string? TraceId = null) : IQuery<IReadOnlyList<SysOperLogExportVo>>;

/// <summary>登录日志导出</summary>
public sealed record GetSysLoginInfoExportQuery(string? UserName, string? ClientKey, string? DeviceType,
    string? Ipaddr, string? Status, DateTime? BeginTime, DateTime? EndTime, string? Keyword)
    : IQuery<IReadOnlyList<SysLoginInfoExportVo>>;

/// <summary>公告导出</summary>
public sealed record GetSysNoticeExportQuery(string? NoticeTitle, string? NoticeType, string? Status,
    long? CreateBy, string? Keyword) : IQuery<IReadOnlyList<SysNoticeExportVo>>;
