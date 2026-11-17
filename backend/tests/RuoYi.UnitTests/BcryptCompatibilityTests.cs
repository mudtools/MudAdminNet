using RuoYi.SharedKernel.Utils;

namespace RuoYi.UnitTests;

/// <summary>
/// WP0.3 关键验证点：存量 hutool BCrypt（$2a$）密码哈希兼容性。
/// 源端 SysUser.password 由 hutool BCrypt.hashpw 生成（$2a$10$ 前缀），
/// 必须能被 BCrypt.Net-Next 校验通过，否则存量用户无法登录（docs R2）。
/// </summary>
public class BcryptCompatibilityTests
{
    /// <summary>真实 hutool 生成的存量哈希：明文 "admin123"</summary>
    private const string HutoolHash = "$2a$10$7JB720yubVSZvUI0rEqK/.VqGOZTH.ulu33dHOiBE8ByOhJIrdAu2";

    [Fact]
    public void 存量_Hutool_2a_哈希应校验通过()
    {
        Assert.True(HashUtils.BcryptCheck("admin123", HutoolHash));
    }

    [Fact]
    public void 错误密码应校验失败()
    {
        Assert.False(HashUtils.BcryptCheck("wrong-password", HutoolHash));
    }

    [Fact]
    public void 新生成哈希应可自校验且带_2a_前缀()
    {
        var hash = HashUtils.BcryptHash("Passw0rd!");
        Assert.StartsWith("$2a$", hash);
        Assert.True(HashUtils.BcryptCheck("Passw0rd!", hash));
        Assert.False(HashUtils.BcryptCheck("Passw0rd", hash));
    }

    [Fact]
    public void 空哈希应判为失败而非抛异常()
    {
        Assert.False(HashUtils.BcryptCheck("admin123", string.Empty));
    }
}
