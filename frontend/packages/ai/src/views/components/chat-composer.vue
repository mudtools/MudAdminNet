<script setup lang="ts">
import type { AiPushStopMode } from '@mud/contracts/ai';
import type { AiPendingAttachment } from '@mud/core/ai';

import { computed, ref } from 'vue';

import { PaperClipOutlined, SendOutlined } from '@antdv-next/icons';
import { TextArea, Tooltip } from 'antdv-next';

import AttachmentChip from './attachment-chip.vue';
import { useLongPressStop } from './use-long-press-stop';

const props = defineProps<{
  /**
   * 本轮为交互对话运行（SSE `run` 帧下发）：生成中可追加输入；
   * 追加走独立端点，与 Push 纠偏互不复用。
   */
  appendable?: boolean;
  /** 附件总开关（管理员） */
  attachmentEnabled: boolean;
  attachments: AiPendingAttachment[];
  /** 是否有 system:oss:upload 权限 */
  canUpload: boolean;
  modelValue: string;
  /** 本轮为 Push 运行：生成中可输入纠偏指令 */
  preemptable: boolean;
  /** 预览紧凑模式：缩小内边距、精简提示文案 */
  previewCompact?: boolean;
  streaming: boolean;
  uploading: boolean;
}>();

const emit = defineEmits<{
  append: [];
  files: [files: File[]];
  removeAttachment: [uid: string];
  retryAttachment: [uid: string];
  send: [];
  stop: [mode?: AiPushStopMode];
  'update:modelValue': [value: string];
}>();

// 停止按钮手势：短按 graceful、长按 immediate（与移动端同语义）
const { onStopClick, onStopPointerDown, onStopPointerLeave, onStopPointerUp } =
  useLongPressStop((mode) => emit('stop', mode));

const textareaRef = ref<{ focus: () => void }>();
const fileInputRef = ref<HTMLInputElement>();

const hasReady = computed(() =>
  props.attachments.some((item) => item.status === 'ready'),
);

const canSubmit = computed(
  () =>
    !props.streaming &&
    !props.uploading &&
    (props.modelValue.trim().length > 0 || hasReady.value),
);

/** 运行中纠偏可用性：仅 Push 运行且已有指令文本时可提交 */
const canPreempt = computed(
  () => props.preemptable && !props.uploading && !!props.modelValue.trim(),
);

/** 交互运行追加输入可用性：运行中且已有文本（不附带附件，单条字节由服务端限制） */
const canAppend = computed(
  () => !!props.appendable && !props.uploading && !!props.modelValue.trim(),
);

function pickFiles() {
  fileInputRef.value?.click();
}

function handleFilesPicked(event: Event) {
  const input = event.target as HTMLInputElement;
  const files = Array.from(input.files ?? []);
  input.value = '';
  if (files.length > 0) {
    emit('files', files);
  }
}

function onValueChange(value?: number | string) {
  emit('update:modelValue', value === undefined ? '' : String(value));
}

function handleEnter(event: KeyboardEvent) {
  // 中文输入法候选词确认也会触发 Enter：isComposing 时不能发送
  if (event.isComposing || event.shiftKey) {
    return;
  }
  event.preventDefault();
  // 生成中：追加输入优先（交互运行），其次 Push 纠偏；空闲时只发送新消息
  if (canAppend.value) {
    emit('append');
    return;
  }
  if (canSubmit.value || canPreempt.value) {
    emit('send');
  }
}

function handleSendClick() {
  if (canAppend.value) {
    emit('append');
    return;
  }
  if (canSubmit.value) {
    emit('send');
  }
}

function focus() {
  textareaRef.value?.focus();
}

defineExpose({ focus });
</script>

<template>
  <div
    class="bg-card shrink-0 rounded-lg p-3"
    :class="previewCompact ? 'p-2' : ''"
  >
    <div v-if="attachments.length" class="mb-2 flex flex-wrap gap-1">
      <AttachmentChip
        v-for="item of attachments"
        :key="item.uid"
        :item="item"
        @remove="(uid) => emit('removeAttachment', uid)"
        @retry="(uid) => emit('retryAttachment', uid)"
      />
    </div>
    <TextArea
      ref="textareaRef"
      :auto-size="{ minRows: 2, maxRows: 6 }"
      :disabled="streaming && !preemptable && !appendable"
      :value="modelValue"
      :placeholder="
        previewCompact ? '输入问题…' : '输入问题，Enter 发送，Shift+Enter 换行'
      "
      @keydown.enter.exact="handleEnter"
      @update:value="onValueChange"
    />
    <input
      ref="fileInputRef"
      style="display: none"
      multiple
      type="file"
      @change="handleFilesPicked"
    />
    <div class="mt-2 flex items-center justify-between gap-2">
      <div
        class="text-muted-foreground flex min-w-0 items-center gap-2 text-xs"
      >
        <span class="truncate">
          <template v-if="uploading">附件上传中…</template>
          <template v-else-if="streaming && appendable"
            >生成中，可追加输入</template
          >
          <template v-else-if="streaming && preemptable"
            >生成中，可输入纠偏指令</template
          >
          <template v-else-if="streaming">
            正在生成回复，点击「停止生成」可中断
          </template>
          <template v-else-if="!previewCompact"
            >Enter 发送，Shift+Enter 换行</template
          >
        </span>
        <!-- 上下文用量：并入输入区底栏，不再单占消息区一行 -->
        <slot name="usage"></slot>
      </div>
      <div class="flex shrink-0 items-center gap-2.5">
        <Tooltip
          v-if="attachmentEnabled"
          :title="
            !canUpload
              ? '管理员未开启对话附件'
              : streaming
                ? '生成中不可添加附件'
                : '添加附件'
          "
        >
          <button
            class="attach-btn"
            type="button"
            aria-label="添加附件"
            :disabled="streaming || !canUpload"
            title="添加附件"
            @click="pickFiles"
          >
            <PaperClipOutlined class="text-base" />
          </button>
        </Tooltip>
        <!-- Push 运行中可提交纠偏指令；停止生成为同位置互斥开关 -->
        <button
          v-if="streaming && preemptable"
          class="action-btn preempt-btn"
          type="button"
          aria-label="发送纠偏指令"
          :disabled="!canPreempt"
          title="发送纠偏指令（Enter）"
          @click="emit('send')"
        >
          <SendOutlined class="text-base" />
          <span>发送纠偏</span>
        </button>

        <!-- 交互运行生成中：提交追加输入（与停止生成互斥展示，同排并存） -->
        <button
          v-else-if="streaming && appendable"
          class="action-btn preempt-btn"
          type="button"
          aria-label="追加输入"
          :disabled="!canAppend"
          title="追加输入（Enter）"
          @click="emit('append')"
        >
          <SendOutlined class="text-base" />
          <span>追加</span>
        </button>

        <!-- 发送 / 停止生成合并为同一位置的互斥开关按钮；长按停止按钮立即断流 -->
        <button
          v-if="streaming"
          class="action-btn stop-btn"
          type="button"
          aria-label="停止生成"
          title="停止生成"
          @pointerdown="onStopPointerDown"
          @pointerup="onStopPointerUp"
          @pointerleave="onStopPointerLeave"
          @click="onStopClick"
        >
          <span class="stop-indicator" aria-hidden="true">
            <span class="stop-square"></span>
          </span>
          <span>停止生成</span>
        </button>
        <button
          v-else
          class="action-btn send-btn"
          type="button"
          aria-label="发送消息"
          :disabled="!canSubmit"
          :title="canSubmit ? '发送（Enter）' : '输入内容或选择附件后可发送'"
          @click="handleSendClick"
        >
          <SendOutlined class="send-icon text-base" />
          <span>发送</span>
          <kbd class="send-shortcut">Enter</kbd>
        </button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.action-btn {
  display: inline-flex;
  gap: 8px;
  align-items: center;
  justify-content: center;
  height: 40px;
  padding: 0 20px;
  font-size: 14px;
  font-weight: 500;
  line-height: 1;
  cursor: pointer;
  user-select: none;
  border-radius: 12px;
  transition:
    background-color 0.2s ease,
    border-color 0.2s ease,
    box-shadow 0.2s ease,
    color 0.2s ease,
    transform 0.15s ease;
}

.action-btn:focus-visible {
  outline: 2px solid var(--ant-color-primary);
  outline-offset: 2px;
}

.send-btn {
  color: var(--ant-color-text-light-solid, #fff);
  background: linear-gradient(
    135deg,
    var(--ant-color-primary) 0%,
    var(--ant-color-primary-active) 100%
  );
  border: 1px solid transparent;
  box-shadow: 0 6px 16px -6px
    color-mix(in srgb, var(--ant-color-primary) 50%, transparent);
}

.send-btn:hover:not(:disabled) {
  box-shadow: 0 10px 22px -8px
    color-mix(in srgb, var(--ant-color-primary) 62%, transparent);
  transform: translateY(-1px);
}

.send-btn:active:not(:disabled) {
  transform: translateY(0) scale(0.97);
}

.send-btn:disabled {
  color: var(--ant-color-text-quaternary);
  cursor: not-allowed;
  background: var(--ant-color-fill-secondary);
  box-shadow: none;
}

.send-icon {
  transition: transform 0.2s ease;
}

.send-btn:hover:not(:disabled) .send-icon {
  transform: translate(2px, -2px);
}

.send-shortcut {
  padding: 2px 6px;
  margin-left: 2px;
  font-family: inherit;
  font-size: 11px;
  font-weight: 400;
  line-height: 1.2;
  color: inherit;
  background: rgb(255 255 255 / 18%);
  border: 1px solid rgb(255 255 255 / 30%);
  border-radius: 6px;
}

.send-btn:disabled .send-shortcut {
  background: transparent;
  border-color: var(--ant-color-border);
}

.stop-btn {
  color: var(--ant-color-error-text);
  background: var(--ant-color-error-bg);
  border: 1px solid var(--ant-color-error-border);
  box-shadow: 0 4px 12px -6px
    color-mix(in srgb, var(--ant-color-error) 40%, transparent);
}

.stop-btn:hover {
  color: var(--ant-color-text-light-solid, #fff);
  background: var(--ant-color-error);
  border-color: var(--ant-color-error);
  box-shadow: 0 8px 20px -6px
    color-mix(in srgb, var(--ant-color-error) 55%, transparent);
  transform: translateY(-1px);
}

.stop-btn:active {
  transform: translateY(0) scale(0.97);
}

.stop-btn:focus-visible {
  outline-color: var(--ant-color-error);
}

.stop-indicator {
  position: relative;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 14px;
  height: 14px;
}

.stop-indicator::before {
  position: absolute;
  inset: 0;
  content: '';
  background: var(--ant-color-error);
  border-radius: 4px;
  animation: stop-pulse 1.8s ease-out infinite;
}

.stop-square {
  position: relative;
  width: 10px;
  height: 10px;
  background: var(--ant-color-error);
  border-radius: 2px;
  transition: background-color 0.2s ease;
}

.stop-btn:hover .stop-indicator::before {
  background: #fff;
}

.stop-btn:hover .stop-square {
  background: #fff;
}

.attach-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 40px;
  color: var(--ant-color-text-secondary);
  cursor: pointer;
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border-secondary);
  border-radius: 12px;
  transition: all 0.2s ease;
}

.attach-btn:hover:not(:disabled) {
  color: var(--ant-color-primary);
  background: var(--ant-color-primary-bg);
  border-color: var(--ant-color-primary-border);
}

.attach-btn:disabled {
  cursor: not-allowed;
  opacity: 0.5;
}

.preempt-btn {
  color: var(--ant-color-primary);
  background: var(--ant-color-primary-bg);
  border: 1px solid var(--ant-color-primary-border);
}

.preempt-btn:hover:not(:disabled) {
  color: var(--ant-color-text-light-solid, #fff);
  background: var(--ant-color-primary);
  border-color: var(--ant-color-primary);
  box-shadow: 0 8px 20px -6px
    color-mix(in srgb, var(--ant-color-primary) 55%, transparent);
  transform: translateY(-1px);
}

.preempt-btn:active:not(:disabled) {
  transform: translateY(0) scale(0.97);
}

.preempt-btn:focus-visible {
  outline-color: var(--ant-color-primary);
}

.preempt-btn:disabled {
  color: var(--ant-color-text-quaternary);
  cursor: not-allowed;
  background: var(--ant-color-fill-secondary);
}

@keyframes stop-pulse {
  0% {
    opacity: 0.45;
    transform: scale(1);
  }

  100% {
    opacity: 0;
    transform: scale(1.9);
  }
}
</style>
