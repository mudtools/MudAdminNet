namespace MudAdmin.Api.Contracts.Dictionaries;

/// <summary>
/// 字典变更广播负载（dict:changed 主题与 SSE <c>dict-changed</c> 帧共用）。
/// <para><see cref="Types"/> 为空数组表示全量刷新（缓存被重置）；<see cref="Version"/> 为字符串，规避 long 的 JS 精度约束。</para>
/// </summary>
public sealed record DictChangedEvent(string Version, IReadOnlyList<string> Types);
