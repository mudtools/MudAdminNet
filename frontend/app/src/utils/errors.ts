import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import { WORKFLOW_TASK_STALE } from '@mud/workflow/core';

export class TaskStaleError extends Error {
  readonly code = WORKFLOW_TASK_STALE;

  constructor(message = '任务已被他人办理，请刷新后重试。') {
    super(message);
    this.name = 'TaskStaleError';
  }
}

export function getBusinessCode(error: unknown) {
  if (typeof error !== 'object' || error === null) return undefined;
  const code = (error as { code?: unknown }).code;
  return typeof code === 'number' || typeof code === 'string'
    ? code
    : undefined;
}

export function isOfflineError(error: unknown) {
  if (
    error instanceof BusinessException ||
    error instanceof UnauthorizedException
  ) {
    return false;
  }
  if (typeof navigator !== 'undefined' && navigator.onLine === false)
    return true;

  const value = error as
    | undefined
    | { code?: unknown; message?: unknown; name?: unknown; response?: unknown };
  if (value?.response) return false;
  const code = String(value?.code ?? '');
  const message = String(value?.message ?? '');
  const name = String(value?.name ?? '');
  return (
    code === 'ERR_NETWORK' ||
    name === 'TypeError' ||
    /network error|failed to fetch|load failed|network request failed|internet disconnected/i.test(
      message,
    )
  );
}

export function isTimeoutError(error: unknown) {
  const value = error as undefined | { code?: unknown; message?: unknown };
  return (
    value?.code === 'ECONNABORTED' ||
    /timeout|timed out/i.test(String(value?.message ?? ''))
  );
}

export function isForbiddenError(error: unknown) {
  return (
    getBusinessCode(error) === 403 ||
    (typeof error === 'object' &&
      error !== null &&
      (error as { response?: { status?: number } }).response?.status === 403)
  );
}

export function errorMessage(error: unknown, online = true) {
  if (!online || isOfflineError(error)) return '网络已断开，请恢复连接后重试。';
  if (isTimeoutError(error)) return '请求超时，请重试。';
  if (error instanceof Error && error.message) return error.message;
  return '操作失败，请稍后重试。';
}
