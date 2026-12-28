using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;

using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Install;

/// <summary>演示种子写入统计（只用于回报文案，不参与幂等判断）。</summary>
internal readonly record struct WorkflowDemoTouch(int Inserted, int Revived)
{
    /// <summary>无变更</summary>
    public static WorkflowDemoTouch Empty => new(0, 0);

    /// <summary>本次实际写入的行数（新增 + 恢复）</summary>
    public int Total => Inserted + Revived;

    public static WorkflowDemoTouch operator +(WorkflowDemoTouch left, WorkflowDemoTouch right)
        => new(left.Inserted + right.Inserted, left.Revived + right.Revived);
}

/// <summary>
/// 工作流演示数据包：示例流程（请假 / 费用报销 / 采购申请）、示例内置表单与单据、
/// 已办轨迹与抄送、触发器与连接器。
/// 只由 <c>DemoDataSeeder</c>（安装勾选演示 / 管理端手工导入）调用，运行期自动补种永不写入；
/// 固定主键 + 逐表补齐，被逻辑删除的演示行在显式导入时恢复，用户自建的同编码数据一律保留不动。
/// </summary>
internal static partial class WorkflowDemoSeed
{
    /// <summary>演示数据默认归属操作人：超管（定义/表单/轨迹等治理数据的审计主体）。</summary>
    private const long SeedCreateBy = SystemConstants.SuperAdminUserId;

    /// <summary>
    /// 示例流程实例发起人：公网演示共享账号。演示号以 DataScope=4（本部门及以下）访问，
    /// 参与人守卫非超管只放行"本人发起/办理/抄送"的实例，故实例 create_by 必须指向演示号才可见。
    /// 定义/表单/历史轨迹等治理数据仍归超管。
    /// </summary>
    private const long DemoInitiator = SystemConstants.DemoAccountUserId;

    /// <summary>演示数据统一归属部门（与示例流程一致）。</summary>
    private const long SeedCreateDept = 1761000000000000103L;

    /// <summary>演示数据主键基线：模块自有演示行统一落在演示专用段内，偏移沿用旧演示编码的相对值。</summary>
    private const long DemoSeedIdBase = 1761900000000001000L;

    // 流程分类（常驻安装种子中的分类行）

    /// <summary>假勤管理（请假流程分类，对应常驻分类 17623…1001）</summary>
    internal const string LeaveCategoryId = "1762300000000001001";

    /// <summary>财务管理/报销（对应常驻分类 17623…1011）</summary>
    private const string ExpenseCategoryId = "1762300000000001011";

    /// <summary>财务管理/采购（对应常驻分类 17623…1012）</summary>
    private const string PurchaseCategoryId = "1762300000000001012";

    // 演示流程定义

    /// <summary>请假示例流程</summary>
    internal const long LeaveDefinitionId = DemoSeedIdBase + 1L;

    /// <summary>费用报销示例流程</summary>
    internal const long ExpenseDefinitionId = DemoSeedIdBase + 2L;

    /// <summary>采购申请示例流程</summary>
    internal const long PurchaseDefinitionId = DemoSeedIdBase + 3L;

    internal const string LeaveFlowCode = "demo_leave";
    internal const string ExpenseFlowCode = "demo_expense";
    internal const string PurchaseFlowCode = "demo_purchase";

    // 演示内置表单

    /// <summary>报销申请单（表头）</summary>
    internal const long ExpenseFormId = DemoSeedIdBase + 801L;

    /// <summary>报销申请单发布版本</summary>
    internal const long ExpenseFormVersionId = DemoSeedIdBase + 811L;

    /// <summary>采购申请单（表头）</summary>
    internal const long PurchaseFormId = DemoSeedIdBase + 802L;

    /// <summary>采购申请单发布版本</summary>
    internal const long PurchaseFormVersionId = DemoSeedIdBase + 812L;

    /// <summary>表单分类：费用报销（演示行，随演示数据写入）</summary>
    internal const long ExpenseFormCategoryId = DemoSeedIdBase + 200L;

    /// <summary>表单分类：采购申请（演示行，随演示数据写入）</summary>
    internal const long PurchaseFormCategoryId = DemoSeedIdBase + 201L;

    /// <summary>请假流程的业务表单路由（业务端隐藏静态路由，与前端 flowComponentsMap 同一字符串）。</summary>
    internal const string LeaveFormRoute = "/workflow/leave/start";

    /// <summary>
    /// 导入演示数据：表单 → 流程 → 运行期单据 → 集成配置。
    /// 顺序不可颠倒：流程节点绑定的是精确表单版本，触发器绑定的是流程定义。
    /// </summary>
    internal static Task<string> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
        => SeedCoreAsync(seed, DateTime.UtcNow, cancellationToken);

    private static async Task<string> SeedCoreAsync(ISeedDataAccess seed, DateTime now,
        CancellationToken cancellationToken)
    {
        var (formTouch, availableFormIds) = await SeedFormsAsync(seed, now, cancellationToken);
        var (flowTouch, definitionIds) = await SeedFlowsAsync(seed, now, availableFormIds, cancellationToken);
        var runtimeTouch = await SeedRuntimeAsync(seed, now, definitionIds, cancellationToken);
        var integrationTouch = await SeedIntegrationAsync(seed, now, definitionIds, cancellationToken);

        var touch = formTouch + flowTouch + runtimeTouch + integrationTouch;
        return touch.Total == 0
            ? "工作流演示数据已存在"
            : $"工作流演示数据已就绪（新增 {touch.Inserted} 条、恢复 {touch.Revived} 条）";
    }

    /// <summary>
    /// 按固定主键幂等补齐带逻辑删除的表：已存在但被逻辑删除的演示行恢复 flag，缺失的行才插入。
    /// <paramref name="inIds"/> 由调用方按本组演示主键收口，避免误伤用户数据。
    /// </summary>
    private static async Task<WorkflowDemoTouch> EnsureLogicalAsync<TEntity>(ISeedDataAccess seed,
        Expression<Func<TEntity, bool>> inIds, IReadOnlyList<TEntity> rows, Func<TEntity, long> key, DateTime now,
        CancellationToken cancellationToken) where TEntity : LogicalDeleteEntity
    {
        var existing = await seed.QueryAsync(inIds, includeDeleted: true, ct: cancellationToken);
        var existingIds = existing.Select(key).ToHashSet();
        var revived = existing.Count(row => row.DelFlag != "0");
        if (revived > 0)
        {
            await seed.UpdateAsync<TEntity>(inIds,
                update => update.Set(row => row.DelFlag, "0").Set(row => row.UpdateTime, now),
                includeDeleted: true, ct: cancellationToken);
        }

        var missing = rows.Where(row => !existingIds.Contains(key(row))).ToList();
        if (missing.Count > 0)
        {
            await seed.InsertAsync(missing, cancellationToken);
        }
        return new WorkflowDemoTouch(missing.Count, revived);
    }

    /// <summary>按固定主键幂等补齐没有逻辑删除列的表（表单版本、示例业务表）。</summary>
    private static async Task<WorkflowDemoTouch> InsertMissingAsync<TEntity>(ISeedDataAccess seed,
        Expression<Func<TEntity, bool>> inIds, IReadOnlyList<TEntity> rows, Func<TEntity, long> key,
        CancellationToken cancellationToken) where TEntity : class
    {
        var existingIds = (await seed.QueryAsync(inIds, ct: cancellationToken)).Select(key).ToHashSet();
        var missing = rows.Where(row => !existingIds.Contains(key(row))).ToList();
        if (missing.Count > 0)
        {
            await seed.InsertAsync(missing, cancellationToken);
        }
        return new WorkflowDemoTouch(missing.Count, 0);
    }

    /// <summary>示例流程默认对全部用户开放发起（与安装向导的"装完即可跑"体验一致）。</summary>
    private static async Task<WorkflowDemoTouch> EnsureStartGrantAsync(ISeedDataAccess seed, long definitionId,
        DateTime now, CancellationToken cancellationToken)
    {
        var hasStartScope = await seed.AnyAsync<ResourceGrant>(
            scope => scope.ResourceType == WorkflowResourceAccess.DefinitionType
                     && scope.ResourceId == definitionId,
            cancellationToken);
        if (hasStartScope)
        {
            return WorkflowDemoTouch.Empty;
        }

        await seed.InsertAsync([
            new ResourceGrant
            {
                // 授权表主键非自增，必须显式取不冲突的演示段（基线 +900 起，与流程/表单主键错开）
                Id = GrantId(definitionId),
                ResourceType = WorkflowResourceAccess.DefinitionType,
                ResourceId = definitionId,
                SubjectType = ResourceGrantSubjects.Everyone,
                SubjectId = 0,
                Actions = WorkflowResourceAccess.StartBit,
                CreateDept = SeedCreateDept,
                CreateBy = SeedCreateBy,
                CreateTime = now
            }
        ], cancellationToken);
        return new WorkflowDemoTouch(1, 0);
    }

    /// <summary>演示授权行的固定主键：演示段基线 +900 起，按示例流程定义顺序递增。</summary>
    private static long GrantId(long definitionId) => DemoSeedIdBase + 900L + definitionId - LeaveDefinitionId + 1;

    /// <summary>序列化演示 JSON（表单结构/数据、流程变量统一走同一入口，走统一 camelCase 口径）。</summary>
    private static string SerializeJson(object value) => JsonSerializer.Serialize(value, JsonDefaults.Web);

    /// <summary>拼装"发起人 + 表单数据"的流程变量串（键名与引擎写入口径一致）。</summary>
    private static string MergeFormDataVariable(long initiator, string formDataJson)
        => "{\"initiator\":" + initiator.ToString(CultureInfo.InvariantCulture)
           + ",\"formData\":" + formDataJson + "}";
}
