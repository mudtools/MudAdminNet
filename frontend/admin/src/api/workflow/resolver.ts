import { runtime } from '@/runtime';
import { createWorkflowApiResolver } from '@mud/workflow/api';

/**
 * 管理端工作流 API 组合根。
 * 共享实现只依赖注入的客户端；管理端不提供请假示例与字典缓存能力。
 */
export const workflowApiResolver = createWorkflowApiResolver({
  client: runtime.http,
});
