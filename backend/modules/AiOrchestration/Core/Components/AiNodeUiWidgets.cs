namespace MudAdmin.Modules.AiOrchestration.Components;

/// <summary>节点参数面板控件类型闭集（x-ui.widget），前端 TS 联合类型与此一一对应。</summary>
public static class AiNodeUiWidgets
{
    public const string Select = "select";
    public const string RadioGroup = "radio-group";
    public const string ModelSelect = "model-select";
    public const string ToolSelect = "tool-select";
    public const string SubAgentSelect = "sub-agent-select";
    public const string McpSelect = "mcp-select";
    public const string KnowledgeSelect = "knowledge-select";
    public const string VariableTextarea = "variable-textarea";
    public const string CodeTextarea = "code-textarea";
    public const string InputMapEditor = "input-map-editor";
    public const string JsonSchemaEditor = "json-schema-editor";
    public const string JsonText = "json-text";
    public const string FormFieldSelect = "form-field-select";
    public const string AssignmentsEditor = "assignments-editor";
    public const string RetryPolicy = "retry-policy";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Select, RadioGroup, ModelSelect, ToolSelect, SubAgentSelect, McpSelect, KnowledgeSelect,
        VariableTextarea, CodeTextarea, InputMapEditor, JsonSchemaEditor, JsonText,
        FormFieldSelect, AssignmentsEditor, RetryPolicy
    };

    public static readonly IReadOnlySet<string> Groups = new HashSet<string>(StringComparer.Ordinal)
    {
        "basic", "sampling", "io", "retry"
    };
}
