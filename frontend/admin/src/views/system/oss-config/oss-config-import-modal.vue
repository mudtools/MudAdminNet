<script setup lang="ts">
import type { OssConfig } from '@/api/system/oss-config/model';

import { ref } from 'vue';

import { useVbenModal } from '@/components';
import { FormTextArea as TextArea } from '@/components/global/form';
import { useI18n } from '@mud/ui/locales';

const emit = defineEmits<{ import: [data: Partial<OssConfig>] }>();

const { t } = useI18n() as unknown as { t: (key: string) => string };

const jsonText = ref('');

const [BasicModal, modalApi] = useVbenModal({
  fullscreenButton: false,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
});

function handleConfirm() {
  const text = jsonText.value.trim();
  if (!text) {
    window.message.error(t('pages.system.ossConfig.pasteJson'));
    return;
  }
  let data: Partial<OssConfig>;
  try {
    data = JSON.parse(text);
  } catch {
    window.message.error(t('pages.system.ossConfig.jsonFormatError'));
    return;
  }
  if (typeof data !== 'object' || data === null || Array.isArray(data)) {
    window.message.error(t('pages.system.ossConfig.configFormatError'));
    return;
  }
  emit('import', data);
  modalApi.close();
}

function handleClosed() {
  jsonText.value = '';
}
</script>

<template>
  <BasicModal :title="$t('pages.system.ossConfig.importConfig')" :width="550">
    <TextArea
      v-model:value="jsonText"
      :auto-size="{ minRows: 8, maxRows: 16 }"
      allow-clear
      class="w-full"
      :placeholder="$t('pages.system.ossConfig.pasteJsonHint')"
    />
  </BasicModal>
</template>
