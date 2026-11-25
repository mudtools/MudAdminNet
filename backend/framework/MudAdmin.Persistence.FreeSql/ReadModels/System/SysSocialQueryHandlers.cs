using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>社会化绑定列表 Handler（对应源 queryListByUserId：仅当前登录用户）</summary>
public sealed class GetSysSocialListQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetSysSocialListQuery, IReadOnlyList<SysSocialVo>>
{
    public async ValueTask<IReadOnlyList<SysSocialVo>> Handle(GetSysSocialListQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var rows = await fsql.Select<SysSocial>().Where(a => a.UserId == userId).ToListAsync(cancellationToken);
        return rows.Select(a => new SysSocialVo
        {
            Id = a.Id,
            UserId = a.UserId,
            AuthId = a.AuthId,
            Source = a.Source,
            AccessToken = a.AccessToken,
            ExpireIn = a.ExpireIn ?? 0,
            RefreshToken = a.RefreshToken,
            OpenId = a.OpenId,
            UserName = a.UserName,
            NickName = a.NickName,
            Email = a.Email,
            Avatar = a.Avatar,
            AccessCode = a.AccessCode,
            UnionId = a.UnionId,
            Scope = a.Scope,
            TokenType = a.TokenType,
            IdToken = a.IdToken,
            MacAlgorithm = a.MacAlgorithm,
            MacKey = a.MacKey,
            Code = a.Code,
            OauthToken = a.OauthToken,
            OauthTokenSecret = a.OauthTokenSecret,
            CreateTime = a.CreateTime
        }).ToList();
    }
}
