<script setup lang="ts">
import { ref } from 'vue';

import { sensitiveTermPreview } from '@/api/system/sensitive-term';
import { useVbenModal } from '@/components';
import { TextArea } from 'antdv-next';

const source = ref('');
const result = ref('');
const running = ref(false);

async function handlePreview() {
  running.value = true;
  try {
    result.value = await sensitiveTermPreview(source.value);
  } finally {
    running.value = false;
  }
}

const [BasicModal, modalApi] = useVbenModal({
  width: 680,
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const { text } = modalApi.getData() as { text?: string };
    source.value = text ?? '';
    result.value = '';
    if (source.value) {
      void handlePreview();
    }
  },
  onClosed() {
    source.value = '';
    result.value = '';
  },
});
</script>

<template>
  <BasicModal :title="$t('pages.system.sensitiveTerm.previewTitle')">
    <div class="flex flex-col gap-3">
      <div class="text-xs text-gray-400">
        {{ $t('pages.system.sensitiveTerm.previewHint') }}
      </div>
      <TextArea
        :rows="5"
        :maxlength="2000"
        show-count
        allow-clear
        :placeholder="$t('pages.system.sensitiveTerm.previewPlaceholder')"
        v-model:value="source"
      />
      <div class="flex justify-end">
        <a-button type="primary" :loading="running" @click="handlePreview">
          {{ $t('pages.common.preview') }}
        </a-button>
      </div>
      <div class="rounded-md border border-gray-200 p-3">
        <div class="mb-1 text-xs text-gray-400">
          {{ $t('pages.system.sensitiveTerm.previewResultLabel') }}
        </div>
        <div class="min-h-10 break-all whitespace-pre-wrap">
          {{ result || '—' }}
        </div>
      </div>
    </div>
  </BasicModal>
</template>
