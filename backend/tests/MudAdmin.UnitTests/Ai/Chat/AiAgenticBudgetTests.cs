using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// Agentic 五维检索预算口径：深度档位表解析、与全局硬上限取 min（不与普通工具调用次数混算）、
/// 超限告警、次数/字符耗尽判定。
/// </summary>
public sealed class AiAgenticBudgetTests
{
    [Fact]
    public void 默认档位取medium五维()
    {
        var budget = Create(depth: null);

        Assert.Equal(8, budget.MaxRounds);
        Assert.Equal(20, budget.MaxModelSteps);
        Assert.Equal(60, budget.MaxToolCalls);
        Assert.Equal(TimeSpan.FromSeconds(120), budget.MaxWallClock);
        Assert.Equal(64_000, budget.MaxRetrievedChars);
        Assert.Equal(2, budget.MaxSameCall);
        Assert.Equal(AiAgenticDepths.Medium, budget.Depth);
    }

    [Theory]
    [InlineData(AiAgenticDepths.Low, 4, 10, 30, 60, 32_000)]
    [InlineData(AiAgenticDepths.High, 16, 40, 120, 300, 160_000)]
    public void 档位映射解析五维(string depth, int rounds, int steps, int toolCalls, int wallSeconds, int chars)
    {
        var budget = Create(depth);

        Assert.Equal(rounds, budget.MaxRounds);
        Assert.Equal(steps, budget.MaxModelSteps);
        Assert.Equal(toolCalls, budget.MaxToolCalls);
        Assert.Equal(TimeSpan.FromSeconds(wallSeconds), budget.MaxWallClock);
        Assert.Equal(chars, budget.MaxRetrievedChars);
    }

    [Fact]
    public void 未知档位归一到medium()
        => Assert.Equal(AiAgenticDepths.Medium, Create("unknown").Depth);

    [Fact]
    public void 不与普通工具单轮调用次数上限取min()
    {
        var options = new AiOptions
        {
            Tools = new AiToolRuntimeOptions { MaxCallsPerTurn = 1 }
        };

        var budget = AiAgenticBudget.Create(AiAgenticDepths.High, options, NullLogger.Instance);

        Assert.Equal(120, budget.MaxToolCalls);
        Assert.Equal(16, budget.MaxRounds);
    }

    [Fact]
    public void 超全局硬上限时逐维钳制并告警()
    {
        var logger = new CapturingLogger();
        var options = new AiOptions();
        options.Rag.Agentic.MaxRounds = 5;
        options.Rag.Agentic.DepthBudgets.High.MaxRounds = 12;
        options.Rag.Agentic.DepthBudgets.High.MaxToolCalls = 200;

        var budget = AiAgenticBudget.Create(AiAgenticDepths.High, options, logger);

        Assert.Equal(5, budget.MaxRounds);
        Assert.Equal(120, budget.MaxToolCalls);
        Assert.NotEmpty(logger.Warnings);
        Assert.Contains(logger.Warnings, item => item.Contains("12", StringComparison.Ordinal) && item.Contains('5'));
    }

    [Fact]
    public void 档位内未超硬上限不输出告警()
    {
        var logger = new CapturingLogger();

        AiAgenticBudget.Create(AiAgenticDepths.Medium, new AiOptions(), logger);

        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void 次数或字符任一耗尽即停()
    {
        var budget = Create(AiAgenticDepths.Low);

        Assert.False(budget.IsExhausted(3, 31_999));
        Assert.True(budget.IsExhausted(4, 0));
        Assert.True(budget.IsExhausted(0, 32_000));
    }

    private static AiAgenticBudget Create(string? depth)
        => AiAgenticBudget.Create(depth, new AiOptions(), NullLogger.Instance);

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
