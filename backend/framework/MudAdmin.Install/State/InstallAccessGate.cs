using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

namespace MudAdmin.Install;

/// <summary>
/// 安装入口的并发与令牌闸门：
/// <list type="bullet">
/// <item><see cref="RunExclusiveAsync{T}"/> 只保护短临界区（状态读取/落盘、报告下载），不在后台整段安装期间持有；</item>
/// <item><see cref="TryBeginRun"/> / <see cref="EndRun"/> 防止同一时刻启动第二个后台安装；</item>
/// <item><see cref="EnsureTokenAsync"/> 负责令牌定长比较、失败计数持久化与锁定。</item>
/// </list>
/// 所有字段均为只读并发原语（闸门单例，不保存请求级状态）。
/// </summary>
public sealed class InstallAccessGate : IDisposable
{
    private const int TokenFailureLimit = 5;
    private static readonly TimeSpan TokenLockDuration = TimeSpan.FromMinutes(10);

    private readonly InstallStateStore _store;
    private readonly InstallOptions _options;
    private readonly InstallJournal _journal;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _exclusive = new(1, 1);
    private readonly SemaphoreSlim _runSlot = new(1, 1);

    public InstallAccessGate(InstallStateStore store, IOptions<InstallOptions> options, InstallJournal journal,
        TimeProvider timeProvider)
    {
        _store = store;
        _options = options.Value;
        _journal = journal;
        _timeProvider = timeProvider;
    }

    /// <summary>是否已有后台安装任务在执行。</summary>
    public bool IsRunActive => _runSlot.CurrentCount == 0;

    /// <summary>在互斥区内执行短临界区操作（不跨越长时间 IO）。</summary>
    public async Task RunExclusiveAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        await _exclusive.WaitAsync(cancellationToken);
        try
        {
            await action(cancellationToken);
        }
        finally
        {
            _exclusive.Release();
        }
    }

    /// <summary>在互斥区内执行短临界区操作并返回结果（不跨越长时间 IO）。</summary>
    public async Task<T> RunExclusiveAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        await _exclusive.WaitAsync(cancellationToken);
        try
        {
            return await action(cancellationToken);
        }
        finally
        {
            _exclusive.Release();
        }
    }

    /// <summary>尝试占用后台安装槽位（同一时刻只允许一个安装任务；非阻塞）。</summary>
    public bool TryBeginRun() => _runSlot.Wait(0);

    /// <summary>释放后台安装槽位。</summary>
    public void EndRun()
    {
        try
        {
            _runSlot.Release();
        }
        catch (SemaphoreFullException)
        {
            // 槽位已空（异常路径重复释放）时忽略
        }
    }

    /// <summary>
    /// 校验安装令牌：已安装状态默认放行；本机访问按配置豁免；连续失败达到上限锁定 10 分钟（状态持久化）。
    /// </summary>
    public async Task<InstallState> EnsureTokenAsync(InstallState state, string? token, bool localRequest,
        CancellationToken cancellationToken, bool allowInstalled = true)
    {
        if (allowInstalled && state.Status == InstallStatuses.Installed)
        {
            return state;
        }

        if (localRequest && _options.AllowLocalTokenBypass)
        {
            return state;
        }

        var now = _timeProvider.GetUtcNow();
        if (state.LockedUntil.HasValue && state.LockedUntil.Value > now)
        {
            throw new ServiceException($"安装入口已锁定，请于 {state.LockedUntil.Value:HH:mm} 后重试");
        }

        if (TokenMatches(token, state.Token))
        {
            if (state.TokenFailures != 0)
            {
                state.TokenFailures = 0;
                await _store.WriteAsync(state, cancellationToken);
            }

            return state;
        }

        state.TokenFailures++;
        if (state.TokenFailures >= TokenFailureLimit)
        {
            state.LockedUntil = now.Add(TokenLockDuration);
            state.TokenFailures = 0;
        }

        await _store.WriteAsync(state, cancellationToken);
        await _journal.AppendLogAsync("安装令牌校验失败", cancellationToken);
        throw new ServiceException(string.IsNullOrEmpty(token)
            ? "请输入安装令牌（可在服务启动日志中找到）"
            : "安装令牌不正确，请核对服务启动日志中的令牌");
    }

    /// <summary>定长比较，避免通过响应时间猜测令牌。</summary>
    internal static bool TokenMatches(string? input, string? expected)
    {
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        var left = Encoding.UTF8.GetBytes(input);
        var right = Encoding.UTF8.GetBytes(expected);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    /// <summary>释放闸门自身信号量（DI 单例释放时调用一次）。</summary>
    public void Dispose()
    {
        _exclusive.Dispose();
        _runSlot.Dispose();
    }
}
