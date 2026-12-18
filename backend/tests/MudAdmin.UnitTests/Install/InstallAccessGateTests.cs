using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Install;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Install;

/// <summary>安装入口闸门的令牌定长比较、失败锁定、并发运行槽与互斥区语义。</summary>
public sealed class InstallAccessGateTests
{
    [Fact]
    public async Task 连续五次令牌错误后应锁定十分钟()
    {
        var (gate, store, _, clock) = Create();
        try
        {
            var state = await store.EnsureAsync(CancellationToken.None);
            state.Token = "secret-token";
            var now = clock.GetUtcNow();

            for (var attempt = 0; attempt < 5; attempt++)
            {
                await Assert.ThrowsAsync<ServiceException>(() => gate.EnsureTokenAsync(state, "wrong", false,
                    CancellationToken.None));
            }

            Assert.NotNull(state.LockedUntil);
            Assert.Equal(now.AddMinutes(10), state.LockedUntil);
            await Assert.ThrowsAsync<ServiceException>(() => gate.EnsureTokenAsync(state, "secret-token", false,
                CancellationToken.None));
        }
        finally
        {
            gate.Dispose();
        }
    }

    [Fact]
    public async Task 正确令牌应清空失败计数()
    {
        var (gate, store, _, clock) = Create();
        try
        {
            var state = await store.EnsureAsync(CancellationToken.None);
            state.Token = "secret-token";

            await Assert.ThrowsAsync<ServiceException>(() => gate.EnsureTokenAsync(state, "wrong", false,
                CancellationToken.None));

            var verified = await gate.EnsureTokenAsync(state, "secret-token", false, CancellationToken.None);

            Assert.Equal(0, verified.TokenFailures);
        }
        finally
        {
            gate.Dispose();
        }
    }

    [Theory]
    [InlineData("secret", "secret", true)]
    [InlineData("secret", "secret2", false)]
    [InlineData("secret", "", false)]
    [InlineData(null, null, false)]
    public void 令牌比较应定长且区分内容(string? input, string? expected, bool matched)
        => Assert.Equal(matched, InstallAccessGate.TokenMatches(input, expected));

    [Fact]
    public async Task 并发互斥区不应重叠执行()
    {
        var (gate, _, _, _) = Create();
        try
        {
            var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondEntered = false;

            var first = gate.RunExclusiveAsync(async ct =>
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task;
            }, CancellationToken.None);
            await firstStarted.Task;

            var second = gate.RunExclusiveAsync(async ct =>
            {
                secondEntered = true;
            }, CancellationToken.None);

            // 第一个临界区未释放时，第二个必须仍在等待
            await Task.Delay(100);
            Assert.False(secondEntered);

            releaseFirst.TrySetResult();
            await Task.WhenAll(first, second);
            Assert.True(secondEntered);
        }
        finally
        {
            gate.Dispose();
        }
    }

    [Fact]
    public async Task 已安装状态应免令牌放行()
    {
        var (gate, store, _, _) = Create();
        try
        {
            var state = await store.EnsureAsync(CancellationToken.None);
            state.Status = InstallStatuses.Installed;

            var verified = await gate.EnsureTokenAsync(state, "wrong-token", false, CancellationToken.None);

            Assert.Same(state, verified);
        }
        finally
        {
            gate.Dispose();
        }
    }

    [Fact]
    public async Task 本机访问应按配置豁免令牌()
    {
        var (gate, store, _, _) = Create(allowLocalTokenBypass: true);
        try
        {
            var state = await store.EnsureAsync(CancellationToken.None);
            state.Token = "secret-token";

            var verified = await gate.EnsureTokenAsync(state, null, localRequest: true, CancellationToken.None);

            Assert.Same(state, verified);
            Assert.Equal(0, verified.TokenFailures);
        }
        finally
        {
            gate.Dispose();
        }
    }

    [Fact]
    public void 运行槽同一时刻只允许一个任务()
    {
        var (gate, _, _, _) = Create();
        try
        {
            Assert.False(gate.IsRunActive);
            Assert.True(gate.TryBeginRun());
            Assert.True(gate.IsRunActive);
            Assert.False(gate.TryBeginRun());

            gate.EndRun();
            Assert.False(gate.IsRunActive);
            Assert.True(gate.TryBeginRun());
            gate.EndRun();
        }
        finally
        {
            gate.Dispose();
        }
    }

    [Fact]
    public async Task 互斥区应在释放后允许下一次进入()
    {
        var (gate, _, _, _) = Create();
        try
        {
            var first = await gate.RunExclusiveAsync(ct => Task.FromResult(1), CancellationToken.None);
            var second = await gate.RunExclusiveAsync(ct => Task.FromResult(2), CancellationToken.None);

            Assert.Equal(1, first);
            Assert.Equal(2, second);
        }
        finally
        {
            gate.Dispose();
        }
    }

    private static (InstallAccessGate Gate, InstallStateStore Store, InstallJournal Journal, FakeTimeProvider Clock)
        Create(bool allowLocalTokenBypass = false)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"mudadmin-gate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var options = new InstallOptions
        {
            ContentRoot = directory,
            StateFile = Path.Combine(directory, "install-state.json"),
            LogFile = Path.Combine(directory, "install.log"),
            AllowLocalTokenBypass = allowLocalTokenBypass
        };
        var wrapped = Options.Create(options);
        var store = new InstallStateStore(wrapped);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var journal = new InstallJournal(store, wrapped, clock, NullLogger<InstallJournal>.Instance);
        var gate = new InstallAccessGate(store, wrapped, journal, clock);
        return (gate, store, journal, clock);
    }

    /// <summary>固定时钟（仅推进读取值，不依赖真实系统时间）。</summary>
    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;
    }
}
