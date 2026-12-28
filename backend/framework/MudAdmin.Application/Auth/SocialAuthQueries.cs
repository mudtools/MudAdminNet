using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.Auth;

/// <summary>第三方绑定跳转地址查询（Handler 见 Infrastructure.ReadModels.Auth）</summary>
public sealed record GetSocialBindingUrlQuery(string Source) : IQuery<string>;
