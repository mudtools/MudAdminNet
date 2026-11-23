namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>社会化关系视图对象（对应源 SysSocialVo；字段与实体 1:1，含各平台可选字段）</summary>
public class SysSocialVo
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>平台+平台唯一id</summary>
    public string? AuthId { get; set; }

    /// <summary>用户来源</summary>
    public string? Source { get; set; }

    /// <summary>用户的授权令牌</summary>
    public string? AccessToken { get; set; }

    /// <summary>授权令牌有效期（秒）</summary>
    public int ExpireIn { get; set; }

    /// <summary>刷新令牌</summary>
    public string? RefreshToken { get; set; }

    /// <summary>平台编号唯一id</summary>
    public string? OpenId { get; set; }

    /// <summary>登录账号</summary>
    public string? UserName { get; set; }

    /// <summary>用户昵称</summary>
    public string? NickName { get; set; }

    /// <summary>用户邮箱</summary>
    public string? Email { get; set; }

    /// <summary>头像地址</summary>
    public string? Avatar { get; set; }

    /// <summary>平台授权信息</summary>
    public string? AccessCode { get; set; }

    /// <summary>用户 unionid</summary>
    public string? UnionId { get; set; }

    /// <summary>授予的权限</summary>
    public string? Scope { get; set; }

    /// <summary>令牌类型</summary>
    public string? TokenType { get; set; }

    /// <summary>id token</summary>
    public string? IdToken { get; set; }

    /// <summary>小米平台附带属性</summary>
    public string? MacAlgorithm { get; set; }

    /// <summary>小米平台附带属性</summary>
    public string? MacKey { get; set; }

    /// <summary>授权code</summary>
    public string? Code { get; set; }

    /// <summary>Twitter 附带属性</summary>
    public string? OauthToken { get; set; }

    /// <summary>Twitter 附带属性</summary>
    public string? OauthTokenSecret { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }
}
