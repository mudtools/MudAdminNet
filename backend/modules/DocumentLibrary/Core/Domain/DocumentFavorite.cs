using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

/// <summary>用户对文档的个人收藏；同一用户对同一文档最多一条。</summary>
public sealed class DocumentFavorite : EntityBase
{
    /// <summary>收藏主键。</summary>
    public long Id { get; set; }

    /// <summary>被收藏的文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>收藏用户主键。</summary>
    public long UserId { get; set; }

    /// <summary>收藏时间（UTC）。</summary>
    public DateTime CreateTime { get; set; }
}
