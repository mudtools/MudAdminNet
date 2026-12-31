<script setup lang="ts">
import type { PptxViewer } from '@file-viewer/pptx';

import { onBeforeUnmount, ref, watch } from 'vue';

import { PptxViewer as NativePptxViewer } from '@file-viewer/pptx';

import '@file-viewer/pptx/styles.css';

defineOptions({ name: 'DocumentPptxRenderer' });
const props = defineProps<{ fileName?: string; src: string }>();
const emit = defineEmits<{ error: [message: string] }>();

const target = ref<HTMLDivElement>();
const loading = ref(false);
const error = ref('');
let viewer: null | PptxViewer = null;
let controller: AbortController | undefined;
let renderVersion = 0;

function isAbortError(caught: unknown) {
  return (
    typeof caught === 'object' &&
    caught !== null &&
    'name' in caught &&
    caught.name === 'AbortError'
  );
}

function destroyViewer() {
  viewer?.destroy();
  viewer = null;
}

watch(
  () => props.src,
  async (src) => {
    const version = ++renderVersion;
    controller?.abort();
    controller = undefined;
    destroyViewer();
    error.value = '';
    if (!src) {
      loading.value = false;
      return;
    }

    const activeController = new AbortController();
    controller = activeController;
    loading.value = true;
    let instance: null | PptxViewer = null;
    try {
      const response = await fetch(src, {
        signal: activeController.signal,
      });
      if (!response.ok) {
        throw new Error('PPTX 内容读取失败');
      }
      const buffer = await response.arrayBuffer();
      if (version !== renderVersion) {
        return;
      }
      if (!target.value) {
        throw new Error('PPTX 预览容器尚未就绪');
      }
      instance = await NativePptxViewer.open(buffer, target.value, {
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
        instance.destroy();
        instance = null;
        return;
      }
      destroyViewer();
      viewer = instance;
      instance = null;
    } catch (caught) {
      instance?.destroy();
      if (version === renderVersion && !isAbortError(caught)) {
        error.value =
          caught instanceof Error ? caught.message : 'PPTX 渲染失败';
        emit('error', error.value);
      }
    } finally {
      if (version === renderVersion) {
        loading.value = false;
        if (controller === activeController) {
          controller = undefined;
        }
      }
    }
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  renderVersion += 1;
  controller?.abort();
  controller = undefined;
  destroyViewer();
});
</script>

<template>
  <div class="relative h-full w-full overflow-auto">
    <div ref="target" class="min-h-full w-full"></div>
    <div
      v-if="loading"
      class="absolute inset-0 flex items-center justify-center bg-white/60 text-sm text-gray-500"
    >
      正在解析演示文稿…
    </div>
    <div v-if="error" class="px-4 py-3 text-sm text-red-500">
      {{ error }}
    </div>
  </div>
</template>
