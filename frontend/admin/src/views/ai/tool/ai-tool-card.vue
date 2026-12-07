<script setup lang="ts">
import type { AiToolItem } from '@/api/ai/tool/model';

import { computed } from 'vue';

import { EntityCard, EntityCardField } from '@mud/ui/business/entity-card';
import { Tag } from 'antdv-next';

import { toolIcon, toolSourceColor } from './data';

defineOptions({ name: 'AiToolCard' });

const props = defineProps<{
  record: AiToolItem;
  scopeText: string;
}>();

const emit = defineEmits<{
  grant: [record: AiToolItem];
}>();

const icon = computed(() => toolIcon(props.record.toolKey));
const sourceColor = computed(() => toolSourceColor(props.record.toolKey));
/** 需授权工具用琥珀色、内置开放工具用绿色：卡片光晕据此着色 */
const tone = computed(() => (props.record.requiresGrant ? 'amber' : 'emerald'));
/** 展示名与工具标识相同则不重复展示标识 */
const subtitle = computed(() =>
  props.record.displayName === props.record.name ? '' : props.record.name,
);
</script>

<template>
  <EntityCard
    :description="record.description ?? ''"
    :icon="icon"
    :subtitle="subtitle"
    :title="record.displayName"
    :tone="tone"
  >
    <template #tags>
      <Tag :color="sourceColor">{{ record.source }}</Tag>
      <Tag :color="record.requiresGrant ? 'orange' : 'green'">
        {{
          record.requiresGrant
            ? $t('pages.ai.tool.grantRequired')
            : $t('pages.ai.tool.builtin')
        }}
      </Tag>
    </template>

    <template #subtitle>
      <span class="font-mono">{{ subtitle }}</span>
    </template>

    <template #meta>
      <EntityCardField
        :label="$t('pages.ai.tool.visibleScope')"
        :text="scopeText"
      >
        {{ scopeText }}
      </EntityCardField>
    </template>

    <template #actions>
      <action-button
        v-access:code="['ai:tool:edit']"
        :disabled="!record.requiresGrant"
        @click="emit('grant', record)"
      >
        {{ $t('pages.ai.tool.configureGrant') }}
      </action-button>
    </template>
  </EntityCard>
</template>
