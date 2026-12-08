using Microsoft.ML.OnnxRuntime;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>ONNX 推理会话 + 输入名/方图边长（由模型输入维度推导，缺省回退）。</summary>
internal sealed class YoloModelSession : IDisposable
{
    public required string Path { get; init; }

    public required InferenceSession Session { get; init; }

    public required string InputName { get; init; }

    public required int Size { get; init; }

    public static YoloModelSession Load(string path, int fallbackSize)
    {
        var session = new InferenceSession(path, new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        });
        var input = session.InputMetadata.First();
        var dimensions = input.Value.Dimensions;
        var size = dimensions.Length >= 2 && dimensions[^1] > 0 ? dimensions[^1] : fallbackSize;
        return new YoloModelSession
        {
            Path = path,
            Session = session,
            InputName = input.Key,
            Size = size
        };
    }

    public void Dispose() => Session.Dispose();
}
