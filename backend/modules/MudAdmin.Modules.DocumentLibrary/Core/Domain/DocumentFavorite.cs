using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

/// <summary>用户对文档的个人收藏；同一用户对同一文档最多一条。</summary>
public sealed class DocumentFavorite : EntityBase
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public long UserId { get; set; }
    public DateTime CreateTime { get; set; }
}
