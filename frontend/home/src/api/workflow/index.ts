import type { WorkflowDictOption } from '@mud/workflow/core';

import { runtime } from '@/runtime';
import { createWorkflowApiResolver } from '@mud/workflow/api';

/** 字典选项进程内缓存：业务端多处表单共用同一字典，避免重复请求。 */
const dictOptionCache = new Map<string, Promise<WorkflowDictOption[]>>();

/**
 * 业务端工作流 API 组合根。
 * 相对管理端额外注入字典缓存与请假示例能力。
 */
export const workflowApiResolver = createWorkflowApiResolver({
  client: runtime.http,
  dictCache: dictOptionCache,
  leave: true,
});
