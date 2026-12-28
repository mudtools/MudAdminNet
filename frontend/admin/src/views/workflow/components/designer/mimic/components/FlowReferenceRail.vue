<script setup lang="ts">
import type { WorkflowFieldDescriptor } from '@mud/workflow/core';

import { ref } from 'vue';

import { MenuFoldOutlined, MenuUnfoldOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';

import FieldReferencePanel from './FieldReferencePanel.vue';

defineOptions({ name: 'FlowReferenceRail' });

withDefaults(
  defineProps<{
    descriptors?: null | readonly WorkflowFieldDescriptor[];
    isDesktop?: boolean;
    selected?: null | string;
    usage?: Record<
      string,
      { assignments: string[]; conditions: string[]; permissions: string[] }
    >;
  }>(),
  { descriptors: null, isDesktop: false, selected: null, usage: () => ({}) },
);

const emit = defineEmits<{ select: [field: string] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const STORAGE_KEY = 'workflow-designer:field-rail';

function readCollapsed(): boolean {
  try {
    return localStorage.getItem(STORAGE_KEY) !== '0';
  } catch {
    return true;
  }
}

function writeCollapsed(collapsed: boolean): void {
  try {
    localStorage.setItem(STORAGE_KEY, collapsed ? '1' : '0');
  } catch {
    // 本地存储不可用时忽略折叠态记忆
  }
}

const collapsed = ref(readCollapsed());

function toggle() {
  collapsed.value = !collapsed.value;
  writeCollapsed(collapsed.value);
}
</script>

<template>
  <aside v-if="isDesktop" class="flex min-h-0 shrink-0 flex-col">
    <div
      v-if="collapsed"
      class="border-border flex w-[32px] flex-col items-center gap-2 self-stretch border-l py-2"
    >
      <button
        type="button"
        class="text-muted-foreground hover:text-primary text-xs"
        :aria-label="t('pages.workflow.mimic.fieldRefs.expand')"
        @click="toggle"
      >
        <MenuUnfoldOutlined />
      </button>
      <span class="text-muted-foreground text-xs [writing-mode:vertical-rl]">{{
        t('pages.workflow.mimic.fieldRefs.title')
      }}</span>
    </div>
    <div v-else class="flex min-h-0 flex-1 flex-col">
      <div
        class="border-border flex shrink-0 items-center justify-between border-b pb-1"
      >
        <span class="text-muted-foreground text-xs">{{
          t('pages.workflow.mimic.fieldRefs.title')
        }}</span>
        <button
          type="button"
          class="text-muted-foreground hover:text-primary text-xs"
          :aria-label="t('pages.workflow.mimic.fieldRefs.collapse')"
          @click="toggle"
        >
          <MenuFoldOutlined />
        </button>
      </div>
      <FieldReferencePanel
        class="min-h-0 w-[240px] flex-1 overflow-y-auto pt-2"
        :descriptors="descriptors"
        :selected="selected"
        :usage="usage"
        @select="emit('select', $event)"
      />
    </div>
  </aside>
</template>
