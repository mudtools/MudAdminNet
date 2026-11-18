namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程 SpEL 表达式定义聚合（flow_spel，对应源 FlowSpel / FlwSpelServiceImpl）。
/// 领域规则：预览表达式必填、状态必填、各文本字段不超过 255；表达式全局唯一（唯一性由用例按仓储校验）。
/// </summary>
public class FlowSpel : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>表达式及相关文本字段长度上限（对应表 varchar(255)）</summary>
    public const int MAX_TEXT_LENGTH = 255;

    /// <summary>状态：正常</summary>
    public const string STATUS_NORMAL = "0";

    /// <summary>状态：停用</summary>
    public const string STATUS_DISABLE = "1";

    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>组件名称（SpEL 规则组件 bean 名）</summary>
    public string? ComponentName { get; set; }

    /// <summary>方法名</summary>
    public string? MethodName { get; set; }

    /// <summary>参数</summary>
    public string? MethodParams { get; set; }

    /// <summary>预览spel表达式</summary>
    public string ViewSpel { get; set; } = string.Empty;

    /// <summary>状态（0正常 1停用）</summary>
    public string Status { get; set; } = STATUS_NORMAL;

    /// <summary>备注（办理人描述，前端按该字段展示）</summary>
    public string? Remark { get; set; }

    /// <summary>新增表达式（对应源 insertByBo）</summary>
    public static FlowSpel Create(string? componentName, string? methodName, string? methodParams,
        string? viewSpel, string? status, string? remark)
    {
        Validate(viewSpel, status, componentName, methodName, methodParams, remark);

        return new FlowSpel
        {
            ComponentName = componentName,
            MethodName = methodName,
            MethodParams = methodParams,
            ViewSpel = viewSpel!,
            Status = status!,
            Remark = remark
        };
    }

    /// <summary>修改表达式（对应源 updateByBo）</summary>
    public void UpdateDetails(string? componentName, string? methodName, string? methodParams,
        string? viewSpel, string? status, string? remark)
    {
        Validate(viewSpel, status, componentName, methodName, methodParams, remark);

        ComponentName = componentName;
        MethodName = methodName;
        MethodParams = methodParams;
        ViewSpel = viewSpel!;
        Status = status!;
        Remark = remark;
    }

    private static void Validate(string? viewSpel, string? status, string? componentName, string? methodName,
        string? methodParams, string? remark)
    {
        if (string.IsNullOrWhiteSpace(viewSpel))
        {
            throw new DomainException("预览spel值不能为空");
        }
        if (string.IsNullOrWhiteSpace(status))
        {
            throw new DomainException("状态（0正常 1停用）不能为空");
        }

        if (viewSpel.Length > MAX_TEXT_LENGTH
            || componentName is { Length: > MAX_TEXT_LENGTH }
            || methodName is { Length: > MAX_TEXT_LENGTH }
            || methodParams is { Length: > MAX_TEXT_LENGTH }
            || remark is { Length: > MAX_TEXT_LENGTH })
        {
            throw new DomainException($"表达式字段长度不能超过 {MAX_TEXT_LENGTH} 个字符");
        }
    }
}
