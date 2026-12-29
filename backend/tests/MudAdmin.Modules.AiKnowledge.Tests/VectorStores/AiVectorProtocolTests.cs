using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Buffers.Binary;
using System.Globalization;

namespace MudAdmin.Modules.AiKnowledge.Tests.VectorStores;

public sealed class AiVectorProtocolTests
{
    private static readonly float[] UnitVector = [1f];

    [Fact]
    public void Float32编码应固定小端字节序()
    {
        var bytes = AiVectorCodec.Encode(new float[] { 1f, -2f, 0.5f }, 3);

        Assert.Equal(new byte[] { 0, 0, 128, 63, 0, 0, 0, 192, 0, 0, 0, 63 }, bytes);
        Assert.Equal(1f, BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(0, 4)));
        Assert.Equal(new float[] { 1f, -2f, 0.5f }, AiVectorCodec.Decode(bytes, 3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 空维度或负维度应拒绝(int dimension)
    {
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.Encode(UnitVector.AsMemory(), dimension));
    }

    [Fact]
    public void 非有限浮点与错误字节长度应拒绝()
    {
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.Encode(new float[] { float.NaN }.AsMemory(), 1));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.Encode(new float[] { float.PositiveInfinity }.AsMemory(), 1));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.Decode(new byte[3], 1));
    }

    [Fact]
    public void 集合标识应拒绝注入并限制长度()
    {
        Assert.Equal("safe_1", AiVectorCodec.ValidateCollection("safe_1", 3));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.ValidateCollection("safe;drop", 3));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.ValidateCollection(new string('a', 129), 3));
    }

    [Fact]
    public void 向量UUID应稳定且符合版本与变体位()
    {
        var first = AiVectorCodec.ToStableUuid("500:900");
        var second = AiVectorCodec.ToStableUuid("500:900");
        var bytes = first.ToByteArray();
        Assert.Equal(first, second);
        Assert.Equal(5, (bytes[6] >> 4) & 0x0f);
        Assert.Equal(2, bytes[8] >> 6);
    }

    [Fact]
    public void 内置向量标识应允许确定性目标前缀()
    {
        Assert.Equal(900, AiVectorCodec.GetBuiltInChunkId("500:900"));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.GetBuiltInChunkId("500:bad"));
    }
}
