<script setup lang="ts">
import type {
  FlowTaskInfo,
  WorkflowExecutionForm,
  WorkflowTaskAction,
  WorkflowTaskActionResult,
} from '../../core/index.js';
import type { WorkflowTaskActionInput } from '../composables/use-workflow-task-actions.js';

import { computed, ref } from 'vue';

import { Alert, Button, Space } from 'antdv-next';

import { getTaskActionAvailability } from '../../core/index.js';
import { useWorkflowTaskActions } from '../composables/use-workflow-task-actions.js';
import { useWorkflowContext } from '../context.js';
import WorkflowActionDialog from './WorkflowActionDialog.vue';

const props = defineProps<{
  executionForm?: null | WorkflowExecutionForm;
  formData?: Record<string, unknown>;
  task: FlowTaskInfo;
  variables?: Record<string, unknown>;
}>();

const emit = defineEmits<{
  completed: [result: WorkflowTaskActionResult];
}>();

const context = useWorkflowContext();
const actions = useWorkflowTaskActions({ context });
const dialogMode = ref<WorkflowTaskAction>('approve');
const dialogOpen = ref(false);
const canEdit = computed(() => context.hasAccess(['workflow:task:edit']));
const availability = computed(() =>
  getTaskActionAvailability(props.task, canEdit.value),
);

function enabled(action: WorkflowTaskAction): boolean {
  return availability.value.some(
    (item) => item.action === action && item.enabled,
  );
}

function openDialog(mode: WorkflowTaskAction): void {
  actions.resetError();
  dialogMode.value = mode;
  dialogOpen.value = true;
}

async function submit(input: WorkflowTaskActionInput): Promise<void> {
  try {
    await actions.execute(dialogMode.value, props.task, input);
    dialogOpen.value = false;
    if (actions.lastResult.value) emit('completed', actions.lastResult.value);
  } catch {
    // 弹窗保持打开，意见、附件与幂等键均保留，等待用户显式重试。
  }
}

async function claim(): Promise<void> {
  try {
    await actions.execute('claim', props.task);
    if (actions.lastResult.value) emit('completed', actions.lastResult.value);
  } catch {
    // 统一错误提示由下方 Alert 展示。
  }
}
</script>

<template>
  <div class="space-y-3">
    <Alert
      v-if="task.invalidReason"
      :message="task.invalidReason"
      show-icon
      type="warning"
    />
    <Alert
      v-else-if="actions.error.value"
      :message="actions.errorMessage.value"
      show-icon
      type="error"
    />
    <Space wrap>
      <Button
        v-if="enabled('approve')"
        type="primary"
        @click="openDialog('approve')"
      >
        同意
      </Button>
      <Button
        v-if="enabled('reject')"
        danger
        :disabled="actions.submitting.value"
        @click="openDialog('reject')"
      >
        驳回
      </Button>
      <Button
        v-if="enabled('transfer')"
        :disabled="actions.submitting.value"
        @click="openDialog('transfer')"
      >
        转办
      </Button>
      <Button
        v-if="enabled('claim')"
        :loading="actions.submitting.value"
        @click="claim"
      >
        认领
      </Button>
    </Space>

    <WorkflowActionDialog
      v-model:open="dialogOpen"
      :busy="actions.submitting.value"
      :execution-form="executionForm"
      :form-data="formData"
      :mode="dialogMode"
      :task="task"
      :variables="variables"
      @submit="submit"
    />
  </div>
</template>
