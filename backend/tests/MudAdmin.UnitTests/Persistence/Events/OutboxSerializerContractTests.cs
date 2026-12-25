using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.UnitTests.Persistence.Events;

/// <summary>
/// 发件箱稳定事件键契约测试（docs/adr/0008-1.0-pilot-validation-plan.md P1）：
/// 稳定键与模式版本随载荷往返、未注册键直接失败、落库内容不含程序集限定名、
/// 注册表键唯一且格式合法、<see cref="EventTypeAttribute"/> 对非法键 fail-fast。
/// </summary>
public sealed class OutboxSerializerContractTests
{
    [Fact]
    public void 稳定键与模式版本应随载荷往返()
    {
        var (eventType, schemaVersion, payload) = DomainEventOutboxSerializer.Serialize(new ContractEvent(42, "payload"));

        Assert.Equal("Tests.ContractEvent.v1", eventType);
        Assert.Equal(1, schemaVersion);
        Assert.Contains("payload", payload);

        var restored = DomainEventOutboxSerializer.Deserialize(eventType, payload);
        var typed = Assert.IsType<ContractEvent>(restored);
        Assert.Equal(42, typed.Id);
        Assert.Equal("payload", typed.Tag);
    }

    [Fact]
    public void 未注册稳定键应抛出明确异常()
    {
        Assert.Throws<InvalidOperationException>(
            () => DomainEventOutboxSerializer.Deserialize("Missing.UnknownEvent.v1", "{}"));
        Assert.Null(DomainEventOutboxSerializer.ResolveType("Missing.UnknownEvent.v1"));
    }

    [Fact]
    public void 落库载荷不应包含程序集限定名()
    {
        var (_, _, payload) = DomainEventOutboxSerializer.Serialize(new ContractEvent(1, "secret-tag"));

        Assert.DoesNotContain("MudAdmin", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("AssemblyQualifiedName", payload, StringComparison.Ordinal);
        Assert.DoesNotContain(", Version=", payload, StringComparison.Ordinal);
        // 反序列化依赖稳定键而非 CLR 全限定名：改名/换程序集后旧行仍可还原
        Assert.DoesNotContain(nameof(ContractEvent), payload, StringComparison.Ordinal);
    }

    [Fact]
    public void 注册表应键唯一且全部符合稳定键格式()
    {
        var all = DomainEventTypeRegistry.All;
        Assert.NotEmpty(all);

        foreach (var (key, registration) in all)
        {
            Assert.Equal(key, registration.Key);
            Assert.True(registration.SchemaVersion >= 1, $"{key} 模式版本必须 >= 1");
            Assert.NotNull(registration.EventType);
            Assert.True(typeof(IDomainEvent).IsAssignableFrom(registration.EventType));
            Assert.Matches(@"^.+\..+\.v\d+$", key);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("NoVersion")]
    [InlineData("Context.Event")]
    [InlineData(".Event.v1")]
    [InlineData("Context..v1")]
    [InlineData("Context.Event.v0")]
    [InlineData("Context.Event.vx")]
    public void 非法稳定键应在特性构造时失败(string key)
    {
        Assert.Throws<ArgumentException>(() => new EventTypeAttribute(key));
    }

    [Fact]
    public void 合法稳定键应解析出上下文与模式版本()
    {
        var attribute = new EventTypeAttribute("Demo.Renamed.v3");

        Assert.Equal("Demo.Renamed.v3", attribute.Key);
        Assert.Equal(3, attribute.SchemaVersion);
    }

    /// <summary>public 以便 Outbox 反序列化（System.Text.Json 需要可访问的具体类型）</summary>
    [EventType("Tests.ContractEvent.v1")]
    public sealed record ContractEvent(long Id, string Tag) : DomainEvent;
}
