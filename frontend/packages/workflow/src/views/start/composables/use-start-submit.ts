import type { WorkflowExecutionForm } from '../../../core/index.js';

import { BusinessException, UnauthorizedException } from '@mud/contracts/http';

import {
  getWorkflowTaskErrorCode,
  WORKFLOW_REVISION_CONFLICT,
} from '../../../core/index.js';

/** 提交失败的三种处理口径：权限收回、修订冲突、其他（普通 601 属其他）。 */
export type StartFailureKind = 'access' | 'other' | 'revision';

/** 提交必须使用详情返回的修订号，列表值可能与详情表单内容不同源。 */
export function expectedRevisionOf(
  form?: null | WorkflowExecutionForm,
): string {
  return (form?.form?.startContext?.designRevision ?? '').trim();
}

export function formVersionIdOf(form?: null | WorkflowExecutionForm): string {
  const versionId = form?.form?.startContext?.formVersionId;
  return versionId === undefined || versionId === null ? '' : String(versionId);
}

export function fieldPermissionsOf(form?: null | WorkflowExecutionForm) {
  return form?.form?.startContext?.fieldPermissions ?? form?.fieldPermissions;
}

export function classifyStartFailure(error: unknown): StartFailureKind {
  if (getWorkflowTaskErrorCode(error) === WORKFLOW_REVISION_CONFLICT) {
    return 'revision';
  }
  if (error instanceof UnauthorizedException) {
    return 'access';
  }
  if (error instanceof BusinessException) {
    return error.code === 401 || error.code === 403 ? 'access' : 'other';
  }
  return 'other';
}

export function startFailureMessage(
  error: unknown,
  kind: StartFailureKind,
): string {
  if (kind === 'revision') {
    return '流程已更新，请确认表单内容后重新提交';
  }
  if (kind === 'access') {
    return '该流程的发起权限已变更，请刷新后重试';
  }
  return error instanceof Error ? error.message : '流程发起失败，请稍后重试';
}
