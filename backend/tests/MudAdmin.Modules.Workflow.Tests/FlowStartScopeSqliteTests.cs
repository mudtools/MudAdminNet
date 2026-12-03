using System.Text.Json;
using FreeSql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;


namespace MudAdmin.Modules.Workflow.Tests;

public sealed class FlowStartScopeSqliteTests : IAsyncLifetime
{
    private const long UserId = 7;
    private const long RoleId = 42;
    private const long DeptId = 500;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_scope_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowStartScopeRepository _scopes = null!;
    private FlowDefinitionRepository _definitions = null!;
    private FlowCategoryRepository _categories = null!;
    private FlowFormRepository _forms = null!;
    private long _nextScopeId = 10_000;

    public async Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath};Default Timeout=5")
            .Build();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);
        _fsql.ConfigureEntityMappings(typeof(SystemEntityMappings).Assembly, typeof(WorkflowModule).Assembly);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure(FreeSqlEntityMappings.ConfiguredTypes.ToArray());
        await UniqueIndexInstaller.InstallAsync(_fsql, NullLogger.Instance, CancellationToken.None);
        _scopes = new FlowStartScopeRepository(_fsql);
        _definitions = new FlowDefinitionRepository(_fsql, TimeProvider.System, Substitute.For<ITransactionState>());
        _categories = new FlowCategoryRepository(_fsql);
        _forms = new FlowFormRepository(_fsql, TimeProvider.System, Substitute.For<ITransactionState>());
    }

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 有效范围_定义直接规则与各级分类规则取并集并保留来源()
    {
        SeedCategory(1, 0, "0", "根分类");
        SeedCategory(10, 1, "0,1", "一级分类");
        SeedCategory(21, 10, "0,1,10", "二级分类");
        SeedDefinition(100, "21");
        SeedDefinition(101, "10");
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.Role, RoleId);
        SeedScope(FlowStartScopeTarget.Category, 1, FlowStartScopeSubject.Everyone, 0);
        SeedScope(FlowStartScopeTarget.Category, 10, FlowStartScopeSubject.Dept, DeptId);
        SeedScope(FlowStartScopeTarget.Category, 21, FlowStartScopeSubject.User, UserId);

        var rows = await _scopes.GetEffectiveForDefinitionsAsync([100, 101], CancellationToken.None);

        var definitionRows = rows.Where(row => row.DefinitionId == 100).ToArray();
        Assert.Equal(4, definitionRows.Length);
        Assert.Contains(definitionRows, row => row.SourceCategoryId is null
                                               && row.SubjectType == FlowStartScopeSubject.Role);
        Assert.Contains(definitionRows, row => row.SourceCategoryId == 1 && row.SourceCategoryName == "根分类");
        Assert.Contains(definitionRows, row => row.SourceCategoryId == 10 && row.SourceCategoryName == "一级分类");
        Assert.Contains(definitionRows, row => row.SourceCategoryId == 21 && row.SourceCategoryName == "二级分类");
        Assert.Equal(2, rows.Count(row => row.DefinitionId == 101));
    }

    [Fact]
    public async Task 分类继承_祖级按完整ID匹配避免1误命中10或21()
    {
        SeedCategory(1, 0, "0", "分类1");
        SeedCategory(10, 1, "0,1", "分类10");
        SeedCategory(21, 10, "0,1,10", "分类21");
        SeedCategory(100, 21, "0,21", "另一分支");
        SeedDefinition(100, "100");
        SeedScope(FlowStartScopeTarget.Category, 1, FlowStartScopeSubject.Role, 1);
        SeedScope(FlowStartScopeTarget.Category, 10, FlowStartScopeSubject.Role, 2);
        SeedScope(FlowStartScopeTarget.Category, 21, FlowStartScopeSubject.User, UserId);

        var rows = await _scopes.GetEffectiveForDefinitionsAsync([100], CancellationToken.None);

        Assert.Equal([21L], rows.Select(row => row.SourceCategoryId).Distinct().OrderBy(id => id));
    }

    [Fact]
    public async Task 唯一索引_同目标同主体拒绝重复但允许不同目标或主体()
    {
        var indexSql = await _fsql.Ado.ExecuteScalarAsync(
            "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'uk_flow_start_scope'") as string;
        Assert.Contains("target_type, target_id, subject_type, subject_id", indexSql);
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, UserId);

        await Assert.ThrowsAnyAsync<Exception>(() => _fsql.Insert(new FlowStartScope
        {
            Id = _nextScopeId++,
            TargetType = FlowStartScopeTarget.Definition,
            TargetId = 100,
            SubjectType = FlowStartScopeSubject.User,
            SubjectId = UserId
        }).ExecuteAffrowsAsync());
        await _fsql.Insert(new FlowStartScope
        {
            Id = _nextScopeId++,
            TargetType = FlowStartScopeTarget.Definition,
            TargetId = 101,
            SubjectType = FlowStartScopeSubject.User,
            SubjectId = UserId
        }).ExecuteAffrowsAsync();
        await _fsql.Insert(new FlowStartScope
        {
            Id = _nextScopeId++,
            TargetType = FlowStartScopeTarget.Definition,
            TargetId = 100,
            SubjectType = FlowStartScopeSubject.Role,
            SubjectId = RoleId
        }).ExecuteAffrowsAsync();

        Assert.Equal(3, await _fsql.Select<FlowStartScope>().CountAsync());
    }

    [Fact]
    public async Task 保存定义范围_请求内去重并拒绝全员互斥和停用主体()
    {
        SeedDefinition(100, null);
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, 8);

        using (var uowm = new UnitOfWorkManager(_fsql))
        {
            using (var uow = uowm.Begin())
            {
                var scopedScopes = new FlowStartScopeRepository(uowm.Orm);
                var scopedDefinitions = new FlowDefinitionRepository(uowm.Orm, TimeProvider.System, ActiveTransactionState());
                var scopedHandler = new SaveFlowStartScopeCommandHandler(scopedScopes, scopedDefinitions,
                    EnabledDirectory());
                await scopedHandler.Handle(new SaveFlowStartScopeCommand(100, new FlowStartScopeBo
                {
                    RoleIds = [RoleId, RoleId],
                    DeptIds = [DeptId, DeptId],
                    UserIds = [UserId, UserId]
                }), CancellationToken.None);
                uow.Commit();
            }
        }

        var direct = await _scopes.GetDirectAsync(FlowStartScopeTarget.Definition, 100, CancellationToken.None);
        Assert.Equal(3, direct.Count);
        Assert.Equal([RoleId], direct.Where(row => row.SubjectType == FlowStartScopeSubject.Role)
            .Select(row => row.SubjectId));
        Assert.DoesNotContain(direct, row => row.SubjectId == 8);

        async Task AssertInvalidBodyAsync(FlowStartScopeBo body)
        {
            using var manager = new UnitOfWorkManager(_fsql);
            using var unit = manager.Begin();
            var scopedHandler = new SaveFlowStartScopeCommandHandler(
                new FlowStartScopeRepository(manager.Orm),
                new FlowDefinitionRepository(manager.Orm, TimeProvider.System, ActiveTransactionState()), EnabledDirectory());
            await Assert.ThrowsAsync<DomainException>(() =>
                scopedHandler.Handle(new SaveFlowStartScopeCommand(100, body), CancellationToken.None).AsTask());
        }

        await AssertInvalidBodyAsync(new FlowStartScopeBo
        {
            AllUsers = true,
            RoleIds = [RoleId]
        });
        await AssertInvalidBodyAsync(new FlowStartScopeBo { RoleIds = [999] });
        Assert.Equal(3, (await _scopes.GetDirectAsync(FlowStartScopeTarget.Definition, 100,
            CancellationToken.None)).Count);
    }

    [Fact]
    public async Task 保存分类范围_物理替换并支持查询回显()
    {
        SeedCategory(500, 0, "0", "分类");
        SeedScope(FlowStartScopeTarget.Category, 500, FlowStartScopeSubject.User, 8);
        var handler = new SaveFlowCategoryStartScopeCommandHandler(_scopes, _categories, EnabledDirectory());

        using (var uowm = new UnitOfWorkManager(_fsql))
        {
            using (var uow = uowm.Begin())
            {
                var scopedScopes = new FlowStartScopeRepository(uowm.Orm);
                var scopedCategories = new FlowCategoryRepository(uowm.Orm);
                var scopedHandler = new SaveFlowCategoryStartScopeCommandHandler(scopedScopes, scopedCategories,
                    EnabledDirectory());
                await scopedHandler.Handle(new SaveFlowCategoryStartScopeCommand(500, new FlowStartScopeBo
                {
                    AllUsers = true
                }), CancellationToken.None);
                uow.Commit();
            }
        }

        var query = new GetFlowStartScopeQueryHandler(_scopes, _definitions, _categories,
            Options.Create(new WorkflowStartScopeOptions()));
        var result = await query.Handle(new GetFlowStartScopeQuery(null, 500), CancellationToken.None);

        Assert.True(result.AllUsers);
        Assert.Empty(result.RoleIds);
        Assert.Empty(result.Inherited);
        Assert.Single(await _scopes.GetDirectAsync(FlowStartScopeTarget.Category, 500, CancellationToken.None));
    }

    [Fact]
    public async Task 查询定义范围_直接配置与分类继承分开回显()
    {
        SeedCategory(1, 0, "0", "根分类");
        SeedDefinition(100, "1");
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, UserId);
        SeedScope(FlowStartScopeTarget.Category, 1, FlowStartScopeSubject.Role, RoleId);
        var query = new GetFlowStartScopeQueryHandler(_scopes, _definitions, _categories,
            Options.Create(new WorkflowStartScopeOptions()));

        var result = await query.Handle(new GetFlowStartScopeQuery(100, null), CancellationToken.None);

        Assert.Equal([UserId], result.UserIds);
        Assert.Empty(result.RoleIds);
        var inherited = Assert.Single(result.Inherited);
        Assert.Equal(1, inherited.CategoryId);
        Assert.Equal("根分类", inherited.CategoryName);
        Assert.Equal([RoleId], inherited.RoleIds);
    }

    [Fact]
    public async Task 复制定义_只复制直接范围且目标旧范围被替换()
    {
        SeedDefinition(100, "1");
        SeedDefinition(101, null);
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.Role, RoleId);
        SeedScope(FlowStartScopeTarget.Definition, 101, FlowStartScopeSubject.User, 8);

        using (var uowm = new UnitOfWorkManager(_fsql))
        {
            using (var uow = uowm.Begin())
            {
                await new FlowStartScopeRepository(uowm.Orm)
                    .CopyForDefinitionAsync(100, 101, CancellationToken.None);
                uow.Commit();
            }
        }

        var copied = await _scopes.GetDirectAsync(FlowStartScopeTarget.Definition, 101, CancellationToken.None);
        var row = Assert.Single(copied);
        Assert.Equal(FlowStartScopeSubject.Role, row.SubjectType);
        Assert.Equal(RoleId, row.SubjectId);
    }

    [Fact]
    public async Task 删除定义与分类_分别清理直接范围且互不影响()
    {
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, UserId);
        SeedScope(FlowStartScopeTarget.Definition, 101, FlowStartScopeSubject.User, UserId);
        SeedScope(FlowStartScopeTarget.Category, 500, FlowStartScopeSubject.Role, RoleId);
        SeedScope(FlowStartScopeTarget.Category, 501, FlowStartScopeSubject.Role, RoleId);

        using (var uowm = new UnitOfWorkManager(_fsql))
        {
            using (var uow = uowm.Begin())
            {
                await new FlowStartScopeRepository(uowm.Orm)
                    .DeleteByDefinitionsAsync([100, 100], CancellationToken.None);
                await new FlowStartScopeRepository(uowm.Orm)
                    .DeleteByCategoryAsync(500, CancellationToken.None);
                uow.Commit();
            }
        }

        Assert.Empty(await _scopes.GetDirectAsync(FlowStartScopeTarget.Definition, 100, CancellationToken.None));
        Assert.Single(await _scopes.GetDirectAsync(FlowStartScopeTarget.Definition, 101, CancellationToken.None));
        Assert.Empty(await _scopes.GetDirectAsync(FlowStartScopeTarget.Category, 500, CancellationToken.None));
        Assert.Single(await _scopes.GetDirectAsync(FlowStartScopeTarget.Category, 501, CancellationToken.None));
    }

    [Fact]
    public async Task 范围替换_随命令事务回滚且不破坏原配置()
    {
        SeedDefinition(100, null);
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, 8);

        using (var uowm = new UnitOfWorkManager(_fsql))
        {
            using (var uow = uowm.Begin())
            {
                await new FlowStartScopeRepository(uowm.Orm).ReplaceAsync(FlowStartScopeTarget.Definition, 100,
                    [new FlowStartScope
                    {
                        TargetType = FlowStartScopeTarget.Definition,
                        TargetId = 100,
                        SubjectType = FlowStartScopeSubject.Everyone,
                        SubjectId = 0
                    }], CancellationToken.None);
                uow.Rollback();
            }
        }

        var restored = await _scopes.GetDirectAsync(FlowStartScopeTarget.Definition, 100, CancellationToken.None);
        var row = Assert.Single(restored);
        Assert.Equal(FlowStartScopeSubject.User, row.SubjectType);
        Assert.Equal(8, row.SubjectId);
    }

    [Fact]
    public async Task 范围替换_同一目标并发提交不残留旧授权()
    {
        SeedDefinition(100, null);
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, 8);
        var firstReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var otherFsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath};Default Timeout=5")
            .Build();
        AuditAop.Register(otherFsql, TimeProvider.System);
        new WorkflowEntityMappings().Apply(otherFsql);

        var first = Task.Run(async () =>
        {
            using var manager = new UnitOfWorkManager(_fsql);
            using var unit = manager.Begin();
            await new FlowStartScopeRepository(manager.Orm).ReplaceAsync(FlowStartScopeTarget.Definition, 100,
                [new FlowStartScope
                {
                    TargetType = FlowStartScopeTarget.Definition,
                    TargetId = 100,
                    SubjectType = FlowStartScopeSubject.Role,
                    SubjectId = RoleId
                }], CancellationToken.None);
            firstReady.SetResult();
            await releaseFirst.Task;
            unit.Commit();
        });
        await firstReady.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var second = Task.Run(async () =>
        {
            using var manager = new UnitOfWorkManager(otherFsql);
            using var unit = manager.Begin();
            await new FlowStartScopeRepository(manager.Orm).ReplaceAsync(FlowStartScopeTarget.Definition, 100,
                [new FlowStartScope
                {
                    TargetType = FlowStartScopeTarget.Definition,
                    TargetId = 100,
                    SubjectType = FlowStartScopeSubject.User,
                    SubjectId = UserId
                }], CancellationToken.None);
            unit.Commit();
        });
        await Task.Delay(50);
        Assert.False(second.IsCompleted);
        releaseFirst.SetResult();
        await Task.WhenAll(first, second);

        var final = await _scopes.GetDirectAsync(FlowStartScopeTarget.Definition, 100, CancellationToken.None);
        var row = Assert.Single(final);
        Assert.Equal(FlowStartScopeSubject.User, row.SubjectType);
        Assert.Equal(UserId, row.SubjectId);
        Assert.Single(await _fsql.Select<FlowStartScopeLock>()
            .Where(a => a.TargetType == FlowStartScopeTarget.Definition && a.TargetId == 100)
            .ToListAsync());
    }

    [Fact]
    public async Task 可发起列表_同时返回在线与业务表单并按范围过滤()
    {
        await SeedPublishedFormAsync(900, "online_form", "在线表单");
        SeedDefinition(100, null);
        SeedDefinition(101, null);
        SeedDefinition(102, null);
        SeedGraph(100, WorkflowFormBinding.Online(900, 900_900));
        SeedGraph(101, WorkflowFormBinding.Business("business/start"));
        SeedGraph(102, WorkflowFormBinding.Business("business/denied"));
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, UserId);
        SeedScope(FlowStartScopeTarget.Definition, 101, FlowStartScopeSubject.Role, RoleId);
        SeedScope(FlowStartScopeTarget.Definition, 102, FlowStartScopeSubject.User, 8);
        var authorizer = CreateAuthorizer();

        var result = await new GetStartableFormDefinitionsQueryHandler(_fsql, authorizer,
                new TestCurrentUser(UserId), TimeProvider.System)
            .Handle(new GetStartableFormDefinitionsQuery(), CancellationToken.None);

        Assert.Equal([100L, 101L], result.Select(item => item.DefinitionId).OrderBy(id => id));
        var online = result.Single(item => item.DefinitionId == 100);
        Assert.Equal(FlowForm.TypeInternal, online.FormType);
        Assert.Equal(900, online.FormId);
        Assert.Equal("在线表单", online.FormName);
        Assert.Null(online.FormPath);
        var business = result.Single(item => item.DefinitionId == 101);
        Assert.Equal(FlowForm.TypeBusiness, business.FormType);
        Assert.Null(business.FormId);
        Assert.Null(business.FormName);
        Assert.Equal("business/start", business.FormPath);
    }

    [Fact]
    public async Task 可发起列表_过滤未发布挂起软删无绑定及未发布在线表单()
    {
        await SeedPublishedFormAsync(900, "published_form", "已发布表单");
        await SeedDraftForm(901);
        SeedDefinition(100, null);
        SeedDefinition(101, null);
        SeedDefinition(102, null);
        SeedDefinition(103, null);
        SeedDefinition(104, null);
        SeedDefinition(105, null);
        SeedDefinition(106, null);
        SeedDefinition(107, null);
        SeedGraph(100, WorkflowFormBinding.Online(900, 900_900));
        SeedGraph(101, WorkflowFormBinding.Business("business/start"));
        SeedGraph(106, WorkflowFormBinding.Online(901, 900_901));
        _fsql.Insert(new List<FlowNode>
        {
            new()
            {
                Id = 10701, DefinitionId = 107, NodeType = WorkflowNodeType.Start,
                NodeCode = "start", NodeName = "开始", DelFlag = "0"
            },
            new()
            {
                Id = 10702, DefinitionId = 107, NodeType = WorkflowNodeType.End,
                NodeCode = "end", NodeName = "结束", DelFlag = "0"
            }
        }).ExecuteAffrows();
        _fsql.Update<FlowDefinition>().Set(definition => definition.IsPublish, WorkflowPublishStatus.Unpublished)
            .Where(definition => definition.Id == 102).ExecuteAffrows();
        _fsql.Update<FlowDefinition>().Set(definition => definition.ActivityStatus, WorkflowActivityStatus.Suspended)
            .Where(definition => definition.Id == 103).ExecuteAffrows();
        _fsql.Update<FlowDefinition>().DisableGlobalFilter().Set(definition => definition.DelFlag, "1")
            .Where(definition => definition.Id == 104).ExecuteAffrows();

        var result = await new GetStartableFormDefinitionsQueryHandler(_fsql,
                CreateAuthorizer(WorkflowStartScopeOptions.Everyone), new TestCurrentUser(UserId), TimeProvider.System)
            .Handle(new GetStartableFormDefinitionsQuery(), CancellationToken.None);

        Assert.Equal([100L, 101L], result.Select(item => item.DefinitionId).OrderBy(id => id));
    }

    [Fact]
    public async Task 在线表单详情_越权时拒绝且不读取表单内容()
    {
        await SeedPublishedFormAsync(900, "online_form", "在线表单");
        SeedDefinition(100, null);
        SeedGraph(100, WorkflowFormBinding.Online(900, 900_900));
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, 8);
        var authorizer = CreateAuthorizer();
        var forms = Substitute.For<IFlowFormRepository>();
        var handler = new GetStartableDefinitionFormQueryHandler(_fsql, forms, authorizer);

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new GetStartableDefinitionFormQuery(100), CancellationToken.None).AsTask());

        Assert.Equal(HttpStatus.Forbidden, error.Code);
        await forms.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        await forms.DidNotReceive().GetCurrentVersionAsync(Arg.Any<FlowForm>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 真实目录_用户角色部门停用逻辑删除与解绑立即收权()
    {
        _fsql.Insert(new SysUser
        {
            UserId = UserId, UserName = "scope_user", NickName = "发起用户", DeptId = DeptId,
            Status = SystemConstants.Normal, DelFlag = "0"
        }).ExecuteAffrows();
        _fsql.Insert(new SysRole
        {
            RoleId = RoleId, RoleName = "发起角色", RoleKey = "scope_role",
            Status = SystemConstants.Normal, DelFlag = "0"
        }).ExecuteAffrows();
        _fsql.Insert(new List<SysDept>
        {
            new()
            {
                DeptId = 1, ParentId = 0, Ancestors = "0", DeptName = "根部门",
                Status = SystemConstants.Normal, DelFlag = "0"
            },
            new()
            {
                DeptId = DeptId, ParentId = 1, Ancestors = "0,1", DeptName = "子部门",
                Status = SystemConstants.Normal, DelFlag = "0"
            }
        }).ExecuteAffrows();
        _fsql.Insert(new SysUserRole { UserId = UserId, RoleId = RoleId }).ExecuteAffrows();
        SeedDefinition(100, null);
        SeedDefinition(101, null);
        SeedDefinition(102, null);
        SeedDefinition(103, null);
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.Role, RoleId);
        SeedScope(FlowStartScopeTarget.Definition, 101, FlowStartScopeSubject.Dept, 1);
        SeedScope(FlowStartScopeTarget.Definition, 102, FlowStartScopeSubject.User, UserId);
        SeedScope(FlowStartScopeTarget.Definition, 103, FlowStartScopeSubject.Dept, DeptId);
        var directory = new SystemDirectory(_fsql, new TestCurrentUser(UserId),
            Substitute.For<IDataScopeService>());
        var authorizer = new WorkflowStartAuthorizer(_scopes, directory, new TestCurrentUser(UserId),
            Options.Create(new WorkflowStartScopeOptions()));
        long[] CandidateIds() => [100, 101, 102, 103];

        Assert.Equal(CandidateIds(), await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));

        _fsql.Update<SysRole>().Set(role => role.Status, SystemConstants.Disable)
            .Where(role => role.RoleId == RoleId).ExecuteAffrows();
        Assert.Equal([101L, 102L, 103L], await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));
        _fsql.Update<SysRole>().Set(role => role.Status, SystemConstants.Normal)
            .Where(role => role.RoleId == RoleId).ExecuteAffrows();
        _fsql.Update<SysRole>().DisableGlobalFilter().Set(role => role.DelFlag, "1")
            .Where(role => role.RoleId == RoleId).ExecuteAffrows();
        Assert.Equal([101L, 102L, 103L], await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));
        _fsql.Update<SysRole>().DisableGlobalFilter().Set(role => role.DelFlag, "0")
            .Where(role => role.RoleId == RoleId).ExecuteAffrows();
        _fsql.Delete<SysUserRole>().Where(role => role.UserId == UserId && role.RoleId == RoleId).ExecuteAffrows();
        Assert.Equal([101L, 102L, 103L], await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));

        _fsql.Update<SysDept>().Set(dept => dept.Status, SystemConstants.Disable)
            .Where(dept => dept.DeptId == 1).ExecuteAffrows();
        Assert.Equal([102L, 103L], await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));
        _fsql.Update<SysDept>().DisableGlobalFilter().Set(dept => dept.DelFlag, "1")
            .Where(dept => dept.DeptId == 1).ExecuteAffrows();
        Assert.Equal([102L, 103L], await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));
        _fsql.Update<SysDept>().DisableGlobalFilter()
            .Set(dept => dept.DelFlag, "0").Set(dept => dept.Status, SystemConstants.Normal)
            .Where(dept => dept.DeptId == 1).ExecuteAffrows();
        _fsql.Update<SysDept>().Set(dept => dept.Status, SystemConstants.Disable)
            .Where(dept => dept.DeptId == DeptId).ExecuteAffrows();
        Assert.Equal([101L, 102L], await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));

        _fsql.Update<SysUser>().Set(user => user.Status, SystemConstants.Disable)
            .Where(user => user.UserId == UserId).ExecuteAffrows();
        Assert.Empty(await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));
        _fsql.Update<SysUser>().DisableGlobalFilter()
            .Set(user => user.DelFlag, "1").Set(user => user.Status, SystemConstants.Normal)
            .Where(user => user.UserId == UserId).ExecuteAffrows();
        Assert.Empty(await authorizer.GetVisibleDefinitionIdsAsync(CandidateIds(), CancellationToken.None));
    }

    [Fact]
    public async Task FlowCode发起_按最终解析的最新已发布定义执行范围鉴权()
    {
        SeedDefinition(100, null);
        SeedDefinition(101, null);
        _fsql.Update<FlowDefinition>().Set(definition => definition.FlowCode, "same_flow")
            .Where(definition => definition.Id == 100 || definition.Id == 101).ExecuteAffrows();
        var denied = Substitute.For<IWorkflowStartAuthorizer>();
        denied.EnsureCanStartAsync(100, Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        denied.EnsureCanStartAsync(101, Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ServiceException(HttpStatus.Forbidden, "无权发起该流程")));
        var runtime = Substitute.For<IFlowEngineRepository>();
        // FlowCode 解析会先锁流程编码：仓储行锁必须在真实事务内执行
        using var uowManager = new UnitOfWorkManager(_fsql);
        using var root = uowManager.Begin(Propagation.Required);
        var definitions = new FlowDefinitionRepository(uowManager.Orm, TimeProvider.System,
            new FreeSqlTransactionState(uowManager));
        var starter = new WorkflowInstanceStarter(definitions, new WorkflowDefinitionStartGuard(definitions),
            runtime, null!, null!, null!, null!, null!, null!, null!, denied, new TestCurrentUser(UserId),
            TimeProvider.System, ActiveUnitOfWork());

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            starter.StartAsync(new FlowStartBo { FlowCode = "same_flow", BusinessId = "flow-code-1" },
                CancellationToken.None));

        Assert.Equal(HttpStatus.Forbidden, error.Code);
        await denied.Received(1).EnsureCanStartAsync(101, Arg.Any<CancellationToken>());
        await denied.DidNotReceive().EnsureCanStartAsync(100, Arg.Any<CancellationToken>());
        await runtime.DidNotReceive().AddInstanceAsync(Arg.Any<FlowInstance>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 人工发起_在线与业务入口均在写入前执行同一授权()
    {
        // 只验证授权顺序：用替身跳过定义行锁，避免依赖真实事务
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        definitions.GetForUpdateAsync(100, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FlowDefinition?>(
            new FlowDefinition
            {
                Id = 100,
                FlowCode = "flow_100",
                FlowName = "流程100",
                Version = "1",
                IsPublish = WorkflowPublishStatus.Published,
                ActivityStatus = WorkflowActivityStatus.Active,
                DelFlag = "0"
            }));
        var denied = Substitute.For<IWorkflowStartAuthorizer>();
        denied.EnsureCanStartAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ServiceException("无权发起该流程")));
        var runtime = Substitute.For<IFlowEngineRepository>();
        var starter = new WorkflowInstanceStarter(definitions, new WorkflowDefinitionStartGuard(definitions),
            runtime, null!, null!, null!, null!, null!, null!, null!, denied, new TestCurrentUser(UserId),
            TimeProvider.System, ActiveUnitOfWork());
        var request = new FlowStartBo { DefinitionId = 100, BusinessId = "biz-1" };

        await Assert.ThrowsAsync<ServiceException>(() => starter.StartAsync(request, CancellationToken.None));
        await Assert.ThrowsAsync<ServiceException>(() =>
            starter.StartPreparedAsync(request, null!, CancellationToken.None));

        await denied.Received(2).EnsureCanStartAsync(100, Arg.Any<CancellationToken>());
        await runtime.DidNotReceive().GetInstanceByBusinessIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await runtime.DidNotReceive().AddInstanceAsync(Arg.Any<FlowInstance>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 远程数据源_仅发起用户按可见在线表单收敛且拒绝越权读取()
    {
        await SeedPublishedFormAsync(900, "visible_form", "可见表单", "source_visible");
        await SeedPublishedFormAsync(901, "hidden_form", "隐藏表单", "source_hidden");
        SeedDefinition(100, null);
        SeedDefinition(101, null);
        SeedGraph(100, WorkflowFormBinding.Online(900, 900_900));
        SeedGraph(101, WorkflowFormBinding.Online(901, 900_901));
        SeedScope(FlowStartScopeTarget.Definition, 100, FlowStartScopeSubject.User, UserId);
        SeedScope(FlowStartScopeTarget.Definition, 101, FlowStartScopeSubject.User, 8);
        var source = Substitute.For<IRemoteOptionSource>();
        source.Sources.Returns(new List<RemoteOptionSourceInfo>
        {
            new("source_visible"), new("source_hidden")
        });
        source.IsRegistered(Arg.Any<string>())
            .Returns(call => call.Arg<string>() is "source_visible" or "source_hidden");
        source.FetchAsync(Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>?>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RemoteOptionItem>>([new("选项", "1")]));
        var authorizer = CreateAuthorizer();
        var startUser = new TestCurrentUser(UserId, new HashSet<string> { "workflow:task:start" });

        var infos = await new GetRemoteFormOptionSourcesQueryHandler([source], _fsql, authorizer, startUser)
            .Handle(new GetRemoteFormOptionSourcesQuery(), CancellationToken.None);
        var options = new GetRemoteFormOptionsQueryHandler([source], _fsql, authorizer, startUser);
        var allowed = await options.Handle(new GetRemoteFormOptionsQuery("source_visible", null),
            CancellationToken.None);

        Assert.Equal(["source_visible"], infos.Select(info => info.SourceKey));
        Assert.Single(allowed);
        await Assert.ThrowsAsync<DomainException>(() =>
            options.Handle(new GetRemoteFormOptionsQuery("source_hidden", null), CancellationToken.None).AsTask());
        await source.DidNotReceive().FetchAsync("source_hidden", Arg.Any<IReadOnlyDictionary<string, string>?>(),
            Arg.Any<CancellationToken>());

        var manager = new TestCurrentUser(UserId, new HashSet<string> { "workflow:form:query" });
        var all = await new GetRemoteFormOptionSourcesQueryHandler([source], _fsql, authorizer, manager)
            .Handle(new GetRemoteFormOptionSourcesQuery(), CancellationToken.None);
        Assert.Equal(["source_hidden", "source_visible"], all.Select(info => info.SourceKey).OrderBy(key => key));
    }

    private static ITransactionState ActiveTransactionState()
    {
        var state = Substitute.For<ITransactionState>();
        state.IsActive.Returns(true);
        return state;
    }

    private static IUnitOfWork ActiveUnitOfWork()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        unitOfWork.IsActive.Returns(true);
        return unitOfWork;
    }

    private WorkflowStartAuthorizer CreateAuthorizer(string policy = WorkflowStartScopeOptions.AdminOnly)
        => new(_scopes, EnabledDirectory(), new TestCurrentUser(UserId),
            Options.Create(new WorkflowStartScopeOptions { UnconfiguredPolicy = policy }));

    private static ISystemDirectory EnabledDirectory()
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(call.ArgAt<IReadOnlyCollection<long>>(0).ToArray()));
        directory.GetEnabledRoleIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(call.ArgAt<IReadOnlyCollection<long>>(0)
                .Where(id => id != 999).ToArray()));
        directory.GetEnabledDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(call.ArgAt<IReadOnlyCollection<long>>(0)
                .Where(id => id != 999).ToArray()));
        directory.GetUserRoleIdsAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([RoleId]));
        return directory;
    }

    private void SeedDefinition(long id, string? category)
    {
        _fsql.Insert(new FlowDefinition
        {
            Id = id,
            FlowCode = $"flow_{id}",
            FlowName = $"流程{id}",
            Category = category,
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
            DelFlag = "0"
        }).ExecuteAffrows();
    }

    private void SeedCategory(long id, long parentId, string ancestors, string name)
    {
        _fsql.Insert(new FlowCategory
        {
            CategoryId = id,
            ParentId = parentId,
            Ancestors = ancestors,
            CategoryName = name,
            DelFlag = "0"
        }).ExecuteAffrows();
    }

    private void SeedScope(int targetType, long targetId, int subjectType, long subjectId)
    {
        _fsql.Insert(new FlowStartScope
        {
            Id = _nextScopeId++,
            TargetType = targetType,
            TargetId = targetId,
            SubjectType = subjectType,
            SubjectId = subjectId
        }).ExecuteAffrows();
    }

    private void SeedGraph(long definitionId, WorkflowFormBinding binding)
    {
        var nodeBase = definitionId * 100;
        _fsql.Insert(new List<FlowNode>
        {
            new()
            {
                Id = nodeBase + 1, DefinitionId = definitionId, NodeType = WorkflowNodeType.Start,
                NodeCode = "start", NodeName = "开始", DelFlag = "0"
            },
            new()
            {
                Id = nodeBase + 2, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between,
                NodeCode = "apply", NodeName = "申请", PermissionFlag = "${initiator}",
                FormBinding = binding.ToStorageJson(), DelFlag = "0"
            },
            new()
            {
                Id = nodeBase + 3, DefinitionId = definitionId, NodeType = WorkflowNodeType.End,
                NodeCode = "end", NodeName = "结束", DelFlag = "0"
            }
        }).ExecuteAffrows();
        _fsql.Insert(new List<FlowSkip>
        {
            new()
            {
                Id = nodeBase + 11, DefinitionId = definitionId, NowNodeCode = "start",
                NextNodeCode = "apply", SkipType = WorkflowSkipType.Pass, DelFlag = "0"
            },
            new()
            {
                Id = nodeBase + 12, DefinitionId = definitionId, NowNodeCode = "apply",
                NextNodeCode = "end", SkipType = WorkflowSkipType.Pass, DelFlag = "0"
            }
        }).ExecuteAffrows();
    }

    private async Task SeedDraftForm(long id)
    {
        var form = FlowForm.Create($"draft_form_{id}", "未发布表单", FlowForm.TypeInternal, null, null);
        form.Id = id;
        form.DelFlag = "0";
        var version = FlowFormVersionRecord.CreateDraft(id, 1, "{\"schemaVersion\":1,\"rule\":[]}");
        version.Id = 900_000 + id;
        await _forms.AddAsync(form, version);
    }

    private async Task SeedPublishedFormAsync(long id, string code, string name, string? sourceKey = null)
    {
        var form = FlowForm.Create(code, name, FlowForm.TypeInternal, null, null);
        form.Id = id;
        form.DelFlag = "0";
        var content = sourceKey is null
            ? "{\"schemaVersion\":1,\"rule\":[]}"
            : JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                engine = "form-create",
                rule = new[] { new { type = "remoteSelect", field = "choice", props = new { sourceKey } } }
            });
        var version = FlowFormVersionRecord.CreateDraft(id, 1, content);
        version.Id = 900_000 + id;
        version.Publish(DateTime.UtcNow);
        form.MarkPublished(version.Id);
        await _forms.AddAsync(form, version);
    }

    private sealed class TestCurrentUser(long userId, ISet<string>? menuPermission = null) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = new()
        {
            UserId = userId,
            MenuPermission = menuPermission ?? new HashSet<string>()
        };
    }
}
