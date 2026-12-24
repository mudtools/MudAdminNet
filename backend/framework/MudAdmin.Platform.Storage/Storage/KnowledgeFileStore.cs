using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.Platform.Storage;

/// <summary>
/// 知识模块 OSS 删除实现：按 sys_oss 记录定位存储服务商并删除对象与记录。
/// 与 DocumentFileStore 的区别：知识直传文件不经文档中心私有前缀与私有桶约束，
/// 记录缺失或对象不存在都按幂等处理（docs/需求说明-06-AI知识库.md）。
/// </summary>
public sealed class KnowledgeFileStore(
    ISysOssRepository repository,
    IOssProviderResolver resolver,
    ITranslationCacheInvalidator translationCache) : IKnowledgeFileStore
{
    public async Task DeleteAsync(long ossId, CancellationToken ct = default)
    {
        var entity = await repository.GetAsync(ossId, ct);
        if (entity is null)
        {
            return;
        }

        var provider = await resolver.ResolveAsync(entity.Service, ct);
        await provider.DeleteAsync(entity.FileName, ct);
        await repository.DeleteAsync([ossId], ct);
        await translationCache.InvalidateAsync(TranslationTypes.OssIdToUrl, [ossId], ct);
    }
}
