using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

using MudAdmin.AI.Models;
namespace MudAdmin.AI.Recommendation;

/// <summary>
/// 推荐问题生成（docs/需求说明-05-AI.md）：
/// 主回答结束后用轻量提示词并行生成 3 条追问，独立超时（默认 2s），
/// 失败/超时静默返回空集合；<b>不写 sys_ai_usage、不占配额、不进入对话历史</b>。
/// <para>
/// <b>指令三级降级</b>（docs/需求说明-05-AI.md）：智能体 <c>Basic.QuestionRecommend.Prompt</c> →
/// 平台槽位 <c>chat.followup</c> → 内置常量；<c>{{maxQuestions}}</c>/<c>{{maxChars}}</c> 由部署配置注入。
/// </para>
/// </summary>
public sealed partial class AiQuestionRecommender(
    IAiChatClientProvider clientProvider,
    IOptionsMonitor<AiOptions> options,
    ILogger<AiQuestionRecommender> logger,
    IAiPromptSlotProvider? slotProvider = null) : IAiQuestionRecommender
{
    private const int MaxAnswerChars = 1_500;
    private const int MaxPromptChars = 2_000;

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    /// <summary>内置指令：智能体未定制且槽位不可用时的回退值（与 <see cref="AiPromptSlots"/> 同源）。</summary>
    private static string BuiltInInstruction => AiPromptSlots.BuiltIn(AiPromptSlots.FollowUp);

    public async Task<IReadOnlyList<string>> RecommendAsync(AiQuestionRecommendRequest request,
        CancellationToken ct = default)
    {
        var settings = options.CurrentValue.Recommendation;
        if (!settings.Enabled || string.IsNullOrWhiteSpace(request.Answer))
        {
            return [];
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(200, settings.TimeoutMs)));
        try
        {
            var client = clientProvider.GetClient(request.Model);
            var chatOptions = new ChatOptions
            {
                Temperature = 0.3f,
                MaxOutputTokens = Math.Max(120, settings.MaxQuestions * 48)
            };
            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, await BuildInstructionsAsync(request.Prompt, settings, ct)),
                new(ChatRole.User, BuildUserPrompt(request.UserQuestion, request.Answer))
            };

            var response = await client.GetResponseAsync(messages, chatOptions, timeout.Token);
            return Parse(response.Text, settings);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.LogTimeout(logger, settings.TimeoutMs);
            return [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogFailed(logger, ex);
            return [];
        }
    }

    /// <summary>
    /// 指令三级降级：智能体定制 → 槽位资产 → 内置常量；后两者渲染 <c>{{maxQuestions}}</c>/<c>{{maxChars}}</c>。
    /// </summary>
    private async Task<string> BuildInstructionsAsync(string? customPrompt, AiRecommendationOptions settings,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(customPrompt))
        {
            var trimmed = customPrompt.Trim();
            return trimmed.Length <= MaxPromptChars ? trimmed : trimmed[..MaxPromptChars];
        }

        var template = BuiltInInstruction;
        if (slotProvider is not null)
        {
            var content = await slotProvider.ResolveAsync(AiPromptSlots.FollowUp, ct);
            if (!string.IsNullOrWhiteSpace(content))
            {
                template = content;
            }
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["maxQuestions"] = settings.MaxQuestions.ToString(CultureInfo.InvariantCulture),
            ["maxChars"] = settings.MaxQuestionChars.ToString(CultureInfo.InvariantCulture)
        };
        return PromptTemplate.Render(template, values);
    }

    private static string BuildUserPrompt(string question, string answer)
    {
        var trimmedAnswer = answer.Trim();
        if (trimmedAnswer.Length > MaxAnswerChars)
        {
            trimmedAnswer = trimmedAnswer[..MaxAnswerChars];
        }

        return $"用户问题：{question.Trim()}\n\n助手回答：{trimmedAnswer}";
    }

    /// <summary>解析 JSON 数组；容忍 Markdown 代码块与行内编号，去空、去重、限长。</summary>
    private static List<string> Parse(string? text, AiRecommendationOptions settings)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var candidates = new List<string>();
        var start = text.IndexOf('[');
        var end = text.LastIndexOf(']');
        if (start >= 0 && end > start)
        {
            try
            {
                var array = JsonSerializer.Deserialize<string[]>(text[start..(end + 1)], JsonOptions);
                if (array is not null)
                {
                    candidates.AddRange(array);
                }
            }
            catch (JsonException)
            {
                // 落到按行解析
            }
        }

        if (candidates.Count == 0)
        {
            candidates.AddRange(Regex.Split(text, @"[\r\n]+"));
        }

        var result = new List<string>(settings.MaxQuestions);
        foreach (var candidate in candidates)
        {
            var value = Normalize(candidate);
            if (value.Length == 0 || value.Length > settings.MaxQuestionChars)
            {
                continue;
            }
            if (!result.Contains(value, StringComparer.Ordinal))
            {
                result.Add(value);
            }
            if (result.Count >= settings.MaxQuestions)
            {
                break;
            }
        }

        return result;
    }

    private static string Normalize(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return string.Empty;
        }

        var value = candidate.Trim().Trim('"', '\'', '“', '”', '‘', '’', '-', '*', ' ');
        value = QuestionTextPatterns.NumberPrefix().Replace(value, string.Empty);
        return value.Trim();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "推荐问题生成超时（{TimeoutMs}ms），本轮不下发")]
        public static partial void LogTimeout(ILogger logger, int timeoutMs);

        [LoggerMessage(Level = LogLevel.Debug, Message = "推荐问题生成失败，本轮不下发")]
        public static partial void LogFailed(ILogger logger, Exception exception);
    }
}
