using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Domain.System;

/// <summary>
/// 字典数据聚合（sys_dict_data）。
/// 领域规则集中在工厂/行为里：标签/键值/类型/样式属性长度不变量；属性 setter 仅为 FreeSql 映射保留，
/// 业务代码一律走 <see cref="Create"/> 与 <see cref="UpdateDetails"/>。
/// 与 SysConfig 样板一致：继承 <see cref="AuditableEntity"/>（无 del_flag，物理删除）并实现 <see cref="IAggregateRoot"/>。
/// </summary>
public class SysDictData : AuditableEntity, IAggregateRoot
{
    /// <summary>字典标签长度上限（源 @Size(max=100)）</summary>
    public const int MAX_DICT_LABEL_LENGTH = 100;

    /// <summary>字典键值长度上限（源 @Size(max=100)）</summary>
    public const int MAX_DICT_VALUE_LENGTH = 100;

    /// <summary>字典类型长度上限（源 @Size(max=100)）</summary>
    public const int MAX_DICT_TYPE_LENGTH = 100;

    /// <summary>样式属性长度上限（源 @Size(max=100)）</summary>
    public const int MAX_CSS_CLASS_LENGTH = 100;

    /// <summary>字典编码</summary>
    public long DictCode { get; set; }

    /// <summary>字典排序</summary>
    public int DictSort { get; set; }

    /// <summary>字典标签</summary>
    public string? DictLabel { get; set; } = string.Empty;

    /// <summary>字典键值</summary>
    public string? DictValue { get; set; } = string.Empty;

    /// <summary>字典类型</summary>
    public string? DictType { get; set; } = string.Empty;

    /// <summary>样式属性（其他样式扩展）</summary>
    public string? CssClass { get; set; }

    /// <summary>表格回显样式</summary>
    public string? ListClass { get; set; }

    /// <summary>是否默认（Y是 N否）</summary>
    public string? IsDefault { get; set; } = SystemConstants.NO;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>
    /// 创建聚合（对应源 POST /system/dict/data）。
    /// 主键/审计字段由持久化 AOP 填充；新增后由用例回填字典数据缓存（对应源 @CachePut）。
    /// </summary>
    public static SysDictData Create(int? dictSort, string? dictLabel, string? dictValue,
        string? dictType, string? cssClass, string? listClass, string? isDefault, string? remark)
    {
        var entity = new SysDictData();
        entity.Apply(dictSort, dictLabel, dictValue, dictType, cssClass, listClass, isDefault, remark);
        return entity;
    }

    /// <summary>
    /// 更新聚合（对应源 PUT /system/dict/data）。
    /// 集中做长度不变量校验；**只应用非空字段**（与源 MP 默认 NOT_NULL 更新策略一致，
    /// dictSort 为可空入参，null 表示不参与 SET）。
    /// </summary>
    public void UpdateDetails(int? dictSort, string? dictLabel, string? dictValue,
        string? dictType, string? cssClass, string? listClass, string? isDefault, string? remark)
        => Apply(dictSort, dictLabel, dictValue, dictType, cssClass, listClass, isDefault, remark);

    /// <summary>
    /// 变更所属字典类型（字典类型改名时由用例逐条调用）。
    /// 作为聚合行为暴露而不是"仓储批量 UPDATE"：不变量（长度）在领域内校验，
    /// 改名流程的编排（加载子项→逐条变更→保存→缓存失效）留在应用层。
    /// </summary>
    public void ChangeType(string dictType)
    {
        if (dictType is { Length: > MAX_DICT_TYPE_LENGTH })
        {
            throw new DomainException($"字典类型长度不能超过 {MAX_DICT_TYPE_LENGTH} 个字符");
        }

        DictType = dictType;
    }

    private void Apply(int? dictSort, string? dictLabel, string? dictValue,
        string? dictType, string? cssClass, string? listClass, string? isDefault, string? remark)
    {
        if (dictLabel is { Length: > MAX_DICT_LABEL_LENGTH })
        {
            throw new DomainException($"字典标签长度不能超过 {MAX_DICT_LABEL_LENGTH} 个字符");
        }
        if (dictValue is { Length: > MAX_DICT_VALUE_LENGTH })
        {
            throw new DomainException($"字典键值长度不能超过 {MAX_DICT_VALUE_LENGTH} 个字符");
        }
        if (dictType is { Length: > MAX_DICT_TYPE_LENGTH })
        {
            throw new DomainException($"字典类型长度不能超过 {MAX_DICT_TYPE_LENGTH} 个字符");
        }
        if (cssClass is { Length: > MAX_CSS_CLASS_LENGTH })
        {
            throw new DomainException($"样式属性长度不能超过 {MAX_CSS_CLASS_LENGTH} 个字符");
        }

        // 非空字段才更新（对应源 MP NOT_NULL 更新策略）
        if (dictSort.HasValue)
        {
            DictSort = dictSort.Value;
        }
        if (dictLabel is not null)
        {
            DictLabel = dictLabel;
        }
        if (dictValue is not null)
        {
            DictValue = dictValue;
        }
        if (dictType is not null)
        {
            DictType = dictType;
        }
        if (cssClass is not null)
        {
            CssClass = cssClass;
        }
        if (listClass is not null)
        {
            ListClass = listClass;
        }
        if (isDefault is not null)
        {
            IsDefault = isDefault;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
    }
}