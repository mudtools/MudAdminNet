using System.Text.Json;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Serialization;
using MudAdmin.Api.Serialization.Json;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.IntegrationTests.Sensitive;

/// <summary>
/// [Sensitive] 脱敏回归：掩码规则对齐源 SensitiveStrategy/hutool DesensitizedUtil，
/// 免脱敏判定对齐源 SysSensitiveServiceImpl（未登录必脱敏、roleKey+perms 同时声明须同时满足、超管免脱敏）。
/// </summary>
[Trait("Category", "Component")]
public class SensitivePipelineTests
{
    private sealed class SampleDto
    {
        [Sensitive(SensitiveStrategy.IdCard)]
        public string? IdCard { get; set; }

        [Sensitive(SensitiveStrategy.Phone)]
        public string? Phone { get; set; }

        [Sensitive(SensitiveStrategy.Email, Perms = ["system:user:edit"])]
        public string? Email { get; set; }

        [Sensitive(SensitiveStrategy.Phone, RoleKey = ["common"], Perms = ["system:user:edit"])]
        public string? BothPhone { get; set; }

        [Sensitive(SensitiveStrategy.BankCard)]
        public string? BankCard { get; set; }

        [Sensitive(SensitiveStrategy.ClearToNull)]
        public string? Token { get; set; }
    }

    private static SampleDto Sample() => new()
    {
        IdCard = "110101199003078515",
        Phone = "13812348000",
        Email = "admin@example.com",
        BothPhone = "13812348000",
        BankCard = "6226456952351452853",
        Token = "secret-token"
    };

    private static string Serialize(SampleDto dto)
        => JsonSerializer.Serialize(dto, MudAdminJsonOptions.Create());

    [Fact]
    public void 掩码规则应与源hutool一致()
    {
        Assert.Equal("138****8000", SensitiveMasker.Mask("13812348000", SensitiveStrategy.Phone));
        Assert.Equal("110***********8515", SensitiveMasker.Mask("110101199003078515", SensitiveStrategy.IdCard));
        Assert.Equal("a****@example.com", SensitiveMasker.Mask("admin@example.com", SensitiveStrategy.Email));
        Assert.Equal("6226 **** **** **** 853", SensitiveMasker.Mask("6226456952351452853", SensitiveStrategy.BankCard));
        Assert.Equal("北京市海淀********", SensitiveMasker.Mask("北京市海淀区中关村大街1号", SensitiveStrategy.Address));
        Assert.Equal("张**", SensitiveMasker.Mask("张三丰", SensitiveStrategy.ChineseName));
        Assert.Equal("0101*****78", SensitiveMasker.Mask("01012345678", SensitiveStrategy.FixedPhone));
        Assert.Equal("0", SensitiveMasker.Mask("1761100000000000001", SensitiveStrategy.UserId));
        Assert.Equal("******", SensitiveMasker.Mask("secret", SensitiveStrategy.Password));
        Assert.Equal("192.*.*.*", SensitiveMasker.Mask("192.168.1.10", SensitiveStrategy.Ipv4));
        Assert.Equal("2001:*:*:*:*:*:*:*", SensitiveMasker.Mask("2001:db8::1", SensitiveStrategy.Ipv6));
        Assert.Equal("苏D4***0", SensitiveMasker.Mask("苏D40000", SensitiveStrategy.CarLicense));
        Assert.Equal("陕A1****D", SensitiveMasker.Mask("陕A12345D", SensitiveStrategy.CarLicense));
        Assert.Equal("a*****", SensitiveMasker.Mask("abcdef", SensitiveStrategy.FirstMask));
        Assert.Equal("abcd****mnop", SensitiveMasker.Mask("abcdefghijklmnop", SensitiveStrategy.StringMask));
        Assert.Equal("ab************op", SensitiveMasker.Mask("abcdefghijklmnop", SensitiveStrategy.MaskHighSecurity));
        Assert.Equal(string.Empty, SensitiveMasker.Mask("secret", SensitiveStrategy.Clear));
        Assert.Null(SensitiveMasker.Mask("secret", SensitiveStrategy.ClearToNull));
    }

    [Fact]
    public void 无登录上下文时应全部脱敏()
    {
        CurrentUserAmbient.Clear();

        var json = Serialize(Sample());

        Assert.Contains("\"idCard\":\"110***********8515\"", json);
        Assert.Contains("\"phone\":\"138****8000\"", json);
        Assert.Contains("\"email\":\"a****@example.com\"", json);
        Assert.Contains("\"bothPhone\":\"138****8000\"", json);
    }

    [Fact]
    public void 持有免脱敏权限时应输出原值()
    {
        CurrentUserAmbient.Set(new LoginUser
        {
            UserId = 2,
            RolePermission = new HashSet<string> { "common" },
            MenuPermission = new HashSet<string> { "system:user:edit" }
        });
        try
        {
            var json = Serialize(Sample());

            Assert.Contains("\"email\":\"admin@example.com\"", json);
            Assert.Contains("\"bothPhone\":\"13812348000\"", json);
            // 无免脱敏声明的字段仍然脱敏
            Assert.Contains("\"phone\":\"138****8000\"", json);
        }
        finally
        {
            CurrentUserAmbient.Clear();
        }
    }

    [Fact]
    public void 角色与权限同时声明时须同时满足()
    {
        // 只有角色、没有权限 → 仍需脱敏（源 hasRoleOr && hasPermissionOr）
        CurrentUserAmbient.Set(new LoginUser
        {
            UserId = 3,
            RolePermission = new HashSet<string> { "common" },
            MenuPermission = new HashSet<string>()
        });
        try
        {
            Assert.Contains("\"bothPhone\":\"138****8000\"", Serialize(Sample()));
        }
        finally
        {
            CurrentUserAmbient.Clear();
        }
    }

    [Fact]
    public void 超级管理员应免脱敏()
    {
        CurrentUserAmbient.Set(new LoginUser
        {
            UserId = SystemConstants.SuperAdminUserId,
            RolePermission = new HashSet<string>(),
            MenuPermission = new HashSet<string>()
        });
        try
        {
            var json = Serialize(Sample());

            Assert.Contains("\"idCard\":\"110101199003078515\"", json);
            Assert.Contains("\"phone\":\"13812348000\"", json);
            Assert.Contains("\"bankCard\":\"6226456952351452853\"", json);
        }
        finally
        {
            CurrentUserAmbient.Clear();
        }
    }

    [Fact]
    public void 超管标识符角色应免脱敏()
    {
        // 非内置用户但持有 superadmin 角色标识：经 LoginUser.IsSuperAdmin 统一豁免
        CurrentUserAmbient.Set(new LoginUser
        {
            UserId = 4,
            RolePermission = new HashSet<string> { "superadmin" },
            MenuPermission = new HashSet<string>()
        });
        try
        {
            Assert.Contains("\"phone\":\"13812348000\"", Serialize(Sample()));
        }
        finally
        {
            CurrentUserAmbient.Clear();
        }
    }

    [Fact]
    public void 清空为null策略应输出null()
    {
        CurrentUserAmbient.Clear();

        var json = Serialize(Sample());

        Assert.Contains("\"token\":null", json);
    }
}
