<script setup lang="ts">
import type {
  MobileTaskActionResult,
  MobileTaskDetail,
  TaskActionType,
} from '@/types/mobile';

import { computed, nextTick, ref, watch } from 'vue';

import { Button, Field, Popup, showToast } from '@/adapters/mobile-ui';
import {
  errorMessage,
  isOfflineError,
  isTimeoutError,
  TaskStaleError,
} from '@/utils/errors';
import {
  clearTaskIdempotencyIntentInBrowser,
  resolveTaskIdempotencyKeyInBrowser,
} from '@/utils/idempotency';
import { useNetwork, useProjection, useRuntime } from '@/utils/inject';
import {
  getWorkflowTaskErrorCode,
  WORKFLOW_TASK_ALREADY_PROCESSED,
} from '@mud/workflow/core';

const props = defineProps<{ task: MobileTaskDetail }>();
const emit = defineEmits<{
  stale: [];
  success: [result: MobileTaskActionResult];
}>();
const projection = useProjection();
const network = useNetwork();
const runtime = useRuntime();
const processing = ref(false);
const error = ref('');
const opinion = ref('');
const transferOpen = ref(false);
const targetUserId = ref('');
const actionPanelRef = ref<HTMLElement>();
const transferPanelRef = ref<HTMLElement>();
let transferReturnFocus: HTMLElement | null = null;
const allowed = computed(
  () => new Set(props.task.actions.map((action) => action.type)),
);

watch(transferOpen, async (isOpen) => {
  if (isOpen) {
    const activeElement = document.activeElement;
    transferReturnFocus =
      activeElement instanceof HTMLElement && activeElement !== document.body
        ? activeElement
        : (actionPanelRef.value?.querySelector<HTMLElement>(
            '.transfer-trigger',
          ) ?? null);
    await nextTick();
    const panel = transferPanelRef.value;
    const firstTarget = panel?.querySelector<HTMLButtonElement>('.target');
    const confirm = panel?.querySelector<HTMLButtonElement>('.van-button');
    (firstTarget ?? confirm ?? panel)?.focus();
    return;
  }
  await nextTick();
  transferReturnFocus?.focus();
  transferReturnFocus = null;
});

function handleTransferKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.preventDefault();
    event.stopPropagation();
    transferOpen.value = false;
    return;
  }
  if (event.key !== 'Tab') return;

  const panel = transferPanelRef.value;
  if (!panel) return;
  const focusable = [
    ...panel.querySelectorAll<HTMLElement>(
      'button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
    ),
  ].filter((element) => !element.hidden);
  if (!focusable.length) {
    event.preventDefault();
    panel.focus();
    return;
  }

  const first = focusable[0];
  const last = focusable.at(-1);
  const active = document.activeElement;
  if (event.shiftKey && (active === first || !panel.contains(active))) {
    event.preventDefault();
    last?.focus();
  } else if (!event.shiftKey && (active === last || !panel.contains(active))) {
    event.preventDefault();
    first?.focus();
  }
}

function fingerprint(type: TaskActionType, target = '') {
  return JSON.stringify([
    props.task.id,
    props.task.version,
    type,
    opinion.value,
    target,
  ]);
}

async function submit(type: TaskActionType) {
  if (processing.value) return;
  if (
    !allowed.value.has(type) ||
    props.task.readOnly ||
    props.task.invalidReason
  ) {
    showToast('当前任务不允许此操作');
    return;
  }
  if (type === 'reject' && !opinion.value.trim()) {
    showToast('请填写驳回意见');
    return;
  }
  const target = type === 'transfer' ? targetUserId.value : '';
  if (type === 'transfer' && !target) {
    showToast('请选择转办人');
    return;
  }
  const currentFingerprint = fingerprint(type, target);
  const idempotencyKey = resolveTaskIdempotencyKeyInBrowser(
    runtime.session.namespace,
    props.task.id,
    type,
    currentFingerprint,
  );
  if (!network.online) {
    error.value = '网络已断开，办理未提交。意见和重试标识已保留。';
    return;
  }
  processing.value = true;
  error.value = '';
  try {
    const result =
      type === 'transfer'
        ? await projection.transfer({
            expectedVersion: props.task.version,
            idempotencyKey,
            message: opinion.value,
            targetUserId: target,
            taskId: props.task.id,
          })
        : await projection.complete({
            action: type,
            expectedVersion: props.task.version,
            formCustom: props.task.formCustom,
            formPath: props.task.formPath,
            idempotencyKey,
            message: opinion.value,
            taskId: props.task.id,
          });
    clearTaskIdempotencyIntentInBrowser(
      runtime.session.namespace,
      props.task.id,
    );
    transferOpen.value = false;
    emit('success', result);
  } catch (reason) {
    if (reason instanceof TaskStaleError) {
      clearTaskIdempotencyIntentInBrowser(
        runtime.session.namespace,
        props.task.id,
      );
      showToast(reason.message);
      emit('stale');
    } else if (
      getWorkflowTaskErrorCode(reason) === WORKFLOW_TASK_ALREADY_PROCESSED
    ) {
      // 幂等键指纹含 version，任务已被他人办理时版本不变，保留键只会永久复用同一结果。
      clearTaskIdempotencyIntentInBrowser(
        runtime.session.namespace,
        props.task.id,
      );
      showToast('该任务已被他人办理，正在刷新详情');
      emit('stale');
    } else {
      error.value = `${errorMessage(reason)}${isWriteRetrySafe(reason) ? ' 可直接重试，系统不会重复办理。' : ''}`;
    }
  } finally {
    processing.value = false;
  }
}

function isWriteRetrySafe(reason: unknown) {
  return !network.online || isOfflineError(reason) || isTimeoutError(reason);
}
</script>

<template>
  <section
    v-if="!task.readOnly && !task.invalidReason && task.actions.length"
    ref="actionPanelRef"
    class="action-panel"
    aria-label="任务办理"
  >
    <Field
      v-model="opinion"
      :disabled="processing"
      autosize
      label="办理意见"
      maxlength="500"
      placeholder="请输入办理意见（驳回必填）"
      rows="2"
      show-word-limit
      type="textarea"
    />
    <p v-if="error" class="action-error" role="alert">{{ error }}</p>
    <div class="buttons">
      <Button
        v-if="allowed.has('reject')"
        :disabled="processing"
        plain
        type="danger"
        @click="submit('reject')"
      >
        驳回
      </Button>
      <Button
        v-if="allowed.has('transfer')"
        class="transfer-trigger"
        :disabled="processing"
        plain
        type="warning"
        @click="transferOpen = true"
        >转办</Button
      >
      <Button
        v-if="allowed.has('approve')"
        :loading="processing"
        type="primary"
        @click="submit('approve')"
        >同意</Button
      >
    </div>

    <Popup
      v-model:show="transferOpen"
      aria-labelledby="transfer-title"
      aria-modal="true"
      :tabindex="-1"
      position="bottom"
      round
    >
      <div
        ref="transferPanelRef"
        class="transfer-panel"
        tabindex="-1"
        @keydown="handleTransferKeydown"
      >
        <h3 id="transfer-title">选择转办人</h3>
        <p id="transfer-hint" class="hint">
          目标由服务端移动投影提供，客户端不会猜测办理权限。
        </p>
        <button
          v-for="target in task.actions.find(
            (action) => action.type === 'transfer',
          )?.targets || []"
          :key="target.userId"
          class="target"
          :aria-pressed="targetUserId === target.userId"
          :class="{ selected: targetUserId === target.userId }"
          type="button"
          @click="targetUserId = target.userId"
        >
          {{ target.userName }}
          <span>{{ targetUserId === target.userId ? '已选择' : '选择' }}</span>
        </button>
        <p
          v-if="
            !task.actions.find((action) => action.type === 'transfer')?.targets
              ?.length
          "
          class="hint"
        >
          服务端未提供可选转办人。
        </p>
        <Button
          block
          :loading="processing"
          type="primary"
          @click="submit('transfer')"
          >确认转办</Button
        >
      </div>
    </Popup>
  </section>
</template>

<style scoped>
.action-panel {
  position: sticky;
  bottom: calc(50px + env(safe-area-inset-bottom));
  left: 0;
  z-index: 5;
  box-sizing: border-box;
  padding: 10px 12px 14px;
  background: var(--mud-color-surface);
  border-top: 1px solid var(--mud-color-border);
}

.buttons {
  display: flex;
  gap: 8px;
  margin-top: 10px;
}

.buttons :deep(.van-button) {
  flex: 1;
}

.action-error {
  margin: 4px 0 0;
  font-size: 12px;
  line-height: 1.5;
  color: var(--van-danger-color);
}

.transfer-panel {
  max-height: 70vh;
  padding: 18px 16px calc(20px + env(safe-area-inset-bottom));
  overflow-y: auto;
}

.transfer-panel h3 {
  margin: 0 0 8px;
  font-size: 17px;
  text-align: center;
}

.hint {
  margin: 0 0 12px;
  font-size: 12px;
  line-height: 1.6;
  color: var(--van-text-color-2);
}

.target {
  display: flex;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  min-height: 44px;
  padding: 0 12px;
  margin-top: 8px;
  font-size: 14px;
  background: var(--mud-color-background);
  border: 1px solid transparent;
  border-radius: 8px;
}

.target span {
  font-size: 12px;
  color: var(--van-text-color-2);
}

.target.selected {
  background: var(--mud-color-primary-soft);
  border-color: var(--van-primary-color);
}

.target.selected span {
  color: var(--van-primary-color);
}
</style>
