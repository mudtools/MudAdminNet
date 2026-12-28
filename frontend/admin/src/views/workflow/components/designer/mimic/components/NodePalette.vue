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

import {
  hasAdvancedGroup,
  paletteKinds,
  readAdvancedOpen,
  visiblePaletteGroups,
  writeAdvancedOpen,
} from './node-palette-groups';

defineOptions({ name: 'NodePalette' });

const props = withDefaults(defineProps<{ disabled?: boolean }>(), {
  disabled: false,
});

const emit = defineEmits<{ close: []; select: [InsertKind] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const RECENT_KEY = 'workflow-designer:recent-nodes';
const ADVANCED_KINDS = new Set(paletteKinds());

interface PaletteItem {
  key: string;
  label: string;
  icon: any;
  kind?: InsertKind;
  tip?: string;
}

interface PaletteGroup {
  key: string;
  label: string;
  items: PaletteItem[];
}

const ICONS: Record<string, any> = {
  approval: UserOutlined,
  automation: RobotOutlined,
  cc: SendOutlined,
  decision: BranchesOutlined,
  inclusive: ApartmentOutlined,
  parallel: ApartmentOutlined,
  recipient: UserOutlined,
  serial: ApartmentOutlined,
  subProcess: PartitionOutlined,
};

function toItem(kind: InsertKind, name: string): PaletteItem {
  return {
    key: kind,
    kind,
    label: t(`pages.workflow.mimic.nodePalette.items.${name}.label`),
    icon: ICONS[kind],
    tip: t(`pages.workflow.mimic.nodePalette.items.${name}.tip`),
  };
}

const ITEMS: Record<InsertKind, PaletteItem> = {
  approval: toItem('approval', 'approval'),
  automation: toItem('automation', 'automation'),
  cc: toItem('cc', 'cc'),
  decision: toItem('decision', 'decision'),
  inclusive: toItem('inclusive', 'inclusive'),
  parallel: toItem('parallel', 'parallel'),
  recipient: toItem('recipient', 'recipient'),
  serial: toItem('serial', 'serial'),
  subProcess: toItem('subProcess', 'subProcess'),
};

function readRecent(): InsertKind[] {
  try {
    const raw = localStorage.getItem(RECENT_KEY);
    const parsed = raw ? JSON.parse(raw) : [];
    return Array.isArray(parsed)
      ? parsed.filter((item): item is InsertKind => ADVANCED_KINDS.has(item))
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

const keyword = ref('');
const activeIndex = ref(0);
const rootRef = ref<HTMLElement>();
const recentKinds = ref<InsertKind[]>(readRecent());
const advancedOpen = ref(readAdvancedOpen());

const filteredGroups = computed<PaletteGroup[]>(() => {
  const text = keyword.value.trim().toLowerCase();
  return visiblePaletteGroups(text, advancedOpen.value)
    .map((group) => ({
      key: group.key,
      label: t(group.labelKey),
      items: group.items
        .map((entry) => ITEMS[entry.kind])
        .filter((entry): entry is PaletteItem => Boolean(entry))
        .filter(
          (entry) =>
            !text ||
            entry.label.toLowerCase().includes(text) ||
            (entry.tip ?? '').toLowerCase().includes(text),
        ),
    }))
    .filter((group) => group.items.length > 0);
});

const recentItems = computed<PaletteItem[]>(() =>
  recentKinds.value
    .map((kind) => ITEMS[kind])
    .filter((item): item is PaletteItem => Boolean(item)),
);

const enabledItems = computed<PaletteItem[]>(() =>
  filteredGroups.value.flatMap((group) => group.items),
);

const showAdvancedToggle = computed(
  () => hasAdvancedGroup() && keyword.value.trim().length === 0,
);

function toggleAdvanced() {
  advancedOpen.value = !advancedOpen.value;
  writeAdvancedOpen(advancedOpen.value);
  activeIndex.value = 0;
}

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
      :key="group.key"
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

    <div v-if="showAdvancedToggle" class="flex flex-col gap-1">
      <button
        type="button"
        class="border-border text-muted-foreground hover:border-primary hover:text-primary rounded-md border border-dashed px-2 py-1.5 text-xs"
        :disabled="disabled"
        @click="toggleAdvanced"
      >
        {{
          advancedOpen
            ? $t('pages.workflow.mimic.nodePalette.advancedCollapse')
            : $t('pages.workflow.mimic.nodePalette.advancedExpand')
        }}
      </button>
      <span v-if="!advancedOpen" class="text-muted-foreground px-1 text-xs">
        {{ $t('pages.workflow.mimic.nodePalette.advancedHint') }}
      </span>
    </div>

    <span
      v-if="filteredGroups.length === 0"
      class="text-muted-foreground px-1 py-2 text-xs"
    >
      {{ $t('pages.workflow.mimic.nodePalette.noMatch') }}
    </span>
  </div>
</template>
