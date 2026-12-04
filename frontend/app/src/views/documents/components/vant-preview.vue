<script setup lang="ts">
import { computed, ref } from 'vue';

import { Button, Empty, Loading, NavBar, Popup } from '@/adapters/mobile-ui';
import { useDocumentApi } from '@/api/documents';
import { DocumentPreviewContent } from '@mud/documents/preview';

defineProps<{
  documentId?: string;
  fileName?: string;
  fileSize?: null | number | string;
  fileSuffix?: string;
  show: boolean;
}>();

const emit = defineEmits<{ 'update:show': [value: boolean] }>();

const api = useDocumentApi();
const contentRef = ref<InstanceType<typeof DocumentPreviewContent>>();

const status = computed(() => contentRef.value?.status ?? 'loading');
const statusMessage = computed(() => contentRef.value?.statusMessage ?? '');

function close() {
  emit('update:show', false);
}

function retry() {
  contentRef.value?.load();
}
</script>

<template>
  <Popup
    :round="true"
    :show="show"
    :style="{ height: '90%' }"
    position="bottom"
    teleport="body"
    @update:show="(value: boolean) => emit('update:show', value)"
  >
    <div class="preview-shell">
      <NavBar
        :title="fileName || '文档预览'"
        left-arrow
        safe-area-inset-top
        @click-left="close"
      />
      <div class="preview-body">
        <div v-if="status === 'loading'" class="preview-loading">
          <Loading color="#1989fa">正在加载文档…</Loading>
        </div>
        <div v-else-if="status === 'error'" class="preview-error">
          <Empty :description="statusMessage || '文档加载失败'" image="error" />
          <Button
            class="preview-retry"
            size="small"
            type="primary"
            @click="retry"
          >
            重新加载
          </Button>
        </div>
        <div
          v-else-if="
            status === 'legacy-excel' ||
            status === 'too-large' ||
            status === 'unsupported'
          "
          class="preview-empty"
        >
          <Empty :description="statusMessage" image="default" />
        </div>
        <DocumentPreviewContent
          ref="contentRef"
          :api="api"
          :document-id="documentId"
          :file-name="fileName"
          :file-size="fileSize"
          :file-suffix="fileSuffix"
        />
      </div>
    </div>
  </Popup>
</template>

<style scoped>
.preview-shell {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  background: var(--mud-color-bg-container, #fff);
}

.preview-body {
  flex: 1;
  min-height: 0;
  padding: 8px;
  overflow: auto;
}

.preview-loading {
  display: flex;
  justify-content: center;
  padding: 64px 0;
}

.preview-error,
.preview-empty {
  padding: 48px 0;
  text-align: center;
}

.preview-retry {
  margin-top: 16px;
}
</style>
