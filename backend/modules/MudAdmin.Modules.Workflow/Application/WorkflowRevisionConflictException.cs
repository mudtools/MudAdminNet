using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 设计修订号冲突：仍是 601 警告码，但带稳定 errorCode，
/// 前端据此区分「设计器/发起页需要刷新」与普通并发冲突。
/// </summary>
public sealed class WorkflowRevisionConflictException()
    : ConcurrencyConflictException("流程定义已被其他操作修改，请刷新后重试", ErrorCodes.WorkflowRevisionConflict);
