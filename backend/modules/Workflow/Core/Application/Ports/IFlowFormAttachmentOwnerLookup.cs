namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>附件归属查询结果：是否存在、以及是否归属于指定用户</summary>
public sealed record FlowFormAttachmentOwnership(bool Exists, bool OwnedByUser);

/// <summary>
/// 附件归属查询：按 ossId 批量读取 sys_oss 的存在性与上传人（create_by），
/// 供表单提交时校验"只能引用本人上传的附件"。模块不引用 System 聚合，走只读端口。
/// </summary>
public interface IFlowFormAttachmentOwnerLookup
{
    /// <summary>返回 ossId → 存在性与归属（不存在的 ossId 也会返回 Exists=false 的结果）</summary>
    Task<IReadOnlyDictionary<long, FlowFormAttachmentOwnership>> GetOwnershipAsync(
        IReadOnlyCollection<long> ossIds, long userId, CancellationToken ct = default);
}
