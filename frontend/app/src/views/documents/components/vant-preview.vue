<script setup lang="ts">
import { computed, ref } from 'vue';

import { useDocumentApi } from '@/api/documents';
import {
  Button,
  Empty,
  Loading,
  NavBar,
  Popup,
} from '@/adapters/mobile-ui';
import { DocumentPreviewContent } from '@mud/documents/preview';

const props = defineProps<{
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
    <div class="flex h-full min-h-0 flex-col bg-white">
      <NavBar
        :title="fileName || '文档预览'"
        left-arrow
        safe-area-inset-top
        @click-left="close"
      />
      <div class="min-h-0 flex-1 overflow-auto p-2">
        <div
          v-if="status === 'loading'"
          class="flex justify-center py-16"
        >
          <Loading color="#1989fa">正在加载文档…</Loading>
        </div>
        <div
          v-else-if="status === 'error'"
          class="py-12 text-center"
        >
          <Empty :description="statusMessage || '文档加载失败'" image="error" />
          <Button class="mt-4" size="small" type="primary" @click="retry">
            重新加载
          </Button>
        </div>
        <div
          v-else-if="
            status === 'legacy-excel' ||
            status === 'too-large' ||
            status === 'unsupported'
          "
          class="py-12"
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
