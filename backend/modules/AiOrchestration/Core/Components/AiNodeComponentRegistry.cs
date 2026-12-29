using System.Text.Json;

using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Modules.AiOrchestration.Components;

/// <summary>
/// 默认组件注册表：内置节点（Begin/LLM/Agent/Retrieval/Tool/Code/Condition/Switch/Categorize/Scored/
/// Loop/Parallel/Variable/Message/UserFillUp/Approval）。
/// 描述符是前端调色板、参数表单与编译参数校验的唯一事实来源；新增节点类型只需在此登记。
/// </summary>
public sealed class AiNodeComponentRegistry : IAiNodeComponentRegistry
{
    private const string ModelKeyField = """
        "modelKey":{"type":"string","minLength":1,"maxLength":100,"title":"模型","description":"仅可选启用中的对话（Chat）模型","x-ui":{"widget":"model-select","purpose":"Chat","group":"basic"}}
        """;

    private const string PromptFields = """
          "systemInstruction":{"type":"string","maxLength":20000,"title":"系统指令","description":"定义角色、任务边界与输出要求，支持插入变量","x-ui":{"widget":"variable-textarea","rows":4,"group":"basic"}},
          "userTemplate":{"type":"string","maxLength":20000,"title":"用户提示词模板","description":"本轮输入给模型的用户消息模板，留空默认使用系统提问","x-ui":{"widget":"variable-textarea","rows":4,"group":"basic"}}
        """;

    private const string SamplingFields = """
          "temperature":{"type":"number","minimum":0,"maximum":2,"title":"采样温度","description":"数值越低输出越确定，留空使用模型默认配置","x-ui":{"group":"sampling"}},
          "topP":{"type":"number","minimum":0,"maximum":1,"title":"核采样概率（top_p）","description":"仅从累计概率不超过该值的高概率候选词中采样","x-ui":{"group":"sampling"}},
          "maxOutputTokens":{"type":"integer","minimum":1,"maximum":100000,"title":"最大输出 Token 数","description":"单次模型回复允许生成的最大 Token 数","x-ui":{"group":"sampling"}},
          "reasoningEffort":{"type":"string","enum":["none","low","medium","high","extra_high"],"title":"推理档位","description":"提高推理强度会增加耗时与 Token 消耗","x-ui":{"widget":"select","group":"sampling","enumLabels":{"none":"关闭","low":"低","medium":"中","high":"高","extra_high":"极高"}}},
          "reasoningOutput":{"type":"string","enum":["none","summary","full"],"title":"推理过程输出","description":"控制是否向用户展示模型思考摘要或完整推理过程","x-ui":{"widget":"select","group":"sampling","enumLabels":{"none":"不输出","summary":"摘要","full":"完整过程"}}}
        """;

    private const string InputMapField = """
        "inputMap":{"type":"object","additionalProperties":{"type":"string"},"title":"输入别名映射","description":"为直接上游节点输出起别名，在模板中以「别名.content」引用；多上游节点建议显式配置","x-ui":{"widget":"input-map-editor","group":"io"}}
        """;

    private const string RetryPolicyField = """
        "retryPolicy":{"type":"object","additionalProperties":false,"required":["maxAttempts"],"title":"重试策略","description":"节点失败后的有界自动重试；开启普通工具写操作的智能体节点不允许配置","x-ui":{"widget":"retry-policy","group":"retry"},"properties":{"maxAttempts":{"type":"integer","minimum":1,"maximum":5,"title":"最大尝试次数","description":"含首次执行在内的总尝试次数（1~5）"},"initialDelayMs":{"type":"integer","minimum":0,"maximum":5000,"title":"初始重试间隔（毫秒）"},"backoffFactor":{"type":"number","minimum":1,"maximum":4,"title":"退避倍数"},"retryOn":{"type":"array","title":"重试触发错误码","description":"留空按默认超时与节点失败重试","items":{"type":"string","enum":["NODE_TIMEOUT","NODE_FAILED"],"x-ui":{"enumLabels":{"NODE_TIMEOUT":"节点超时","NODE_FAILED":"节点执行失败"}}}}}}
        """;

    private readonly IReadOnlyDictionary<string, AiNodeComponentDescriptor> _descriptors;

    public AiNodeComponentRegistry()
    {
        var items = new AiNodeComponentDescriptor[]
        {
            Descriptor(AiNodeTypes.Begin, "开始", "基础", "图唯一入口", "入口节点：注入用户提问、附件与用户上下文，每个图必须有且仅有一个。",
                """
                {"type":"object","additionalProperties":false,"properties":{
                  "displayName":{"type":"string","maxLength":64,"title":"入口显示名","description":"展示在画布与运行日志中的入口名称，不影响 nodeId","x-ui":{"group":"basic"}},
                  "outputAs":{"type":"string","enum":["text","json"],"title":"入口输出格式","description":"入口节点内容字段的序列化格式","x-ui":{"widget":"select","group":"basic","enumLabels":{"text":"文本","json":"JSON"}}}
                }}
                """, [], false, "context"),

            Descriptor(AiNodeTypes.Llm, "大模型", "模型", "单次模型调用", "单次模型调用：支持采样、推理档位与可选结构化 JSON 输出（解析失败按有界次数修复重试）。",
                """
                {"type":"object","additionalProperties":false,"required":["modelKey","systemInstruction"],"properties":{
                  __MODEL_KEY__,
                  __PROMPT_FIELDS__,
                  "historyWindow":{"type":"integer","minimum":0,"maximum":50,"title":"历史对话轮数","description":"携带的历史对话轮数，0 表示不携带","x-ui":{"group":"basic"}},
                  __SAMPLING_FIELDS__,
                  "structuredOutput":{"type":"object","additionalProperties":true,"title":"结构化输出 Schema","description":"配置 JSON Schema 约束模型输出结构，解析失败自动修复重试","x-ui":{"widget":"json-schema-editor","group":"io"}},
                  __INPUT_MAP__,
                  "visualAttachments":{"type":"boolean","title":"读取视觉附件","description":"允许将用户图片附件传给视觉模型理解","x-ui":{"group":"basic"}},
                  __RETRY_POLICY__
                }}
                """, ["text"], true, "text"),

            Descriptor(AiNodeTypes.Agent, "智能体", "模型", "多轮工具推理", "多轮 ReAct 智能体：普通工具、MCP 服务与子智能体分别声明并并集挂载，每次节点执行新建独立会话。",
                """
                {"type":"object","additionalProperties":false,"required":["modelKey","systemInstruction"],"properties":{
                  __MODEL_KEY__,
                  __PROMPT_FIELDS__,
                  "toolMode":{"type":"string","enum":["whitelist","all"],"default":"whitelist","title":"普通工具范围","description":"白名单模式仅挂载指定普通工具；全量模式挂载当前用户全部可见普通工具；MCP 与子智能体独立声明","x-ui":{"widget":"radio-group","group":"basic","enumLabels":{"whitelist":"指定工具","all":"自动挂载全部可用工具"}}},
                  "toolNames":{"type":"array","items":{"type":"string"},"maxItems":64,"title":"指定工具","description":"普通工具范围选为白名单时生效，留空表示不挂载普通工具","x-ui":{"widget":"tool-select","group":"basic","visibleWhen":{"param":"toolMode","in":["whitelist"]}}},
                  "subAgentIds":{"type":"array","items":{"type":"string","format":"longId"},"maxItems":16,"title":"子智能体","description":"仅可选已发布且非图编排模式的智能体；工具权限仍受当前用户授权约束","x-ui":{"widget":"sub-agent-select","group":"basic"}},
                  "mcpServerIds":{"type":"array","items":{"type":"string","format":"longId"},"maxItems":16,"title":"MCP 服务","description":"挂载所选启用中 MCP 服务的工具，受当前用户工具授权约束","x-ui":{"widget":"mcp-select","group":"basic"}},
                  "maxTurns":{"type":"integer","minimum":1,"maximum":100,"title":"最大推理轮数","description":"模型思考与工具调用循环的最大步数上限","x-ui":{"group":"basic"}},
                  "allowWriteTools":{"type":"boolean","title":"普通工具写操作","description":"仅放开普通工具中的写操作；MCP 与子智能体按各自声明挂载，开启后禁止配置重试策略","x-ui":{"group":"basic"}},
                  "historyWindow":{"type":"integer","minimum":0,"maximum":50,"title":"历史对话轮数","description":"携带的历史对话轮数，0 表示不携带","x-ui":{"group":"basic"}},
                  __SAMPLING_FIELDS__,
                  __INPUT_MAP__,
                  __RETRY_POLICY__
                }}
                """, ["agent"], true, "text"),

            Descriptor(AiNodeTypes.Retrieval, "知识检索", "知识", "多路召回与重排", "复用既有混合检索管线：多路召回、重排与引用装配，结果作为下游节点输入。",
                """
                {"type":"object","additionalProperties":false,"required":["knowledgeIds"],"properties":{
                  "knowledgeIds":{"type":"array","items":{"type":"string","format":"longId"},"minItems":1,"maxItems":16,"title":"知识库","description":"检索的知识库范围，最多 16 个","x-ui":{"widget":"knowledge-select","group":"basic"}},
                  "queryTemplate":{"type":"string","maxLength":20000,"title":"检索词模板","description":"留空默认使用用户提问，支持插入上游输出变量","x-ui":{"widget":"variable-textarea","rows":3,"group":"basic"}},
                  "topK":{"type":"integer","minimum":1,"maximum":50,"title":"召回条数 TopK","description":"进入重排与上下文的最大候选片段数","x-ui":{"group":"sampling"}},
                  "threshold":{"type":"number","minimum":0,"maximum":1,"title":"相似度阈值","description":"低于该分数的召回片段会被过滤","x-ui":{"group":"sampling"}},
                  "rerankModelKey":{"type":"string","maxLength":100,"title":"重排模型","description":"留空不重排；仅可选启用中的 Rerank 模型","x-ui":{"widget":"model-select","purpose":"Rerank","group":"sampling"}},
                  "citationTokenBudget":{"type":"integer","minimum":0,"maximum":1000000,"title":"引用 Token 预算","description":"注入上下文的知识引用片段总 Token 上限","x-ui":{"group":"io"}},
                  __INPUT_MAP__,
                  __RETRY_POLICY__
                }}
                """, [], false, "citations"),

            Descriptor(AiNodeTypes.Tool, "工具调用", "工具", "直调业务工具", "按工具函数名直调普通业务工具：经统一授权、护栏与写动作提案，不绕过既有审计。",
                """
                {"type":"object","additionalProperties":false,"required":["toolName"],"properties":{
                  "toolName":{"type":"string","minLength":1,"maxLength":128,"title":"目标工具","description":"选择当前用户有权限调用的普通工具函数","x-ui":{"widget":"tool-select","group":"basic"}},
                  "argumentsTemplate":{"type":"string","maxLength":20000,"title":"入参模板（JSON）","description":"工具入参 JSON 模板，支持变量占位","x-ui":{"widget":"variable-textarea","rows":6,"group":"basic"}},
                  "failFast":{"type":"boolean","title":"失败即中止","description":"开启后执行失败立即抛出并终止流程，关闭时按节点容错策略处理","x-ui":{"group":"basic"}},
                  "maskResult":{"type":"boolean","title":"脱敏结果","description":"输出到下游与日志前对敏感信息做脱敏","x-ui":{"group":"basic"}},
                  __INPUT_MAP__
                }}
                """, ["tools"], false, "text"),

            Descriptor(AiNodeTypes.Code, "代码执行", "工具", "沙箱运行脚本", "在隔离沙箱中运行 Python/JavaScript 脚本；默认关闭，未启用时编译拒绝。",
                """
                {"type":"object","additionalProperties":false,"required":["lang","script"],"properties":{
                  "lang":{"type":"string","enum":["python","javascript"],"title":"脚本语言","description":"沙箱执行环境语言类型","x-ui":{"widget":"select","group":"basic","enumLabels":{"python":"Python","javascript":"JavaScript"}}},
                  "script":{"type":"string","maxLength":20000,"title":"脚本内容","description":"沙箱内执行的脚本源码","x-ui":{"widget":"code-textarea","rows":12,"group":"basic"}},
                  "timeoutSeconds":{"type":"integer","minimum":1,"maximum":300,"title":"超时时间（秒）","description":"脚本执行超过该时长将被强制终止","x-ui":{"group":"basic"}},
                  "maskResult":{"type":"boolean","title":"脱敏结果","description":"输出到下游与日志前对敏感信息做脱敏","x-ui":{"group":"basic"}}
                }}
                """, [], false, "text"),

            Descriptor(AiNodeTypes.Condition, "条件分支", "控制", "出边条件互斥命中", "分支门：按出边条件顺序求值，首个命中即命中（互斥）；可声明一条无条件默认边。",
                """
                {"type":"object","additionalProperties":false,"properties":{
                  "failOnNoMatch":{"type":"boolean","title":"无命中时报错","description":"关闭时无分支命中走默认边或结束分支","x-ui":{"group":"basic"}},
                  "defaultDisplayName":{"type":"string","maxLength":64,"title":"默认分支名称","description":"展示在默认出边上的说明文案","x-ui":{"group":"basic"}}
                }}
                """, [], false, "route"),

            Descriptor(AiNodeTypes.Switch, "等值分支", "控制", "字面值等值比对", "等值门：渲染 source 与各出边 eq 字面值比对，按声明顺序首个命中互斥；支持默认边。",
                """
                {"type":"object","additionalProperties":false,"required":["source"],"properties":{
                  "source":{"type":"string","maxLength":20000,"title":"比较源模板","description":"渲染后参与等值比较的字符串","x-ui":{"widget":"variable-textarea","rows":2,"group":"basic"}},
                  "failOnNoMatch":{"type":"boolean","title":"无命中时报错","description":"开启后所有分支均未命中时判定节点失败，关闭时尝试走默认分支","x-ui":{"group":"basic"}}
                }}
                """, [], false, "route"),

            Descriptor(AiNodeTypes.Categorize, "关键字分类", "控制", "关键字包含匹配", "分类门：渲染 text 后按出边 kw 关键字做包含匹配（忽略大小写），按声明顺序首个命中互斥。",
                """
                {"type":"object","additionalProperties":false,"required":["text"],"properties":{
                  "text":{"type":"string","maxLength":20000,"title":"分类文本模板","description":"渲染后用于关键字匹配的待分类文本","x-ui":{"widget":"variable-textarea","rows":3,"group":"basic"}},
                  "failOnNoMatch":{"type":"boolean","title":"无命中时报错","description":"开启后所有分支均未命中时判定节点失败，关闭时尝试走默认分支","x-ui":{"group":"basic"}}
                }}
                """, [], false, "route"),

            Descriptor(AiNodeTypes.Scored, "评分分档", "控制", "分值区间分档", "分档门：渲染 score 为数值后按出边 band 区间（左闭右开）顺序命中，首个命中互斥。",
                """
                {"type":"object","additionalProperties":false,"required":["score"],"properties":{
                  "score":{"type":"string","maxLength":20000,"title":"分值模板","description":"渲染为数值后按分值区间分档","x-ui":{"widget":"variable-textarea","rows":2,"group":"basic"}},
                  "failOnNoMatch":{"type":"boolean","title":"无命中时报错","description":"开启后所有分支均未命中时判定节点失败，关闭时尝试走默认分支","x-ui":{"group":"basic"}}
                }}
                """, [], false, "route"),

            Descriptor(AiNodeTypes.Loop, "循环子图", "控制", "按轮执行子图", "子图宏：parentId 归属的本节点子图按轮执行；迭代数/继续条件/数组来源至少其一，maxIterations 有界防死循环。",
                """
                {"type":"object","additionalProperties":false,"properties":{
                  "iterations":{"type":"integer","minimum":1,"maximum":100000,"title":"固定迭代次数","description":"按指定次数重复执行子图","x-ui":{"group":"basic"}},
                  "while":{"type":"string","maxLength":20000,"title":"继续循环条件","description":"表达式为真时继续循环，留空不按条件终止","x-ui":{"widget":"variable-textarea","rows":2,"group":"basic"}},
                  "itemsTemplate":{"type":"string","maxLength":20000,"title":"迭代数组模板","description":"渲染为数组后逐项循环，模板中可用 item/index 引用当前元素","x-ui":{"widget":"variable-textarea","rows":2,"group":"basic"}},
                  "maxIterations":{"type":"integer","minimum":1,"maximum":100000,"title":"最大迭代上限","description":"防止死循环的安全上限，超过即终止循环","x-ui":{"group":"basic"}},
                  "failFast":{"type":"boolean","title":"子项失败即中止","description":"任一子图执行失败时立即中止剩余批次","x-ui":{"group":"basic"}}
                }}
                """, [], false, "macro"),

            Descriptor(AiNodeTypes.Parallel, "并行子图", "控制", "数组并行子图", "子图宏：把 itemsTemplate 渲染的数组逐项交给本节点子图，maxConcurrency 限流且输出严格保序。",
                """
                {"type":"object","additionalProperties":false,"required":["itemsTemplate"],"properties":{
                  "itemsTemplate":{"type":"string","maxLength":20000,"title":"并行数组模板","description":"渲染为数组后逐项并行执行，模板中可用 item/index 引用当前元素","x-ui":{"widget":"variable-textarea","rows":3,"group":"basic"}},
                  "maxConcurrency":{"type":"integer","minimum":1,"maximum":32,"title":"最大并发数","description":"同一时刻并行执行子图的最大实例数","x-ui":{"group":"basic"}},
                  "failFast":{"type":"boolean","title":"子项失败即中止","description":"任一子图执行失败时立即中止剩余批次","x-ui":{"group":"basic"}}
                }}
                """, [], false, "macro"),

            Descriptor(AiNodeTypes.Variable, "变量赋值", "控制", "写全局变量表", "向全局变量表写入模板渲染结果，供后续节点引用；同名覆盖需显式声明。",
                """
                {"type":"object","additionalProperties":false,"required":["assignments"],"properties":{
                  "assignments":{"type":"array","minItems":1,"maxItems":32,"title":"变量赋值列表","description":"按顺序向全局变量表写入的赋值项","x-ui":{"widget":"assignments-editor","group":"basic"},"items":{
                    "type":"object","additionalProperties":false,"required":["name","valueTemplate"],"properties":{
                      "name":{"type":"string","minLength":1,"maxLength":64,"title":"变量名","description":"写入全局变量表的变量名"},
                      "valueTemplate":{"type":"string","maxLength":20000,"title":"值模板","description":"渲染后作为变量值的模板文本"},
                      "type":{"type":"string","enum":["string","number","boolean","json"],"title":"变量类型","description":"变量值转换后的目标类型","x-ui":{"enumLabels":{"string":"字符串","number":"数值","boolean":"布尔","json":"JSON"}}}
                    }}}
                }}
                """, [], false, "variables"),

            Descriptor(AiNodeTypes.Message, "消息输出", "展示", "渲染下发消息", "渲染 Markdown 消息并下发；作为终态节点时其输出即本次运行的最终回答。",
                """
                {"type":"object","additionalProperties":false,"required":["template"],"properties":{
                  "template":{"type":"string","minLength":1,"maxLength":100000,"title":"消息模板","description":"输出的 Markdown 正文，支持插入上游输出与系统变量","x-ui":{"widget":"variable-textarea","rows":8,"group":"basic"}},
                  "stream":{"type":"boolean","title":"流式输出","description":"开启后消息内容按增量帧实时下发给前端","x-ui":{"group":"basic"}},
                  "terminal":{"type":"boolean","title":"标记为终态输出","description":"开启后该消息可作为整轮运行的最终回答","x-ui":{"group":"basic"}},
                  "grounding":{"type":"boolean","title":"引用溯源标注","description":"结合上游检索引用为输出正文绑定引用标记","x-ui":{"group":"basic"}},
                  __INPUT_MAP__
                }}
                """, [], true, "text"),

            Descriptor(AiNodeTypes.UserFillUp, "人工填表", "人工", "挂起等人工填表", "挂起等待人工提交表单：落检查点后释放执行线程与租约，恢复由显式提交驱动。",
                """
                {"type":"object","additionalProperties":false,"required":["formTitle"],"properties":{
                  "formTitle":{"type":"string","minLength":1,"maxLength":128,"title":"表单标题","description":"展示给填写人的表单标题","x-ui":{"group":"basic"}},
                  "formSchemaJson":{"type":"string","maxLength":200000,"title":"表单 JSON Schema","description":"定义人工填写表单字段的 JSON Schema 文本","x-ui":{"widget":"json-text","rows":10,"group":"basic"}},
                  "requiredFields":{"type":"array","items":{"type":"string"},"maxItems":64,"title":"必填字段","description":"提交表单时强制要求填写的字段名列表","x-ui":{"widget":"form-field-select","group":"basic"}},
                  "submitLabel":{"type":"string","maxLength":32,"title":"提交按钮文案","description":"表单提交按钮显示文本，留空使用默认文案","x-ui":{"group":"basic"}},
                  "replyTemplate":{"type":"string","maxLength":20000,"title":"恢复后回复模板","description":"人工提交恢复执行后输出的消息模板，留空按默认回执输出","x-ui":{"widget":"variable-textarea","rows":3,"group":"basic"}},
                  "terminal":{"type":"boolean","title":"终态节点","description":"开启后作为流程终态节点声明","x-ui":{"group":"basic"}},
                  __INPUT_MAP__
                }}
                """, [], false, "suspend"),

            Descriptor(AiNodeTypes.Approval, "人工审批", "人工", "挂起等人工审批", "挂起等待人工审批：与写动作提案共用确认机制，确认后按幂等键继续。",
                """
                {"type":"object","additionalProperties":false,"required":["title"],"properties":{
                  "title":{"type":"string","minLength":1,"maxLength":128,"title":"审批标题","description":"展示在审批待办卡片上的标题","x-ui":{"group":"basic"}},
                  "summaryTemplate":{"type":"string","maxLength":20000,"title":"审批摘要模板","description":"展示给审批人的摘要正文模板，支持插入变量","x-ui":{"widget":"variable-textarea","rows":4,"group":"basic"}},
                  "replyTemplate":{"type":"string","maxLength":20000,"title":"审批后回复模板","description":"审批完成恢复执行后输出的消息模板","x-ui":{"widget":"variable-textarea","rows":3,"group":"basic"}},
                  "actionKind":{"type":"string","maxLength":64,"title":"动作类型标识","description":"业务动作标识，用于审批路由与审计归类","x-ui":{"group":"basic"}},
                  "requireComment":{"type":"boolean","title":"要求填写审批意见","description":"开启后审批人必须填写意见才能提交","x-ui":{"group":"basic"}},
                  "terminal":{"type":"boolean","title":"终态节点","description":"开启后作为流程终态节点声明","x-ui":{"group":"basic"}},
                  __INPUT_MAP__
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

    private static AiNodeComponentDescriptor Descriptor(string type, string displayName, string category, string summary,
        string description, string schemaJson, IReadOnlyList<string> capabilities, bool streaming, string outputContract)
        => new(type, displayName, category, summary, description, ParseSchema(Expand(schemaJson)), capabilities, streaming, outputContract);

    private static string Expand(string schemaJson) => schemaJson
        .Replace("__MODEL_KEY__", ModelKeyField, StringComparison.Ordinal)
        .Replace("__PROMPT_FIELDS__", PromptFields, StringComparison.Ordinal)
        .Replace("__SAMPLING_FIELDS__", SamplingFields, StringComparison.Ordinal)
        .Replace("__INPUT_MAP__", InputMapField, StringComparison.Ordinal)
        .Replace("__RETRY_POLICY__", RetryPolicyField, StringComparison.Ordinal);

    /// <summary>把 schema JSON 文本解析为 JsonElement；描述符在构造期固定，解析失败属编码错误。</summary>
    public static JsonElement ParseSchema(string schemaJson)
    {
        using var document = JsonDocument.Parse(schemaJson);
        return document.RootElement.Clone();
    }
}
