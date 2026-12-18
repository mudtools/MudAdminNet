using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System.AiAsset.Normalize;

/// <summary>基础交互配置的归一。</summary>
internal static class AiAgentBasicNormalizer
{
    internal static AiAgentBasicConfig Normalize(AiAgentBasicConfig basic)
    {
        if (basic.OpenScript?.Length > 2_000)
        {
            throw new ServiceException("开场白不能超过 2000 个字符");
        }
        var questions = AiAgentConfigNormalizer.NormalizeNames(basic.OpenQuestions, 20, 500, "开场问题");
        var commands = AiAgentConfigNormalizer.NormalizeNames(basic.Commands, 20, 100, "快捷命令");
        if (basic.BackgroundImg?.Length > 500)
        {
            throw new ServiceException("背景图地址不能超过 500 个字符");
        }
        if (basic.QuestionRecommend?.Prompt?.Length > 2_000)
        {
            throw new ServiceException("问题推荐提示词不能超过 2000 个字符");
        }

        // 未知会话模式回退 default（与前端枚举解耦，避免脏值直接进快照）
        var chatMode = AiChatModes.Normalize(basic.ChatMode);
        return basic with
        {
            ChatMode = chatMode,
            OpenQuestions = questions,
            Commands = commands,
            QuestionRecommend = basic.QuestionRecommend is null
                ? null : basic.QuestionRecommend with { Prompt = basic.QuestionRecommend.Prompt }
        };
    }
}
