<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue';

defineOptions({ name: 'TextRenderer' });
const props = defineProps<{ fileName: string; src: string }>();

const text = ref('');
const loading = ref(false);
const error = ref('');
const truncated = ref(false);
let controller: AbortController | undefined;
let requestVersion = 0;
const MAX_TEXT_LENGTH = 2 * 1024 * 1024;

watch(
  () => props.src,
  async (src) => {
    const version = ++requestVersion;
    controller?.abort();
    controller = new AbortController();
    text.value = '';
    error.value = '';
    truncated.value = false;
    if (!src) {
      return;
    }

    loading.value = true;
    try {
      const response = await fetch(src, { signal: controller.signal });
      if (!response.ok) {
        throw new Error('文本内容读取失败');
      }
      const content = await response.text();
      if (version !== requestVersion) {
        return;
      }
      truncated.value = content.length > MAX_TEXT_LENGTH;
      text.value = content.slice(0, MAX_TEXT_LENGTH);
      if (props.fileName.toLowerCase().endsWith('.json')) {
        try {
          text.value = JSON.stringify(JSON.parse(text.value), null, 2);
        } catch {
          // 非合法 JSON 时保留原文，按纯文本展示。
        }
      }
    } catch (caught) {
      if (
        version === requestVersion &&
        !(caught instanceof DOMException && caught.name === 'AbortError')
      ) {
        error.value =
          caught instanceof Error ? caught.message : '文本内容读取失败';
      }
    } finally {
      if (version === requestVersion) {
        loading.value = false;
      }
    }
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  requestVersion += 1;
  controller?.abort();
});
</script>

<template>
  <div
    class="bg-muted/20 h-[70vh] min-h-[320px] overflow-auto rounded-md border p-4"
  >
    <div v-if="loading" class="text-muted-foreground text-sm">
      正在加载文本内容…
    </div>
    <div v-else-if="error" class="text-sm text-red-500">{{ error }}</div>
    <pre
      v-else
      class="m-0 font-mono text-sm leading-6 break-words whitespace-pre-wrap"
      >{{ text }}</pre>
    <div v-if="truncated" class="mt-3 text-xs text-orange-500">
      文本内容过大，仅展示前 200 万字符，请下载查看完整文件。
    </div>
  </div>
</template>
