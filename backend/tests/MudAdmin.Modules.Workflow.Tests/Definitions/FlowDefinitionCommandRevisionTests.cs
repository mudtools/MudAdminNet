using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>定义更新、发布与取消发布的修订号及不可变状态门禁</summary>
public sealed class FlowDefinitionCommandRevisionTests
{
    private const long DefinitionId = 8001;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1")]
    public async Task 更新_期望修订号缺失或非法时拒绝读取(string? expectedRevision)
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var handler = new UpdateFlowDefinitionCommandHandler(repository);

        var error = await Assert.ThrowsAsync<DomainException>(() => handler.Handle(
            new UpdateFlowDefinitionCommand(new FlowDefinitionBo
            {
                Id = DefinitionId,
                ExpectedRevision = expectedRevision
            }), CancellationToken.None).AsTask());

        Assert.Contains("修订号", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 更新_修订号不一致时拒绝写入()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(new FlowDefinition
            {
                Id = DefinitionId,
                FlowCode = "leave",
                DesignRevision = 2
            }));

        var error = await Assert.ThrowsAsync<WorkflowRevisionConflictException>(() =>
            new UpdateFlowDefinitionCommandHandler(repository).Handle(new UpdateFlowDefinitionCommand(
                new FlowDefinitionBo { Id = DefinitionId, ExpectedRevision = "1" }), CancellationToken.None).AsTask());

        Assert.Equal(ErrorCodes.WorkflowRevisionConflict, error.ErrorCode);
        Assert.Contains("刷新", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(WorkflowPublishStatus.Published)]
    [InlineData(WorkflowPublishStatus.Expired)]
    public async Task 更新_已发布或已失效定义禁止原地修改(int status)
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(new FlowDefinition
            {
                Id = DefinitionId,
                FlowCode = "leave",
                IsPublish = status,
                DesignRevision = 0
            }));

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            new UpdateFlowDefinitionCommandHandler(repository).Handle(new UpdateFlowDefinitionCommand(
                new FlowDefinitionBo { Id = DefinitionId, ExpectedRevision = "0" }), CancellationToken.None).AsTask());

        Assert.Contains("禁止原地修改", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 更新_流程编码变更时拒绝且不写库()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition("leave", 0)));

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            new UpdateFlowDefinitionCommandHandler(repository).Handle(new UpdateFlowDefinitionCommand(
                new FlowDefinitionBo { Id = DefinitionId, FlowCode = "leave-v2", ExpectedRevision = "0" }),
                CancellationToken.None).AsTask());

        Assert.Contains("不可修改", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 更新_编码回显一致时允许改名称()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var definition = Definition("leave", 0);
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(definition));
        repository.UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        var result = await new UpdateFlowDefinitionCommandHandler(repository).Handle(
            new UpdateFlowDefinitionCommand(new FlowDefinitionBo
            {
                Id = DefinitionId,
                FlowCode = " leave ",
                FlowName = "请假（新）",
                ExpectedRevision = "0"
            }), CancellationToken.None).AsTask();

        Assert.True(result);
        Assert.Equal("请假（新）", definition.FlowName);
        Assert.Equal("leave", definition.FlowCode);
    }

    [Fact]
    public async Task 设计器保存_流程编码变更时拒绝且不写库()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition("leave", 0)));
        var (nodes, skips) = FlowSkeleton.Build(DefinitionId);
        var handler = new SaveDesignerDefinitionCommandHandler(repository,
            Substitute.For<IWorkflowDefinitionSemanticValidator>(),
            new WorkflowSubProcessGraphValidator(repository),
            new WorkflowDesignerFormService(Substitute.For<IFlowFormRepository>(), []),
            Substitute.For<ICurrentUser>(), TimeProvider.System);

        var error = await Assert.ThrowsAsync<DomainException>(() => handler.Handle(
            new SaveDesignerDefinitionCommand(new DesignerSaveBo
            {
                ExpectedRevision = "0",
                Definition = ToDesignerJson(nodes, skips, DefinitionId, "leave-v2"),
                Form = new DesignerSaveFormBo { Mode = "NONE" }
            }), CancellationToken.None).AsTask());

        Assert.Contains("不可修改", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
        await repository.DidNotReceive().DeleteNodesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 设计器保存_已绑定在线表单携带结构时拒绝且不写库()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition("leave", 0)));
        var (nodes, skips) = FlowSkeleton.Build(DefinitionId);
        var handler = new SaveDesignerDefinitionCommandHandler(repository,
            Substitute.For<IWorkflowDefinitionSemanticValidator>(),
            new WorkflowSubProcessGraphValidator(repository),
            new WorkflowDesignerFormService(Substitute.For<IFlowFormRepository>(), []),
            Substitute.For<ICurrentUser>(), TimeProvider.System);

        var error = await Assert.ThrowsAsync<DomainException>(() => handler.Handle(
            new SaveDesignerDefinitionCommand(new DesignerSaveBo
            {
                ExpectedRevision = "0",
                Definition = ToDesignerJson(nodes, skips, DefinitionId, "leave"),
                Form = new DesignerSaveFormBo
                {
                    Mode = "ONLINE",
                    FormId = "form-1",
                    FormVersionId = "ver-1",
                    Schema = "{\"rule\":[]}"
                }
            }), CancellationToken.None).AsTask());

        Assert.Contains("表单库", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
        await repository.DidNotReceive().DeleteNodesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 设计器保存_仅回传表单引用时完成绑定且不产生草稿()
    {
        const long formId = 7101;
        var schema = "{\"rule\":[]}";
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition("leave", 0)));
        repository.UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        var forms = Substitute.For<IFlowFormRepository>();
        forms.GetForUpdateAsync(formId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowForm?>(new FlowForm { Id = formId, FormType = FlowForm.TypeInternal }));
        forms.GetVersionAsync(7101, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowFormVersionRecord?>(new FlowFormVersionRecord
            {
                Id = 7101, FormId = formId, FormContent = schema
            }));
        var (nodes, skips) = FlowSkeleton.Build(DefinitionId);
        var handler = new SaveDesignerDefinitionCommandHandler(repository,
            Substitute.For<IWorkflowDefinitionSemanticValidator>(),
            new WorkflowSubProcessGraphValidator(repository),
            new WorkflowDesignerFormService(forms, []),
            AdminUser(), TimeProvider.System);

        var result = await handler.Handle(new SaveDesignerDefinitionCommand(new DesignerSaveBo
        {
            ExpectedRevision = "0",
            Definition = ToDesignerJson(nodes, skips, DefinitionId, "leave"),
            Form = new DesignerSaveFormBo
            {
                Mode = "ONLINE",
                FormId = formId.ToString(CultureInfo.InvariantCulture),
                FormVersionId = "7101",
                ExpectedFormContentHash = WorkflowFormContentHash.Compute(schema)
            }
        }), CancellationToken.None);

        Assert.Equal("ONLINE", result.FormBinding?.Kind);
        Assert.Equal(formId.ToString(CultureInfo.InvariantCulture), result.FormBinding?.FormId);
        Assert.Equal("7101", result.FormBinding?.FormVersionId);
        Assert.Equal(WorkflowFormContentHash.Compute(schema), result.FormContentHash);
        await forms.DidNotReceive().AddAsync(Arg.Any<FlowForm>(), Arg.Any<FlowFormVersionRecord>(),
            Arg.Any<CancellationToken>());
        await forms.DidNotReceive().AddVersionAsync(Arg.Any<FlowFormVersionRecord>(), Arg.Any<CancellationToken>());
        await forms.DidNotReceive().SaveVersionContentAsync(Arg.Any<FlowFormVersionRecord>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 设计器保存_无表单引用携带结构时创建首个草稿版本()
    {
        const string schema =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":[],\"option\":{}}";
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition("leave", 0)));
        repository.UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        IReadOnlyList<FlowNode>? savedNodes = null;
        repository.SyncGraphAsync(DefinitionId, Arg.Any<IReadOnlyList<FlowNode>>(),
            Arg.Any<IReadOnlyList<FlowSkip>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                savedNodes = call.Arg<IReadOnlyList<FlowNode>>();
                return Task.CompletedTask;
            });
        var forms = Substitute.For<IFlowFormRepository>();
        forms.FormCodeExistsAsync("designer_form", null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));
        FlowFormVersionRecord? addedVersion = null;
        forms.AddAsync(Arg.Any<FlowForm>(), Arg.Any<FlowFormVersionRecord>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                // 持久化层雪花算法会同时回填表头与版本主键
                call.Arg<FlowForm>().Id = 9101;
                addedVersion = call.Arg<FlowFormVersionRecord>();
                addedVersion.Id = 7102;
                return Task.CompletedTask;
            });
        var (nodes, skips) = FlowSkeleton.Build(DefinitionId);
        var handler = new SaveDesignerDefinitionCommandHandler(repository,
            Substitute.For<IWorkflowDefinitionSemanticValidator>(),
            new WorkflowSubProcessGraphValidator(repository),
            new WorkflowDesignerFormService(forms, []),
            AdminUser(), TimeProvider.System);

        var result = await handler.Handle(new SaveDesignerDefinitionCommand(new DesignerSaveBo
        {
            ExpectedRevision = "0",
            Definition = ToDesignerJson(nodes, skips, DefinitionId, "leave"),
            Form = new DesignerSaveFormBo
            {
                Mode = "ONLINE",
                Schema = schema,
                FormCode = "designer_form",
                FormName = "设计器表单"
            }
        }), CancellationToken.None);

        Assert.NotNull(addedVersion);
        Assert.True(addedVersion!.IsDraft());
        Assert.Equal(schema, addedVersion.FormContent);
        Assert.Equal("ONLINE", result.FormBinding?.Kind);
        Assert.Equal("9101", result.FormBinding?.FormId);
        Assert.Equal("7102", result.FormBinding?.FormVersionId);
        var apply = savedNodes?.Single(node => node.NodeCode == FlowSkeleton.ApplyCode);
        var bindingJson = apply?.FormBinding ?? string.Empty;
        Assert.Contains("\"formId\":9101", bindingJson, StringComparison.Ordinal);
        Assert.Contains("\"formVersionId\":7102", bindingJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 设计器保存_新增定义响应返回落库修订号()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var (nodes, skips) = FlowSkeleton.Build(0);
        repository.GetByFlowCodeAsync("designer-revision", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowDefinition>>([]));
        repository.AddAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<FlowDefinition>().Id = 9001;
                return Task.CompletedTask;
            });
        var handler = new SaveDesignerDefinitionCommandHandler(repository,
            Substitute.For<IWorkflowDefinitionSemanticValidator>(),
            new WorkflowSubProcessGraphValidator(repository),
            new WorkflowDesignerFormService(Substitute.For<IFlowFormRepository>(), []),
            Substitute.For<ICurrentUser>(), TimeProvider.System);

        var result = await handler.Handle(new SaveDesignerDefinitionCommand(new DesignerSaveBo
        {
            ExpectedRevision = "0",
            Definition = ToDesignerJson(nodes, skips),
            Form = new DesignerSaveFormBo { Mode = "NONE" }
        }), CancellationToken.None);

        // 新增定义库内修订号为 0，响应必须与落库值一致；返回 +1 会让前端下次保存误报冲突
        Assert.Equal("9001", result.DefinitionId);
        Assert.Equal("0", result.Revision);
    }

    [Fact]
    public async Task 发布_先锁版本族再重读并拒绝过期修订号()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var calls = new List<string>();
        var initial = Definition("leave", 1);
        var current = Definition("leave", 2);
        repository.GetAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(initial));
        repository.LockFlowCodeAsync("leave", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls.Add("lock");
                return Task.CompletedTask;
            });
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls.Add("reread");
                return Task.FromResult<FlowDefinition?>(current);
            });
        var handler = PublishHandler(repository);

        var error = await Assert.ThrowsAsync<WorkflowRevisionConflictException>(() =>
            handler.Handle(new PublishFlowDefinitionCommand(DefinitionId, new PublishFlowDefinitionBo { ExpectedRevision = "1" }), CancellationToken.None).AsTask());

        Assert.Equal(ErrorCodes.WorkflowRevisionConflict, error.ErrorCode);
        Assert.Equal(["lock", "reread"], calls);
        Assert.Contains("刷新", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
        await repository.DidNotReceive().UpdatePublishStatusAsync(Arg.Any<IReadOnlyList<long>>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 发布_互斥网关缺少默认分支时拒绝且不写入()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var current = Definition("leave", 0);
        var nodes = new List<FlowNode>
        {
            new() { DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply",
                NodeName = "发起人", PermissionFlag = "${initiator}"
            },
            new() { DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Serial, NodeCode = "gw", NodeName = "条件网关" },
            new() { DefinitionId = DefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        };
        var skips = new List<FlowSkip>
        {
            new()
            {
                DefinitionId = DefinitionId, NowNodeCode = "start", NextNodeCode = "apply",
                SkipType = WorkflowSkipType.Pass
            },
            new()
            {
                DefinitionId = DefinitionId, NowNodeCode = "apply", NextNodeCode = "gw",
                SkipType = WorkflowSkipType.Pass
            },
            new()
            {
                DefinitionId = DefinitionId, NowNodeCode = "gw", NextNodeCode = "end",
                SkipType = WorkflowSkipType.Pass, SkipCondition = "gt@@amount|1000"
            }
        };
        repository.GetAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(current));
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(current));
        repository.GetNodesAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowNode>>(nodes));
        repository.GetSkipsAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowSkip>>(skips));

        var error = await Assert.ThrowsAsync<DomainException>(() => PublishHandler(repository).Handle(
            new PublishFlowDefinitionCommand(DefinitionId, new PublishFlowDefinitionBo { ExpectedRevision = "0" }),
            CancellationToken.None).AsTask());

        Assert.Contains("默认分支", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 发布_同编码旧版本状态更新后自身修订号递增()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var current = Definition("leave", 0);
        var old = new FlowDefinition
        {
            Id = 8002,
            FlowCode = "leave",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published
        };
        var (nodes, skips) = FlowSkeleton.Build(DefinitionId);
        repository.GetAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(current));
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(current));
        repository.GetNodesAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowNode>>(nodes));
        repository.GetSkipsAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowSkip>>(skips));
        repository.GetByFlowCodeAsync("leave", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowDefinition>>([old, current]));
        repository.GetUsedDefinitionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<long>>([old.Id]));
        repository.UpdatePublishStatusAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(1));
        repository.UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<FlowDefinition>().DesignRevision++;
                return Task.FromResult(true);
            });

        Assert.True(await PublishHandler(repository).Handle(
            new PublishFlowDefinitionCommand(DefinitionId, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), CancellationToken.None));

        Assert.Equal(WorkflowPublishStatus.Published, current.IsPublish);
        Assert.Equal(1L, current.DesignRevision);
        await repository.Received(1).LockFlowCodeAsync("leave", Arg.Any<CancellationToken>());
        await repository.Received(1).UpdatePublishStatusAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Single() == old.Id),
            WorkflowPublishStatus.Expired, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 取消发布_仅允许已发布定义()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition("leave", 0)));

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            new UnPublishFlowDefinitionCommandHandler(repository, Timer()).Handle(
                new UnPublishFlowDefinitionCommand(DefinitionId, "0"), CancellationToken.None).AsTask());

        Assert.Contains("仅已发布", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
    }

    private static DefJson ToDesignerJson(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        long? id = null, string flowCode = "designer-revision") => new()
    {
        Id = id,
        FlowCode = flowCode,
        FlowName = "设计器保存",
        NodeList = nodes.Select(node => new NodeJson
        {
            NodeType = (int)node.NodeType,
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            PermissionFlag = node.PermissionFlag,
            NodeRatio = node.NodeRatio,
            Ext = node.Ext,
            SkipList = skips.Where(skip => skip.NowNodeCode == node.NodeCode).Select(skip => new SkipJson
            {
                NowNodeCode = skip.NowNodeCode,
                NextNodeCode = skip.NextNodeCode,
                SkipType = skip.SkipType,
                SkipCondition = skip.SkipCondition
            }).ToList()
        }).ToList()
    };

    private static ICurrentUser AdminUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.LoginUser.Returns(new LoginUser { UserId = SystemConstants.SuperAdminUserId });
        return user;
    }

    private static FlowDefinition Definition(string flowCode, long revision) => new()
    {
        Id = DefinitionId,
        FlowCode = flowCode,
        FlowName = "请假",
        IsPublish = WorkflowPublishStatus.Unpublished,
        DesignRevision = revision
    };

    private static PublishFlowDefinitionCommandHandler PublishHandler(IFlowDefinitionRepository repository)
    {
        var forms = Substitute.For<IFlowFormRepository>();
        return new PublishFlowDefinitionCommandHandler(repository,
            Substitute.For<IWorkflowDefinitionSemanticValidator>(), forms,
            new WorkflowFormPublishService(forms, TimeProvider.System, [], Substitute.For<IBillCodeGenerator>()),
            Substitute.For<ICurrentUser>(), Timer());
    }

    private static WorkflowTimerStartService Timer()
        => new(Substitute.For<IFlowEngineRepository>(), TimeProvider.System,
            Options.Create(new DisplayOptions()), NullLogger<WorkflowTimerStartService>.Instance);
}
