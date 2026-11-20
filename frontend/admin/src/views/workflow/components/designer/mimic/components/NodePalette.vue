<script setup lang="ts">
import type { InsertKind } from '../model/types';

import { computed, nextTick, onMounted, ref } from 'vue';

import {
  ApartmentOutlined,
  RobotOutlined,
  SearchOutlined,
  SendOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { Input, Tooltip } from 'antdv-next';

defineOptions({ name: 'NodePalette' });

const props = withDefaults(
  defineProps<{ allowParallelBranch?: boolean; disabled?: boolean }>(),
  { allowParallelBranch: false, disabled: false },
);

const emit = defineEmits<{ close: []; select: [InsertKind] }>();

const RECENT_KEY = 'workflow-designer:recent-nodes';

interface PaletteItem {
  key: string;
  label: string;
  icon: any;
  kind?: InsertKind;
  disabled?: boolean;
  tip?: string;
}

interface PaletteGroup {
  label: string;
  items: PaletteItem[];
}

const keyword = ref('');
const activeIndex = ref(0);
const rootRef = ref<HTMLElement>();

function readRecent(): InsertKind[] {
  try {
    const raw = localStorage.getItem(RECENT_KEY);
    const parsed = raw ? JSON.parse(raw) : [];
    return Array.isArray(parsed)
      ? parsed.filter((item): item is InsertKind =>
          ['approval', 'inclusive', 'parallel', 'serial'].includes(item),
        )
      : [];
  } catch {
    return [];
  }
}

function writeRecent(kind: InsertKind) {
  try {
    const next = [kind, ...readRecent().filter((item) => item !== kind)].slice(
      0,
      3,
    );
    localStorage.setItem(RECENT_KEY, JSON.stringify(next));
  } catch {
    // 本地存储不可用时忽略“最近使用”
  }
}

const recentKinds = ref<InsertKind[]>(readRecent());

const groups = computed<PaletteGroup[]>(() => [
  {
    label: '人工节点',
    items: [
      {
        key: 'approval',
        kind: 'approval',
        label: '审批人',
        icon: UserOutlined,
        tip: '新增审批节点',
      },
      {
        key: 'cc',
        label: '抄送人',
        icon: SendOutlined,
        disabled: true,
        tip: '抄送节点需要后端支持，当前可在办理时指定抄送人',
      },
      {
        key: 'assignee',
        label: '办理人',
        icon: UserOutlined,
        disabled: true,
        tip: '办理人节点需要后端新增任务类型，当前未启用',
      },
    ],
  },
  {
    label: '分支节点',
    items: [
      {
        key: 'serial',
        kind: 'serial',
        label: '条件分支',
        icon: ApartmentOutlined,
        tip: '按条件互斥流转',
      },
      {
        key: 'parallel',
        kind: 'parallel',
        label: '并行分支',
        icon: ApartmentOutlined,
        disabled: !props.allowParallelBranch,
        tip: props.allowParallelBranch
          ? '所有分支同时执行'
          : '仅支持添加到流程末尾',
      },
      {
        key: 'inclusive',
        kind: 'inclusive',
        label: '包含分支',
        icon: ApartmentOutlined,
        disabled: !props.allowParallelBranch,
        tip: props.allowParallelBranch
          ? '满足条件的分支执行'
          : '仅支持添加到流程末尾',
      },
    ],
  },
  {
    label: '自动化（未启用）',
    items: [
      {
        key: 'automation',
        label: '自动化',
        icon: RobotOutlined,
        disabled: true,
        tip: '自动化需要后端动作编排能力，当前仅支持监听器与事件节点',
      },
      {
        key: 'connector',
        label: '连接器',
        icon: RobotOutlined,
        disabled: true,
        tip: '连接器需要后端集成能力，当前未启用',
      },
    ],
  },
]);

const filteredGroups = computed<PaletteGroup[]>(() => {
  const text = keyword.value.trim().toLowerCase();
  if (!text) return groups.value;
  return groups.value
    .map((group) => ({
      label: group.label,
      items: group.items.filter(
        (item) =>
          item.label.toLowerCase().includes(text) ||
          (item.tip ?? '').toLowerCase().includes(text),
      ),
    }))
    .filter((group) => group.items.length > 0);
});

const recentItems = computed<PaletteItem[]>(() => {
  const all = groups.value.flatMap((group) => group.items);
  return recentKinds.value
    .map((kind) => all.find((item) => item.kind === kind))
    .filter((item): item is PaletteItem => Boolean(item && !item.disabled));
});

const enabledItems = computed<PaletteItem[]>(() =>
  filteredGroups.value
    .flatMap((group) => group.items)
    .filter((item) => !item.disabled && item.kind),
);

function choose(item: PaletteItem) {
  if (props.disabled || item.disabled || !item.kind) return;
  writeRecent(item.kind);
  recentKinds.value = readRecent();
  emit('select', item.kind);
  emit('close');
}

function handleKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.preventDefault();
    emit('close');
    return;
  }
  const list = enabledItems.value;
  if (list.length === 0) return;
  if (event.key === 'ArrowDown') {
    event.preventDefault();
    activeIndex.value = (activeIndex.value + 1) % list.length;
  } else if (event.key === 'ArrowUp') {
    event.preventDefault();
    activeIndex.value = (activeIndex.value - 1 + list.length) % list.length;
  } else if (event.key === 'Enter') {
    event.preventDefault();
    const item = list[activeIndex.value];
    if (item) choose(item);
  }
}

function itemIndex(item: PaletteItem): number {
  return enabledItems.value.findIndex((entry) => entry.key === item.key);
}

onMounted(() => {
  nextTick(() => rootRef.value?.focus());
});
</script>

<template>
  <div
    ref="rootRef"
    class="flex w-[280px] flex-col gap-2 outline-none"
    tabindex="-1"
    @keydown="handleKeydown"
  >
    <Input
      v-model:value="keyword"
      size="small"
      allow-clear
      placeholder="搜索节点"
      @click.stop
    >
      <template #prefix><SearchOutlined class="opacity-60" /></template>
    </Input>

    <div v-if="recentItems.length > 0" class="flex flex-col gap-1">
      <span class="text-muted-foreground px-1 text-xs">最近使用</span>
      <div class="flex flex-wrap gap-1">
        <button
          v-for="item in recentItems"
          :key="`recent-${item.key}`"
          type="button"
          class="border-border hover:border-primary hover:text-primary rounded border px-2 py-1 text-xs"
          @click="choose(item)"
        >
          {{ item.label }}
        </button>
      </div>
    </div>

    <div
      v-for="group in filteredGroups"
      :key="group.label"
      class="flex flex-col gap-1"
    >
      <span class="text-muted-foreground px-1 text-xs">{{ group.label }}</span>
      <div class="grid grid-cols-2 gap-1">
        <Tooltip
          v-for="item in group.items"
          :key="item.key"
          :title="item.disabled ? item.tip : undefined"
        >
          <button
            type="button"
            class="border-border flex flex-col items-start gap-0.5 rounded-md border px-2 py-1.5 text-left transition"
            :class="[
              item.disabled || disabled
                ? 'cursor-not-allowed opacity-50'
                : 'hover:border-primary hover:bg-primary/5',
              itemIndex(item) === activeIndex && !item.disabled
                ? 'border-primary bg-primary/5'
                : '',
            ]"
            :disabled="disabled || item.disabled"
            @click="choose(item)"
          >
            <span class="flex items-center gap-1 text-xs font-medium">
              <component :is="item.icon" class="text-xs" />
              {{ item.label }}
            </span>
            <span class="text-muted-foreground line-clamp-2 text-[11px]">
              {{ item.disabled ? '未启用' : item.tip }}
            </span>
          </button>
        </Tooltip>
      </div>
    </div>

    <span
      v-if="filteredGroups.length === 0"
      class="text-muted-foreground px-1 py-2 text-xs"
    >
      未找到匹配节点
    </span>
  </div>
</template>
