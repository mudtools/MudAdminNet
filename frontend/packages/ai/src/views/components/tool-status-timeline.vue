<script setup lang="ts">
import { ref, watch } from 'vue';

import {
  DownOutlined,
  ThunderboltOutlined,
  UpOutlined,
} from '@antdv-next/icons';
import { Spin } from 'antdv-next';

const props = defineProps<{
  phases: string[];
  streaming: boolean;
}>();

/** 流式中展开、结束后自动收起（D-4） */
const expanded = ref(true);

watch(
  () => props.streaming,
  (streaming) => {
    expanded.value = streaming;
  },
);
</script>

<template>
  <div v-if="phases.length" class="bg-card rounded-lg px-3 py-2 text-xs">
    <button
      :aria-expanded="expanded"
      class="text-muted-foreground flex w-full items-center gap-2 text-left"
      type="button"
      @click="expanded = !expanded"
    >
      <Spin v-if="streaming" size="small" />
      <ThunderboltOutlined v-else />
      <span>{{ streaming ? '处理中' : `处理过程（${phases.length}）` }}</span>
      <span class="ml-auto flex items-center gap-1">
        {{ expanded ? '收起' : '展开' }}
        <UpOutlined v-if="expanded" />
        <DownOutlined v-else />
      </span>
    </button>
    <ul v-if="expanded" class="mt-1 space-y-1">
      <li v-for="(phase, index) of phases" :key="`${index}-${phase}`">
        · {{ phase }}
      </li>
    </ul>
  </div>
</template>
