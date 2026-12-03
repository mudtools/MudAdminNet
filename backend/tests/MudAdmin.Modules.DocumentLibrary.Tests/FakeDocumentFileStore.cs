using System.Collections.Concurrent;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

/// <summary>内存文件端口：记录读取/删除/写入，删除重复调用保持幂等。</summary>
public sealed class FakeDocumentFileStore : IDocumentFileStore
{
    private readonly ConcurrentDictionary<long, byte[]> _objects = new();
    private long _nextId;
    private int _writeCalls;
    private int _readCalls;
    private int _deleteCalls;

    public int WriteCalls => _writeCalls;
    public int ReadCalls => _readCalls;
    public int DeleteCalls => _deleteCalls;
    public IReadOnlyDictionary<long, byte[]> Objects => _objects;

    public async Task<DocumentStoredFile> WriteAsync(string originalName, string contentType, long length,
        Stream content, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _writeCalls);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        var id = Interlocked.Increment(ref _nextId);
        _objects[id] = buffer.ToArray();
        return new DocumentStoredFile(id, originalName, contentType, length);
    }

    public Task<DocumentStoredFile?> ReadAsync(long ossId, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _readCalls);
        if (!_objects.TryGetValue(ossId, out var bytes))
        {
            return Task.FromResult<DocumentStoredFile?>(null);
        }
        return Task.FromResult<DocumentStoredFile?>(new DocumentStoredFile(
            ossId, $"file-{ossId}.txt", "text/plain", bytes.LongLength, new MemoryStream(bytes, writable: false)));
    }

    public Task DeleteAsync(long ossId, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _deleteCalls);
        _objects.TryRemove(ossId, out _);
        return Task.CompletedTask;
    }
}
