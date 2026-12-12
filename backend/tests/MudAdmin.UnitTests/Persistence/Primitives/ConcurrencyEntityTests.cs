using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Composition.Web;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Persistence.Primitives;

/// <summary>乐观锁领域行为测试（MarkExpectedVersion 缺失/非法拒绝，合法赋值）。</summary>
public class ConcurrencyEntityTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void 期望版本缺失或非法应抛领域异常(int? expectedVersion)
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);

        Assert.Throws<DomainException>(() => entity.MarkExpectedVersion(expectedVersion));
    }

    [Fact]
    public void 合法期望版本应赋值()
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);
        entity.Version = 5;

        entity.MarkExpectedVersion(3);

        Assert.Equal(3, entity.Version);
    }
}
