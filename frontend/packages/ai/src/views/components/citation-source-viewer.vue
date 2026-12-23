<script setup lang="ts">
/**
 * 引用原文定位查看器（PC 共享）弹窗壳：内容区见 CitationSourceContent。
 * 需要内嵌到抽屉/分栏的场景直接复用内容组件，避免第二套预览实现。
 */
import type { SourceChunkFocus } from './source-focus';

import { computed, watch } from 'vue';

import { useVbenModal } from '@mud/ui/popup';

import CitationSourceContent from './citation-source-content.vue';

defineOptions({ name: 'AiCitationSourceViewer' });
const props = defineProps<{
  /** 下载实现（一般由平台注入）；缺省时隐藏下载按钮 */
  download?: () => Promise<void>;
  fileName: string;
  focus?: null | SourceChunkFocus;
  /** 读取原文二进制；由各端平台能力注入 */
  loadBlob: () => Promise<Blob>;
  open: boolean;
}>();
const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const [BasicModal, modalApi] = useVbenModal({
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      emit('update:open', false);
    }
  },
  width: 960,
});

watch(
  () => props.open,
  (open) => {
    if (open) {
      modalApi.open();
    } else {
      void modalApi.close();
    }
  },
  { immediate: true },
);

const title = computed(() =>
  props.fileName ? `查看原文 · ${props.fileName}` : '查看原文',
);
</script>

<template>
  <BasicModal :title="title">
    <CitationSourceContent
      v-if="open"
      :download="download"
      :file-name="fileName"
      :focus="focus"
      :load-blob="loadBlob"
    />
  </BasicModal>
</template>
