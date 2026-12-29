using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;

internal static class AiVectorCodec
{
    public static byte[] Encode(ReadOnlyMemory<float> vector, int dimension)
    {
        Validate(vector, dimension);
        var bytes = new byte[vector.Length * sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), vector.Span[i]);
        }
        return bytes;
    }

    public static float[] Decode(ReadOnlyMemory<byte> bytes, int dimension)
    {
        if (bytes.Length != dimension * sizeof(float))
        {
            throw new InvalidOperationException("向量字节长度与声明的维度不一致");
        }
        var vector = new float[dimension];
        for (var i = 0; i < vector.Length; i++)
        {
            vector[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.Span.Slice(i * sizeof(float), sizeof(float)));
        }
        Validate(vector, dimension);
        return vector;
    }

    public static void Validate(ReadOnlyMemory<float> vector, int dimension)
    {
        if (dimension <= 0 || vector.Length != dimension)
        {
            throw new InvalidOperationException("向量维度与目标集合不一致");
        }
        foreach (var value in vector.Span)
        {
            if (!float.IsFinite(value))
            {
                throw new InvalidOperationException("向量不能包含非有限值");
            }
        }
    }

    public static string ValidateCollection(string collection, int dimension)
    {
        if (dimension <= 0 || collection.Length is < 1 or > 128
            || !char.IsAsciiLetter(collection[0]) && collection[0] != '_'
            || collection.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw new InvalidOperationException("向量集合标识或维度无效");
        }
        return collection;
    }

    public static Guid ToStableUuid(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("向量标识不能为空");
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes);
    }

    public static long GetBuiltInChunkId(string vectorId)
    {
        var separator = vectorId.LastIndexOf(':');
        return separator >= 0 && long.TryParse(vectorId[(separator + 1)..], NumberStyles.None,
            CultureInfo.InvariantCulture, out var chunkId) && chunkId > 0
            ? chunkId
            : throw new InvalidOperationException("内置向量标识无效");
    }
}
