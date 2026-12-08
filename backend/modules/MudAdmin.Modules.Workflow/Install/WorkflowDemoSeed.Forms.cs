using System.Globalization;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Install;

// 演示数据分块：内置表单（表单分类 + 表头 + 发布版本 + form-create 结构）。
// 结构与数据同源生成（System.Text.Json 序列化），避免手写 JSON 转义错位；
// 结构必须通过 WorkflowFormRuleValidator.ValidateSchema 的白名单校验。
internal static partial class WorkflowDemoSeed
{
    /// <summary>演示内置表单的写入计划（表头/发布版本/结构/演示数据一次带全）。</summary>
    private sealed record DemoFormPlan(long Id, string Code, string Name, long CategoryId, long VersionId,
        string Schema, string DataJson);

    /// <summary>
    /// 写入表单分类与内置表单；返回"流程可以安全绑定的表单 id 集合"。
    /// 表单编码已被非演示数据占用时跳过该表单（不改用户数据，依赖表单的示例流程也随之跳过）。
    /// </summary>
    private static async Task<(WorkflowDemoTouch Touch, IReadOnlySet<long> FormIds)> SeedFormsAsync(
        ISeedDataAccess seed, DateTime now, CancellationToken cancellationToken)
    {
        var categoryIds = new[] { ExpenseFormCategoryId, PurchaseFormCategoryId };
        var touch = await EnsureLogicalAsync<FlowFormCategory>(seed,
            category => categoryIds.Contains(category.CategoryId), BuildFormCategories(now),
            category => category.CategoryId, now, cancellationToken);

        var formIds = new HashSet<long>();
        foreach (var plan in BuildFormPlans(now))
        {
            var outcome = await EnsureFormAsync(seed, plan, now, cancellationToken);
            if (outcome is null)
            {
                continue;
            }
            touch += outcome.Value;
            formIds.Add(plan.Id);
        }
        return (touch, formIds);
    }

    private static async Task<WorkflowDemoTouch?> EnsureFormAsync(ISeedDataAccess seed, DemoFormPlan plan,
        DateTime now, CancellationToken cancellationToken)
    {
        var found = await seed.QueryAsync<FlowForm>(form => form.Id == plan.Id, includeDeleted: true,
            ct: cancellationToken);
        var existing = found.Count > 0 ? found[0] : null;
        if (existing is null)
        {
            // 固定主键不存在但编码已被占用：说明用户自建了同编码表单，保留用户数据并跳过演示表单
            var sameCode = await seed.QueryAsync<FlowForm>(form => form.FormCode == plan.Code,
                includeDeleted: true, ct: cancellationToken);
            if (sameCode.Count > 0)
            {
                return null;
            }
        }

        var touch = WorkflowDemoTouch.Empty;
        if (existing is null)
        {
            await seed.InsertAsync([BuildForm(plan, now)], cancellationToken);
            touch += new WorkflowDemoTouch(1, 0);
        }
        else if (existing.DelFlag != "0")
        {
            await seed.UpdateAsync<FlowForm>(form => form.Id == plan.Id,
                update => update.Set(form => form.DelFlag, "0").Set(form => form.UpdateTime, now),
                includeDeleted: true, ct: cancellationToken);
            touch += new WorkflowDemoTouch(0, 1);
        }

        // 版本行没有逻辑删除列：只补缺失的发布版本，已存在则视为用户已处理，不覆盖结构
        var versionIds = new[] { plan.VersionId };
        touch += await InsertMissingAsync<FlowFormVersionRecord>(seed,
            version => versionIds.Contains(version.Id), [BuildFormVersion(plan, now)],
            version => version.Id, cancellationToken);
        return touch;
    }

    private static FlowForm BuildForm(DemoFormPlan plan, DateTime now) => new()
    {
        Id = plan.Id,
        FormCode = plan.Code,
        FormName = plan.Name,
        IsPublish = WorkflowPublishStatus.Published,
        FormType = FlowForm.TypeInternal,
        CategoryId = plan.CategoryId,
        CurrentVersionId = plan.VersionId,
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = now
    };

    private static FlowFormVersionRecord BuildFormVersion(DemoFormPlan plan, DateTime now) => new()
    {
        Id = plan.VersionId,
        FormId = plan.Id,
        Version = 1,
        FormContent = plan.Schema,
        IsPublish = WorkflowPublishStatus.Published,
        ChangeLog = "演示内置表单：安装演示数据时写入的初始版本",
        PublishedAt = now,
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = now
    };

    private static List<FlowFormCategory> BuildFormCategories(DateTime now) =>
    [
        FormCategory(ExpenseFormCategoryId, "费用报销", 1, now),
        FormCategory(PurchaseFormCategoryId, "采购申请", 2, now)
    ];

    private static FlowFormCategory FormCategory(long id, string name, int order, DateTime now)
    {
        var category = FlowFormCategory.Create(FlowFormCategory.RootParentId, null, name, order);
        category.CategoryId = id;
        category.DelFlag = "0";
        category.CreateDept = SeedCreateDept;
        category.CreateBy = SeedCreateBy;
        category.CreateTime = now;
        return category;
    }

    private static List<DemoFormPlan> BuildFormPlans(DateTime now) =>
    [
        new(ExpenseFormId, "demo_expense_claim", "报销申请单（演示）", ExpenseFormCategoryId, ExpenseFormVersionId,
            ExpenseFormSchema(), ExpenseFormDataJson(now)),
        new(PurchaseFormId, "demo_purchase_apply", "采购申请单（演示）", PurchaseFormCategoryId, PurchaseFormVersionId,
            PurchaseFormSchema(), PurchaseFormDataJson(now))
    ];

    /// <summary>报销申请单结构：费用类型 / 金额 / 发生日期 / 事由。</summary>
    private static string ExpenseFormSchema() => SerializeJson(new
    {
        schemaVersion = 1,
        engine = "form-create",
        rule = new object[]
        {
            new
            {
                type = "select", field = "expenseType", title = "费用类型",
                options = new object[]
                {
                    new { label = "交通费", value = "traffic" },
                    new { label = "住宿费", value = "hotel" },
                    new { label = "餐饮费", value = "meal" },
                    new { label = "办公用品", value = "office" }
                },
                props = new { placeholder = "请选择费用类型" },
                validate = new object[] { new { required = true, message = "请选择费用类型" } }
            },
            new
            {
                type = "inputNumber", field = "amount", title = "报销金额（元）",
                props = new { min = 0, precision = 2, placeholder = "请输入报销金额" },
                validate = new object[] { new { required = true, message = "请输入报销金额" } }
            },
            new
            {
                type = "datePicker", field = "expenseDate", title = "费用发生日期",
                props = new { type = "date", valueFormat = "YYYY-MM-DD", placeholder = "请选择费用发生日期" },
                validate = new object[] { new { required = true, message = "请选择费用发生日期" } }
            },
            new
            {
                type = "input", field = "reason", title = "事由说明",
                props = new { type = "textarea", rows = 3, placeholder = "请简要说明费用用途" },
                validate = new object[] { new { required = true, message = "请填写事由说明" } }
            }
        }
    });

    /// <summary>报销单演示数据（与结构字段一一对应，可直接通过 ValidateData）。</summary>
    internal static string ExpenseFormDataJson(DateTime now) => SerializeJson(new
    {
        expenseType = "traffic",
        amount = 860.5,
        expenseDate = CalendarDate(now.AddDays(-9)),
        reason = "客户现场支持往返高铁票（演示数据）"
    });

    /// <summary>采购申请单结构：物品名称 / 数量 / 预算 / 期望到货日期 / 备注。</summary>
    private static string PurchaseFormSchema() => SerializeJson(new
    {
        schemaVersion = 1,
        engine = "form-create",
        rule = new object[]
        {
            new
            {
                type = "input", field = "itemName", title = "采购物品",
                props = new { placeholder = "请输入物品名称" },
                validate = new object[] { new { required = true, message = "请填写采购物品" } }
            },
            new
            {
                type = "inputNumber", field = "quantity", title = "数量",
                props = new { min = 1, precision = 0, placeholder = "请输入数量" },
                validate = new object[] { new { required = true, message = "请输入采购数量" } }
            },
            new
            {
                type = "inputNumber", field = "budget", title = "预算金额（元）",
                props = new { min = 0, precision = 2, placeholder = "请输入预算金额" }
            },
            new
            {
                type = "datePicker", field = "expectDate", title = "期望到货日期",
                props = new { type = "date", valueFormat = "YYYY-MM-DD", placeholder = "请选择期望到货日期" }
            },
            new
            {
                type = "input", field = "remark", title = "备注",
                props = new { type = "textarea", rows = 3, placeholder = "补充说明（可选）" }
            }
        }
    });

    /// <summary>采购单演示数据。</summary>
    internal static string PurchaseFormDataJson(DateTime now) => SerializeJson(new
    {
        itemName = "A4 打印纸",
        quantity = 20,
        budget = 1600,
        expectDate = CalendarDate(now.AddDays(12)),
        remark = "行政办公耗材补充（演示数据）"
    });

    /// <summary>表单里的日期按 yyyy-MM-dd 落库（与 datePicker 的 valueFormat 一致）。</summary>
    private static string CalendarDate(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
