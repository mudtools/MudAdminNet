using FreeSql;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Install;

namespace MudAdmin.Infrastructure.Install;

/// <summary>演示数据补装实现：管理端显式触发，幂等，与安装期写入共用 <see cref="DemoDataSeeder"/>。</summary>
public sealed class DemoDataService(DemoDataSeeder seeder, IFreeSql fsql) : IDemoDataService
{
    public async Task<DemoDataResultVo> ImportAsync(CancellationToken cancellationToken)
    {
        var result = await seeder.SeedAsync(fsql, "demo", cancellationToken);
        return new DemoDataResultVo(
            result.Depts,
            result.Posts,
            result.Roles,
            result.BillRules,
            result.Users,
            result.Menus,
            result.DictTypes,
            result.DictData,
            result.RoleMenus,
            result.AlreadyInstalled,
            result.Messages);
    }
}
