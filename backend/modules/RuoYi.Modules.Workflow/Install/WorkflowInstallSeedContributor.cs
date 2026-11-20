using FreeSql;

using RuoYi.Infrastructure.Install;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Modules.Workflow.Install;

/// <summary>
/// 工作流安装种子：流程分类、SpEL 表达式与请假示例流程。
/// 分类/表达式 ID 与源端 ry_workflow.sql 完全一致；示例流程补齐源端手工导入的 demo_leave，
/// 保证安装完成即可在「请假申请」与「流程定义」中看到可运行的流程。
/// </summary>
public sealed class WorkflowInstallSeedContributor : IInstallSeedContributor
{
    public string ModuleName => "Workflow";

    private const long DemoDefinitionId = 900001L;
    private const string DemoFlowCode = "demo_leave";
    private const string LeaveCategoryId = "1762300000000000101";
    private const string ManagerExt =
        "[{\"code\":\"ButtonPermissionEnum\",\"value\":\"back,copy,file,termination,pop,trust,transfer,addSign,subSign\"},{\"code\":\"VariablesEnum\",\"value\":\"leaveDays,leaveType\"}]";

    public async Task<string?> SeedAsync(IFreeSql fsql, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var createBy = SystemConstants.SUPER_ADMIN_USER_ID;
        var createDept = 1761000000000000103L;

        var categories = BuildCategories(now, createBy, createDept);
        var categoryIds = categories.Select(c => c.CategoryId).ToArray();
        var existingCategoryIds = await fsql.Select<FlowCategory>()
            .Where(c => categoryIds.Contains(c.CategoryId))
            .ToListAsync(c => c.CategoryId, cancellationToken);
        var newCategories = categories.Where(c => !existingCategoryIds.Contains(c.CategoryId)).ToList();
        if (newCategories.Count > 0)
        {
            await fsql.Insert(newCategories).ExecuteAffrowsAsync(cancellationToken);
        }

        var spels = BuildSpels(now, createBy, createDept);
        var spelIds = spels.Select(s => s.Id).ToArray();
        var existingSpelIds = await fsql.Select<FlowSpel>()
            .Where(s => spelIds.Contains(s.Id))
            .ToListAsync(s => s.Id, cancellationToken);
        var newSpels = spels.Where(s => !existingSpelIds.Contains(s.Id)).ToList();
        if (newSpels.Count > 0)
        {
            await fsql.Insert(newSpels).ExecuteAffrowsAsync(cancellationToken);
        }

        var flowMessage = await SeedDemoFlowAsync(fsql, now, createBy, createDept, cancellationToken);

        return $"工作流种子 {newCategories.Count} 个分类、{newSpels.Count} 个表达式、{flowMessage}";
    }

    private static List<FlowCategory> BuildCategories(DateTime now, long createBy, long createDept) =>
    [
        Category(1762300000000000100L, 0, "0", "OA审批", 0, now, createBy, createDept),
        Category(1762300000000000101L, 1762300000000000100L, "0,1762300000000000100", "假勤管理", 0, now, createBy, createDept),
        Category(1762300000000000102L, 1762300000000000100L, "0,1762300000000000100", "人事管理", 1, now, createBy, createDept),
        Category(1762300000000000103L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "请假", 0, now, createBy, createDept),
        Category(1762300000000000104L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "出差", 1, now, createBy, createDept),
        Category(1762300000000000105L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "加班", 2, now, createBy, createDept),
        Category(1762300000000000106L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "换班", 3, now, createBy, createDept),
        Category(1762300000000000107L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "外出", 4, now, createBy, createDept),
        Category(1762300000000000108L, 1762300000000000102L, "0,1762300000000000100,1762300000000000102", "转正", 1, now, createBy, createDept),
        Category(1762300000000000109L, 1762300000000000102L, "0,1762300000000000100,1762300000000000102", "离职", 2, now, createBy, createDept)
    ];

    private static FlowCategory Category(long id, long parentId, string ancestors, string name, int order,
        DateTime now, long createBy, long createDept) => new()
    {
        CategoryId = id,
        ParentId = parentId,
        Ancestors = ancestors,
        CategoryName = name,
        OrderNum = order,
        DelFlag = "0",
        CreateDept = createDept,
        CreateBy = createBy,
        CreateTime = now
    };

    private static List<FlowSpel> BuildSpels(DateTime now, long createBy, long createDept) =>
    [
        new()
        {
            Id = 1762400000000000001L,
            ComponentName = "spelRuleComponent",
            MethodName = "selectDeptLeaderById",
            MethodParams = "initiatorDeptId",
            ViewSpel = "#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}",
            Remark = "根据部门id获取部门负责人",
            Status = FlowSpel.STATUS_NORMAL,
            DelFlag = "0",
            CreateDept = createDept,
            CreateBy = createBy,
            CreateTime = now
        },
        new()
        {
            Id = 1762400000000000002L,
            ComponentName = null,
            MethodName = null,
            MethodParams = "initiator",
            ViewSpel = "${initiator}",
            Remark = "流程发起人",
            Status = FlowSpel.STATUS_NORMAL,
            DelFlag = "0",
            CreateDept = createDept,
            CreateBy = createBy,
            CreateTime = now
        }
    ];

    /// <summary>
    /// 写入请假示例流程：定义、节点、跳转按固定 ID 分别幂等补齐，
    /// 避免安装中断后重跑时出现"定义已存在但节点/跳转缺失"导致流程不可用。
    /// 若 demo_leave 已由用户自行创建（ID 与本种子不一致），保留用户数据不做改动。
    /// </summary>
    private static async Task<string> SeedDemoFlowAsync(IFreeSql fsql, DateTime now, long createBy, long createDept,
        CancellationToken cancellationToken)
    {
        var definitions = await fsql.Select<FlowDefinition>()
            .Where(d => d.Id == DemoDefinitionId || d.FlowCode == DemoFlowCode)
            .ToListAsync(cancellationToken);
        var definition = definitions.FirstOrDefault(d => d.Id == DemoDefinitionId) ?? definitions.FirstOrDefault();
        var definitionCreated = definition is null;
        if (definition is null)
        {
            definition = new FlowDefinition
            {
                Id = DemoDefinitionId,
                FlowCode = DemoFlowCode,
                FlowName = "请假流程",
                ModelValue = "CLASSICS",
                Category = LeaveCategoryId,
                Version = WorkflowConstants.INITIAL_VERSION,
                IsPublish = WorkflowPublishStatus.PUBLISHED,
                FormCustom = "N",
                FormPath = "/workflow/leaveEdit/index",
                ActivityStatus = WorkflowActivityStatus.ACTIVE,
                DelFlag = "0",
                CreateDept = createDept,
                CreateBy = createBy,
                CreateTime = now
            };
            await fsql.Insert(definition).ExecuteAffrowsAsync(cancellationToken);
        }
        else if (definition.Id != DemoDefinitionId)
        {
            return "请假示例流程已存在（编码 demo_leave，保留现有定义）";
        }

        var nodes = BuildDemoNodes(definition.Id, now, createBy, createDept);
        var nodeIds = nodes.Select(n => n.Id).ToArray();
        var existingNodeIds = await fsql.Select<FlowNode>()
            .Where(n => nodeIds.Contains(n.Id))
            .ToListAsync(n => n.Id, cancellationToken);
        var newNodes = nodes.Where(n => !existingNodeIds.Contains(n.Id)).ToList();
        if (newNodes.Count > 0)
        {
            await fsql.Insert(newNodes).ExecuteAffrowsAsync(cancellationToken);
        }

        var skips = BuildDemoSkips(definition.Id, now, createBy, createDept);
        var skipIds = skips.Select(s => s.Id).ToArray();
        var existingSkipIds = await fsql.Select<FlowSkip>()
            .Where(s => skipIds.Contains(s.Id))
            .ToListAsync(s => s.Id, cancellationToken);
        var newSkips = skips.Where(s => !existingSkipIds.Contains(s.Id)).ToList();
        if (newSkips.Count > 0)
        {
            await fsql.Insert(newSkips).ExecuteAffrowsAsync(cancellationToken);
        }

        if (definitionCreated)
        {
            return "请假示例流程已创建";
        }
        return newNodes.Count > 0 || newSkips.Count > 0
            ? $"请假示例流程已补齐 {newNodes.Count} 个节点、{newSkips.Count} 条跳转"
            : "请假示例流程已存在";
    }

    private static List<FlowNode> BuildDemoNodes(long definitionId, DateTime now, long createBy, long createDept) =>
    [
        Node(900011L, WorkflowNodeType.START, definitionId, "start", "开始", "150,200|150,200|0,0|0,0", "0", now, createBy, createDept,
            nodeRatio: "0"),
        Node(900012L, WorkflowNodeType.BETWEEN, definitionId, "apply", "请假申请", "300,200|300,200|0,0|0,0", "0", now, createBy, createDept,
            permissionFlag: "${" + WorkflowConstants.INITIATOR + "}", nodeRatio: "0", formPath: "/workflow/leaveEdit/index"),
        Node(900013L, WorkflowNodeType.BETWEEN, definitionId, "manager", "部门主管审批", "450,200|450,200|0,0|0,0", "0", now, createBy, createDept,
            permissionFlag: $"role:{SystemConstants.SUPER_ADMIN_ROLE_ID}", nodeRatio: "100", ext: ManagerExt),
        Node(900014L, WorkflowNodeType.END, definitionId, "end", "结束", "600,200|600,200|0,0|0,0", "0", now, createBy, createDept,
            nodeRatio: "0")
    ];

    private static List<FlowSkip> BuildDemoSkips(long definitionId, DateTime now, long createBy, long createDept) =>
    [
        Skip(900021L, definitionId, "start", WorkflowNodeType.START, "apply", WorkflowNodeType.BETWEEN,
            WorkflowSkipType.PASS, "开始→申请人", "220,200|220,200|0,0|0,0", now, createBy, createDept),
        Skip(900022L, definitionId, "apply", WorkflowNodeType.BETWEEN, "manager", WorkflowNodeType.BETWEEN,
            WorkflowSkipType.PASS, "提交审批", "370,200|370,200|0,0|0,0", now, createBy, createDept),
        Skip(900023L, definitionId, "manager", WorkflowNodeType.BETWEEN, "apply", WorkflowNodeType.BETWEEN,
            WorkflowSkipType.REJECT, "驳回申请人", "450,260|450,260|0,0|0,0", now, createBy, createDept),
        Skip(900024L, definitionId, "manager", WorkflowNodeType.BETWEEN, "end", WorkflowNodeType.END,
            WorkflowSkipType.PASS, "审批通过", "520,200|520,200|0,0|0,0", now, createBy, createDept)
    ];

    private static FlowNode Node(long id, int nodeType, long definitionId, string code, string name,
        string coordinate, string delFlag, DateTime now, long createBy, long createDept,
        string? permissionFlag = null, string? nodeRatio = null, string? formPath = null, string? ext = null) => new()
    {
        Id = id,
        NodeType = nodeType,
        DefinitionId = definitionId,
        NodeCode = code,
        NodeName = name,
        PermissionFlag = permissionFlag,
        NodeRatio = nodeRatio,
        Coordinate = coordinate,
        FormCustom = formPath is null ? null : "N",
        FormPath = formPath,
        Ext = ext,
        DelFlag = delFlag,
        CreateDept = createDept,
        CreateBy = createBy,
        CreateTime = now
    };

    private static FlowSkip Skip(long id, long definitionId, string nowCode, int nowType, string nextCode, int nextType,
        string skipType, string skipName, string coordinate, DateTime now, long createBy, long createDept) => new()
    {
        Id = id,
        DefinitionId = definitionId,
        NowNodeCode = nowCode,
        NowNodeType = nowType,
        NextNodeCode = nextCode,
        NextNodeType = nextType,
        SkipType = skipType,
        SkipName = skipName,
        Coordinate = coordinate,
        DelFlag = "0",
        CreateDept = createDept,
        CreateBy = createBy,
        CreateTime = now
    };
}
