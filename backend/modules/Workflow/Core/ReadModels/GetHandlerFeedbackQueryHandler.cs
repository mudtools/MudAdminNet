using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>办理人名称回显 Handler（源 handlerFeedback：按存储前缀分组批量取名，保持入参顺序）</summary>
public sealed class GetHandlerFeedbackQueryHandler(IFreeSql fsql, ISystemDirectory directory)
    : IQueryHandler<GetHandlerFeedbackQuery, IReadOnlyList<HandlerFeedBackVo>>
{
    public async ValueTask<IReadOnlyList<HandlerFeedBackVo>> Handle(GetHandlerFeedbackQuery query,
        CancellationToken cancellationToken)
    {
        var storageIds = query.StorageIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToArray();
        if (storageIds.Length == 0)
        {
            return [];
        }

        var byType = new Dictionary<WorkflowAssigneeType, List<string>>();
        foreach (var storageId in storageIds)
        {
            var parsed = WorkflowAssigneeStorage.Parse(storageId);
            if (parsed is not { } item)
            {
                continue;
            }
            if (!byType.TryGetValue(item.Type, out var keys))
            {
                keys = [];
                byType[item.Type] = keys;
            }
            keys.Add(item.Key);
        }

        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (type, keys) in byType)
        {
            var ids = keys.Select(key => long.TryParse(key, out var parsedId) ? parsedId : 0L)
                .Where(id => id > 0).Distinct().ToArray();

            IReadOnlyDictionary<long, string> loaded = type switch
            {
                WorkflowAssigneeType.User => await directory.GetUserNamesAsync(ids, cancellationToken),
                WorkflowAssigneeType.Role => await directory.GetRoleNamesAsync(ids, cancellationToken),
                WorkflowAssigneeType.Dept => await directory.GetDeptNamesAsync(ids, cancellationToken),
                WorkflowAssigneeType.Post => await directory.GetPostNamesAsync(ids, cancellationToken),
                _ => new Dictionary<long, string>()
            };

            if (type == WorkflowAssigneeType.Spel)
            {
                var spels = await fsql.Select<FlowSpel>()
                    .Where(a => keys.Contains(a.ViewSpel))
                    .ToListAsync(a => new { a.ViewSpel, a.Remark }, cancellationToken);
                foreach (var spel in spels)
                {
                    names[spel.ViewSpel] = spel.Remark;
                }
                continue;
            }

            foreach (var (id, name) in loaded)
            {
                names[WorkflowAssigneeStorage.Build(type, id)] = name;
            }
        }

        return storageIds.Select(storageId =>
            new HandlerFeedBackVo(storageId, names.GetValueOrDefault(storageId))).ToList();
    }
}
