using Microsoft.Extensions.AI;

using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>远程文件解析工具来源：白名单为空等同不启用（由解析器在调用期兜底）。</summary>
internal sealed class RemoteFileToolSource(IEnumerable<IAiRemoteFileParser> remoteFileParsers) : IAiToolSource
{
    public string Key => "remote-file";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var parser = remoteFileParsers.FirstOrDefault(item => item.Enabled);
        if (parser is null)
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>([]);
        }

        var items = new List<AiToolFunction>
        {
            new(AiToolDescriptors.Business(AiToolCatalog.ParseRemoteFileToolName,
                "下载并解析用户给出的远程文件（PDF/Word/Excel/PPT/HTML/Markdown/文本），返回抽取文本；仅支持 HTTPS 且域名在白名单内，图片/音频请改用附件"),
                AIFunctionFactory.Create((Func<string, string?, CancellationToken, Task<string>>)
                    parser.ParseJsonAsync, AiToolCatalog.ParseRemoteFileToolName,
                    "下载并解析用户给出的远程文件（PDF/Word/Excel/PPT/HTML/Markdown/文本），返回抽取文本；仅支持 HTTPS 且域名在白名单内，图片/音频请改用附件")),
        };

        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items
            .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
            .ToList());
    }
}
