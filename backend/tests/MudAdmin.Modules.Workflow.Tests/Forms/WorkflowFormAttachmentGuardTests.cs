using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 附件归属兜底：新引用必须存在且由当前用户上传；历史引用不重复校验；管理员跳过上传人校验。
/// </summary>
public sealed class WorkflowFormAttachmentGuardTests
{
    private static readonly long[] ExpectedRequestedIds = [11L];
    private static readonly long[] ExpectedRowAttachmentIds = [22L, 22L];
    private static readonly long[] ExpectedProcessAttachmentIds = [22L];

    private const string UploadForm =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
        "{\"type\":\"upload\",\"field\":\"files\",\"title\":\"附件\",\"props\":{\"multiple\":true}}," +
        "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
        "{\"type\":\"upload\",\"field\":\"files\",\"title\":\"行附件\"}]}}]}";

    private static Dictionary<string, object?> Attachment(long ossId, string name = "附件.pdf") =>
        new() { ["ossId"] = ossId, ["name"] = name };

    private static Dictionary<string, object?> Data(string field, params long[] ossIds) => new()
    {
        [field] = ossIds.Select(id => (object?)Attachment(id)).ToList()
    };

    private static WorkflowFormAttachmentGuard CreateGuard(FakeLookup lookup, bool superAdmin = false)
        => new(lookup, new FakeCurrentUser(new LoginUser
        {
            UserId = superAdmin ? SystemConstants.SuperAdminUserId : 100
        }));

    [Fact]
    public async Task 新附件不存在或非本人上传时拒绝()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>
        {
            [11] = new(true, true),
            [22] = new(true, false),
            [33] = new(false, false)
        });

        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAsync(UploadForm, Data("files", 22), null));
        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAsync(UploadForm, Data("files", 33), null));

        // 本人上传通过
        await CreateGuard(lookup).ValidateAsync(UploadForm, Data("files", 11), null);
    }

    [Fact]
    public async Task 历史附件不重复校验上传人()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>
        {
            [11] = new(true, true),
            [22] = new(true, false)
        });

        // 22 是发起时已上传的历史值（即使不属于当前办理人也放行），11 是本次新增本人上传
        await CreateGuard(lookup).ValidateAsync(UploadForm, Data("files", 22, 11), Data("files", 22));
        Assert.Equal(ExpectedRequestedIds, lookup.Requested);
    }

    [Fact]
    public async Task 子表单行内附件同样校验归属()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>
        {
            [44] = new(false, false)
        });
        var data = new Dictionary<string, object?>
        {
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["files"] = new List<object?> { Attachment(44) } }
            }
        };

        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAsync(UploadForm, data, null));
        Assert.Contains(44L, lookup.Requested);
    }

    [Fact]
    public async Task 历史附件跨字段或跨子表行移动必须重新校验归属()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>
        {
            [22] = new(true, false)
        });
        var movedAcrossFields = new Dictionary<string, object?>
        {
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["files"] = new List<object?> { Attachment(22) } }
            }
        };
        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAsync(UploadForm, movedAcrossFields, Data("files", 22)));

        var movedAcrossRows = new Dictionary<string, object?>
        {
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?>(),
                new Dictionary<string, object?> { ["files"] = new List<object?> { Attachment(22) } }
            }
        };
        var previous = new Dictionary<string, object?>
        {
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["files"] = new List<object?> { Attachment(22) } }
            }
        };
        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAsync(UploadForm, movedAcrossRows, previous));

        Assert.Equal(ExpectedRowAttachmentIds, lookup.Requested);
    }

    [Fact]
    public async Task 管理员跳过上传人校验()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>
        {
            [22] = new(true, false)
        });

        await CreateGuard(lookup, superAdmin: true).ValidateAsync(UploadForm, Data("files", 22), null);
    }

    [Fact]
    public async Task 非附件字段不触发归属查询()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>());
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[{\"type\":\"input\",\"field\":\"reason\"}]}";

        await CreateGuard(lookup).ValidateAsync(form,
            new Dictionary<string, object?> { ["reason"] = "出差" }, null);
        Assert.Empty(lookup.Requested);
    }

    [Fact]
    public async Task 流程附件按逗号拆分去重并校验归属()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>
        {
            [11] = new(true, true),
            [22] = new(true, false)
        });

        await CreateGuard(lookup).ValidateAttachmentsAsync("11, 11,11");
        Assert.Equal(ExpectedRequestedIds, lookup.Requested);

        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAttachmentsAsync("11,22"));
        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAttachmentsAsync("33"));
    }

    [Fact]
    public async Task 流程附件空值与非法标识()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>());

        await CreateGuard(lookup).ValidateAttachmentsAsync(null);
        await CreateGuard(lookup).ValidateAttachmentsAsync("  ");
        Assert.Empty(lookup.Requested);

        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAttachmentsAsync("abc"));
        await Assert.ThrowsAsync<DomainException>(() =>
            CreateGuard(lookup).ValidateAttachmentsAsync("0"));
    }

    [Fact]
    public async Task 流程附件管理员跳过上传人校验()
    {
        var lookup = new FakeLookup(new Dictionary<long, FlowFormAttachmentOwnership>
        {
            [22] = new(true, false)
        });

        await CreateGuard(lookup, superAdmin: true).ValidateAttachmentsAsync("22");
        Assert.Equal(ExpectedProcessAttachmentIds, lookup.Requested);
    }

    private sealed class FakeCurrentUser(LoginUser? loginUser) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = loginUser;
    }

    private sealed class FakeLookup(IReadOnlyDictionary<long, FlowFormAttachmentOwnership> ownership)
        : IFlowFormAttachmentOwnerLookup
    {
        public List<long> Requested { get; } = [];

        public Task<IReadOnlyDictionary<long, FlowFormAttachmentOwnership>> GetOwnershipAsync(
            IReadOnlyCollection<long> ossIds, long userId, CancellationToken ct = default)
        {
            Requested.AddRange(ossIds);
            return Task.FromResult(ownership);
        }
    }
}
