<script setup lang="ts">
import type { AiPendingAttachment } from '@mud/core/ai';

import { computed, ref } from 'vue';

import {
  PaperClipOutlined,
  SendOutlined,
  StopOutlined,
} from '@antdv-next/icons';
import { Button, TextArea, Tooltip } from 'antdv-next';

import AttachmentChip from './attachment-chip.vue';

const props = defineProps<{
  /** 附件总开关（管理员） */
  attachmentEnabled: boolean;
  attachments: AiPendingAttachment[];
  /** 是否有 system:oss:upload 权限 */
  canUpload: boolean;
  modelValue: string;
  /** 本轮为 Push 运行：生成中可输入纠偏指令 */
  preemptable: boolean;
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

/** 运行中纠偏可用性：仅 Push 运行且已有指令文本时可提交 */
const canPreempt = computed(
  () => props.preemptable && !props.uploading && !!props.modelValue.trim(),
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
  if (canSubmit.value || canPreempt.value) {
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
      :disabled="streaming && !preemptable"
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
          <template v-else-if="streaming && preemptable"
            >生成中，可输入纠偏指令</template
          >
          <template v-else-if="streaming">生成中，可随时停止</template>
          <template v-else>Enter 发送，Shift+Enter 换行</template>
        </span>
        <!-- 上下文用量：并入输入区底栏，不再单占消息区一行（PRD-08 §6.3） -->
        <slot name="usage"></slot>
      </div>
      <div class="flex items-center gap-2">
        <Tooltip
          v-if="attachmentEnabled"
          :title="canUpload ? '添加附件' : '管理员未开启对话附件'"
        >
          <Button
            :disabled="streaming || !canUpload"
            title="添加附件"
            @click="pickFiles"
          >
            <PaperClipOutlined />
          </Button>
        </Tooltip>
        <Button
          v-if="streaming && preemptable"
          :disabled="!canPreempt"
          type="primary"
          @click="emit('send')"
        >
          <template #icon><SendOutlined /></template>
          发送纠偏
        </Button>
        <Button v-if="streaming" danger @click="emit('stop')">
          <template #icon><StopOutlined /></template>
          停止生成
        </Button>
        <Button
          v-if="!streaming"
          :disabled="!canSubmit"
          type="primary"
          @click="emit('send')"
        >
          <template #icon><SendOutlined /></template>
          发送
        </Button>
      </div>
    </div>
  </div>
</template>
