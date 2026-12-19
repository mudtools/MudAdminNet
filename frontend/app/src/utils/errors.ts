import type { AppErrorReport } from '@/types/events';
import type { AppEventBus } from '@/utils/event-bus';

import { $t as t } from '@/locales';
import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import { WORKFLOW_TASK_STALE } from '@mud/workflow/core';

export class TaskStaleError extends Error {
  readonly code = WORKFLOW_TASK_STALE;

  constructor(message = t('pages.app.errors.taskStale')) {
    super(message);
    this.name = 'TaskStaleError';
  }
}

/**
 * 只有「明确断网」才判为离线。
 *
 * 过去把任意 `TypeError` 都当成离线，会把渲染期空指针、JSON 解析失败等代码缺陷
 * 误报成「网络已断开」，用户看到的提示与真实原因完全不符。
 */
const OFFLINE_MESSAGE =
  /network error|failed to fetch|load failed|network request failed|internet disconnected|networkerror|net::err_/i;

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
  return code === 'ERR_NETWORK' || OFFLINE_MESSAGE.test(message);
}

export function isTimeoutError(error: unknown) {
  const value = error as undefined | { code?: unknown; message?: unknown };
  return (
    value?.code === 'ECONNABORTED' ||
    /timeout|timed out/i.test(String(value?.message ?? ''))
  );
}

export function errorMessage(error: unknown, online = true) {
  if (!online || isOfflineError(error))
    return t('pages.app.common.networkOffline');
  if (isTimeoutError(error)) return t('pages.app.common.requestTimeout');
  // 只透出服务端业务文案（中文）与自定义任务错误；原始异常 message 往往是
  // 英文技术信息（如 "Cannot read properties of undefined"），不应直接展示给用户。
  if (
    error instanceof BusinessException ||
    error instanceof UnauthorizedException ||
    error instanceof TaskStaleError
  ) {
    return error.message || t('pages.app.common.actionFailed');
  }
  return t('pages.app.common.actionFailed');
}

/** 动态导入（路由懒加载 chunk）失败：网络抖动或发版后旧 chunk 失效。 */
export function isChunkLoadError(error: unknown) {
  const value = error as undefined | { message?: unknown; name?: unknown };
  const name = String(value?.name ?? '');
  const message = String(value?.message ?? '');
  return (
    name === 'ChunkLoadError' ||
    /failed to fetch dynamically imported module|importing a module script failed|unable to preload css/i.test(
      message,
    )
  );
}

/**
 * 统一错误上报入口（控制台 + 事件总线）。
 *
 * 目前没有真实上报通道，先保证「错误不再被静默吞掉」：写控制台便于真机排查，
 * 同时发 `app:error` 事件，后续接埋点/上报只需在总线监听处挂一个消费者。
 */
export function createAppErrorReporter(eventBus: AppEventBus) {
  return function reportAppError(
    scope: AppErrorReport['scope'],
    error: unknown,
    path?: string,
  ) {
    const value = error as
      undefined | { message?: unknown; name?: unknown; stack?: unknown };
    const report: AppErrorReport = {
      message: String(
        value?.message ?? error ?? t('pages.app.common.unknownError'),
      ),
      name: String(
        value?.name ??
          (error instanceof Error ? 'Error' : t('pages.app.common.unknown')),
      ),
      scope,
      timestamp: Date.now(),
      ...(path ? { path } : {}),
      ...(typeof value?.stack === 'string' ? { stack: value.stack } : {}),
    };
    console.error(`[${report.scope}] ${report.message}`, error);
    eventBus.emit('app:error', report);
    return report;
  };
}
