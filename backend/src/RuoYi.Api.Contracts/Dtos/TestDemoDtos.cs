using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Api.Contracts.Dtos;

/// <summary>
/// 测试单表 DTO（对应源 TestDemoVo；序列化管线演示：翻译 Tag 字段、脱敏、大数转字符串）。
/// 跨层数据契约：Api 绑定/输出、Application Command、Infrastructure 读模型共用，不含任何 ORM 类型。
/// </summary>
public class TestDemoVo
{
    /// <summary>主键（JSON 输出为字符串，雪花 ID 精度保护）</summary>
    public long Id { get; set; }

    /// <summary>部门id</summary>
    public long? DeptId { get; set; }

    /// <summary>用户id</summary>
    public long? UserId { get; set; }

    /// <summary>排序号</summary>
    public int? OrderNum { get; set; }

    /// <summary>key键</summary>
    public string? TestKey { get; set; }

    /// <summary>值</summary>
    public string? Value { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>版本号</summary>
    public int? Version { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }

    // —— 序列化管线演示（docs WP1.3）——

    /// <summary>key 字典标签（[Translation] + mapper=TestKey，源端 TestKeyTag 契约）</summary>
    [Translation(TranslationType.DICT_LABEL, DictType = "test_key", Mapper = nameof(TestKey))]
    public string? TestKeyTag { get; set; }

    /// <summary>用户昵称（mapper=UserId）</summary>
    [Translation(TranslationType.USER_ID_TO_NICKNAME, Mapper = nameof(UserId))]
    public string? UserIdTag { get; set; }

    /// <summary>部门名称（mapper=DeptId）</summary>
    [Translation(TranslationType.DEPT_ID_TO_NAME, Mapper = nameof(DeptId))]
    public string? DeptIdTag { get; set; }

    /// <summary>手机号（[Sensitive] 脱敏演示）</summary>
    [Sensitive(SensitiveType.Mobile)]
    public string? PhoneNumber { get; set; }
}

/// <summary>
/// 测试单表业务对象（对应源 TestDemoBo；Controller 绑定入参）。
/// </summary>
public class TestDemoBo
{
    /// <summary>主键（更新时必填）</summary>
    public long? Id { get; set; }

    /// <summary>部门id</summary>
    public long? DeptId { get; set; }

    /// <summary>用户id</summary>
    public long? UserId { get; set; }

    /// <summary>排序号</summary>
    public int? OrderNum { get; set; }

    /// <summary>key键</summary>
    public string? TestKey { get; set; }

    /// <summary>值</summary>
    public string? Value { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>版本号</summary>
    public int? Version { get; set; }
}
