using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// Agentic 检索预算口径：档位常量、未知深度归一、
/// 轮次与部署/工具预算取 min（被钳制时告警）、次数/字符任一耗尽即停。
/// </summary>
public sealed class AiAgenticBudgetTests
{
    [Fact]
    public void 默认档位取medium()
    {
        var budget = Create(depth: null);

        Assert.Equal(6, budget.MaxRounds);
        Assert.Equal(TimeSpan.FromSeconds(60), budget.MaxWallClock);
        Assert.Equal(32_000, budget.MaxRetrievedChars);
        Assert.Equal(2, budget.MaxSameCall);
        Assert.Equal(AiAgenticDepths.Medium, budget.Depth);
    }

    [Theory]
    [InlineData(AiAgenticDepths.Low, 4, 16_000, AiAgenticDepths.Low)]
    [InlineData(AiAgenticDepths.High, 8, 64_000, AiAgenticDepths.High)]
    [InlineData("unknown", 6, 32_000, AiAgenticDepths.Medium)]
    public void 档位映射与未知归一(string depth, int rounds, int chars, string expectedDepth)
    {
        var budget = Create(depth);

        Assert.Equal(rounds, budget.MaxRounds);
        Assert.Equal(chars, budget.MaxRetrievedChars);
        Assert.Equal(expectedDepth, budget.Depth);
    }

    [Fact]
    public void 轮次被部署上限与工具调用上限取min钳制()
    {
        var options = Options(agenticMaxRounds: 2, maxCallsPerTurn: 5);

        var budget = AiAgenticBudget.Create(AiAgenticDepths.High, options, NullLogger.Instance);

        Assert.Equal(2, budget.MaxRounds);
    }

    [Fact]
    public void 轮次被工具调用上限钳制()
    {
        var options = Options(agenticMaxRounds: 9, maxCallsPerTurn: 3);

        var budget = AiAgenticBudget.Create(AiAgenticDepths.Medium, options, NullLogger.Instance);

        Assert.Equal(3, budget.MaxRounds);
    }

    [Fact]
    public void 未被钳制时不输出告警()
    {
        var logger = new CapturingLogger();
        var options = Options(agenticMaxRounds: 9, maxCallsPerTurn: 9);

        AiAgenticBudget.Create(AiAgenticDepths.Medium, options, logger);

        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void 被钳制时输出告警且记录期望与实际值()
    {
        var logger = new CapturingLogger();
        var options = Options(agenticMaxRounds: 1, maxCallsPerTurn: 9);

        var budget = AiAgenticBudget.Create(AiAgenticDepths.High, options, logger);

        Assert.Equal(1, budget.MaxRounds);
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("8", warning);
        Assert.Contains("1", warning);
    }

    [Fact]
    public void 次数或字符任一耗尽即停()
    {
        var budget = Create(AiAgenticDepths.Low);

        Assert.False(budget.IsExhausted(3, 15_999));
        Assert.True(budget.IsExhausted(4, 0));
        Assert.True(budget.IsExhausted(0, 16_000));
    }

    private static AiAgenticBudget Create(string? depth) => AiAgenticBudget.Create(depth, Options(), NullLogger.Instance);

    private static AiOptions Options(int agenticMaxRounds = 10, int maxCallsPerTurn = 8) => new()
    {
        Rag = new AiRagOptions { AgenticMaxRounds = agenticMaxRounds },
        Tools = new AiToolRuntimeOptions { MaxCallsPerTurn = maxCallsPerTurn }
    };

    private sealed class CapturingLogger : ILogger<AiAgenticBudget>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
