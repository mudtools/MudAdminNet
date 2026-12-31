<script setup lang="ts">
import type { ID } from '@mud/contracts';

import type {
  FlowTaskInfo,
  LeaveFormValues,
  LeaveVO,
  WorkflowTaskActionResult,
} from '../../core/index.js';
import type { WorkflowLeaveSubmitResult } from '../composables/use-workflow-leave.js';
import type { WorkflowTaskActionInput } from '../composables/use-workflow-task-actions.js';

import { computed, ref, watch } from 'vue';

import { Alert, Button, Spin } from 'antdv-next';

import { useWorkflowLeave } from '../composables/use-workflow-leave.js';
import { useWorkflowTaskActions } from '../composables/use-workflow-task-actions.js';
import { useWorkflowContext } from '../context.js';
import WorkflowActionDialog from '../task/WorkflowActionDialog.vue';
import LeaveForm from './LeaveForm.vue';

const props = withDefaults(
  defineProps<{
    definitionId?: string;
    /** 外部（页面 footer）承载操作按钮时置真，隐藏表单内自带的按钮行 */
    externalFooter?: boolean;
    initialValue?: LeaveVO;
    leaveId?: ID;
    /** 是否渲染内部标题；宿主已提供页面标题时关闭，避免标题重复 */
    showHeading?: boolean;
    startOnly?: boolean;
    title?: string;
  }>(),
  { externalFooter: false, showHeading: true, startOnly: false },
);

const emit = defineEmits<{
  cancel: [];
  completed: [
    payload: WorkflowLeaveSubmitResult & { result: WorkflowTaskActionResult },
  ];
  draft: [leave: LeaveVO];
  reset: [];
  started: [payload: WorkflowLeaveSubmitResult];
}>();

const context = useWorkflowContext();
const leaveState = useWorkflowLeave({
  context,
  definitionId: () => props.definitionId,
  initialValue: props.initialValue,
  leaveId: props.leaveId,
});
const actions = useWorkflowTaskActions({ context });
const started = ref<null | WorkflowLeaveSubmitResult>(null);
const applicantTask = ref<FlowTaskInfo | null>(null);
const dialogOpen = ref(false);
const formKey = ref(0);
const fallbackInitial = ref<LeaveVO | undefined>(props.initialValue);
const leaveFormRef = ref<InstanceType<typeof LeaveForm>>();

const formInitialValue = computed(
  () => leaveState.leave.value ?? fallbackInitial.value,
);
const busy = computed(
  () =>
    leaveState.submitting.value ||
    leaveState.loading.value ||
    Boolean(started.value),
);
const error = computed(
  () => leaveState.error.value || actions.errorMessage.value || '',
);

watch(
  () => props.leaveId,
  (id) => {
    if (id !== undefined && id !== '') void leaveState.load(id);
  },
  { immediate: true },
);

watch(
  () => props.initialValue,
  (value) => {
    fallbackInitial.value = value;
  },
);

async function submit(values: LeaveFormValues): Promise<void> {
  try {
    const result = await leaveState.submitAndStart(values);
    started.value = result;
    emit('started', result);
    if (props.startOnly || !result.workflow) return;
    try {
      applicantTask.value = await context.api.task.getTask(
        result.workflow.taskId,
      );
      dialogOpen.value = true;
    } catch (cause) {
      leaveState.error.value =
        cause instanceof Error ? cause.message : '申请人任务加载失败';
    }
  } catch {
    // 表单保留用户输入，错误由统一 Alert 展示。
  }
}

async function saveDraft(values: LeaveFormValues): Promise<void> {
  try {
    const leave = await leaveState.saveDraft(values);
    emit('draft', leave);
  } catch {
    // 错误由统一 Alert 展示。
  }
}

async function completeApplicant(
  input: WorkflowTaskActionInput,
): Promise<void> {
  if (!applicantTask.value || !started.value) return;
  try {
    await actions.execute('approve', applicantTask.value, input);
    dialogOpen.value = false;
    const result = actions.lastResult.value;
    if (result) emit('completed', { ...started.value, result });
  } catch {
    // 不关闭弹窗，保留意见与幂等键等待显式重试。
  }
}

function reset(): void {
  leaveState.reset();
  fallbackInitial.value = undefined;
  started.value = null;
  applicantTask.value = null;
  dialogOpen.value = false;
  actions.resetError();
  formKey.value += 1;
  emit('reset');
}

const actionsVisible = computed(
  () => !started.value && !leaveState.loading.value,
);

// 供页面 footer 通过模板 ref 触发表单提交/保存草稿/取消
defineExpose({
  actionsVisible,
  cancel: () => emit('cancel'),
  saveDraft: () => leaveFormRef.value?.saveDraft(),
  submit: () => leaveFormRef.value?.submit(),
  submitting: busy,
});
</script>

<template>
  <Spin :spinning="leaveState.loading.value">
    <div class="mx-auto max-w-3xl space-y-4">
      <div v-if="showHeading">
        <h2 class="m-0 text-lg font-semibold">{{ title || '发起请假申请' }}</h2>
        <p class="text-muted-foreground mt-1 mb-0 text-sm">
          请假业务与流程发起使用同一份共享表单，提交后继续完成申请人节点。
        </p>
      </div>
      <Alert v-if="error" :message="error" show-icon type="error" />
      <Alert
        v-if="started"
        message="请假流程已发起。请完成申请人节点；若暂时关闭弹窗，可稍后从待办任务继续办理。"
        show-icon
        type="success"
      />

      <div
        class="rounded-lg border border-[var(--ant-color-border-secondary)] bg-[var(--ant-color-bg-container)] p-5"
      >
        <LeaveForm
          ref="leaveFormRef"
          :key="formKey"
          :initial-value="formInitialValue"
          :show-footer="!started && !externalFooter"
          :submitting="busy"
          @cancel="emit('cancel')"
          @draft="saveDraft"
          @submit="submit"
        />
        <div v-if="started" class="mt-4 flex justify-end gap-2">
          <Button
            v-if="applicantTask"
            type="primary"
            @click="dialogOpen = true"
          >
            继续提交申请人节点
          </Button>
          <Button @click="reset">重新发起</Button>
        </div>
      </div>
    </div>

    <WorkflowActionDialog
      v-if="applicantTask"
      v-model:open="dialogOpen"
      :busy="actions.submitting.value"
      mode="approve"
      :task="applicantTask"
      @submit="completeApplicant"
    />
  </Spin>
</template>
