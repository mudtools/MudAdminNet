namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>自定义 Header 解析结果（保存期校验与运行期构造共用，避免两份 JSON 解析漂移）。</summary>
internal sealed record WorkflowConnectorHeader(string Name, string Value);

/// <summary>签名参数解析结果；缺省值即内置 HMAC-SHA256 三头。</summary>
internal sealed record WorkflowConnectorSignature(string Algorithm, string Header, string TimestampHeader,
    string NonceHeader);
