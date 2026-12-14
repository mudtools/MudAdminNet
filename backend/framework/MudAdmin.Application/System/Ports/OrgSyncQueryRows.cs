namespace MudAdmin.Application.System.Ports;

/// <summary>用户名称键行（同步认领/查重用最小投影）。</summary>
public sealed record SysUserNameRow(long UserId, string UserName, string NickName, string? EmployeeNo,
    long? DeptId);

/// <summary>部门路径行（同步上下文拼全路径名用最小投影）。</summary>
public sealed record SysDeptPathRow(long DeptId, string DeptName, string? Ancestors);
