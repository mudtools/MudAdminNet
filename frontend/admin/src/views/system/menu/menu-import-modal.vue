<script setup lang="ts">
import type { Menu } from '@/api/system/menu/model';

import { ref } from 'vue';

import { useVbenModal } from '@/components';
import { FormTextArea as TextArea } from '@/components/global/form';
import { useI18n } from '@mud/ui/locales';

const emit = defineEmits<{ import: [data: Partial<Menu>] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const jsonText = ref('');

const [BasicModal, modalApi] = useVbenModal({
  fullscreenButton: false,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
});

function handleConfirm() {
  const text = jsonText.value.trim();
  if (!text) {
    window.message.error(t('pages.system.menu.importEmpty'));
    return;
  }
  let data: Partial<Menu>;
  try {
    data = JSON.parse(text);
  } catch {
    window.message.error(t('pages.system.menu.importJsonInvalid'));
    return;
  }
  if (typeof data !== 'object' || data === null || Array.isArray(data)) {
    window.message.error(t('pages.system.menu.importFormatInvalid'));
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
  <BasicModal :title="$t('pages.system.menu.importConfig')" :width="550">
    <TextArea
      v-model:value="jsonText"
      :auto-size="{ minRows: 8, maxRows: 16 }"
      allow-clear
      class="w-full"
      :placeholder="$t('pages.system.menu.importPlaceholder')"
    />
  </BasicModal>
</template>
