namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>
/// 自动化动作（node.ext.AutomationEnum 的 JSON 数组元素）。
/// 只支持 http / variable / message 三类，不引入脚本引擎。
/// </summary>
public class WorkflowAutomationAction
{
    /// <summary>动作类型（http / variable / message）</summary>
    public string? Type { get; set; }

    /// <summary>HTTP 方法（GET/POST/PUT/DELETE，type=http 时有效）</summary>
    public string? Method { get; set; }

    /// <summary>HTTP 地址（type=http 时与 ConnectorCode 二选一；连接器模式下作为相对路径/完整 https 地址）</summary>
    public string? Url { get; set; }

    /// <summary>连接器编码（type=http 时可选：复用连接器的地址/凭据/Header/重试配置）</summary>
    public string? ConnectorCode { get; set; }

    /// <summary>HTTP 请求头</summary>
    public Dictionary<string, string>? Headers { get; set; }

    /// <summary>HTTP 请求体</summary>
    public string? Body { get; set; }

    /// <summary>变量键（type=variable 时必填）</summary>
    public string? Key { get; set; }

    /// <summary>变量值（type=variable 时有效）</summary>
    public string? Value { get; set; }

    /// <summary>接收人 id 串，逗号分隔（type=message 时有效）</summary>
    public string? UserIds { get; set; }

    /// <summary>消息内容（type=message 时必填）</summary>
    public string? Content { get; set; }
}

/// <summary>设计态模拟运行结果</summary>
public class WorkflowSimulationVo
{
    /// <summary>模拟是否走通</summary>
    public bool Success { get; set; }

    /// <summary>失败原因（成功为 null）</summary>
    public string? Message { get; set; }

    /// <summary>推演步骤</summary>
    public List<WorkflowSimulationStepVo> Steps { get; set; } = [];
}

/// <summary>模拟运行步骤</summary>
public class WorkflowSimulationStepVo
{
    /// <summary>节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>节点种类（approval / cc / recipient / automation）</summary>
    public string? NodeKind { get; set; }

    /// <summary>动作（apply / approve / cc / automation / branch / end）</summary>
    public string? Action { get; set; }

    /// <summary>命中条件原文（分支步骤有效）</summary>
    public string? Condition { get; set; }

    /// <summary>解析到的办理人/抄送人</summary>
    public List<WorkflowSimulationUserVo> Approvers { get; set; } = [];

    /// <summary>非阻断提示（办理人解析失败、未知节点种类等）</summary>
    public string? Warning { get; set; }
}

/// <summary>模拟运行用户</summary>
public class WorkflowSimulationUserVo
{
    /// <summary>用户 id</summary>
    public long UserId { get; set; }

    /// <summary>昵称</summary>
    public string? NickName { get; set; }
}

/// <summary>模拟运行入参</summary>
public class WorkflowSimulationBo
{
    /// <summary>流程变量（覆盖实例变量的临时值，仅用于推演）</summary>
    public Dictionary<string, object?>? Variables { get; set; }
}
