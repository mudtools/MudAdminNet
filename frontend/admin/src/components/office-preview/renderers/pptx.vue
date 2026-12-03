<script setup lang="ts">
import type { PptxViewer } from '@file-viewer/pptx';

import { onBeforeUnmount, ref, watch } from 'vue';

import { PptxViewer as NativePptxViewer } from '@file-viewer/pptx';

import '@file-viewer/pptx/styles.css';

defineOptions({ name: 'PptxRenderer' });
const props = defineProps<{ src: string }>();
const emit = defineEmits<{ error: [message: string] }>();

const target = ref<HTMLDivElement>();
const loading = ref(false);
const error = ref('');
let viewer: null | PptxViewer = null;
let renderVersion = 0;

function destroyViewer() {
  viewer?.destroy();
  viewer = null;
}

watch(
  () => props.src,
  async (src) => {
    const version = ++renderVersion;
    destroyViewer();
    error.value = '';
    if (!src) {
      return;
    }

    loading.value = true;
    try {
      const response = await fetch(src);
      const buffer = await response.arrayBuffer();
      if (version !== renderVersion) {
        return;
      }
      if (!target.value) {
        throw new Error('PPTX 预览容器尚未就绪');
      }
      viewer = await NativePptxViewer.open(buffer, target.value, {
        engineOptions: {
          keyBoardShortCut: false,
          mediaProcess: false,
        },
        fitMode: 'contain',
        lazySlides: true,
        onError: (caught) => {
          if (version === renderVersion) {
            error.value =
              caught instanceof Error ? caught.message : 'PPTX 渲染失败';
            emit('error', error.value);
          }
        },
      });
      if (version !== renderVersion) {
        viewer.destroy();
        viewer = null;
      }
    } catch (caught) {
      if (version === renderVersion) {
        error.value =
          caught instanceof Error ? caught.message : 'PPTX 渲染失败';
        emit('error', error.value);
      }
    } finally {
      if (version === renderVersion) {
        loading.value = false;
      }
    }
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  renderVersion += 1;
  destroyViewer();
});
</script>

<template>
  <div class="relative h-[70vh] min-h-[480px] w-full overflow-auto">
    <div ref="target" class="min-h-full w-full"></div>
    <div
      v-if="loading"
      class="bg-background/60 text-muted-foreground absolute inset-0 flex items-center justify-center text-sm"
    >
      正在解析演示文稿…
    </div>
    <div v-if="error" class="px-4 py-3 text-sm text-red-500">
      {{ error }}
    </div>
  </div>
</template>
