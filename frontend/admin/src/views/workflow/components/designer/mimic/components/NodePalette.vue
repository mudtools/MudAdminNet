<script setup lang="ts">
import type { InsertKind } from '@mud/workflow/core';

import { computed, nextTick, onMounted, ref } from 'vue';

import {
  ApartmentOutlined,
  BranchesOutlined,
  PartitionOutlined,
  RobotOutlined,
  SearchOutlined,
  SendOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Input, Tooltip } from 'antdv-next';

defineOptions({ name: 'NodePalette' });

const props = withDefaults(defineProps<{ disabled?: boolean }>(), {
  disabled: false,
});

const emit = defineEmits<{ close: []; select: [InsertKind] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const RECENT_KEY = 'workflow-designer:recent-nodes';

interface PaletteItem {
  key: string;
  label: string;
  icon: any;
  kind?: InsertKind;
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
          [
            'approval',
            'automation',
            'cc',
            'decision',
            'inclusive',
            'parallel',
            'recipient',
            'serial',
            'subProcess',
          ].includes(item),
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
    label: t('pages.workflow.mimic.nodePalette.groups.human'),
    items: [
      {
        key: 'approval',
        kind: 'approval',
        label: t('pages.workflow.mimic.nodePalette.items.approval.label'),
        icon: UserOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.approval.tip'),
      },
      {
        key: 'cc',
        kind: 'cc',
        label: t('pages.workflow.mimic.nodePalette.items.cc.label'),
        icon: SendOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.cc.tip'),
      },
      {
        key: 'recipient',
        kind: 'recipient',
        label: t('pages.workflow.mimic.nodePalette.items.recipient.label'),
        icon: UserOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.recipient.tip'),
      },
    ],
  },
  {
    label: t('pages.workflow.mimic.nodePalette.groups.branch'),
    items: [
      {
        key: 'serial',
        kind: 'serial',
        label: t('pages.workflow.mimic.nodePalette.items.serial.label'),
        icon: ApartmentOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.serial.tip'),
      },
      {
        key: 'parallel',
        kind: 'parallel',
        label: t('pages.workflow.mimic.nodePalette.items.parallel.label'),
        icon: ApartmentOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.parallel.tip'),
      },
      {
        key: 'inclusive',
        kind: 'inclusive',
        label: t('pages.workflow.mimic.nodePalette.items.inclusive.label'),
        icon: ApartmentOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.inclusive.tip'),
      },
      {
        key: 'decision',
        kind: 'decision',
        label: t('pages.workflow.mimic.nodePalette.items.decision.label'),
        icon: BranchesOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.decision.tip'),
      },
    ],
  },
  {
    label: t('pages.workflow.mimic.nodePalette.groups.automation'),
    items: [
      {
        key: 'automation',
        kind: 'automation',
        label: t('pages.workflow.mimic.nodePalette.items.automation.label'),
        icon: RobotOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.automation.tip'),
      },
      {
        key: 'subProcess',
        kind: 'subProcess',
        label: t('pages.workflow.mimic.nodePalette.items.subProcess.label'),
        icon: PartitionOutlined,
        tip: t('pages.workflow.mimic.nodePalette.items.subProcess.tip'),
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
    .filter((item): item is PaletteItem => Boolean(item));
});

const enabledItems = computed<PaletteItem[]>(() =>
  filteredGroups.value
    .flatMap((group) => group.items)
    .filter((item) => item.kind),
);

function choose(item: PaletteItem) {
  if (props.disabled || !item.kind) return;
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
      :placeholder="$t('pages.workflow.mimic.nodePalette.searchPlaceholder')"
      @click.stop
    >
      <template #prefix><SearchOutlined class="opacity-60" /></template>
    </Input>

    <div v-if="recentItems.length > 0" class="flex flex-col gap-1">
      <span class="text-muted-foreground px-1 text-xs">{{
        $t('pages.workflow.mimic.nodePalette.recent')
      }}</span>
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
        <Tooltip v-for="item in group.items" :key="item.key" :title="item.tip">
          <button
            type="button"
            class="border-border flex flex-col items-start gap-0.5 rounded-md border px-2 py-1.5 text-left transition"
            :class="[
              disabled
                ? 'cursor-not-allowed opacity-50'
                : 'hover:border-primary hover:bg-primary/5',
              itemIndex(item) === activeIndex
                ? 'border-primary bg-primary/5'
                : '',
            ]"
            :disabled="disabled"
            @click="choose(item)"
          >
            <span class="flex items-center gap-1 text-xs font-medium">
              <component :is="item.icon" class="text-xs" />
              {{ item.label }}
            </span>
            <span class="text-muted-foreground line-clamp-2 text-[11px]">
              {{ item.tip }}
            </span>
          </button>
        </Tooltip>
      </div>
    </div>

    <span
      v-if="filteredGroups.length === 0"
      class="text-muted-foreground px-1 py-2 text-xs"
    >
      {{ $t('pages.workflow.mimic.nodePalette.noMatch') }}
    </span>
  </div>
</template>
