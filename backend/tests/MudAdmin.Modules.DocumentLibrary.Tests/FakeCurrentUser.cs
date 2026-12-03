using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class FakeCurrentUser : ICurrentUser
{
    public LoginUser? LoginUser { get; set; }

    public bool IsLoggedIn => LoginUser is not null;

    public long? UserId => LoginUser?.UserId;

    public long? DeptId => LoginUser?.DeptId;

    public string? ClientId => LoginUser?.ClientId;

    public bool IsAdmin => LoginUser?.IsSuperAdmin ?? false;
}
