using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.Platform.Storage;

/// <summary>
/// 对象存储读取实现：按 sys_oss 记录定位存储服务商并读原文件。
/// 只读端口供打印模板等模块使用，写入口仍由 SysOss 上传用例统一收口。
/// </summary>
public sealed class StoredFileReader(ISysOssRepository repository, IOssProviderResolver resolver) : IStoredFileReader
{
    public async Task<StoredFileContent?> ReadAsync(long ossId, CancellationToken ct = default)
    {
        var entity = await repository.GetAsync(ossId, ct);
        if (entity is null)
        {
            return null;
        }

        var provider = await resolver.ResolveAsync(entity.Service, ct);
        var result = await provider.GetAsync(entity.FileName, ct);
        if (result.Content is null)
        {
            return null;
        }

        return new StoredFileContent(result.Content, result.ContentType, entity.OriginalName, entity.CreateBy);
    }
}
