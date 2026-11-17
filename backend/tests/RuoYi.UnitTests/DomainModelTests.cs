using RuoYi.Domain.Common;
using RuoYi.Domain.Demo;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.UnitTests;

/// <summary>
/// 领域层单元测试：不变量、幂等、领域事件、状态流转（不依赖 ORM/数据库）。
/// </summary>
public class DomainModelTests
{
    [Fact]
    public void 创建时值超长应违例()
    {
        var tooLong = new string('x', TestDemo.MAX_VALUE_LENGTH + 1);

        var ex = Assert.Throws<DomainException>(() =>
            TestDemo.Create(null, null, null, "k", tooLong, null, null));

        Assert.Contains("值长度", ex.Message);
    }

    [Fact]
    public void 创建时键超长应违例()
    {
        var tooLong = new string('k', TestDemo.MAX_TEST_KEY_LENGTH + 1);

        Assert.Throws<DomainException>(() => TestDemo.Create(null, null, null, tooLong, null, null, null));
    }

    [Fact]
    public void 创建应初始化版本号()
    {
        var entity = TestDemo.Create(1, 2, 3, "k", "v", "r", null);
        Assert.Equal(1, entity.Version);
    }

    [Fact]
    public void 值未变化时不应产生领域事件()
    {
        var entity = new TestDemo { Id = 1, Value = "v" };

        entity.UpdateDetails(null, null, null, null, "v", null);

        Assert.Empty(entity.DomainEvents);
    }

    [Fact]
    public void 值变化时应登记领域事件并更新字段()
    {
        var entity = new TestDemo { Id = 1, Value = "v1", TestKey = "k1" };

        entity.UpdateDetails(9, 8, 7, "k2", "v2", "r2");

        Assert.Equal("k2", entity.TestKey);
        Assert.Equal(9, entity.DeptId);
        var domainEvent = Assert.IsType<TestDemoValueChangedEvent>(Assert.Single(entity.DomainEvents));
        Assert.Equal("v1", domainEvent.OldValue);
        Assert.Equal("v2", domainEvent.NewValue);
    }

    [Fact]
    public void 清空事件后聚合不再持有()
    {
        var entity = new TestDemo { Id = 1, Value = "v1" };
        entity.UpdateDetails(null, null, null, null, "v2", null);

        entity.ClearDomainEvents();

        Assert.Empty(entity.DomainEvents);
    }

    [Fact]
    public void 停用启用应幂等()
    {
        var user = new SysUser { Status = SystemConstants.NORMAL };

        user.Disable();
        user.Disable();
        Assert.Equal(SystemConstants.DISABLE, user.Status);

        user.Enable();
        user.Enable();
        Assert.Equal(SystemConstants.NORMAL, user.Status);
    }

    [Fact]
    public void 记录登录应写入IP与时间()
    {
        var user = new SysUser();
        var loginAt = new DateTime(2026, 11, 17, 10, 0, 0);

        user.RecordLogin("127.0.0.1", loginAt);

        Assert.Equal("127.0.0.1", user.LoginIp);
        Assert.Equal(loginAt, user.LoginDate);
    }
}
