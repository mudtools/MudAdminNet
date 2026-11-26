<script setup lang="ts">
import type {
  MobileTaskActionResult,
  MobileTaskDetail,
  TaskActionType,
} from '@/types/mobile';

import { computed, ref } from 'vue';

import { Button, Field, Popup, Toast } from '@/adapters/mobile-ui';
import { errorMessage, TaskStaleError } from '@/utils/errors';
import { createIdempotencyKey } from '@/utils/idempotency';
import { useNetwork, useProjection } from '@/utils/inject';

const props = defineProps<{ task: MobileTaskDetail }>();
const emit = defineEmits<{
  stale: [];
  success: [result: MobileTaskActionResult];
}>();
const projection = useProjection();
const network = useNetwork();
const processing = ref(false);
const error = ref('');
const opinion = ref('');
const transferOpen = ref(false);
const targetUserId = ref('');
const pending = ref<null | { fingerprint: string; key: string }>(null);
const allowed = computed(
  () => new Set(props.task.actions.map((action) => action.type)),
);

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
    Toast('当前任务不允许此操作');
    return;
  }
  if (type === 'reject' && !opinion.value.trim()) {
    Toast('请填写驳回意见');
    return;
  }
  const target = type === 'transfer' ? targetUserId.value : '';
  if (type === 'transfer' && !target) {
    Toast('请选择转办人');
    return;
  }
  if (!network.online) {
    error.value = '网络已断开，办理未提交。意见和重试标识已保留。';
    return;
  }
  const currentFingerprint = fingerprint(type, target);
  if (pending.value?.fingerprint !== currentFingerprint) {
    pending.value = {
      fingerprint: currentFingerprint,
      key: createIdempotencyKey(),
    };
  }
  processing.value = true;
  error.value = '';
  try {
    const result =
      type === 'transfer'
        ? await projection.transfer({
            expectedVersion: props.task.version,
            idempotencyKey: pending.value.key,
            message: opinion.value,
            targetUserId: target,
            taskId: props.task.id,
          })
        : await projection.complete({
            action: type,
            expectedVersion: props.task.version,
            idempotencyKey: pending.value.key,
            message: opinion.value,
            taskId: props.task.id,
          });
    transferOpen.value = false;
    emit('success', result);
  } catch (reason) {
    if (reason instanceof TaskStaleError) {
      pending.value = null;
      Toast(reason.message);
      emit('stale');
    } else {
      error.value = `${errorMessage(reason)}${isWriteRetrySafe(reason) ? ' 可直接重试，系统不会重复办理。' : ''}`;
    }
  } finally {
    processing.value = false;
  }
}

function isWriteRetrySafe(reason: unknown) {
  return (
    !network.online ||
    String((reason as { code?: unknown })?.code ?? '') === 'ERR_NETWORK' ||
    reason instanceof TypeError
  );
}
</script>

<template>
  <section
    v-if="!task.readOnly && !task.invalidReason && task.actions.length"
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
        :disabled="processing"
        plain
        type="warning"
        @click="transferOpen = true"
      >
        转办
      </Button>
      <Button
        v-if="allowed.has('approve')"
        :loading="processing"
        type="primary"
        @click="submit('approve')"
        >同意</Button
      >
    </div>

    <Popup v-model:show="transferOpen" position="bottom" round>
      <div class="transfer-panel">
        <h3>选择转办人</h3>
        <p class="hint">目标由服务端移动投影提供，客户端不会猜测办理权限。</p>
        <button
          v-for="target in task.actions.find(
            (action) => action.type === 'transfer',
          )?.targets || []"
          :key="target.userId"
          class="target"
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
  background: #fff;
  border-top: 1px solid #eee;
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
  background: #f7f8fa;
  border: 1px solid transparent;
  border-radius: 8px;
}

.target span {
  font-size: 12px;
  color: var(--van-text-color-2);
}

.target.selected {
  background: #edf5ff;
  border-color: var(--van-primary-color);
}

.target.selected span {
  color: var(--van-primary-color);
}
</style>
