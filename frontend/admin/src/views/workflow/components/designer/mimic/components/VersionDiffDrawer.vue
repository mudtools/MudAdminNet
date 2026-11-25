<script setup lang="ts">
import type { FlowDocument } from '../model/types';
import type { DiffEntry, NodeDiff } from '../model/version-diff';

import { computed } from 'vue';

import { Drawer, Tag } from 'antdv-next';

import { diffDocuments } from '../model/version-diff';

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

const diff = computed(() => {
  if (!props.base || !props.target) return null;
  return diffDocuments(props.base, props.target);
});

const STATUS_META: Record<
  NodeDiff['status'],
  { color: string; label: string }
> = {
  added: { color: 'green', label: '新增' },
  modified: { color: 'orange', label: '修改' },
  removed: { color: 'red', label: '删除' },
};

function typeLabel(type: DiffEntry['type']): string {
  if (type === 'added') return '新增';
  if (type === 'removed') return '删除';
  return '修改';
}

function entryText(entry: DiffEntry): string {
  if (entry.type === 'added') return entry.after ?? '';
  if (entry.type === 'removed') return entry.before ?? '';
  return `${entry.before || '空'} → ${entry.after || '空'}`;
}
</script>

<template>
  <Drawer
    :open="open"
    width="640"
    :title="`版本对比${targetLabel ? `：${targetLabel}` : ''}`"
    @update:open="(value: boolean) => emit('update:open', value)"
  >
    <div v-if="!diff" class="text-muted-foreground py-8 text-center text-xs">
      请选择要对比的历史版本
    </div>
    <div
      v-else-if="!diff.hasChanges"
      class="text-muted-foreground py-8 text-center text-xs"
    >
      两个版本没有结构差异
    </div>
    <div v-else class="flex flex-col gap-4">
      <section v-if="diff.flow.length > 0" class="flex flex-col gap-2">
        <span class="text-sm font-medium">流程属性</span>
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
        <span class="text-sm font-medium">节点（{{ diff.nodes.length }}）</span>
        <div
          v-for="node in diff.nodes"
          :key="node.id"
          class="border-border rounded border p-2"
        >
          <div class="flex items-center gap-2">
            <Tag class="!m-0" :color="STATUS_META[node.status].color">
              {{ STATUS_META[node.status].label }}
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
        <span class="text-sm font-medium"
          >分支条件（{{ diff.branches.length }}）</span
        >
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
