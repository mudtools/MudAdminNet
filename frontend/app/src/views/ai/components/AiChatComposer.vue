<script setup lang="ts">
import type { AiPushStopMode } from '@mud/contracts/ai';

import { computed, ref } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

const props = defineProps<{
  acceptTypes: string;
  /**
   * 本轮为交互对话运行（SSE `run` 帧下发）：生成中可追加输入；
   * 追加走独立端点，与 Push 纠偏互不复用。
   */
  appendable?: boolean;
  attachmentEnabled: boolean;
  canSend: boolean;
  /** 本轮为 Push 运行：生成中可输入纠偏指令 */
  preemptable: boolean;
  streaming: boolean;
  uploading: boolean;
}>();

const emit = defineEmits<{
  append: [];
  picked: [files: File[]];
  send: [];
  stop: [mode?: AiPushStopMode];
}>();

const draft = defineModel<string>({ required: true });

const fileInputRef = ref<HTMLInputElement>();
const field = ref<HTMLTextAreaElement>();

/** 运行中纠偏可用性：仅 Push 运行且已有指令文本时可提交 */
const canPreempt = computed(
  () => props.preemptable && !props.uploading && !!draft.value.trim(),
);

/** 交互运行追加输入可用性：运行中且已有文本（单条上限由服务端约束） */
const canAppend = computed(
  () => !!props.appendable && !props.uploading && !!draft.value.trim(),
);

/** 原生文件选择：移动浏览器直接唤起相机/相册，input 由本组件持有 */
function pickFile() {
  fileInputRef.value?.click();
}

function onFileInputChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const files = [...(input.files ?? [])];
  // 清空 value：否则连续选择同一文件不触发 change
  input.value = '';
  emit('picked', files);
}

/**
 * 停止按钮长按阈值：短按走 graceful（下一模型步收口），长按走 immediate（立即断流）。
 */
const longPressStopMs = 600;
let stopPressTimer: ReturnType<typeof setTimeout> | undefined;
let stopPressFired = false;
let suppressStopClick = false;

function clearStopPressTimer() {
  if (stopPressTimer !== undefined) {
    clearTimeout(stopPressTimer);
    stopPressTimer = undefined;
  }
}

function onStopPointerDown() {
  stopPressFired = false;
  clearStopPressTimer();
  stopPressTimer = setTimeout(() => {
    stopPressTimer = undefined;
    stopPressFired = true;
    emit('stop', 'immediate');
  }, longPressStopMs);
}

function onStopPointerUp() {
  const fired = stopPressFired;
  clearStopPressTimer();
  // 无论是否长按，pointerup 后的 click 都需要抑制，避免同一手势重复下发停止信号
  suppressStopClick = true;
  if (!fired) {
    emit('stop');
  }
}

function onStopPointerLeave() {
  clearStopPressTimer();
}

function onStopClick() {
  if (suppressStopClick) {
    suppressStopClick = false;
    return;
  }
  // 键盘可达性：Enter/Space 只触发 click（无 pointerdown/up）
  emit('stop');
}

defineExpose({ field, pickFile });
</script>

<template>
  <div class="ai-composer">
    <button
      v-if="attachmentEnabled"
      class="ai-composer__icon"
      :aria-label="t('pages.app.ai.composer.pickAttachmentAria')"
      :disabled="streaming || uploading"
      type="button"
      @click="pickFile"
    >
      <Icon name="add-o" size="20" />
    </button>
    <input
      ref="fileInputRef"
      :accept="acceptTypes"
      class="ai-file-input"
      multiple
      type="file"
      @change="onFileInputChange"
    />
    <textarea
      ref="field"
      v-model="draft"
      :aria-label="t('pages.app.ai.composer.inputAria')"
      class="ai-composer__field"
      :disabled="streaming && !preemptable && !appendable"
      maxlength="8000"
      :placeholder="t('pages.app.ai.composer.placeholder')"
      rows="1"
    />
    <button
      v-if="streaming && preemptable"
      class="ai-composer__btn is-primary"
      :disabled="!canPreempt"
      type="button"
      @click="emit('send')"
    >
      {{ t('pages.app.ai.composer.preempt') }}
    </button>
    <button
      v-else-if="streaming && appendable"
      class="ai-composer__btn is-primary"
      :disabled="!canAppend"
      type="button"
      @click="emit('append')"
    >
      {{ t('pages.app.ai.composer.append') }}
    </button>
    <button
      v-if="streaming"
      class="ai-composer__btn"
      type="button"
      :title="t('pages.app.ai.composer.stopLongPress')"
      @pointerdown="onStopPointerDown"
      @pointerup="onStopPointerUp"
      @pointerleave="onStopPointerLeave"
      @click="onStopClick"
    >
      {{ t('pages.app.ai.composer.stop') }}
    </button>
    <button
      v-else
      class="ai-composer__btn is-primary"
      :disabled="!canSend"
      type="button"
      @click="emit('send')"
    >
      {{ t('pages.app.ai.composer.send') }}
    </button>
  </div>
</template>
