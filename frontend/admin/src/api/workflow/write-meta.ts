import type { WorkflowWriteMeta } from '@mud/workflow/core';

export type { WorkflowWriteMeta };

/**
 * 写请求元数据 → runtime.http 配置。
 * runtime.http 会把 idempotencyKey / expectedVersion 落成 Idempotency-Key 与 X-Expected-Version 请求头。
 */
export function toWorkflowWriteConfig(meta?: WorkflowWriteMeta) {
  if (!meta) return undefined;
  return {
    idempotencyKey: meta.idempotencyKey,
    ...(meta.expectedVersion === undefined
      ? {}
      : { expectedVersion: meta.expectedVersion }),
  };
}
