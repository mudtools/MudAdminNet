<script setup lang="ts">
import type { DocumentApi } from '../api';

import { computed, ref } from 'vue';
import { useI18n } from 'vue-i18n';

import { Alert, Button, Spin } from 'antdv-next';

import { DocumentPreviewContent } from '../preview';

const props = withDefaults(
  defineProps<{
    api?: DocumentApi;
    documentId?: string;
    fileName?: string;
    fileSize?: null | number | string;
    fileSuffix?: string;
    /** 自定义原文读取函数；用于知识库等非文档中心内容接口 */
    loadBlob?: () => Promise<Blob>;
    password?: null | string;
    recycled?: boolean;
    shareCode?: string;
  }>(),
  { recycled: false },
);

const { t } = useI18n();

const contentRef = ref<InstanceType<typeof DocumentPreviewContent>>();

const status = computed(() => contentRef.value?.status ?? 'loading');
const statusMessage = computed(() => contentRef.value?.statusMessage ?? '');

const alertType = computed(() => {
  switch (status.value) {
    case 'error': {
      return 'error' as const;
    }
    case 'legacy-excel':
    case 'too-large': {
      return 'warning' as const;
    }
    default: {
      return 'info' as const;
    }
  }
});

const showAlert = computed(() =>
  ['error', 'legacy-excel', 'too-large', 'unsupported'].includes(status.value),
);

function retry() {
  contentRef.value?.load();
}

defineExpose({ retry, status, statusMessage });
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <Alert
      v-if="showAlert"
      class="shrink-0"
      :message="statusMessage"
      :type="alertType"
      show-icon
    />
    <Spin
      class="min-h-0 flex-1"
      :classes="{ container: 'h-full min-h-0' }"
      :spinning="status === 'loading'"
    >
      <DocumentPreviewContent ref="contentRef" v-bind="props" />
    </Spin>
    <Button v-if="status === 'error'" class="shrink-0" @click="retry">
      {{ t('ui.documentPreview.reload') }}
    </Button>
  </div>
</template>
