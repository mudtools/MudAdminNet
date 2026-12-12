using MudAdmin.Identity.Security;

namespace MudAdmin.UnitTests.Identity.Security;

/// <summary>
/// 关键验证点：存量 hutool BCrypt（$2a$）密码哈希兼容性。
/// 源端 SysUser.password 由 hutool BCrypt.hashpw 生成（$2a$10$ 前缀），
/// 必须能被 BCrypt.Net-Next 校验通过，否则存量用户无法登录（docs R2）。
/// 实现位于 Infrastructure.Security（领域层不再依赖加密库）。
/// </summary>
public class BcryptCompatibilityTests
{
    /// <summary>真实 hutool 生成的存量哈希：明文 "admin123"</summary>
    private const string HutoolHash = "$2a$10$7JB720yubVSZvUI0rEqK/.VqGOZTH.ulu33dHOiBE8ByOhJIrdAu2";

    private static readonly BcryptPasswordService Service = new();

    [Fact]
    public void 存量_Hutool_2a_哈希应校验通过()
    {
        Assert.True(Service.Verify(HutoolHash, "admin123"));
    }

    [Fact]
    public void 错误密码应校验失败()
    {
        Assert.False(Service.Verify(HutoolHash, "wrong-password"));
    }

    [Fact]
    public void 新生成哈希应可自校验且带_2a_前缀()
    {
        var hash = Service.Hash("Passw0rd!");
        Assert.StartsWith("$2a$", hash);
        Assert.True(Service.Verify(hash, "Passw0rd!"));
        Assert.False(Service.Verify(hash, "Passw0rd"));
    }

    [Fact]
    public void 空哈希应判为失败而非抛异常()
    {
        Assert.False(Service.Verify(string.Empty, "admin123"));
    }
}
