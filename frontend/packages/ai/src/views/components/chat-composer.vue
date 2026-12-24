<script setup lang="ts">
import type { AiPendingAttachment } from '@mud/core/ai';

import { computed, ref } from 'vue';

import { PaperClipOutlined, SendOutlined } from '@antdv-next/icons';
import { TextArea, Tooltip } from 'antdv-next';

import AttachmentChip from './attachment-chip.vue';

const props = defineProps<{
  /** 附件总开关（管理员） */
  attachmentEnabled: boolean;
  attachments: AiPendingAttachment[];
  /** 是否有 system:oss:upload 权限 */
  canUpload: boolean;
  modelValue: string;
  streaming: boolean;
  uploading: boolean;
}>();

const emit = defineEmits<{
  files: [files: File[]];
  removeAttachment: [uid: string];
  retryAttachment: [uid: string];
  send: [];
  stop: [];
  'update:modelValue': [value: string];
}>();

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
  if (canSubmit.value) {
    emit('send');
  }
}

function handleSendClick() {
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
  <div class="bg-card shrink-0 rounded-lg p-3">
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
      :disabled="streaming"
      :value="modelValue"
      placeholder="输入问题，Enter 发送，Shift+Enter 换行"
      @keydown.enter.exact="handleEnter"
      @update:value="onValueChange"
    />
    <input
      ref="fileInputRef"
      class="hidden"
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
          <template v-else-if="streaming">
            正在生成回复，点击「停止生成」可中断
          </template>
          <template v-else>Enter 发送，Shift+Enter 换行</template>
        </span>
        <!-- 上下文用量：并入输入区底栏，不再单占消息区一行（PRD-08 §6.3） -->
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

        <!-- 发送 / 停止生成合并为同一位置的互斥开关按钮 -->
        <button
          v-if="streaming"
          class="action-btn stop-btn"
          type="button"
          aria-label="停止生成"
          title="停止生成"
          @click="emit('stop')"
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
  align-items: center;
  justify-content: center;
  gap: 8px;
  height: 40px;
  padding: 0 20px;
  border-radius: 12px;
  font-size: 14px;
  font-weight: 500;
  line-height: 1;
  cursor: pointer;
  user-select: none;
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
  border: 1px solid transparent;
  background: linear-gradient(
    135deg,
    var(--ant-color-primary) 0%,
    var(--ant-color-primary-active) 100%
  );
  color: var(--ant-color-text-light-solid, #fff);
  box-shadow: 0 6px 16px -6px
    color-mix(in srgb, var(--ant-color-primary) 50%, transparent);
}

.send-btn:hover:not(:disabled) {
  transform: translateY(-1px);
  box-shadow: 0 10px 22px -8px
    color-mix(in srgb, var(--ant-color-primary) 62%, transparent);
}

.send-btn:active:not(:disabled) {
  transform: translateY(0) scale(0.97);
}

.send-btn:disabled {
  background: var(--ant-color-fill-secondary);
  color: var(--ant-color-text-quaternary);
  box-shadow: none;
  cursor: not-allowed;
}

.send-icon {
  transition: transform 0.2s ease;
}

.send-btn:hover:not(:disabled) .send-icon {
  transform: translate(2px, -2px);
}

.send-shortcut {
  margin-left: 2px;
  padding: 2px 6px;
  border-radius: 6px;
  border: 1px solid rgb(255 255 255 / 30%);
  background: rgb(255 255 255 / 18%);
  color: inherit;
  font-family: inherit;
  font-size: 11px;
  font-weight: 400;
  line-height: 1.2;
}

.send-btn:disabled .send-shortcut {
  border-color: var(--ant-color-border);
  background: transparent;
}

.stop-btn {
  border: 1px solid var(--ant-color-error-border);
  background: var(--ant-color-error-bg);
  color: var(--ant-color-error-text);
  box-shadow: 0 4px 12px -6px
    color-mix(in srgb, var(--ant-color-error) 40%, transparent);
}

.stop-btn:hover {
  border-color: var(--ant-color-error);
  background: var(--ant-color-error);
  color: var(--ant-color-text-light-solid, #fff);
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
  content: '';
  position: absolute;
  inset: 0;
  border-radius: 4px;
  background: var(--ant-color-error);
  animation: stop-pulse 1.8s ease-out infinite;
}

.stop-square {
  position: relative;
  width: 10px;
  height: 10px;
  border-radius: 2px;
  background: var(--ant-color-error);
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
  border-radius: 12px;
  border: 1px solid var(--ant-color-border-secondary);
  background: var(--ant-color-bg-container);
  color: var(--ant-color-text-secondary);
  cursor: pointer;
  transition: all 0.2s ease;
}

.attach-btn:hover:not(:disabled) {
  border-color: var(--ant-color-primary-border);
  background: var(--ant-color-primary-bg);
  color: var(--ant-color-primary);
}

.attach-btn:disabled {
  cursor: not-allowed;
  opacity: 0.5;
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
