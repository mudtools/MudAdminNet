<script setup lang="ts">
import type { AiPrompt } from '@/api/ai/prompt/model';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { EntityCard, EntityCardField } from '@mud/ui/business/entity-card';
import { Popconfirm, Tag } from 'antdv-next';

import { promptIcon } from './data';

defineOptions({ name: 'AiPromptCard' });

const props = defineProps<{
  record: AiPrompt;
}>();

const emit = defineEmits<{
  edit: [record: AiPrompt];
  remove: [record: AiPrompt];
}>();

const icon = computed(() => promptIcon(props.record.promptKey));
const versionText = computed(() => `v${props.record.version ?? 1}`);
const updateText = computed(
  () => formatDateTime(props.record.updateTime ?? undefined) || '-',
);
</script>

<template>
  <EntityCard
    :icon="icon"
    :subtitle="record.promptKey"
    :title="record.name"
    tone="sky"
  >
    <template #subtitle>
      <span class="font-mono">{{ record.promptKey }}</span>
    </template>

    <!-- 正文预览：提示词的核心信息，卡片直接给出前几行 -->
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
      <action-button
        v-access:code="['ai:prompt:edit']"
        @click="emit('edit', record)"
      >
        {{ $t('pages.common.edit') }}
      </action-button>
      <span class="ml-auto shrink-0">
        <Popconfirm
          placement="left"
          :title="$t('pages.ai.prompt.deleteConfirm')"
          @confirm="emit('remove', record)"
        >
          <action-button
            v-access:code="['ai:prompt:remove']"
            danger
            @click.stop=""
          >
            {{ $t('pages.common.delete') }}
          </action-button>
        </Popconfirm>
      </span>
    </template>
  </EntityCard>
</template>
