using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.Install.Ports;

/// <summary>安装演示数据（管理端补装入口）。</summary>
public interface IDemoDataService
{
    /// <summary>
    /// 导入演示数据（部门/岗位/角色/账号/示例菜单/示例流程/示例单据规则）。
    /// 幂等：重复导入只补缺，不覆盖用户已有修改；不会自动执行，必须由管理员显式触发。
    /// </summary>
    Task<DemoDataResultVo> ImportAsync(CancellationToken cancellationToken);
}
