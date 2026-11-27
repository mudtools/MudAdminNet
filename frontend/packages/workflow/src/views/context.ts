import type { InjectionKey } from 'vue';

import type { WorkflowViewContext } from './api.js';

import { inject, provide } from 'vue';

export const workflowContextKey: InjectionKey<WorkflowViewContext> = Symbol(
  'mud-workflow-context',
);

/** 仅可在 setup 阶段调用；组合根也可直接 provide(workflowContextKey, context)。 */
export function provideWorkflowContext(context: WorkflowViewContext): void {
  provide(workflowContextKey, context);
}

export function useWorkflowContext(
  explicit?: WorkflowViewContext,
): WorkflowViewContext {
  const context = explicit ?? inject(workflowContextKey, null);
  if (!context) {
    throw new Error(
      '未提供工作流上下文。请用 WorkflowProvider 或 provideWorkflowContext 注入 API resolver 与权限判断。',
    );
  }
  return context;
}

export function useWorkflowApi(
  explicit?: WorkflowViewContext,
): WorkflowViewContext['api'] {
  return useWorkflowContext(explicit).api;
}
