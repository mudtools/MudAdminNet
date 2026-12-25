<script setup lang="ts">
import type { SkillCard } from './skill-cards';

import { computed } from 'vue';

import { InfoCircleOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Checkbox, CheckboxGroup, Input, Tag, Tooltip } from 'antdv-next';

defineOptions({ name: 'AgentSkillPicker' });

const props = defineProps<{
  cards: SkillCard[];
  max: number;
}>();

const emit = defineEmits<{ upgrade: [card: SkillCard] }>();

const model = defineModel<string[]>({ default: () => [] });
const keyword = defineModel<string>('keyword', { default: '' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 失效引用仅允许取消勾选，不参与全选 */
const hasAvailableCard = computed(() =>
  props.cards.some((card) => !card.unavailable),
);

function isSelected(card: SkillCard) {
  return model.value.some((item) => String(item) === card.value);
}

function isDisabled(card: SkillCard) {
  return !isSelected(card) && model.value.length >= props.max;
}

function selectAll() {
  const next = [...model.value];
  const existing = new Set(next);
  for (const card of props.cards) {
    if (card.unavailable || existing.has(card.value)) {
      continue;
    }
    if (next.length >= props.max) {
      break;
    }
    next.push(card.value);
    existing.add(card.value);
  }
  model.value = next;
}

function clear() {
  model.value = [];
}

function tooltipText(card: SkillCard) {
  const lines: string[] = [];
  if (card.description) {
    lines.push(card.description);
  }
  if (card.notGranted) {
    lines.push(t('pages.ai.agent.toolNotGrantedTip'));
  }
  if (card.disabled) {
    lines.push(t('pages.ai.agent.skillDisabledTip'));
  }
  if (card.deleted) {
    lines.push(t('pages.ai.agent.skillDeletedTip'));
  }
  if (card.outdated && card.latestVersionNo !== undefined) {
    lines.push(
      t('pages.ai.agent.skillOutdatedTip', {
        latest: card.latestVersionNo,
        version: card.subtitle ?? '',
      }),
    );
  }
  return lines.join('\n');
}
</script>

<template>
  <div class="w-full">
    <div class="mb-2 flex flex-wrap items-center gap-2">
      <Input
        v-model:value="keyword"
        class="min-w-40 flex-1"
        allow-clear
        :placeholder="$t('pages.ai.agent.skillSearchPlaceholder')"
      />
      <span class="text-muted-foreground shrink-0 text-xs">
        {{
          $t('pages.ai.agent.skillSelectedCount', {
            count: model.length,
            max,
          })
        }}
      </span>
      <a-button
        size="small"
        :disabled="!hasAvailableCard || model.length >= max"
        @click="selectAll"
      >
        {{ $t('pages.ai.agent.skillSelectAll') }}
      </a-button>
      <a-button size="small" :disabled="model.length === 0" @click="clear">
        {{ $t('pages.ai.agent.skillClear') }}
      </a-button>
    </div>
    <CheckboxGroup v-model:value="model" class="!block !w-full">
      <div
        v-if="cards.length > 0"
        class="grid h-[200px] w-full grid-cols-1 content-start gap-2 overflow-y-auto pr-1 sm:grid-cols-2 lg:grid-cols-3"
      >
        <div
          v-for="card in cards"
          :key="card.value"
          class="hover:border-primary/60 flex items-start gap-2 rounded-md border px-2.5 py-2 transition-colors"
          :class="{
            'border-primary/60 bg-primary/5': isSelected(card),
            'border-dashed': card.unavailable,
          }"
        >
          <Checkbox
            :disabled="isDisabled(card)"
            :value="card.value"
            class="!m-0 flex min-w-0 flex-1 items-start"
          >
            <span class="flex min-w-0 flex-1 flex-col gap-0.5">
              <span class="flex min-w-0 items-center gap-1">
                <span class="truncate text-sm font-medium" :title="card.title">
                  {{ card.title }}
                </span>
                <Tag
                  v-if="card.notGranted"
                  class="!me-0 shrink-0"
                  color="warning"
                >
                  {{ $t('pages.ai.agent.skillNotGranted') }}
                </Tag>
                <Tag
                  v-if="card.outdated"
                  class="!me-0 shrink-0"
                  color="processing"
                >
                  {{
                    $t('pages.ai.agent.skillOutdatedTag', {
                      latest: card.latestVersionNo,
                    })
                  }}
                </Tag>
                <Tag
                  v-if="card.disabled"
                  class="!me-0 shrink-0"
                  color="default"
                >
                  {{ $t('pages.ai.agent.skillDisabledTag') }}
                </Tag>
                <Tag v-if="card.deleted" class="!me-0 shrink-0" color="error">
                  {{ $t('pages.ai.agent.skillDeletedTag') }}
                </Tag>
                <Tooltip
                  v-if="
                    card.description ||
                    card.notGranted ||
                    card.outdated ||
                    card.disabled ||
                    card.deleted
                  "
                >
                  <template #title>
                    <div class="max-w-xs whitespace-pre-line">
                      {{ tooltipText(card) }}
                    </div>
                  </template>
                  <span class="text-muted-foreground shrink-0" @click.stop>
                    <InfoCircleOutlined class="text-xs" />
                  </span>
                </Tooltip>
              </span>
              <span
                v-if="card.subtitle"
                class="text-muted-foreground truncate font-mono text-xs"
                :title="card.subtitle"
              >
                {{ card.subtitle }}
              </span>
            </span>
          </Checkbox>
          <a-button
            v-if="card.outdated && card.latestVersionNo !== undefined"
            class="shrink-0 !px-1"
            size="small"
            type="link"
            @click.stop="emit('upgrade', card)"
          >
            {{
              $t('pages.ai.agent.skillUpgradeAction', {
                version: card.latestVersionNo,
              })
            }}
          </a-button>
        </div>
      </div>
      <div
        v-else
        class="text-muted-foreground flex h-[200px] items-center justify-center rounded-md border border-dashed px-3 py-4 text-center text-xs"
      >
        {{ $t('pages.ai.agent.skillEmpty') }}
      </div>
    </CheckboxGroup>
  </div>
</template>
