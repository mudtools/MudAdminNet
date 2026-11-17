using Microsoft.AspNetCore.Identity;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 密码哈希器（对应 Identity IPasswordHasher；源端存量密码为 hutool BCrypt($2a$)，与 Identity 默认 PBKDF2 不兼容，
/// 故自定义为 BCrypt.Net-Next（jBCrypt 同源，$2a$ 兼容）——P0 用存量样本验证。docs §5.1/R2。
/// </summary>
public sealed class BcryptPasswordHasher : IPasswordHasher<SysUser>
{
    public string HashPassword(SysUser user, string password) => HashUtils.BcryptHash(password);

    public PasswordVerificationResult VerifyHashedPassword(SysUser user, string hashedPassword, string providedPassword)
        => HashUtils.BcryptCheck(providedPassword, hashedPassword)
            ? PasswordVerificationResult.Success
            : PasswordVerificationResult.Failed;
}