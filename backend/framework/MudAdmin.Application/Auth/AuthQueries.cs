using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.Auth;

/// <summary>当前用户信息查询（user/roles/permissions）</summary>
public sealed record GetUserInfoQuery : IQuery<UserInfoVo>;
