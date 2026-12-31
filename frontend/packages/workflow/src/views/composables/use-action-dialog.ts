import type {
  FlowTaskInfo,
  NextNodeInfo,
  WorkflowDirectoryUser,
  WorkflowTaskAction,
} from '../../core/index.js';
import type { WorkflowViewContext } from '../api.js';
import type { WorkflowAttachmentFile } from '../task/WorkflowAttachmentCopy.vue';
import type { WorkflowTaskActionInput } from './use-workflow-task-actions.js';

import { computed, reactive, ref, watch } from 'vue';

import { hasNodeButton } from '../../core/index.js';
import { useWorkflowContext } from '../context.js';
import { useAsyncGuard } from './async-guard.js';

export interface ActionDialogPickerState {
  allowUserIds?: string[];
  multiple: boolean;
  nodeCode?: string;
  open: boolean;
  selected: WorkflowDirectoryUser[];
}

export interface UseActionDialogOptions {
  context?: WorkflowViewContext;
  formData: () => Record<string, unknown> | undefined;
  mode: () => WorkflowTaskAction;
  open: () => boolean;
  task: () => FlowTaskInfo;
  variables: () => Record<string, unknown> | undefined;
}

/**
 * 办理弹窗状态机：草稿、驳回/下一节点、办理人/转办/抄送选择与校验错误。
 * 打开、切换任务或切换办理动作时整体重置，并作废在途节点请求。
 */
export function useActionDialog(options: UseActionDialogOptions) {
  const context = options.context ?? useWorkflowContext();
  const draft = reactive<WorkflowTaskActionInput>({});
  const rejectNodes = ref<NextNodeInfo[]>([]);
  const nextNodes = ref<NextNodeInfo[]>([]);
  const transferUser = ref<WorkflowDirectoryUser>();
  const copyUsers = ref<WorkflowDirectoryUser[]>([]);
  const uploadedFiles = ref<WorkflowAttachmentFile[]>([]);
  const assigneeUsers = ref<Record<string, WorkflowDirectoryUser[]>>({});
  const picker = ref<ActionDialogPickerState>();
  const nodeLoading = ref(false);
  const nodeError = ref('');
  const validationError = ref('');
  const guard = useAsyncGuard();

  const assigneeNodes = computed(() =>
    nextNodes.value.filter(
      (node) => node.nodeCode && Boolean(node.permissionFlag?.trim()),
    ),
  );

  function resetDraft(): void {
    for (const key of Object.keys(draft)) {
      Reflect.deleteProperty(draft, key);
    }
    const formData = options.formData();
    draft.formData = formData ? { ...formData } : undefined;
    draft.variables = options.variables();
    rejectNodes.value = [];
    nextNodes.value = [];
    transferUser.value = undefined;
    copyUsers.value = [];
    assigneeUsers.value = {};
    uploadedFiles.value = [];
    picker.value = undefined;
    validationError.value = '';
    nodeError.value = '';
  }

  async function loadNodes(): Promise<void> {
    const mode = options.mode();
    const task = options.task();
    if (!options.open() || mode === 'transfer' || mode === 'claim') {
      return;
    }
    const token = guard.next();
    nodeLoading.value = true;
    nodeError.value = '';
    try {
      const api = context.api;
      const result =
        mode === 'reject'
          ? await api.task.getBackNodes(task.id, task.nodeCode ?? undefined)
          : hasNodeButton(task, 'pop')
            ? await api.task.getNextNodes({ taskId: task.id })
            : [];
      if (!guard.isCurrent(token)) return;
      if (mode === 'reject') rejectNodes.value = result;
      else nextNodes.value = result;
    } catch (cause) {
      if (guard.isCurrent(token)) {
        nodeError.value =
          cause instanceof Error ? cause.message : '节点信息加载失败';
      }
    } finally {
      if (guard.isCurrent(token)) nodeLoading.value = false;
    }
  }

  watch(
    () => [options.open(), options.task().id, options.mode()] as const,
    ([open]) => {
      if (!open) {
        guard.next();
        nodeLoading.value = false;
        picker.value = undefined;
        return;
      }
      resetDraft();
      void loadNodes();
    },
    { immediate: true },
  );

  function openTransferPicker(): void {
    picker.value = {
      multiple: false,
      open: true,
      selected: transferUser.value ? [transferUser.value] : [],
    };
  }

  function openAssigneePicker(node: NextNodeInfo): void {
    if (!node.nodeCode) return;
    picker.value = {
      allowUserIds: node.permissionFlag
        ?.split(',')
        .map((id) => id.trim())
        .filter(Boolean),
      multiple: true,
      nodeCode: node.nodeCode,
      open: true,
      selected: assigneeUsers.value[node.nodeCode] ?? [],
    };
  }

  function confirmPicker(users: WorkflowDirectoryUser[]): void {
    const value = picker.value;
    if (!value) return;
    if (value.nodeCode) {
      assigneeUsers.value[value.nodeCode] = users;
    } else if (value.multiple) {
      copyUsers.value = users;
    } else {
      transferUser.value = users[0];
    }
  }

  return {
    assigneeNodes,
    assigneeUsers,
    confirmPicker,
    copyUsers,
    draft,
    loadNodes,
    nodeError,
    nodeLoading,
    openAssigneePicker,
    openTransferPicker,
    picker,
    rejectNodes,
    transferUser,
    uploadedFiles,
    validationError,
  };
}
