using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.DocumentLibrary.Domain;

namespace MudAdmin.Modules.DocumentLibrary.Persistence;

public sealed class DocumentLibraryEntityMappings : IEntityMappingContributor
{
    public void Configure(IFreeSql fsql)
    {
        EntityMappings.Map<Document>(fsql, "document", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(255).Position(2);
            a.Property(p => p.Code).Name("code").IsNullable(false).StringLength(64).Position(3);
            a.Property(p => p.CategoryId).Name("category_id").IsNullable(false).Position(4);
            a.Property(p => p.OssId).Name("oss_id").IsNullable(false).Position(5);
            a.Property(p => p.FileSuffix).Name("file_suffix").IsNullable(false).StringLength(16).Position(6);
            a.Property(p => p.ContentType).Name("content_type").IsNullable(false).StringLength(150).Position(7);
            a.Property(p => p.FileSize).Name("file_size").IsNullable(false).Position(8);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(9);
            a.Property(p => p.OwnerId).Name("owner_id").IsNullable(false).Position(10);
            a.Property(p => p.OwnerDeptId).Name("owner_dept_id").IsNullable(true).Position(11);
            a.Property(p => p.DeletedBy).Name("deleted_by").IsNullable(true).Position(12);
            a.Property(p => p.DeletedTime).Name("deleted_time").IsNullable(true).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(16);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(17);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(18);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(19);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(20);
            a.Index("uk_document_code", "code", true);
            a.Index("uk_document_oss", "oss_id", true);
            a.Index("idx_document_category", "category_id");
            a.Index("idx_document_owner", "owner_id");
            a.Index("idx_document_del", "del_flag,deleted_time");
            a.Index("idx_document_status", "status");
        });

        EntityMappings.Map<DocumentCategory>(fsql, "document_category", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ParentId).Name("parent_id").IsNullable(false).Position(2);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.Code).Name("code").IsNullable(false).StringLength(64).Position(4);
            a.Property(p => p.Color).Name("color").IsNullable(true).StringLength(32).Position(5);
            a.Property(p => p.Icon).Name("icon").IsNullable(true).StringLength(100).Position(6);
            a.Property(p => p.Sort).Name("sort").IsNullable(false).Position(7);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(500).Position(8);
            a.Property(p => p.IsSystem).Name("is_system").IsNullable(false).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(15);
            a.Index("uk_document_category_code", "code", true);
            a.Index("idx_document_category_parent", "parent_id");
        });

        EntityMappings.Map<DocumentTag>(fsql, "document_tag", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(50).Position(2);
            a.Property(p => p.Color).Name("color").IsNullable(true).StringLength(32).Position(3);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(4);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(5);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(6);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(7);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(8);
            a.Index("uk_document_tag_name", "name", true);
        });

        EntityMappings.Map<DocumentTagBinding>(fsql, "document_tag_binding", ["DomainEvents"], a =>
        {
            a.Property(p => p.DocumentId).Name("document_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.TagId).Name("tag_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(2);
            a.Index("uk_document_tag_binding", "document_id,tag_id", true);
        });

        EntityMappings.Map<DocumentPermission>(fsql, "document_permission", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(2);
            a.Property(p => p.SubjectType).Name("subject_type").IsNullable(false).StringLength(16).Position(3);
            a.Property(p => p.SubjectId).Name("subject_id").IsNullable(false).Position(4);
            a.Property(p => p.CanView).Name("can_view").IsNullable(false).Position(5);
            a.Property(p => p.CanDownload).Name("can_download").IsNullable(false).Position(6);
            a.Property(p => p.CanEdit).Name("can_edit").IsNullable(false).Position(7);
            a.Property(p => p.CanDelete).Name("can_delete").IsNullable(false).Position(8);
            a.Property(p => p.CanShare).Name("can_share").IsNullable(false).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Index("uk_document_permission_subject", "document_id,subject_type,subject_id", true);
        });

        EntityMappings.Map<DocumentShare>(fsql, "document_share", ["DomainEvents", "IsCancelled", "IsExhausted"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(2);
            a.Property(p => p.ShareCode).Name("share_code").IsNullable(false).StringLength(22).Position(3);
            a.Property(p => p.PasswordHash).Name("password_hash").IsNullable(true).StringLength(128).Position(4);
            a.Property(p => p.ExpireTime).Name("expire_time").IsNullable(false).Position(5);
            a.Property(p => p.VisitCount).Name("visit_count").IsNullable(false).Position(6);
            a.Property(p => p.MaxVisit).Name("max_visit").IsNullable(true).Position(7);
            a.Property(p => p.CancelledBy).Name("cancelled_by").IsNullable(true).Position(8);
            a.Property(p => p.CancelledTime).Name("cancelled_time").IsNullable(true).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(16);
            a.Index("uk_document_share_code", "share_code", true);
            a.Index("idx_document_share_document", "document_id");
        });

        EntityMappings.Map<DocumentAccessLog>(fsql, "document_access_log", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(2);
            a.Property(p => p.ShareId).Name("share_id").IsNullable(true).Position(3);
            a.Property(p => p.UserId).Name("user_id").IsNullable(true).Position(4);
            a.Property(p => p.Action).Name("action").IsNullable(false).StringLength(32).Position(5);
            a.Property(p => p.Ip).Name("ip").IsNullable(true).StringLength(64).Position(6);
            a.Property(p => p.UserAgent).Name("user_agent").IsNullable(true).StringLength(512).Position(7);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(false).Position(8);
            a.Index("idx_document_access_log_time", "create_time");
            a.Index("idx_document_access_log_document", "document_id,action");
            a.Index("idx_document_access_log_share", "share_id,create_time");
        });
    }
}
