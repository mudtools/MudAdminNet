using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Modules.AiOrchestration.Install;

/// <summary>内置智能体模板（研究与内容创作域）：深度研究、结构化抽取、报告生成、智能客服工单。</summary>
internal static class AiAgentTemplateResearchSeeds
{
    internal static AiAgentTemplateSeed DeepResearch()
    {
        var dsl = AiAgentTemplateSeeds.Dsl(
        [
            AiAgentTemplateSeeds.Node("begin", AiNodeTypes.Begin, "开始"),
            AiAgentTemplateSeeds.Node("retrieve_a", AiNodeTypes.Retrieval, "检索·主知识库", new
            {
                knowledgeIds = new[] { AiAgentTemplateSeeds.PlaceholderKnowledgeIdText },
                queryTemplate = "{{sys.query}}",
                topK = 8,
                threshold = 0.2
            }),
            AiAgentTemplateSeeds.Node("retrieve_b", AiNodeTypes.Retrieval, "检索·扩展知识库", new
            {
                knowledgeIds = new[] { AiAgentTemplateSeeds.PlaceholderKnowledgeIdText },
                queryTemplate = "{{sys.query}}",
                topK = 12,
                threshold = 0.35
            }),
            AiAgentTemplateSeeds.Node("aggregate", AiNodeTypes.Llm, "汇总分析", new
            {
                modelKey = AiBuiltInAgent.DefaultModelKey,
                systemInstruction = "你是研究分析助手，综合多路检索证据给出结构化结论，不得臆造未被引用的内容。",
                userTemplate = "研究问题：{{sys.query}}\n\n证据 A：\n{{retrieve_a.content}}\n\n证据 B：\n{{retrieve_b.content}}\n\n请输出研究结论与引用。",
                temperature = 0.3,
                maxOutputTokens = 8192
            }),
            AiAgentTemplateSeeds.Node("report", AiNodeTypes.Message, "输出报告", new
            {
                template = "{{aggregate.content}}",
                terminal = true,
                grounding = true
            })
        ],
        [
            AiAgentTemplateSeeds.FanOut("begin", "retrieve_a"),
            AiAgentTemplateSeeds.FanOut("begin", "retrieve_b"),
            AiAgentTemplateSeeds.FanIn("retrieve_a", "aggregate"),
            AiAgentTemplateSeeds.FanIn("retrieve_b", "aggregate", "retrieve_b"),
            AiAgentTemplateSeeds.Seq("aggregate", "report")
        ]);

        return new(
            AiAgentTemplateSeeds.TemplateIdSeed,
            "deep-research",
            "深度研究",
            "研究分析",
            "双路并行知识检索后汇总为带引用的研究报告；套用后请把检索节点的 knowledgeIds 替换为真实知识库 ID。",
            AiOrchestrationModes.Graph,
            dsl,
            AiAgentTemplateSeeds.Draft(dsl));
    }

    internal static AiAgentTemplateSeed StructuredExtract()
    {
        var dsl = AiAgentTemplateSeeds.Dsl(
        [
            AiAgentTemplateSeeds.Node("begin", AiNodeTypes.Begin, "开始"),
            AiAgentTemplateSeeds.Node("extract", AiNodeTypes.Llm, "结构化抽取", new
            {
                modelKey = AiBuiltInAgent.DefaultModelKey,
                systemInstruction = "你是数据抽取助手，从用户输入中抽取结构化字段；没有可抽取内容时返回空对象。",
                userTemplate = "请从以下输入中抽取结构化数据：\n{{sys.query}}",
                structuredOutput = new { type = "object" },
                visualAttachments = true
            }),
            AiAgentTemplateSeeds.Node("route", AiNodeTypes.Condition, "结果判定", new { defaultDisplayName = "空结果" }),
            AiAgentTemplateSeeds.Node("msg_ok", AiNodeTypes.Message, "输出结果", new
            {
                template = "抽取完成：\n{{extract.content}}",
                terminal = true
            }),
            AiAgentTemplateSeeds.Node("msg_empty", AiNodeTypes.Message, "空结果提示", new
            {
                template = "未识别到可抽取的内容，请补充描述后重试。",
                terminal = true
            })
        ],
        [
            AiAgentTemplateSeeds.Seq("begin", "extract"),
            AiAgentTemplateSeeds.Seq("extract", "route"),
            AiAgentTemplateSeeds.Branch("route", "msg_ok", "length(extract.content) > 0"),
            AiAgentTemplateSeeds.Branch("route", "msg_empty")
        ]);

        return new(
            AiAgentTemplateSeeds.TemplateIdSeed + 1,
            "structured-extract",
            "结构化数据抽取",
            "数据处理",
            "从文本或附件中抽取结构化 JSON，并按是否命中走分支输出；适合工单归档、字段补全等场景。",
            AiOrchestrationModes.Graph,
            dsl,
            AiAgentTemplateSeeds.Draft(dsl));
    }

    internal static AiAgentTemplateSeed ReportWriter()
    {
        var dsl = AiAgentTemplateSeeds.Dsl(
        [
            AiAgentTemplateSeeds.Node("begin", AiNodeTypes.Begin, "开始"),
            AiAgentTemplateSeeds.Node("outline", AiNodeTypes.Llm, "拟定大纲", new
            {
                modelKey = AiBuiltInAgent.DefaultModelKey,
                systemInstruction = "你是报告撰写助手，先输出结构清晰的大纲，再按大纲完成正文。",
                userTemplate = "请为以下主题拟定报告大纲：\n{{sys.query}}"
            }),
            AiAgentTemplateSeeds.Node("draft", AiNodeTypes.Llm, "撰写正文", new
            {
                modelKey = AiBuiltInAgent.DefaultModelKey,
                systemInstruction = "你是报告撰写助手，严格依据大纲扩写正文，保持层级与口径一致。",
                userTemplate = "大纲：\n{{outline.content}}\n\n原始需求：{{sys.query}}\n\n请输出完整正文。",
                temperature = 0.4,
                maxOutputTokens = 8192
            }),
            AiAgentTemplateSeeds.Node("message", AiNodeTypes.Message, "输出报告", new
            {
                template = "{{draft.content}}",
                terminal = true
            })
        ],
        [
            AiAgentTemplateSeeds.Seq("begin", "outline"),
            AiAgentTemplateSeeds.Seq("outline", "draft"),
            AiAgentTemplateSeeds.Seq("draft", "message")
        ]);

        return new(
            AiAgentTemplateSeeds.TemplateIdSeed + 2,
            "report-writer",
            "报告生成",
            "内容创作",
            "先大纲后正文的两段式写作，减少长文跑偏；可直接套用，也可以增删节点形成周报、方案等变体。",
            AiOrchestrationModes.Graph,
            dsl,
            AiAgentTemplateSeeds.Draft(dsl));
    }

    internal static AiAgentTemplateSeed ServiceTicket()
    {
        var dsl = AiAgentTemplateSeeds.Dsl(
        [
            AiAgentTemplateSeeds.Node("begin", AiNodeTypes.Begin, "开始"),
            AiAgentTemplateSeeds.Node("route", AiNodeTypes.Condition, "意图判定", new { defaultDisplayName = "常规咨询" }),
            AiAgentTemplateSeeds.Node("faq", AiNodeTypes.Retrieval, "FAQ 检索", new
            {
                knowledgeIds = new[] { AiAgentTemplateSeeds.PlaceholderKnowledgeIdText },
                queryTemplate = "{{sys.query}}",
                topK = 5,
                threshold = 0.3
            }),
            AiAgentTemplateSeeds.Node("reply", AiNodeTypes.Llm, "生成答复", new
            {
                modelKey = AiBuiltInAgent.DefaultModelKey,
                systemInstruction = "你是客服坐席助手，优先基于检索到的 FAQ 内容作答，并给出下一步建议。",
                userTemplate = "用户问题：{{sys.query}}\n\nFAQ 依据：\n{{faq.content}}\n\n请生成简洁答复。"
            }),
            AiAgentTemplateSeeds.Node("answer", AiNodeTypes.Message, "输出答复", new
            {
                template = "{{reply.content}}",
                terminal = true
            }),
            AiAgentTemplateSeeds.Node("human", AiNodeTypes.Approval, "转人工处理", new
            {
                title = "转人工处理",
                summaryTemplate = "{{sys.query}}",
                actionKind = "transfer_human",
                terminal = true
            })
        ],
        [
            AiAgentTemplateSeeds.Seq("begin", "route"),
            AiAgentTemplateSeeds.Branch("route", "faq", "!contains(lower(sys.query),'人工')"),
            AiAgentTemplateSeeds.Branch("route", "human"),
            AiAgentTemplateSeeds.Seq("faq", "reply"),
            AiAgentTemplateSeeds.Seq("reply", "answer")
        ]);

        return new(
            AiAgentTemplateSeeds.TemplateIdSeed + 3,
            "service-ticket",
            "智能客服工单",
            "客户服务",
            "命中关键词转人工审批，其余走 FAQ 检索加模型答复；套用后请替换知识库 ID 与转人工动作键。",
            AiOrchestrationModes.Graph,
            dsl,
            AiAgentTemplateSeeds.Draft(dsl));
    }
}
