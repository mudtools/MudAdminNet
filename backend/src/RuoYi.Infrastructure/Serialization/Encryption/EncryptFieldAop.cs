using FreeSql.Aop;

namespace RuoYi.Infrastructure.Serialization.Encryption;

/// <summary>
/// 加密字段 AOP（对应源 MybatisEncryptInterceptor / MybatisDecryptInterceptor；适配 FreeSql Aop）：
/// - 写入：Aop.AuditValue（Insert/Update 逐列）对带 [EncryptField] 的属性加密；
/// - 读取：Aop.AuditDataReader（SELECT 逐值填充）对带密文头的值解密，兼容双跑期存量明文。
/// 仅在 Encryption:Enabled=true 时由宿主装配调用（对应源 @ConditionalOnProperty mybatis-encryptor.enable）。
/// </summary>
public static class EncryptFieldAop
{
    /// <summary>注册加密 AOP</summary>
    public static void Register(IFreeSql fsql, EncryptorManager manager)
    {
        // —— 写：加密 ——
        fsql.Aop.AuditValue += (_, e) =>
        {
            if (e.AuditValueType is not (AuditValueType.Insert or AuditValueType.Update or AuditValueType.InsertOrUpdate))
            {
                return;
            }
            if (e.Value is not string plain || plain.Length == 0)
            {
                return;
            }
            var context = manager.ContextOf(e.Property);
            if (context is null)
            {
                return;
            }
            e.Value = manager.Encrypt(plain, context);
        };

        // —— 读：解密 ——
        fsql.Aop.AuditDataReader += (_, e) =>
        {
            if (e.Value is not string cipher || cipher.Length == 0)
            {
                return;
            }
            var context = manager.ContextOf(e.Property);
            if (context is null)
            {
                return;
            }
            e.Value = manager.Decrypt(cipher, context);
        };
    }
}
