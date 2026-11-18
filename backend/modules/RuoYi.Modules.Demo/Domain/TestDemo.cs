using RuoYi.SharedKernel.Domain;

namespace RuoYi.Modules.Demo.Domain;

/// <summary>
/// 测试单表（test_demo；作为迁移验收样本与"聚合样板"）。
/// 领域规则集中在这里：工厂负责创建时不变量，行为方法负责状态变更并登记领域事件；
/// 属性 setter 仅为 FreeSql 映射保留，业务代码不得直接赋值（由 ArchTests/评审约束）。
/// </summary>
public class TestDemo : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>值字段长度上限（领域不变量）</summary>
    public const int MAX_VALUE_LENGTH = 500;

    /// <summary>键字段长度上限</summary>
    public const int MAX_TEST_KEY_LENGTH = 100;

    /// <summary>主键</summary>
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

    /// <summary>版本号（乐观锁，仓储更新时按期望值做 CAS）</summary>
    public int? Version { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>
    /// 创建聚合（对应源 POST /demo/testDemo）。
    /// 校验键长度并初始化版本号；主键/审计字段由持久化 AOP 填充。
    /// </summary>
    public static TestDemo Create(long? deptId, long? userId, int? orderNum, string? testKey, string? value,
        string? remark, int? version)
    {
        if (testKey is { Length: > MAX_TEST_KEY_LENGTH })
        {
            throw new DomainException($"键长度不能超过 {MAX_TEST_KEY_LENGTH}");
        }
        if (value is { Length: > MAX_VALUE_LENGTH })
        {
            throw new DomainException($"值长度不能超过 {MAX_VALUE_LENGTH}");
        }

        return new TestDemo
        {
            DeptId = deptId,
            UserId = userId,
            OrderNum = orderNum,
            TestKey = testKey,
            Value = value,
            Remark = remark,
            Version = version ?? 1
        };
    }

    /// <summary>
    /// 修改聚合（对应源 PUT /demo/testDemo）：集中做不变量校验；
    /// 仅当值发生变化时登记领域事件（幂等避免无意义事件）。
    /// 事件在事务提交后由工作单元派发，消费方负责审计/通知。
    /// </summary>
    public void UpdateDetails(long? deptId, long? userId, int? orderNum, string? testKey, string? value, string? remark)
    {
        if (testKey is { Length: > MAX_TEST_KEY_LENGTH })
        {
            throw new DomainException($"键长度不能超过 {MAX_TEST_KEY_LENGTH}");
        }
        if (value is { Length: > MAX_VALUE_LENGTH })
        {
            throw new DomainException($"值长度不能超过 {MAX_VALUE_LENGTH}");
        }

        DeptId = deptId;
        UserId = userId;
        OrderNum = orderNum;
        TestKey = testKey;
        Remark = remark;

        if (!string.Equals(Value, value, StringComparison.Ordinal))
        {
            var oldValue = Value;
            Value = value;
            RaiseDomainEvent(new TestDemoValueChangedEvent(Id, oldValue, value));
        }
    }
}

/// <summary>测试树表（test_tree）</summary>
public class TestTree : LogicalDeleteEntity
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>父id</summary>
    public long ParentId { get; set; }

    /// <summary>树节点名</summary>
    public string? TreeName { get; set; }

    /// <summary>显示顺序</summary>
    public int? OrderNum { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
