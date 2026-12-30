using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// AI 平台配置一致性：列加密依赖、外部向量提供程序、stdio 白名单与内置向量库容量。
/// </summary>
internal sealed class AiPlatformConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        // AI：已启用但未开启列加密——模型密钥（sys_ai_model.api_key）会以明文落库
        // （docs/需求说明-05-AI.md）：非开发环境按安全基线拒绝启动，
        //       开发态保持告警（零依赖开箱体验）
        if (context.GetValue("Ai:Enabled", false)
            && !context.GetValue("Encryption:Enabled", false))
        {
            var aiPlainLevel = HostEnvironmentNames.IsDevelopmentLike(context.EnvironmentName)
                ? ConfigIssueLevel.Warning
                : ConfigIssueLevel.Error;
            issues.Add(new ConfigIssue(aiPlainLevel,
                "Ai:Enabled=true 但 Encryption:Enabled=false：AI 模型密钥将以明文写入 sys_ai_model（生产必须开启列加密；开发态允许明文零依赖运行）"));
        }
        // AI 知识库：外部向量提供程序必须一次性配齐连接信息，禁止静默回退
        var vectorOptions = new AiVectorStoreOptions();
        context.GetSection("Ai:VectorStore").Bind(vectorOptions);
        var vectorError = vectorOptions.GetValidationError();
        if (vectorError is not null)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error, vectorError));
        }
        // AI 记忆/stdio 的部署依赖：开关打开但白名单为空等于"永不生效"，
        //       启动期提示而不是等到用户点击才暴露（记忆还要求至少一个启用的 Embedding 模型，属运行期数据，不在此校验）。
        //       远程文件解析的开关与白名单已统一到 Outbound:AiRemoteFile（见 OutboundPolicyOptionsValidator），此处不再重复。
        if (context.GetValue("Ai:Mcp:Stdio:Enabled", false)
            && !context.GetSection("Ai:Mcp:Stdio:AllowedCommands").GetChildren().Any())
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Mcp:Stdio:Enabled=true 但 AllowedCommands 为空：stdio MCP 服务不会生效"));
        }
        if (vectorOptions.BuiltInMaxChunks < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:VectorStore:BuiltInMaxChunks 不能为负数（0 表示不限制）"));
        }

        var modelError = context.GetSection("Ai:Model").Get<AiModelRuntimeOptions>()?.GetValidationError();
        if (modelError is not null)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error, modelError));
        }
        // 交互对话运行态控制（停止/追加/查询）：阈值非法会让停止收口或追加上限失效，启动期直接拒绝
        var runControlOptions = new AiChatRunControlOptions();
        context.GetSection("Ai:Chat:RunControl").Bind(runControlOptions);
        var runControlError = runControlOptions.GetValidationError();
        if (runControlError is not null)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error, runControlError));
        }

        // 评测自动回归：漂移阈值非法会让基线对比误报/漏报，启动期直接拒绝
        var driftThreshold = context.GetValue("Ai:Eval:AutoRegression:DriftThreshold", 0.1);
        if (double.IsNaN(driftThreshold) || driftThreshold is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Eval:AutoRegression:DriftThreshold 必须在 0~1 之间"));
        }

        return issues;
    }
}
