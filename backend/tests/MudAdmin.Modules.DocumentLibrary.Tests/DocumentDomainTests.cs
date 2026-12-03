using MudAdmin.Identity.Security;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class DocumentDomainTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 文档状态机应仅允许草稿或已归档发布且仅已发布可归档()
    {
        var document = CreateDocument();

        document.Publish();
        Assert.Equal(DocumentStatuses.Published, document.Status);
        document.Archive();
        Assert.Equal(DocumentStatuses.Archived, document.Status);
        document.Publish();
        Assert.Equal(DocumentStatuses.Published, document.Status);

        var draft = CreateDocument();
        var error = Assert.Throws<DomainException>(() => draft.Archive());
        Assert.Contains("只有已发布", error.Message, StringComparison.Ordinal);
        var published = CreateDocument();
        published.Publish();
        Assert.Throws<DomainException>(() => published.Publish());
    }

    [Fact]
    public void 新建文档应以上传时间作为初始更新时间()
    {
        var document = CreateDocument();

        Assert.Equal(Now, document.CreateTime);
        Assert.Equal(Now, document.UpdateTime);
    }

    [Fact]
    public void 软删除恢复应保留发布状态并清除删除审计()
    {
        var document = CreateDocument();
        document.Publish();
        var deletedAt = Now.AddHours(1);

        document.SoftDelete(200, deletedAt);
        Assert.Equal("1", document.DelFlag);
        Assert.Equal(200, document.DeletedBy);
        Assert.Equal(deletedAt, document.DeletedTime);
        Assert.Throws<DomainException>(() => document.SoftDelete(200, deletedAt));

        document.Restore();
        Assert.Equal("0", document.DelFlag);
        Assert.Null(document.DeletedBy);
        Assert.Null(document.DeletedTime);
        Assert.Equal(DocumentStatuses.Published, document.Status);
        Assert.Throws<DomainException>(() => document.Restore());
    }

    [Fact]
    public void 分享码应为128位随机值的22位Base64Url且样本不重复()
    {
        var codes = Enumerable.Range(0, 512).Select(_ => DocumentShare.GenerateCode()).ToArray();

        Assert.All(codes, code =>
        {
            Assert.Equal(22, code.Length);
            Assert.Matches("^[A-Za-z0-9_-]+$", code);
            Assert.DoesNotContain('=', code);
        });
        Assert.Equal(codes.Length, codes.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void 分享应同时校验取消过期与耗尽边界()
    {
        var share = DocumentShare.Create(1, null, Now.AddMinutes(1), 1, Now);
        share.EnsureAccessible(Now);
        share.VisitCount = 1;
        var exhausted = Assert.Throws<ServiceException>(() => share.EnsureAccessible(Now));
        Assert.Contains("上限", exhausted.Message, StringComparison.Ordinal);

        var expired = DocumentShare.Create(1, null, Now.AddMinutes(1), null, Now);
        var expiryError = Assert.Throws<ServiceException>(() => expired.EnsureAccessible(Now.AddMinutes(1)));
        Assert.Contains("过期", expiryError.Message, StringComparison.Ordinal);

        var cancelled = DocumentShare.Create(1, null, Now.AddMinutes(1), null, Now);
        cancelled.Cancel(2, Now.AddSeconds(1));
        var cancelError = Assert.Throws<ServiceException>(() => cancelled.EnsureAccessible(Now));
        Assert.Contains("取消", cancelError.Message, StringComparison.Ordinal);
        Assert.Throws<DomainException>(() => cancelled.Cancel(2, Now));
    }

    [Fact]
    public void 分享密码应使用不可逆BCrypt哈希且仅能校验明文()
    {
        var verifier = new BcryptPasswordService();
        const string password = "extract-code-123";

        var hash = verifier.Hash(password);

        Assert.StartsWith("$2", hash, StringComparison.Ordinal);
        Assert.NotEqual(password, hash);
        Assert.DoesNotContain(password, hash, StringComparison.Ordinal);
        Assert.True(verifier.Verify(hash, password));
        Assert.False(verifier.Verify(hash, "wrong"));
        Assert.False(verifier.Verify("broken-hash", password));
        Assert.NotEqual(hash, verifier.Hash(password));
    }

    [Fact]
    public void 文档动作位映射应把发布归档归入编辑()
    {
        Assert.Equal(DocumentResourceAccess.ViewBit, DocumentResourceAccess.ToActionBit(DocumentActions.View));
        Assert.Equal(DocumentResourceAccess.DownloadBit, DocumentResourceAccess.ToActionBit(DocumentActions.Download));
        Assert.Equal(DocumentResourceAccess.EditBit, DocumentResourceAccess.ToActionBit(DocumentActions.Edit));
        Assert.Equal(DocumentResourceAccess.EditBit, DocumentResourceAccess.ToActionBit(DocumentActions.Publish));
        Assert.Equal(DocumentResourceAccess.EditBit, DocumentResourceAccess.ToActionBit(DocumentActions.Archive));
        Assert.Equal(DocumentResourceAccess.DeleteBit, DocumentResourceAccess.ToActionBit(DocumentActions.Delete));
        Assert.Equal(DocumentResourceAccess.ShareBit, DocumentResourceAccess.ToActionBit(DocumentActions.Share));
        Assert.Equal(0, DocumentResourceAccess.ToActionBit("Unknown"));
        Assert.True(DocumentResourceAccess.IsReadAction(DocumentActions.View));
        Assert.True(DocumentResourceAccess.IsReadAction(DocumentActions.Download));
        Assert.False(DocumentResourceAccess.IsReadAction(DocumentActions.Edit));
    }

    [Fact]
    public void 扩展名与标签名称应规范化并拒绝非法输入()
    {
        Assert.Equal(".docx", Document.NormalizeSuffix(" DOCX "));
        Assert.Equal(".png", Document.NormalizeSuffix(".PNG"));
        Assert.Equal(".a", Document.NormalizeSuffix("a"));
        Assert.Throws<DomainException>(() => Document.NormalizeSuffix(new string('x', 17)));
        Assert.Equal("合同", DocumentTag.Create(" 合同 ", null).Name);
        Assert.Throws<DomainException>(() => DocumentTag.Create(" ", null));
        Assert.Throws<DomainException>(() => DocumentTag.Create(new string('x', 51), null));
    }

    private static Document CreateDocument() => Document.Create("合同.docx", "DOC-1", 1, 10,
        ".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 100, 1, 5, Now);
}
