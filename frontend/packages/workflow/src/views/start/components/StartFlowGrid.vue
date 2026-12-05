<!--
  发起中心卡片网格（纯展示）：常用区块 + 分类分组，分组可折叠。
  分组顺序直接使用服务端排序结果，未分类由 core 置底。
-->
<script setup lang="ts">
import type { StartableDefinition, StartSection } from '../../../core/index.js';

import { ref } from 'vue';

import { Empty } from 'antdv-next';

import StartFlowCard from './StartFlowCard.vue';

const props = defineProps<{
  activeId?: string;
  disabledReasonOf?: (item: StartableDefinition) => string;
  keyword?: string;
  sections: StartSection[];
}>();

const emit = defineEmits<{ select: [item: StartableDefinition] }>();

const collapsed = ref<Record<string, boolean>>({});

function toggle(key: string) {
  collapsed.value = { ...collapsed.value, [key]: !collapsed.value[key] };
}

function reasonOf(item: StartableDefinition) {
  return props.disabledReasonOf?.(item) || undefined;
}
</script>

<template>
  <div class="flex flex-col gap-5">
    <Empty v-if="sections.length === 0" description="没有匹配的流程" />
    <section v-for="section in sections" :key="section.key">
      <header
        class="mb-2 flex cursor-pointer items-center gap-2 text-sm font-semibold"
        @click="toggle(section.key)"
      >
        <span>{{ section.title }}</span>
        <span class="text-xs font-normal text-muted-foreground">{{
          section.items.length
        }}</span>
        <span class="text-xs text-muted-foreground">{{
          collapsed[section.key] ? '展开' : '收起'
        }}</span>
      </header>
      <div v-show="!collapsed[section.key]" class="start-flow-grid">
        <StartFlowCard
          v-for="item in section.items"
          :key="`${section.key}:${item.definitionId}`"
          :active="activeId === String(item.definitionId)"
          :disabled-reason="reasonOf(item)"
          :item="item"
          :keyword="keyword"
          @select="emit('select', $event)"
        />
      </div>
    </section>
  </div>
</template>

<style scoped>
.start-flow-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
  gap: 10px;
  content-visibility: auto;
}

@media (max-width: 768px) {
  .start-flow-grid {
    grid-template-columns: 1fr;
  }
}
</style>
