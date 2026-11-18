using System.Text.RegularExpressions;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Domain.System;

/// <summary>
/// 字典类型聚合（sys_dict_type）。
/// 领域规则集中在工厂/行为里：类型名/类型 code 长度不变量、字典类型格式（字母开头 + 小写字母/数字/下划线，
/// 对应源 RegexConstants.DICTIONARY_TYPE）；属性 setter 仅为 FreeSql 映射保留，业务代码一律走
/// <see cref="Create"/> 与 <see cref="UpdateDetails"/>。
/// 与 SysConfig 样板一致：继承 <see cref="AuditableEntity"/>（无 del_flag，物理删除）并实现 <see cref="IAggregateRoot"/>。
/// </summary>
public partial class SysDictType : AuditableEntity, IAggregateRoot
{
    /// <summary>字典名称长度上限（源 @Size(max=100)）</summary>
    public const int MAX_DICT_NAME_LENGTH = 100;

    /// <summary>字典类型长度上限（源 @Size(max=100)）</summary>
    public const int MAX_DICT_TYPE_LENGTH = 100;

    /// <summary>字典主键</summary>
    public long DictId { get; set; }

    /// <summary>字典名称</summary>
    public string? DictName { get; set; } = string.Empty;

    /// <summary>字典类型</summary>
    public string? DictType { get; set; } = string.Empty;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>
    /// 创建聚合（对应源 POST /system/dict/type）。
    /// 主键/审计字段由持久化 AOP 填充；新增后由用例回填字典数据缓存（对应源 @CachePut）。
    /// </summary>
    public static SysDictType Create(string? dictName, string? dictType, string? remark)
    {
        var entity = new SysDictType();
        entity.Apply(dictName, dictType, remark);
        return entity;
    }

    /// <summary>
    /// 更新聚合（对应源 PUT /system/dict/type）。
    /// 集中做长度/格式不变量校验；**只应用非空字段**（与源 MP 默认 NOT_NULL 更新策略一致），
    /// 类型 code 变化由调用方负责缓存一致性（旧键失效）与子表 dict_type 级联更新。
    /// </summary>
    public void UpdateDetails(string? dictName, string? dictType, string? remark)
        => Apply(dictName, dictType, remark);

    /// <summary>字典类型格式校验（供仓储层唯一性校验与用例防御调用）</summary>
    public static void ValidateTypeShape(string? dictType)
    {
        if (dictType is { Length: > MAX_DICT_TYPE_LENGTH })
        {
            throw new DomainException($"字典类型长度不能超过 {MAX_DICT_TYPE_LENGTH} 个字符");
        }
        if (dictType is not null && !DictTypeShapeRegex().IsMatch(dictType))
        {
            throw new DomainException("字典类型必须以字母开头，且只能为（小写字母，数字，下滑线）");
        }
    }

    private void Apply(string? dictName, string? dictType, string? remark)
    {
        if (dictName is { Length: > MAX_DICT_NAME_LENGTH })
        {
            throw new DomainException($"字典名称不能超过 {MAX_DICT_NAME_LENGTH} 个字符");
        }
        if (dictType is { Length: > MAX_DICT_TYPE_LENGTH })
        {
            throw new DomainException($"字典类型长度不能超过 {MAX_DICT_TYPE_LENGTH} 个字符");
        }
        if (dictType is not null && !DictTypeShapeRegex().IsMatch(dictType))
        {
            throw new DomainException("字典类型必须以字母开头，且只能为（小写字母，数字，下滑线）");
        }

        // 非空字段才更新（对应源 MP NOT_NULL 更新策略）
        if (dictName is not null)
        {
            DictName = dictName;
        }
        if (dictType is not null)
        {
            DictType = dictType;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex DictTypeShapeRegex();
}