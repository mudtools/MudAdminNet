using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Modules.Demo.Dtos;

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

    // —— 序列化管线演示（docs/需求说明-01-系统基础设施.md）——

    /// <summary>key 字典标签（[Translation] + mapper=TestKey，源端 TestKeyTag 契约）</summary>
    [Translation(TranslationType.DictLabel, DictType = "test_key", Mapper = nameof(TestKey))]
    public string? TestKeyTag { get; set; }

    /// <summary>用户昵称（mapper=UserId）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
    public string? UserIdTag { get; set; }

    /// <summary>部门名称（mapper=DeptId）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptIdTag { get; set; }

    /// <summary>手机号（[Sensitive] 脱敏演示）</summary>
    [Sensitive(SensitiveStrategy.Phone)]
    public string? PhoneNumber { get; set; }
}

/// <summary>
/// 测试单表导出模型（Excel/PDF 共用）：演示 [ExcelColumn] 列映射、字典标签、
/// 展示时区时间与 19 位长整型主键精度保护。
/// </summary>
public class TestDemoExportVo
{
    /// <summary>主键</summary>
    [ExcelColumn("主键", Order = 1)]
    public long Id { get; set; }

    /// <summary>key键（字典标签）</summary>
    [ExcelColumn("key键", Order = 2, DictType = "test_key")]
    public string? TestKey { get; set; }

    /// <summary>值</summary>
    [ExcelColumn("值", Order = 3)]
    public string? Value { get; set; }

    /// <summary>排序号</summary>
    [ExcelColumn("排序号", Order = 4)]
    public int? OrderNum { get; set; }

    /// <summary>部门id</summary>
    [ExcelColumn("部门ID", Order = 5)]
    public long? DeptId { get; set; }

    /// <summary>用户id</summary>
    [ExcelColumn("用户ID", Order = 6)]
    public long? UserId { get; set; }

    /// <summary>备注</summary>
    [ExcelColumn("备注", Order = 7)]
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 8)]
    public DateTime? CreateTime { get; set; }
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
