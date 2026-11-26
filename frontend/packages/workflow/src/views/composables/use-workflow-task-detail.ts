import {
  computed,
  onScopeDispose,
  ref,
  toValue,
  watch,
} from 'vue';
import type { MaybeRefOrGetter } from 'vue';

import { projectWorkflowDetail } from '../../core/workflow-projection.js';
import type {
  FlowInfoResponse,
  FlowTaskInfo,
  WorkflowExecutionForm,
  WorkflowListItem,
  WorkflowTaskPanel,
} from '../../core/index.js';
import type {
  WorkflowApiResolver,
  WorkflowViewContext,
} from '../api.js';
import { useWorkflowContext } from '../context.js';

export interface UseWorkflowTaskDetailOptions {
  api?: WorkflowApiResolver;
  context?: WorkflowViewContext;
  hasEditAccess?: (codes: string[]) => boolean;
  immediate?: boolean;
  item: MaybeRefOrGetter<null | WorkflowListItem>;
  panel: WorkflowTaskPanel;
}

export function useWorkflowTaskDetail(options: UseWorkflowTaskDetailOptions) {
  const context = options.context ?? useWorkflowContext();
  const api = options.api ?? context.api;
  const taskDetail = ref<null | FlowTaskInfo>(null);
  const flowInfo = ref<null | FlowInfoResponse>(null);
  const executionForm = ref<null | WorkflowExecutionForm>(null);
  const formError = ref('');
  const error = ref('');
  const loading = ref(false);
  const reloadToken = ref(0);
  let requestToken = 0;
  let disposed = false;

  const projection = computed(() => {
    const item = toValue(options.item);
    return item
      ? projectWorkflowDetail({
          executionForm: executionForm.value,
          flowInfo: flowInfo.value,
          hasEditAccess: (
            options.hasEditAccess ?? ((codes) => context.hasAccess(codes))
          )(['workflow:task:edit']),
          item,
          panel: options.panel,
          taskDetail: taskDetail.value,
        })
      : null;
  });

  async function reload(): Promise<void> {
    const item = toValue(options.item);
    const token = ++requestToken;
    taskDetail.value = null;
    flowInfo.value = null;
    executionForm.value = null;
    formError.value = '';
    error.value = '';
    if (!item) {
      loading.value = false;
      return;
    }

    loading.value = true;
    const errors: string[] = [];
    const flowRequest = item.businessId
      ? api.task.flowInfo(item.businessId)
      : Promise.resolve(null);
    const taskRequest =
      options.panel === 'waiting'
        ? api.task.getTask(item.id)
        : Promise.resolve(null);
    const formRequest =
      item.formCustom === 'Y'
        ? api.task.loadForm(formSource(options.panel), item.id)
        : Promise.resolve(null);

    const [flowResult, taskResult, formResult] = await Promise.allSettled([
      flowRequest,
      taskRequest,
      formRequest,
    ]);
    if (disposed || token !== requestToken) return;

    if (flowResult.status === 'fulfilled') {
      flowInfo.value = flowResult.value;
    } else {
      errors.push(toErrorMessage(flowResult.reason, '审批轨迹加载失败'));
    }
    if (taskResult.status === 'fulfilled') {
      taskDetail.value = taskResult.value;
    } else {
      errors.push(toErrorMessage(taskResult.reason, '任务详情加载失败'));
    }
    if (formResult.status === 'fulfilled') {
      executionForm.value = formResult.value;
    } else {
      formError.value = toErrorMessage(formResult.reason, '表单数据加载失败');
    }
    error.value = [...new Set(errors)].join('；');
    loading.value = false;
  }

  watch(
    () => [toValue(options.item), options.panel, reloadToken.value],
    () => {
      void reload();
    },
    { immediate: options.immediate ?? true },
  );

  onScopeDispose(() => {
    disposed = true;
    requestToken += 1;
  });

  return {
    error,
    executionForm,
    flowInfo,
    formError,
    loading,
    projection,
    reload,
    taskDetail,
  };
}

function formSource(panel: WorkflowTaskPanel) {
  if (panel === 'instances') return 'instance';
  if (panel === 'waiting') return 'task';
  return 'history';
}

function toErrorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message ? error.message : fallback;
}
