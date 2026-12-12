using System.Text.Json;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.UnitTests.SharedKernel.Serialization;

/// <summary>
/// PushPayload 的 SSE 序列化契约（PRD-14 FIX-01）：
/// 雪花 messageId 超过 JS 安全整数，必须以字符串下发；timestamp 仍为数字。
/// </summary>
public sealed class PushPayloadSerializationTests
{
    private const long Snowflake = 1761400000000012345L;

    private static PushPayload CreatePayload()
        => PushPayload.Of(PushType.Message, PushSource.Backend, "hi") with { MessageId = Snowflake };

    [Fact]
    public void 消息ID应序列化为字符串且时间戳保持数字()
    {
        var json = JsonSerializer.Serialize(CreatePayload(), JsonDefaults.Web);

        using var document = JsonDocument.Parse(json);
        var messageId = document.RootElement.GetProperty("messageId");
        Assert.Equal(JsonValueKind.String, messageId.ValueKind);
        Assert.Equal("1761400000000012345", messageId.GetString());
        Assert.Equal(JsonValueKind.Number, document.RootElement.GetProperty("timestamp").ValueKind);
    }

    [Fact]
    public void 消息ID字符串可完整往返()
    {
        var json = JsonSerializer.Serialize(CreatePayload(), JsonDefaults.Web);
        var round = JsonSerializer.Deserialize<PushPayload>(json, JsonDefaults.Web);

        Assert.NotNull(round);
        Assert.Equal(Snowflake, round.MessageId);
    }

    [Fact]
    public void 兼容历史数字载荷读取()
    {
        var round = JsonSerializer.Deserialize<PushPayload>(
            "{\"messageId\":1761400000000012345,\"type\":\"message\",\"source\":\"backend\",\"timestamp\":1}",
            JsonDefaults.Web);

        Assert.NotNull(round);
        Assert.Equal(Snowflake, round.MessageId);
    }

    [Fact]
    public void 未落库消息不输出空消息ID()
    {
        var payload = PushPayload.Of(PushType.Message, PushSource.Llm, "hi");
        var json = JsonSerializer.Serialize(payload, JsonDefaults.Web);

        Assert.DoesNotContain("messageId", json, StringComparison.Ordinal);
        Assert.Contains("\"timestamp\":", json, StringComparison.Ordinal);
    }
}
