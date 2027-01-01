<script setup lang="ts">
import type { AiPrompt } from '@/api/ai/prompt/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import {
  CardActions,
  EntityCard,
  EntityCardField,
} from '@mud/ui/business/entity-card';
import { IconifyIcon } from '@mud/ui/icons';
import { Tag, Tooltip } from 'antdv-next';

import { promptIcon } from './data';

defineOptions({ name: 'AiPromptCard' });

const props = defineProps<{
  actions: CardActionItem[];
  record: AiPrompt;
  selected?: boolean;
}>();

const emit = defineEmits<{
  detail: [record: AiPrompt];
}>();

const icon = computed(() => promptIcon(props.record.promptKey));
const versionText = computed(() => `v${props.record.version ?? 1}`);
const updateText = computed(
  () => formatDateTime(props.record.updateTime ?? undefined) || '-',
);
const draftRefs = computed(() => props.record.referenceDraft ?? 0);
const publishedRefs = computed(() => props.record.referencePublished ?? 0);
const hasReference = computed(() => draftRefs.value + publishedRefs.value > 0);
</script>

<template>
  <EntityCard :selected="selected">
    <template #identity>
      <div class="flex items-center gap-2.5">
        <span
          class="bg-muted flex size-9 shrink-0 items-center justify-center rounded-lg"
        >
          <IconifyIcon class="size-5" :icon="icon" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="flex items-center gap-1.5">
            <button
              class="min-w-0 truncate text-left text-sm font-medium hover:underline"
              :title="record.name"
              type="button"
              @click="emit('detail', record)"
            >
              {{ record.name }}
            </button>
            <Tooltip
              v-if="record.isSlot"
              :title="$t('pages.ai.prompt.slotNotice')"
            >
              <Tag color="gold" class="shrink-0">
                {{ $t('pages.ai.prompt.slotTag') }}
              </Tag>
            </Tooltip>
          </div>
          <div
            class="text-muted-foreground mt-0.5 truncate font-mono text-xs"
            :title="record.promptKey"
          >
            {{ record.promptKey }}
          </div>
        </div>
      </div>
    </template>

    <template #preview>
      <p
        class="bg-muted line-clamp-4 rounded-md px-2 py-1.5 text-xs leading-5 break-words whitespace-pre-wrap"
        :aria-label="$t('pages.ai.prompt.cardContentLabel')"
        :title="record.content"
      >
        {{ record.content }}
      </p>
    </template>

    <template #meta>
      <EntityCardField :label="$t('pages.ai.prompt.version')">
        <Tag color="blue">{{ versionText }}</Tag>
      </EntityCardField>

      <EntityCardField :label="$t('pages.ai.prompt.referenceColumn')">
        <Tooltip
          v-if="hasReference"
          :title="
            $t('pages.ai.prompt.referenceTooltip', {
              draft: draftRefs,
              published: publishedRefs,
            })
          "
        >
          <Tag :color="draftRefs > 0 ? 'orange' : 'default'">
            {{
              $t('pages.ai.prompt.referenceSummary', {
                count: draftRefs + publishedRefs,
              })
            }}
          </Tag>
        </Tooltip>
        <span v-else class="text-muted-foreground">
          {{ $t('pages.ai.prompt.referenceNone') }}
        </span>
      </EntityCardField>

      <EntityCardField
        :label="$t('pages.ai.prompt.cardUpdateLabel')"
        :text="updateText"
      >
        {{ updateText }}
      </EntityCardField>

      <EntityCardField
        v-if="record.remark"
        :label="$t('pages.ai.prompt.remark')"
        :text="record.remark"
      >
        {{ record.remark }}
      </EntityCardField>
    </template>

    <template #actions>
      <CardActions :items="actions" />
    </template>
  </EntityCard>
</template>
