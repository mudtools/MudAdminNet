using FreeSql;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Install.Ports;

using MudAdmin.Api.Contracts.Persistence;

namespace MudAdmin.Seeding;

/// <summary>演示数据补装实现：管理端显式触发，事务内幂等写入，失败整体回滚。</summary>
public sealed class DemoDataService(DemoDataSeeder seeder, IFreeSql fsql, MudAdmin.Api.Contracts.Persistence.IUnitOfWork unitOfWork) : IDemoDataService
{
    public async Task<DemoDataResultVo> ImportAsync(CancellationToken cancellationToken)
        => await seeder.RunExclusiveAsync(async () =>
        {
            await unitOfWork.BeginAsync(cancellationToken);
            try
            {
                var result = await seeder.SeedCoreAsync(fsql, "demo", cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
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
            catch
            {
                await unitOfWork.RollbackAsync(cancellationToken);
                throw;
            }
        }, cancellationToken);
}
