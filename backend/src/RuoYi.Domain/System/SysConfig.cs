using RuoYi.Domain.Common;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Domain.System;

/// <summary>
/// 参数配置聚合（sys_config）。
/// 领域规则集中在工厂/行为里：键名/键值长度不变量、内置参数不可删除；
/// 属性 setter 仅为 FreeSql 映射保留，业务代码一律走 <see cref="Create"/> 与 <see cref="UpdateDetails"/>。
/// 与 TestDemo 样板一致：继承 <see cref="AuditableEntity"/>（sys_config 无 del_flag，物理删除）并实现 <see cref="IAggregateRoot"/>。
/// </summary>
public class SysConfig : AuditableEntity, IAggregateRoot
{
    /// <summary>参数名称长度上限（源 @Size(max=100)）</summary>
    public const int MAX_CONFIG_NAME_LENGTH = 100;

    /// <summary>参数键名长度上限（源 @Size(max=100)）</summary>
    public const int MAX_CONFIG_KEY_LENGTH = 100;

    /// <summary>参数键值长度上限（源 @Size(max=500)）</summary>
    public const int MAX_CONFIG_VALUE_LENGTH = 500;

    /// <summary>参数主键</summary>
    public long ConfigId { get; set; }

    /// <summary>参数名称</summary>
    public string? ConfigName { get; set; } = string.Empty;

    /// <summary>参数键名</summary>
    public string? ConfigKey { get; set; } = string.Empty;

    /// <summary>参数键值</summary>
    public string? ConfigValue { get; set; } = string.Empty;

    /// <summary>系统内置（Y是 N否）</summary>
    public string? ConfigType { get; set; } = SystemConstants.NO;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否系统内置（内置参数禁止删除，源 deleteConfigByIds 语义）</summary>
    public bool IsBuiltIn => ConfigType == SystemConstants.YES;

    /// <summary>
    /// 创建聚合（对应源 POST /system/config）。
    /// 主键/审计字段由持久化 AOP 填充；新增时写入缓存（对应源 @CachePut）。
    /// </summary>
    public static SysConfig Create(string? configName, string? configKey, string? configValue,
        string? configType, string? remark)
    {
        var entity = new SysConfig();
        entity.Apply(configName, configKey, configValue, configType, remark);
        return entity;
    }

    /// <summary>
    /// 更新聚合（对应源 PUT /system/config 与 PUT /system/config/updateByKey）。
    /// 集中做长度不变量校验；**只应用非空字段**（与源 MP 默认 NOT_NULL 更新策略一致）：
    /// edit 全表单提交 = 全量更新；updateByKey 局部提交 = 局部更新；null 字段不参与 SET。
    /// 键名/键值变化由调用方负责缓存一致性（旧键失效 + 新键回填）。
    /// </summary>
    public void UpdateDetails(string? configName, string? configKey, string? configValue,
        string? configType, string? remark)
        => Apply(configName, configKey, configValue, configType, remark);

    /// <summary>校验参数键名长度不变量（供仓储层唯一性校验前的防御）</summary>
    public static void ValidateKeyShape(string? configKey)
    {
        if (configKey is { Length: > MAX_CONFIG_KEY_LENGTH })
        {
            throw new DomainException($"参数键名长度不能超过 {MAX_CONFIG_KEY_LENGTH} 个字符");
        }
    }

    private void Apply(string? configName, string? configKey, string? configValue,
        string? configType, string? remark)
    {
        if (configName is { Length: > MAX_CONFIG_NAME_LENGTH })
        {
            throw new DomainException($"参数名称不能超过 {MAX_CONFIG_NAME_LENGTH} 个字符");
        }
        if (configKey is { Length: > MAX_CONFIG_KEY_LENGTH })
        {
            throw new DomainException($"参数键名长度不能超过 {MAX_CONFIG_KEY_LENGTH} 个字符");
        }
        if (configValue is { Length: > MAX_CONFIG_VALUE_LENGTH })
        {
            throw new DomainException($"参数键值长度不能超过 {MAX_CONFIG_VALUE_LENGTH} 个字符");
        }

        // 非空字段才更新（对应源 MP NOT_NULL 更新策略；EditGroup 全字段=全量，updateByKey 局部=局部）
        if (configName is not null)
        {
            ConfigName = configName;
        }
        if (configKey is not null)
        {
            ConfigKey = configKey;
        }
        if (configValue is not null)
        {
            ConfigValue = configValue;
        }
        if (configType is not null)
        {
            ConfigType = configType;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
    }
}