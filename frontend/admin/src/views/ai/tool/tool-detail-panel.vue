<script setup lang="ts">
import type { AiToolItem } from '@/api/ai/tool/model';

import { computed } from 'vue';

import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Button, Tag } from 'antdv-next';

import { categoryLabel, effectLabel } from './tool-labels';

defineOptions({ name: 'ToolDetailPanel' });

const props = defineProps<{
  tool: AiToolItem;
}>();

const emit = defineEmits<{
  navigate: [target: 'agents' | 'mcp'];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { copy } = useClipboard({ legacy: true });

const CHAIN_STEP_KEYS = [
  'pages.ai.tool.drawer.chainStep1',
  'pages.ai.tool.drawer.chainStep2',
  'pages.ai.tool.drawer.chainStep3',
  'pages.ai.tool.drawer.chainStep4',
  'pages.ai.tool.drawer.chainStep5',
] as const;
/** 生效链路中当前页负责的环节序号（从 1 起） */
const CURRENT_CHAIN_STEP = 3;

const chainSteps = computed(() =>
  CHAIN_STEP_KEYS.map((key, index) => ({
    current: index + 1 === CURRENT_CHAIN_STEP,
    index: index + 1,
    text: t(key),
  })),
);

const basicRows = computed(() => [
  {
    copyValue: '',
    key: 'name',
    label: t('pages.ai.tool.drawer.toolName'),
    mono: false,
    value: props.tool.displayName,
  },
  {
    copyValue: props.tool.name,
    key: 'identifier',
    label: t('pages.ai.tool.drawer.toolIdentifier'),
    mono: true,
    value: props.tool.name,
  },
  {
    copyValue: props.tool.toolKey,
    key: 'grantKey',
    label: t('pages.ai.tool.drawer.grantKey'),
    mono: true,
    value: props.tool.toolKey,
  },
  {
    copyValue: '',
    key: 'category',
    label: t('pages.ai.tool.drawer.category'),
    mono: false,
    value: categoryLabel(t, props.tool.categoryCode),
  },
  {
    copyValue: '',
    key: 'group',
    label: t('pages.ai.tool.drawer.group'),
    mono: false,
    value: props.tool.groupName || t('pages.ai.tool.drawer.noGroup'),
  },
  {
    copyValue: '',
    key: 'effect',
    label: t('pages.ai.tool.drawer.effect'),
    mono: false,
    value:
      effectLabel(t, props.tool.effectKind) ||
      t('pages.ai.tool.drawer.noEffect'),
  },
]);

async function copyValue(value: string) {
  if (!value) {
    return;
  }
  try {
    await copy(value);
    window.message.success(t('pages.ai.tool.card.copied'));
  } catch {
    window.message.error(t('pages.ai.tool.card.copyFailed'));
  }
}
</script>

<template>
  <div class="flex flex-col gap-4 text-sm">
    <section class="flex flex-col gap-2">
      <div class="font-medium">
        {{ $t('pages.ai.tool.drawer.basicInfo') }}
      </div>
      <div
        class="border-border divide-border divide-y rounded-md border text-xs"
      >
        <div
          v-for="row in basicRows"
          :key="row.key"
          class="flex items-center gap-3 px-3 py-2"
          :data-detail-row="row.key"
        >
          <span class="text-muted-foreground w-24 shrink-0">
            {{ row.label }}
          </span>
          <span
            class="min-w-0 flex-1 break-all"
            :class="row.mono ? 'font-mono' : ''"
          >
            {{ row.value }}
          </span>
          <button
            v-if="row.copyValue"
            class="hover:text-foreground text-muted-foreground inline-flex shrink-0 cursor-pointer items-center"
            :aria-label="$t('pages.ai.tool.card.copyIdentifier')"
            type="button"
            @click="copyValue(row.copyValue)"
          >
            <IconifyIcon class="size-3.5" icon="lucide:copy" />
          </button>
        </div>
        <div class="flex flex-col gap-1 px-3 py-2">
          <span class="text-muted-foreground">
            {{ $t('pages.ai.tool.drawer.description') }}
          </span>
          <span class="leading-5 break-words">{{
            props.tool.description
          }}</span>
        </div>
      </div>
    </section>

    <section class="flex flex-col gap-2">
      <div class="font-medium">
        {{ $t('pages.ai.tool.drawer.chainTitle') }}
      </div>
      <ol class="border-border rounded-md border text-xs">
        <li
          v-for="step in chainSteps"
          :key="step.index"
          class="divide-border flex items-start gap-2 border-b px-3 py-2 last:border-b-0"
          :class="step.current ? 'bg-primary/5' : ''"
        >
          <span
            class="flex size-5 shrink-0 items-center justify-center rounded-full text-[11px]"
            :class="
              step.current
                ? 'bg-primary text-primary-foreground'
                : 'bg-muted text-muted-foreground'
            "
          >
            {{ step.index }}
          </span>
          <span class="min-w-0 flex-1 leading-5">{{ step.text }}</span>
          <Tag v-if="step.current" color="blue">
            {{ $t('pages.ai.tool.drawer.chainCurrent') }}
          </Tag>
        </li>
      </ol>
    </section>

    <div class="flex flex-wrap items-center gap-3">
      <Button size="small" type="link" @click="emit('navigate', 'agents')">
        {{ $t('pages.ai.tool.drawer.gotoAgents') }}
      </Button>
      <Button size="small" type="link" @click="emit('navigate', 'mcp')">
        {{ $t('pages.ai.tool.drawer.gotoMcp') }}
      </Button>
    </div>
  </div>
</template>
