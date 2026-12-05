<script setup lang="ts">
import type { DiffEntry, FlowDocument, NodeDiff } from '@mud/workflow/core';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { diffDocuments } from '@mud/workflow/core';
import { Drawer, Tag } from 'antdv-next';

defineOptions({ name: 'VersionDiffDrawer' });

const props = withDefaults(
  defineProps<{
    base?: FlowDocument | null;
    open: boolean;
    target?: FlowDocument | null;
    targetLabel?: string;
  }>(),
  { base: null, target: null, targetLabel: '' },
);

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const diff = computed(() => {
  if (!props.base || !props.target) return null;
  return diffDocuments(props.base, props.target);
});

const STATUS_META: Record<
  NodeDiff['status'],
  { color: string; labelKey: string }
> = {
  added: { color: 'green', labelKey: 'pages.workflow.mimic.versionDiff.added' },
  modified: {
    color: 'orange',
    labelKey: 'pages.workflow.mimic.versionDiff.modified',
  },
  removed: {
    color: 'red',
    labelKey: 'pages.workflow.mimic.versionDiff.removed',
  },
};

function typeLabel(type: DiffEntry['type']): string {
  if (type === 'added') return t('pages.workflow.mimic.versionDiff.added');
  if (type === 'removed') return t('pages.workflow.mimic.versionDiff.removed');
  return t('pages.workflow.mimic.versionDiff.modified');
}

function entryText(entry: DiffEntry): string {
  if (entry.type === 'added') return entry.after ?? '';
  if (entry.type === 'removed') return entry.before ?? '';
  const empty = t('pages.workflow.mimic.versionDiff.emptyValue');
  return `${entry.before || empty} → ${entry.after || empty}`;
}
</script>

<template>
  <Drawer
    :open="open"
    width="640"
    :title="
      targetLabel
        ? $t('pages.workflow.mimic.versionDiff.titleWith', {
            label: targetLabel,
          })
        : $t('pages.workflow.mimic.versionDiff.title')
    "
    @update:open="(value: boolean) => emit('update:open', value)"
  >
    <div v-if="!diff" class="text-muted-foreground py-8 text-center text-xs">
      {{ $t('pages.workflow.mimic.versionDiff.empty') }}
    </div>
    <div
      v-else-if="!diff.hasChanges"
      class="text-muted-foreground py-8 text-center text-xs"
    >
      {{ $t('pages.workflow.mimic.versionDiff.noDiff') }}
    </div>
    <div v-else class="flex flex-col gap-4">
      <section v-if="diff.flow.length > 0" class="flex flex-col gap-2">
        <span class="text-sm font-medium">{{
          $t('pages.workflow.mimic.versionDiff.flowProps')
        }}</span>
        <div
          v-for="(entry, index) in diff.flow"
          :key="`flow-${index}`"
          class="border-border flex items-center gap-2 rounded border px-2 py-1.5 text-xs"
        >
          <Tag class="!m-0" color="orange">{{ typeLabel(entry.type) }}</Tag>
          <span class="font-medium">{{ entry.label }}</span>
          <span class="text-muted-foreground flex-1 truncate">
            {{ entryText(entry) }}
          </span>
        </div>
      </section>

      <section v-if="diff.nodes.length > 0" class="flex flex-col gap-2">
        <span class="text-sm font-medium">{{
          $t('pages.workflow.mimic.versionDiff.nodes', {
            count: diff.nodes.length,
          })
        }}</span>
        <div
          v-for="node in diff.nodes"
          :key="node.id"
          class="border-border rounded border p-2"
        >
          <div class="flex items-center gap-2">
            <Tag class="!m-0" :color="STATUS_META[node.status].color">
              {{ $t(STATUS_META[node.status].labelKey) }}
            </Tag>
            <span class="text-sm font-medium">{{ node.name }}</span>
            <span class="text-muted-foreground text-xs">{{ node.id }}</span>
          </div>
          <div class="mt-1 flex flex-col gap-1">
            <div
              v-for="(change, index) in node.changes"
              :key="index"
              class="text-muted-foreground text-xs"
            >
              {{ change.label }}：{{ entryText(change) }}
            </div>
          </div>
        </div>
      </section>

      <section v-if="diff.branches.length > 0" class="flex flex-col gap-2">
        <span class="text-sm font-medium">{{
          $t('pages.workflow.mimic.versionDiff.branches', {
            count: diff.branches.length,
          })
        }}</span>
        <div
          v-for="(entry, index) in diff.branches"
          :key="`branch-${index}`"
          class="border-border flex items-center gap-2 rounded border px-2 py-1.5 text-xs"
        >
          <Tag class="!m-0" color="orange">{{ typeLabel(entry.type) }}</Tag>
          <span class="font-medium">{{ entry.label }}</span>
          <span class="text-muted-foreground flex-1 truncate">
            {{ entryText(entry) }}
          </span>
        </div>
      </section>
    </div>
  </Drawer>
</template>
