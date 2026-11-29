using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 缺陷修复回归用例（docs/workflow-module-remediation-plan.md §3）：
/// 每条用例对应一个已确证缺陷，修复回退即失败。
/// </summary>
public class WorkflowRemediationRegressionTests
{
    private static readonly DateTime Now = new(2026, 11, 25, 8, 0, 0, DateTimeKind.Utc);

    // ---------------- WF-BUG-01：实例耗时不得用墙钟差值静默丢样本 ----------------

    [Fact]
    public void 实例耗时应按调用方时钟计算()
    {
        Assert.True(WorkflowTelemetry.TryComputeElapsedMilliseconds(Now, Now.AddSeconds(120), out var elapsed));
        Assert.Equal(120_000d, elapsed, 3);
    }

    [Fact]
    public void 时钟回拨的耗时样本应被识别为无效()
    {
        Assert.False(WorkflowTelemetry.TryComputeElapsedMilliseconds(Now.AddMinutes(5), Now, out var elapsed));
        Assert.True(elapsed < 0);
    }

    // ---------------- WF-BUG-02：触发器记录时间由调用方写入，缺失即拒绝 ----------------

    [Fact]
    public async Task 触发器执行记录缺少创建时间应被拒绝()
    {
        // 守卫在任何数据库访问之前生效，因此仓储依赖可以为 null
        var repository = new WorkflowIntegrationRepository(null!, Options.Create(new EncryptionOptions()));

        await Assert.ThrowsAsync<DomainException>(() => repository.TryAddRecordAsync(new FlowTriggerRecord
        {
            TriggerId = 1,
            DedupeKey = "demo"
        }));
        await Assert.ThrowsAsync<DomainException>(() => repository.TryAddDeliveryAsync(new FlowTriggerDelivery
        {
            OutboxId = 1,
            TriggerId = 1
        }));
    }

    // ---------------- WF-BUG-03：定义级绑定降级必须可观测 ----------------

    [Fact]
    public void 结构完整的定义应解析出申请节点绑定()
    {
        var nodes = new[]
        {
            Node("start", WorkflowNodeType.Start, null),
            Node("apply", WorkflowNodeType.Between,
                WorkflowFormBinding.Online(7, 8).ToStorageJson())
        };
        var skips = new[] { Skip("start", "apply") };

        Assert.True(WorkflowFormBinding.TryResolveForStart(nodes, skips, out var binding, out var reason));
        Assert.True(binding.IsOnline);
        Assert.Equal(7, binding.FormId);
        Assert.Equal(8, binding.FormVersionId);
        Assert.Null(reason);
    }

    [Fact]
    public void 草稿定义缺少申请跳转应降级为未绑定并给出原因()
    {
        var nodes = new[]
        {
            Node("start", WorkflowNodeType.Start, null),
            Node("apply", WorkflowNodeType.Between,
                WorkflowFormBinding.Online(7, 8).ToStorageJson())
        };

        Assert.False(WorkflowFormBinding.TryResolveForStart(nodes, [], out var binding, out var reason));
        Assert.Equal(WorkflowFormBinding.None, binding);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    // ---------------- WF-BUG-04：状态拒绝统一为领域异常 ----------------

    [Fact]
    public async Task 表单精确版本未发布应抛领域异常()
    {
        var form = FlowForm.Create("leave_form", "请假表单", FlowForm.TypeInternal, null, null);
        form.Id = 1;
        var version = FlowFormVersionRecord.CreateDraft(1, 1, "{}");
        version.Id = 2;

        var exception = await Assert.ThrowsAsync<DomainException>(() => PrepareAsync(form, version));
        Assert.Equal("流程绑定的表单版本尚未发布，不能发起", exception.Message);
    }

    [Fact]
    public async Task 表单已发布但精确版本不存在应抛领域异常()
    {
        var form = FlowForm.Create("leave_form", "请假表单", FlowForm.TypeInternal, null, null);
        form.Id = 1;
        form.MarkPublished(1);

        var exception = await Assert.ThrowsAsync<DomainException>(() => PrepareAsync(form, null));
        Assert.Equal("流程绑定的表单版本不存在，不能发起", exception.Message);
    }

    // ---------------- S2b-1：超时策略与引擎的契约（返回 true 才由调用方推进） ----------------

    [Fact]
    public async Task 超时未配置动作时按自动通过交给调用方推进()
    {
        var policy = new WorkflowTimeoutPolicy(null!, null!, null!, null!, null!, TimeProvider.System,
            NullLogger<WorkflowTimeoutPolicy>.Instance);
        var node = new FlowNode { NodeCode = "approve", NodeType = WorkflowNodeType.Between };

        Assert.True(await policy.ApplyAsync(new FlowTask { NodeCode = "approve" },
            new FlowInstance { Id = 1, DefinitionId = 1 }, node, CancellationToken.None),
            "autoPass 分支必须返回 true，否则引擎不会关闭待办也不会推进下一节点");
    }

    private static async Task PrepareAsync(FlowForm form, FlowFormVersionRecord? version)
    {
        var definition = new FlowDefinition
        {
            Id = 1,
            FlowCode = "demo",
            FlowName = "演示流程",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        };
        var applyNode = Node("apply", WorkflowNodeType.Between,
            WorkflowFormBinding.Online(1, 2).ToStorageJson());
        var service = new WorkflowFormStartService(new StubFormRepository(form, version), null!, null!, null!, null!);

        await service.PrepareAsync(definition, applyNode, new Dictionary<string, object?>());
    }

    private static FlowNode Node(string code, int type, string? formBinding)
        => new() { NodeCode = code, NodeType = type, FormBinding = formBinding };

    private static FlowSkip Skip(string now, string next)
        => new()
        {
            NowNodeCode = now,
            NowNodeType = WorkflowNodeType.Start,
            NextNodeCode = next,
            SkipType = WorkflowSkipType.Pass
        };

    /// <summary>仅实现发起校验用到的两个成员，其余一律视为未使用。</summary>
    private sealed class StubFormRepository(FlowForm form, FlowFormVersionRecord? version) : IFlowFormRepository
    {
        public Task<FlowForm?> GetAsync(long id, CancellationToken ct = default)
            => Task.FromResult<FlowForm?>(form);

        public Task<FlowForm?> GetForUpdateAsync(long id, CancellationToken ct = default)
            => Task.FromResult<FlowForm?>(form);

        public Task<FlowFormVersionRecord?> GetCurrentVersionAsync(FlowForm source, CancellationToken ct = default)
            => Task.FromResult<FlowFormVersionRecord?>(null);

        public Task<FlowFormVersionRecord?> GetVersionAsync(long versionId, CancellationToken ct = default)
            => Task.FromResult(version?.Id == versionId ? version : null);

        public Task<IReadOnlyList<FlowFormVersionRecord>> GetVersionsAsync(long formId,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<FlowFormVersionRecord?> GetWorkingVersionAsync(long formId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, FlowFormVersionRecord>> GetWorkingVersionMapAsync(
            IReadOnlyCollection<long> formIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, FlowFormVersionRecord>> GetVersionMapAsync(
            IReadOnlyCollection<long> versionIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<FlowForm>> GetPublishedAsync(CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<(int Total, IReadOnlyList<FlowForm> Rows)> GetPageAsync(FlowFormQueryBo query, PageQuery page,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> FormCodeExistsAsync(string formCode, long? excludeId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task AddAsync(FlowForm entity, FlowFormVersionRecord version, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task AddVersionAsync(FlowFormVersionRecord version, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> UpdateAsync(FlowForm entity, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> SaveVersionContentAsync(FlowFormVersionRecord version, string? formContent,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> PublishAsync(FlowForm entity, FlowFormVersionRecord version,
            FlowFormPublishExpected expected, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> InvalidateAsync(FlowForm entity, FlowFormVersionRecord? currentVersion,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> DeleteDraftsAsync(long[] ids, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> DeleteDraftVersionsAsync(long formId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> HasPublishedReferenceAsync(long formId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> HasInstanceReferenceAsync(long formId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<FlowFormReferenceInfo> GetReferencesAsync(long formId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, int>> CountReferencesAsync(IReadOnlyCollection<long> formIds,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
