<script setup lang="ts">
import type { WorkflowFieldDescriptor } from '@mud/workflow/core';

import { computed, ref } from 'vue';

import { Input } from 'antdv-next';

defineOptions({ name: 'FieldReferencePanel' });

const props = withDefaults(
  defineProps<{
    descriptors?: null | readonly WorkflowFieldDescriptor[];
    selected?: null | string;
    usage?: Record<
      string,
      { assignments: string[]; conditions: string[]; permissions: string[] }
    >;
  }>(),
  { descriptors: null, selected: null, usage: () => ({}) },
);

const emit = defineEmits<{ select: [field: string] }>();

const keyword = ref('');
const ready = computed(() => props.descriptors !== null);
const items = computed(() => {
  const text = keyword.value.trim().toLowerCase();
  const descriptors = props.descriptors ?? [];
  if (!text) return descriptors;
  return descriptors.filter(
    (item) =>
      item.title.toLowerCase().includes(text) ||
      item.path.toLowerCase().includes(text),
  );
});
const referenceCount = computed(() => {
  const total: Record<string, number> = {};
  for (const [field, entry] of Object.entries(props.usage ?? {})) {
    total[field] = new Set([
      ...entry.assignments,
      ...entry.conditions,
      ...entry.permissions,
    ]).size;
  }
  return total;
});
</script>

<template>
  <div
    class="bg-card border-border flex h-full min-h-0 flex-col gap-2 border-l p-3"
  >
    <div class="flex items-center justify-between gap-2">
      <span class="text-xs font-semibold">
        {{ $t('pages.workflow.mimic.fieldRefs.title') }}
      </span>
      <span class="text-muted-foreground text-[11px]">
        {{ items.length }}
      </span>
    </div>
    <Input
      v-model:value="keyword"
      allow-clear
      size="small"
      :placeholder="$t('pages.workflow.mimic.fieldRefs.searchPlaceholder')"
    />
    <div
      v-if="!ready"
      class="text-muted-foreground px-1 py-6 text-center text-xs"
    >
      {{ $t('pages.workflow.mimic.fieldRefs.notReady') }}
    </div>
    <div
      v-else-if="items.length === 0"
      class="text-muted-foreground px-1 py-6 text-center text-xs"
    >
      {{ $t('pages.workflow.mimic.fieldRefs.empty') }}
    </div>
    <ul v-else class="flex min-h-0 flex-1 flex-col gap-1 overflow-y-auto">
      <li v-for="item in items" :key="item.path">
        <button
          type="button"
          class="hover:bg-muted/60 flex w-full flex-col gap-1 rounded px-2 py-1.5 text-left"
          :class="selected === item.path ? 'bg-muted' : ''"
          @click="emit('select', item.path)"
        >
          <span class="flex items-center justify-between gap-2">
            <span class="truncate text-xs">{{ item.title }}</span>
            <span class="text-muted-foreground shrink-0 text-[11px]">
              {{ referenceCount[item.path] ?? 0 }}
            </span>
          </span>
          <span class="text-muted-foreground truncate text-[11px]">
            {{ item.path }}
          </span>
          <span class="flex flex-wrap gap-1">
            <span class="rounded bg-slate-100 px-1 text-[10px]">
              {{ item.controlType || item.valueType }}
            </span>
            <span
              v-if="item.conditionable"
              class="rounded bg-blue-50 px-1 text-[10px]"
            >
              {{ $t('pages.workflow.mimic.fieldRefs.conditionable') }}
            </span>
            <span
              v-if="item.permissionable"
              class="rounded bg-emerald-50 px-1 text-[10px]"
            >
              {{ $t('pages.workflow.mimic.fieldRefs.permissionable') }}
            </span>
          </span>
        </button>
      </li>
    </ul>
  </div>
</template>
