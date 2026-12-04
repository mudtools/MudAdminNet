using NSubstitute;

using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Persistence.FreeSql.Persistence.ResourceAuthorization;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class ResourceGrantServiceSqliteTests : IAsyncLifetime
{
    private const string ResourceType = "test:resource";
    private static readonly long Now = new DateTime(2026, 3, 4, 8, 0, 0, DateTimeKind.Utc).Ticks;

    private readonly DocumentTestDatabase _database = new();
    private readonly ISystemDirectory _directory = Substitute.For<ISystemDirectory>();
    private ResourceGrantService _service = null!;
    private readonly ResourceAccessDescriptor _descriptor;
    private long _idSeed;

    public ResourceGrantServiceSqliteTests()
    {
        _descriptor = new ResourceAccessDescriptor(
            ResourceType,
            "测试资源",
            [
                new ResourceActionDescriptor(1, "read", "读取", ResourceActionFallback.DataScope),
                new ResourceActionDescriptor(2, "edit", "编辑", ResourceActionFallback.None)
            ],
            [ResourceGrantSubjects.Everyone, ResourceGrantSubjects.User,
                ResourceGrantSubjects.Dept, ResourceGrantSubjects.Role],
            ResourceGrantMode.Restrictive,
            ResourceDeptMatch.SelfAndAncestors,
            OwnerBypass: false,
            SupportsInheritance: false,
            ManagePermissionCode: "test:manage");

        _directory.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>([.. call.Arg<IReadOnlyCollection<long>>()]));
        _directory.GetEnabledRoleIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>([.. call.Arg<IReadOnlyCollection<long>>()]));
        _directory.GetEnabledDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>([.. call.Arg<IReadOnlyCollection<long>>()]));
    }

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        // Fsql 在 InitializeAsync 中创建，服务必须在初始化完成后再构建。
        var catalog = Substitute.For<IResourceAccessCatalog>();
        catalog.GetDescriptor(ResourceType).Returns(_descriptor);
        _service = new ResourceGrantService(_database.Fsql, catalog, _directory,
            [new Lazy<IResourceGrantInheritanceResolver>(() => new UpperLevelInheritanceResolver())]);
    }

    public async Task DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task 全员用户角色与部门链应分别命中()
    {
        await AddGrantAsync(1, ResourceGrantSubjects.Everyone, 0, 1);
        await AddGrantAsync(2, ResourceGrantSubjects.User, 7, 1);
        await AddGrantAsync(3, ResourceGrantSubjects.Role, 11, 1);
        await AddGrantAsync(4, ResourceGrantSubjects.Dept, 20, 1);

        var context = new ResourceAccessContext(7, false, [11], 30, [30, 20], null);
        var decisions = await _service.EvaluateAsync(_descriptor, [1, 2, 3, 4], context, 1);

        Assert.True(decisions[1].Granted);
        Assert.True(decisions[2].Granted);
        Assert.True(decisions[3].Granted);
        // 部门链包含上级部门 20 → 命中
        Assert.True(decisions[4].Granted);
    }

    [Fact]
    public async Task 已配置但主体未命中应返回Configured且未授权()
    {
        await AddGrantAsync(1, ResourceGrantSubjects.User, 99, 1);

        var decisions = await _service.EvaluateAsync(_descriptor,
            [1], new ResourceAccessContext(7, false, [], null, [], null), 1);

        Assert.True(decisions[1].Configured);
        Assert.False(decisions[1].Granted);
    }

    [Fact]
    public async Task 全部动作位应按位判断()
    {
        await AddGrantAsync(1, ResourceGrantSubjects.User, 7, 1);
        var context = new ResourceAccessContext(7, false, [], null, [], null);

        Assert.True((await _service.EvaluateAsync(_descriptor, [1], context, 1))[1].Granted);
        Assert.False((await _service.EvaluateAsync(_descriptor, [1], context, 2))[1].Granted);
        var readGranted = await _service.GetGrantedResourceIdsAsync(_descriptor, context, 1);
        var editGranted = await _service.GetGrantedResourceIdsAsync(_descriptor, context, 2);
        Assert.Equal([1L], readGranted);
        Assert.Empty(editGranted);
    }

    [Fact]
    public async Task 继承解析应并入上级分类授权()
    {
        var descriptor = _descriptor with { SupportsInheritance = true };
        var catalog = Substitute.For<IResourceAccessCatalog>();
        catalog.GetDescriptor(ResourceType).Returns(descriptor);
        var service = new ResourceGrantService(_database.Fsql, catalog, _directory,
            [new Lazy<IResourceGrantInheritanceResolver>(() => new UpperLevelInheritanceResolver())]);
        await AddGrantAsync(100, ResourceGrantSubjects.User, 7, 1, "test:parent");

        var decisions = await service.EvaluateAsync(descriptor, [100],
            new ResourceAccessContext(7, false, [], null, [], null), 1);

        Assert.True(decisions[100].Configured);
        Assert.True(decisions[100].Granted);
    }

    [Fact]
    public async Task 保存应拒绝重复主体非法动作与停用主体()
    {
        await Assert.ThrowsAsync<DomainException>(async () => await _service.ReplaceAsync(ResourceType, 1,
            [
                new ResourceGrantItem(ResourceGrantSubjects.User, 7, 3),
                new ResourceGrantItem(ResourceGrantSubjects.User, 7, 1)
            ]));
        await Assert.ThrowsAsync<DomainException>(async () => await _service.ReplaceAsync(ResourceType, 1,
            [new ResourceGrantItem(ResourceGrantSubjects.User, 7, 4)]));

        _directory.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));
        await Assert.ThrowsAsync<DomainException>(async () => await _service.ReplaceAsync(ResourceType, 1,
            [new ResourceGrantItem(ResourceGrantSubjects.User, 7, 1)]));
    }

    [Fact]
    public async Task 保存为全量替换且全员主体ID归一为零()
    {
        await AddGrantAsync(1, ResourceGrantSubjects.Role, 11, 3);

        await _service.ReplaceAsync(ResourceType, 1,
            [new ResourceGrantItem(ResourceGrantSubjects.Everyone, 999, 1)]);

        var rows = await _service.ListAsync(ResourceType, 1);
        var row = Assert.Single(rows);
        Assert.Equal(ResourceGrantSubjects.Everyone, row.SubjectType);
        Assert.Equal(0, row.SubjectId);
        Assert.Equal(1, row.Actions);
    }

    [Fact]
    public async Task 复制应整体覆盖目标资源授权()
    {
        await AddGrantAsync(1, ResourceGrantSubjects.User, 7, 1);
        await AddGrantAsync(2, ResourceGrantSubjects.User, 8, 2);

        await _service.CopyAsync(ResourceType, 1, 2);

        var rows = await _service.ListAsync(ResourceType, 2);
        var row = Assert.Single(rows);
        Assert.Equal(7, row.SubjectId);
        Assert.Equal(1, row.Actions);
    }

    private Task<int> AddGrantAsync(long resourceId, int subjectType, long subjectId, long actions,
        string type = ResourceType)
        => _database.Fsql.Insert(new ResourceGrant
        {
            Id = Interlocked.Increment(ref _idSeed),
            ResourceType = type,
            ResourceId = resourceId,
            SubjectType = subjectType,
            SubjectId = subjectId,
            Actions = actions,
            CreateTime = new DateTime(Now, DateTimeKind.Utc)
        }).ExecuteAffrowsAsync();

    /// <summary>测试用继承：资源 100 继承类型 test:parent 的 100。</summary>
    private sealed class UpperLevelInheritanceResolver : IResourceGrantInheritanceResolver
    {
        public string ResourceType => ResourceGrantServiceSqliteTests.ResourceType;

        public Task<IReadOnlyDictionary<long, IReadOnlyList<ResourceGrantTarget>>> ResolveTargetsAsync(
            IReadOnlyCollection<long> resourceIds, CancellationToken ct = default)
        {
            var map = resourceIds.ToDictionary(id => id, id => (IReadOnlyList<ResourceGrantTarget>)
                [new ResourceGrantTarget(ResourceGrantServiceSqliteTests.ResourceType, id),
                    new ResourceGrantTarget("test:parent", id)]);
            return Task.FromResult<IReadOnlyDictionary<long, IReadOnlyList<ResourceGrantTarget>>>(map);
        }
    }
}
