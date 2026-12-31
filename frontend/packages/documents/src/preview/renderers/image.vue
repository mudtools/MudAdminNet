<script setup lang="ts">
import { ref } from 'vue';

defineOptions({ name: 'DocumentImageRenderer' });
const props = defineProps<{ fileName?: string; src: string }>();
const emit = defineEmits<{ error: [message: string] }>();

const failed = ref(false);

function handleError() {
  if (failed.value) {
    return;
  }
  failed.value = true;
  emit('error', '图片渲染失败');
}
</script>

<template>
  <div class="flex h-full w-full items-center justify-center overflow-auto">
    <img
      v-if="!failed"
      :alt="props.fileName || '文档图片'"
      class="max-h-full max-w-full object-contain"
      :src="src"
      @error="handleError"
    />
    <div v-else class="p-6 text-sm text-red-500">
      图片渲染失败，请下载后查看。
    </div>
  </div>
</template>
