using System.Diagnostics.Metrics;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 指标测量采集器：按 Meter 名订阅并在内存中留存测量值，供用例断言埋点是否真实发生、
/// 标签取值是否符合闭合集合口径。仅测试工程使用，不参与生产可观测装配。
/// </summary>
internal sealed class TestMetricRecorder : IDisposable
{
    private readonly MeterListener _listener = new();

    public List<Measurement> Measurements { get; } = [];

    public TestMetricRecorder(string meterName)
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (string.Equals(instrument.Meter.Name, meterName, StringComparison.Ordinal))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };

        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            Add(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            Add(instrument, value, tags));

        _listener.Start();
    }

    public void Dispose() => _listener.Dispose();

    /// <summary>取指定 instrument 的全部测量（按发生顺序）。</summary>
    public IReadOnlyList<Measurement> Of(string instrumentName)
        => Measurements.Where(measurement => string.Equals(measurement.Instrument, instrumentName,
            StringComparison.Ordinal)).ToList();

    private void Add(Instrument instrument, object value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        => Measurements.Add(new Measurement(instrument.Name, value, tags.ToArray()));

    public readonly record struct Measurement(string Instrument, object Value,
        KeyValuePair<string, object?>[] Tags);

    /// <summary>读取标签值；缺失返回空串，避免断言侧重复判空。</summary>
    public static string Tag(Measurement measurement, string key)
        => measurement.Tags.FirstOrDefault(pair => string.Equals(pair.Key, key, StringComparison.Ordinal)).Value?
            .ToString() ?? string.Empty;
}
