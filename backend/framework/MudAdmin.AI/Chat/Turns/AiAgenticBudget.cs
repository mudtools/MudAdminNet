using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// Agentic 五维检索预算：深度档位给出轮次、模型步数、工具调用次数、墙钟与字符上限，
/// 分别与全局硬上限取 min（不与普通工具单轮次数上限混算；档位超硬上限时告警并钳制）。
/// </summary>
public sealed partial record AiAgenticBudget(
    int MaxRounds,
    int MaxModelSteps,
    int MaxToolCalls,
    TimeSpan MaxWallClock,
    int MaxRetrievedChars,
    string Depth,
    int MaxSameCall = 2)
{
    internal static AiAgenticBudget Create(string? depth, AiOptions options, ILogger logger)
    {
        var agentic = options.Rag.Agentic;
        var level = AiAgenticDepths.Normalize(depth);
        var tier = level switch
        {
            AiAgenticDepths.Low => agentic.DepthBudgets.Low,
            AiAgenticDepths.High => agentic.DepthBudgets.High,
            _ => agentic.DepthBudgets.Medium
        };

        var rounds = ClampDimension(tier.MaxRounds, agentic.MaxRounds, level, "MaxRounds", logger);
        var steps = ClampDimension(tier.MaxModelSteps, agentic.MaxModelSteps, level, "MaxModelSteps", logger);
        var toolCalls = ClampDimension(tier.MaxToolCalls, agentic.MaxToolCalls, level, "MaxToolCalls", logger);
        var wallSeconds = ClampDimension(tier.WallClockSeconds, agentic.MaxWallClockSeconds, level,
            "WallClockSeconds", logger);
        var chars = ClampDimension(tier.MaxRetrievedChars, agentic.MaxRetrievedChars, level,
            "MaxRetrievedChars", logger);

        return new AiAgenticBudget(rounds, steps, toolCalls, TimeSpan.FromSeconds(wallSeconds), chars,
            level, Math.Max(1, agentic.MaxSameCall));
    }

    /// <summary>轮次、工具次数或字符任一耗尽即不可继续检索；墙钟由账本按 <see cref="MaxWallClock"/> 独立判定。</summary>
    public bool IsExhausted(int completedSearchCalls, int retrievedChars)
        => completedSearchCalls >= MaxRounds || retrievedChars >= MaxRetrievedChars;

    private static int ClampDimension(int expected, int hardCap, string depth, string dimension, ILogger logger)
    {
        var effectiveCap = Math.Max(1, hardCap);
        var clamped = Math.Clamp(Math.Max(1, expected), 1, effectiveCap);
        if (clamped != expected && logger.IsEnabled(LogLevel.Warning))
        {
            Log.LogBudgetClamped(logger, depth, dimension, expected, clamped);
        }

        return clamped;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Agentic 检索深度 {Depth} 的预算维度 {Dimension} 上限 {Expected} 被全局硬上限钳制为 {Actual}")]
        public static partial void LogBudgetClamped(ILogger logger, string depth, string dimension, int expected,
            int actual);
    }
}
