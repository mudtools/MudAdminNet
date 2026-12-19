<script setup lang="ts">
import { ref } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

defineProps<{
  acceptTypes: string;
  attachmentEnabled: boolean;
  canSend: boolean;
  streaming: boolean;
  uploading: boolean;
}>();

const emit = defineEmits<{
  enter: [event: KeyboardEvent];
  picked: [files: File[]];
  send: [];
  stop: [];
}>();

const draft = defineModel<string>({ required: true });

const fileInputRef = ref<HTMLInputElement>();
const field = ref<HTMLTextAreaElement>();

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
      <Icon name="photograph" size="20" />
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
      :disabled="streaming"
      maxlength="8000"
      :placeholder="t('pages.app.ai.composer.placeholder')"
      rows="1"
      @keydown.enter.exact="emit('enter', $event)"
    />
    <button
      v-if="streaming"
      class="ai-composer__btn"
      type="button"
      @click="emit('stop')"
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
