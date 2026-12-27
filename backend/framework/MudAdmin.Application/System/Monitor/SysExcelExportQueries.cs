using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 导出用例：筛选条件与列表一致、不分页（PageQuery 默认查全部）。
// 实现复用各模块分页 Handler，保证数据权限/排序语义只有一份。

/// <summary>角色导出（GET 筛选条件同列表）</summary>
public sealed record GetSysRoleExportQuery(long? RoleId, string? RoleName, string? RoleKey, string? Status,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<IReadOnlyList<SysRoleVo>>;

/// <summary>岗位导出</summary>
public sealed record GetSysPostExportQuery(string? PostCode, string? PostCategory, string? PostName,
    string? Status, long? DeptId, long? BelongDeptId, DateTime? BeginTime, DateTime? EndTime, string? Keyword)
    : IQuery<IReadOnlyList<SysPostVo>>;

/// <summary>参数配置导出</summary>
public sealed record GetSysConfigExportQuery(string? ConfigName, string? ConfigType, string? ConfigKey,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<IReadOnlyList<SysConfigVo>>;

/// <summary>字典类型导出</summary>
public sealed record GetSysDictTypeExportQuery(string? DictName, string? DictType, string? Keyword)
    : IQuery<IReadOnlyList<SysDictTypeVo>>;

/// <summary>字典数据导出</summary>
public sealed record GetSysDictDataExportQuery(int? DictSort, string? DictLabel, string? DictType, string? Keyword)
    : IQuery<IReadOnlyList<SysDictDataVo>>;

/// <summary>客户端导出</summary>
public sealed record GetSysClientExportQuery(string? ClientId, string? ClientKey, string? DeviceType,
    string? Status, string? Keyword) : IQuery<IReadOnlyList<SysClientVo>>;

/// <summary>操作日志导出</summary>
public sealed record GetSysOperLogExportQuery(string? Title, int? BusinessType, int[]? BusinessTypes,
    string? OperName, string? OperIp, int? Status, DateTime? BeginTime, DateTime? EndTime, string? Keyword,
    string? Action = null, string? TraceId = null, string? ClientKey = null, string? DeviceType = null)
    : IQuery<IReadOnlyList<SysOperLogVo>>;

/// <summary>登录日志导出</summary>
public sealed record GetSysLoginInfoExportQuery(string? UserName, string? ClientKey, string? DeviceType,
    string? Ipaddr, string? Status, DateTime? BeginTime, DateTime? EndTime, string? Keyword)
    : IQuery<IReadOnlyList<SysLoginInfoVo>>;

/// <summary>公告导出</summary>
public sealed record GetSysNoticeExportQuery(string? NoticeTitle, string? NoticeType, string? Status,
    long? CreateBy, string? Keyword) : IQuery<IReadOnlyList<SysNoticeVo>>;
