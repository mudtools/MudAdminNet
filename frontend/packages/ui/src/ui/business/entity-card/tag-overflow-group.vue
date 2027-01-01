<script setup lang="ts">
import { computed } from 'vue';

import { Popover, Tag } from 'antdv-next';

defineOptions({ name: 'TagOverflowGroup' });

const props = withDefaults(
  defineProps<{
    items: { color?: string; key: string; label: string }[];
    max?: number;
  }>(),
  {
    max: 3,
  },
);

const visible = computed(() => props.items.slice(0, Math.max(0, props.max)));
const hidden = computed(() => props.items.slice(Math.max(0, props.max)));
</script>

<template>
  <div v-if="items.length > 0" class="flex flex-wrap items-center gap-1">
    <Tag v-for="item in visible" :key="item.key" :color="item.color">
      {{ item.label }}
    </Tag>
    <Popover v-if="hidden.length > 0" trigger="click">
      <template #content>
        <div class="flex max-w-64 flex-wrap gap-1">
          <Tag v-for="item in hidden" :key="item.key" :color="item.color">
            {{ item.label }}
          </Tag>
        </div>
      </template>
      <Tag class="cursor-pointer">+{{ hidden.length }}</Tag>
    </Popover>
  </div>
</template>
