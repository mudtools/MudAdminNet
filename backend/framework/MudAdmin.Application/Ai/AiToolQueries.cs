using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai;

/// <summary>AI 工具清单（GET /ai/tool/list；含需授权工具与可授权角色）</summary>
public sealed record GetAiToolListQuery : IQuery<AiToolListResult>;
