namespace MudAdmin.Api.Contracts.Dtos.Auth;

/// <summary>公开入口配置查询入参。</summary>
public sealed class EntryConfigBody
{
    /// <summary>目标客户端标识。</summary>
    public string? ClientId { get; set; }

    /// <summary>设备类型，用于在开放前校验端配置。</summary>
    public string? DeviceType { get; set; }
}

/// <summary>公开入口配置，不包含任何客户端密钥。</summary>
public sealed class EntryConfigVo
{
    public string ClientId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public string DeviceType { get; set; } = string.Empty;
    public ICollection<string> GrantTypes { get; set; } = [];
    public bool CaptchaEnabled { get; set; }
    public string? MinClientVersion { get; set; }
    public int ActiveTimeout { get; set; }
    public int Timeout { get; set; }
    public bool Enabled { get; set; }
}

/// <summary>入口票据签发结果。</summary>
public sealed class EntryTicketVo
{
    public string Ticket { get; set; } = string.Empty;
    public string TargetClientId { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public int ExpiresIn { get; set; } = 60;
}

/// <summary>入口票据签发入参。</summary>
public sealed class EntryTicketBody
{
    public string? TargetClientId { get; set; }
    public string? DeviceId { get; set; }
    public string? ClientVersion { get; set; }
}

/// <summary>入口票据兑换入参。</summary>
public sealed class EntryExchangeBody
{
    public string? Ticket { get; set; }
    public string? TargetClientId { get; set; }
    public string? DeviceId { get; set; }
    public string? ClientVersion { get; set; }
}
