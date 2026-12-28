using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiOrchestration.Components;

/// <summary>
/// 默认组件注册表：内置节点（Begin/LLM/Agent/Retrieval/Tool/Code/Condition/Switch/Categorize/Scored/
/// Loop/Parallel/Variable/Message/UserFillUp/Approval）。
/// 描述符是前端调色板、参数表单与编译参数校验的唯一事实来源；新增节点类型只需在此登记。
/// </summary>
public sealed class AiNodeComponentRegistry : IAiNodeComponentRegistry
{
    private readonly IReadOnlyDictionary<string, AiNodeComponentDescriptor> _descriptors;

    public AiNodeComponentRegistry()
    {
        var items = new AiNodeComponentDescriptor[]
        {
            Descriptor(AiNodeTypes.Begin, "开始", "基础", "入口节点：注入用户提问、附件与用户上下文，每个图必须有且仅有一个。",
                """
                {"type":"object","additionalProperties":false,"properties":{
                  "displayName":{"type":"string","maxLength":64},
                  "outputAs":{"type":"string","enum":["text","json"]}
                }}
                """, [], false, "context"),

            Descriptor(AiNodeTypes.Llm, "大模型", "模型", "单次模型调用：支持采样、推理档位与可选结构化 JSON 输出（解析失败按有界次数修复重试）。",
                """
                {"type":"object","additionalProperties":false,"required":["modelKey","systemInstruction"],"properties":{
                  "modelKey":{"type":"string","minLength":1,"maxLength":100},
                  "systemInstruction":{"type":"string","maxLength":20000},
                  "userTemplate":{"type":"string","maxLength":20000},
                  "historyWindow":{"type":"integer","minimum":0,"maximum":50},
                  "temperature":{"type":"number","minimum":0,"maximum":2},
                  "topP":{"type":"number","minimum":0,"maximum":1},
                  "maxOutputTokens":{"type":"integer","minimum":1,"maximum":100000},
                  "reasoningEffort":{"type":"string","enum":["none","low","medium","high","extra_high"]},
                  "reasoningOutput":{"type":"string","enum":["none","summary","full"]},
                  "structuredOutput":{"type":"object","additionalProperties":true},
                  "inputMap":{"type":"object","additionalProperties":{"type":"string"}},
                  "visualAttachments":{"type":"boolean"},
                  "retryPolicy":{"type":"object","additionalProperties":false,"required":["maxAttempts"],"properties":{"maxAttempts":{"type":"integer","minimum":1,"maximum":5},"initialDelayMs":{"type":"integer","minimum":0,"maximum":5000},"backoffFactor":{"type":"number","minimum":1,"maximum":4},"retryOn":{"type":"array","items":{"type":"string","enum":["NODE_TIMEOUT","NODE_FAILED"]}}}}
                }}
                """, ["text"], true, "text"),

            Descriptor(AiNodeTypes.Agent, "智能体", "模型", "多轮 ReAct 智能体：每次节点执行新建独立会话，复用工具/子智能体/MCP 能力与既有单 Agent 链路。",
                """
                {"type":"object","additionalProperties":false,"required":["modelKey","systemInstruction"],"properties":{
                  "modelKey":{"type":"string","minLength":1,"maxLength":100},
                  "systemInstruction":{"type":"string","maxLength":20000},
                  "userTemplate":{"type":"string","maxLength":20000},
                  "toolNames":{"type":"array","items":{"type":"string"},"maxItems":64},
                  "subAgentIds":{"type":"array","items":{"type":"integer"},"maxItems":16},
                  "mcpServerIds":{"type":"array","items":{"type":"integer"},"maxItems":16},
                  "maxTurns":{"type":"integer","minimum":1,"maximum":100},
                  "allowWriteTools":{"type":"boolean"},
                  "historyWindow":{"type":"integer","minimum":0,"maximum":50},
                  "temperature":{"type":"number","minimum":0,"maximum":2},
                  "topP":{"type":"number","minimum":0,"maximum":1},
                  "maxOutputTokens":{"type":"integer","minimum":1,"maximum":100000},
                  "reasoningEffort":{"type":"string","enum":["none","low","medium","high","extra_high"]},
                  "reasoningOutput":{"type":"string","enum":["none","summary","full"]},
                  "inputMap":{"type":"object","additionalProperties":{"type":"string"}},
                  "retryPolicy":{"type":"object","additionalProperties":false,"required":["maxAttempts"],"properties":{"maxAttempts":{"type":"integer","minimum":1,"maximum":5},"initialDelayMs":{"type":"integer","minimum":0,"maximum":5000},"backoffFactor":{"type":"number","minimum":1,"maximum":4},"retryOn":{"type":"array","items":{"type":"string","enum":["NODE_TIMEOUT","NODE_FAILED"]}}}}
                }}
                """, ["agent"], true, "text"),

            Descriptor(AiNodeTypes.Retrieval, "知识检索", "知识", "复用既有混合检索管线：多路召回、重排与引用装配，结果作为下游节点输入。",
                """
                {"type":"object","additionalProperties":false,"required":["knowledgeIds"],"properties":{
                  "knowledgeIds":{"type":"array","items":{"type":"integer"},"minItems":1,"maxItems":16},
                  "queryTemplate":{"type":"string","maxLength":20000},
                  "topK":{"type":"integer","minimum":1,"maximum":50},
                  "threshold":{"type":"number","minimum":0,"maximum":1},
                  "rerankModelKey":{"type":"string","maxLength":100},
                  "citationTokenBudget":{"type":"integer","minimum":0,"maximum":1000000},
                  "inputMap":{"type":"object","additionalProperties":{"type":"string"}},
                  "retryPolicy":{"type":"object","additionalProperties":false,"required":["maxAttempts"],"properties":{"maxAttempts":{"type":"integer","minimum":1,"maximum":5},"initialDelayMs":{"type":"integer","minimum":0,"maximum":5000},"backoffFactor":{"type":"number","minimum":1,"maximum":4},"retryOn":{"type":"array","items":{"type":"string","enum":["NODE_TIMEOUT","NODE_FAILED"]}}}}
                }}
                """, [], false, "citations"),

            Descriptor(AiNodeTypes.Tool, "工具调用", "工具", "按工具键直调业务/MCP 工具：经统一授权、护栏与写动作提案，不绕过既有审计。",
                """
                {"type":"object","additionalProperties":false,"required":["toolName"],"properties":{
                  "toolName":{"type":"string","minLength":1,"maxLength":128},
                  "argumentsTemplate":{"type":"string","maxLength":20000},
                  "failFast":{"type":"boolean"},
                  "maskResult":{"type":"boolean"},
                  "inputMap":{"type":"object","additionalProperties":{"type":"string"}}
                }}
                """, ["tools"], false, "text"),

            Descriptor(AiNodeTypes.Code, "代码执行", "工具", "在隔离沙箱中运行 Python/JavaScript 脚本；默认关闭，未启用时编译拒绝。",
                """
                {"type":"object","additionalProperties":false,"required":["lang","script"],"properties":{
                  "lang":{"type":"string","enum":["python","javascript"]},
                  "script":{"type":"string","maxLength":20000},
                  "timeoutSeconds":{"type":"integer","minimum":1,"maximum":300},
                  "maskResult":{"type":"boolean"}
                }}
                """, [], false, "text"),

            Descriptor(AiNodeTypes.Condition, "条件分支", "控制", "分支门：按出边条件顺序求值，首个命中即命中（互斥）；可声明一条无条件默认边。",
                """
                {"type":"object","additionalProperties":false,"properties":{
                  "failOnNoMatch":{"type":"boolean"},
                  "defaultDisplayName":{"type":"string","maxLength":64}
                }}
                """, [], false, "route"),

            Descriptor(AiNodeTypes.Switch, "等值分支", "控制", "等值门：渲染 source 与各出边 eq 字面值比对，按声明顺序首个命中互斥；支持默认边。",
                """
                {"type":"object","additionalProperties":false,"required":["source"],"properties":{
                  "source":{"type":"string","maxLength":20000},
                  "failOnNoMatch":{"type":"boolean"}
                }}
                """, [], false, "route"),

            Descriptor(AiNodeTypes.Categorize, "关键字分类", "控制", "分类门：渲染 text 后按出边 kw 关键字做包含匹配（忽略大小写），按声明顺序首个命中互斥。",
                """
                {"type":"object","additionalProperties":false,"required":["text"],"properties":{
                  "text":{"type":"string","maxLength":20000},
                  "failOnNoMatch":{"type":"boolean"}
                }}
                """, [], false, "route"),

            Descriptor(AiNodeTypes.Scored, "评分分档", "控制", "分档门：渲染 score 为数值后按出边 band 区间（左闭右开）顺序命中，首个命中互斥。",
                """
                {"type":"object","additionalProperties":false,"required":["score"],"properties":{
                  "score":{"type":"string","maxLength":20000},
                  "failOnNoMatch":{"type":"boolean"}
                }}
                """, [], false, "route"),

            Descriptor(AiNodeTypes.Loop, "循环子图", "控制", "子图宏：parentId 归属的本节点子图按轮执行；迭代数/继续条件/数组来源至少其一，maxIterations 有界防死循环。",
                """
                {"type":"object","additionalProperties":false,"properties":{
                  "iterations":{"type":"integer","minimum":1,"maximum":100000},
                  "while":{"type":"string","maxLength":20000},
                  "itemsTemplate":{"type":"string","maxLength":20000},
                  "maxIterations":{"type":"integer","minimum":1,"maximum":100000},
                  "failFast":{"type":"boolean"}
                }}
                """, [], false, "macro"),

            Descriptor(AiNodeTypes.Parallel, "并行子图", "控制", "子图宏：把 itemsTemplate 渲染的数组逐项交给本节点子图，maxConcurrency 限流且输出严格保序。",
                """
                {"type":"object","additionalProperties":false,"required":["itemsTemplate"],"properties":{
                  "itemsTemplate":{"type":"string","maxLength":20000},
                  "maxConcurrency":{"type":"integer","minimum":1,"maximum":32},
                  "failFast":{"type":"boolean"}
                }}
                """, [], false, "macro"),

            Descriptor(AiNodeTypes.Variable, "变量赋值", "控制", "向全局变量表写入模板渲染结果，供后续节点引用；同名覆盖需显式声明。",
                """
                {"type":"object","additionalProperties":false,"required":["assignments"],"properties":{
                  "assignments":{"type":"array","minItems":1,"maxItems":32,"items":{
                    "type":"object","additionalProperties":false,"required":["name","valueTemplate"],"properties":{
                      "name":{"type":"string","minLength":1,"maxLength":64},
                      "valueTemplate":{"type":"string","maxLength":20000},
                      "type":{"type":"string","enum":["string","number","boolean","json"]}
                    }}}
                }}
                """, [], false, "variables"),

            Descriptor(AiNodeTypes.Message, "消息输出", "展示", "渲染 Markdown 消息并下发；作为终态节点时其输出即本次运行的最终回答。",
                """
                {"type":"object","additionalProperties":false,"required":["template"],"properties":{
                  "template":{"type":"string","minLength":1,"maxLength":100000},
                  "stream":{"type":"boolean"},"terminal":{"type":"boolean"},
                  "grounding":{"type":"boolean"},
                  "inputMap":{"type":"object","additionalProperties":{"type":"string"}}
                }}
                """, [], true, "text"),

            Descriptor(AiNodeTypes.UserFillUp, "人工填表", "人工", "挂起等待人工提交表单：落检查点后释放执行线程与租约，恢复由显式提交驱动。",
                """
                {"type":"object","additionalProperties":false,"required":["formTitle"],"properties":{
                  "formTitle":{"type":"string","minLength":1,"maxLength":128},
                  "formSchemaJson":{"type":"string","maxLength":200000},
                  "requiredFields":{"type":"array","items":{"type":"string"},"maxItems":64},
                  "submitLabel":{"type":"string","maxLength":32},"terminal":{"type":"boolean"},
                  "inputMap":{"type":"object","additionalProperties":{"type":"string"}}
                }}
                """, [], false, "suspend"),

            Descriptor(AiNodeTypes.Approval, "人工审批", "人工", "挂起等待人工审批：与写动作提案共用确认机制，确认后按幂等键继续。",
                """
                {"type":"object","additionalProperties":false,"required":["title"],"properties":{
                  "title":{"type":"string","minLength":1,"maxLength":128},
                  "summaryTemplate":{"type":"string","maxLength":20000},
                  "actionKind":{"type":"string","maxLength":64},
                  "requireComment":{"type":"boolean"},"terminal":{"type":"boolean"},
                  "inputMap":{"type":"object","additionalProperties":{"type":"string"}}
                }}
                """, [], false, "suspend"),
        };

        _descriptors = items.ToDictionary(
            static descriptor => descriptor.Type,
            static descriptor => descriptor,
            StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public AiNodeComponentDescriptor? Find(string type)
        => type is not null && _descriptors.TryGetValue(type, out var descriptor) ? descriptor : null;

    /// <inheritdoc />
    public IReadOnlyList<AiNodeComponentDescriptor> List() => _descriptors.Values
        .OrderBy(static descriptor => descriptor.Category, StringComparer.Ordinal)
        .ThenBy(static descriptor => descriptor.DisplayName, StringComparer.Ordinal)
        .ToList();

    private static AiNodeComponentDescriptor Descriptor(string type, string displayName, string category,
        string description, string schemaJson, IReadOnlyList<string> capabilities, bool streaming, string outputContract)
        => new(type, displayName, category, description, ParseSchema(schemaJson), capabilities, streaming, outputContract);

    /// <summary>把 schema JSON 文本解析为 JsonElement；描述符在构造期固定，解析失败属编码错误。</summary>
    public static JsonElement ParseSchema(string schemaJson)
    {
        using var document = JsonDocument.Parse(schemaJson);
        return document.RootElement.Clone();
    }
}
