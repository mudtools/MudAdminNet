using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.Auth;

/// <summary>入口公开配置（匿名）：返回客户端展示与登录策略，不返回 secret。</summary>
public sealed record GetEntryConfigQuery(string? ClientId) : IQuery<EntryConfigVo>;
