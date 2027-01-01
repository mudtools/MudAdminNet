<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import {
  CardActions,
  EntityCard,
  EntityCardField,
} from '@mud/ui/business/entity-card';
import { Tag } from 'antdv-next';

import { domainLabels } from './data';

defineOptions({ name: 'AiAgentCard' });

const props = defineProps<{
  actions: CardActionItem[];
  record: AiAgent;
}>();

const statusEnabled = computed(() => props.record.status === '0');
const domains = computed(() => domainLabels(props.record.visibleDomains));
const publishedText = computed(() =>
  props.record.publishedVersionNo ? `v${props.record.publishedVersionNo}` : '',
);
const isOrchestrated = computed(
  () => props.record.orchestrationMode === 'graph',
);
const updateText = computed(
  () => formatDateTime(props.record.updateTime ?? undefined) || '-',
);
</script>

<template>
  <EntityCard
    :description="record.description ?? ''"
    :icon="record.icon || 'lucide:bot'"
    :subtitle="record.agentKey"
    :title="record.name"
  >
    <template #corner>
      <span v-if="publishedText" class="inline-flex items-center gap-1 text-xs">
        <span class="text-muted-foreground">
          {{ $t('pages.ai.agent.cardPublishedLabel') }}
        </span>
        <span class="font-mono font-medium">{{ publishedText }}</span>
      </span>
      <span v-else class="text-muted-foreground text-xs">
        {{ $t('pages.ai.agent.unpublished') }}
      </span>
    </template>

    <template #tags>
      <Tag :color="statusEnabled ? 'green' : 'default'">
        {{
          statusEnabled
            ? $t('pages.ai.agent.enabled')
            : $t('pages.ai.agent.disabled')
        }}
      </Tag>
      <Tag v-if="record.isBuiltIn" color="blue">
        {{ $t('pages.ai.agent.builtInTag') }}
      </Tag>
      <Tag :color="isOrchestrated ? 'purple' : 'default'">
        {{
          isOrchestrated
            ? $t('pages.ai.agent.orchestrationTagGraph')
            : $t('pages.ai.agent.orchestrationTagDefault')
        }}
      </Tag>
    </template>

    <template #subtitle>
      <span class="font-mono">{{ record.agentKey }}</span>
    </template>

    <template #meta>
      <EntityCardField :label="$t('pages.ai.agent.cardDomainLabel')" wrap>
        <Tag v-for="domain in domains" :key="domain" color="blue">
          {{ domain }}
        </Tag>
        <span v-if="domains.length === 0" class="text-muted-foreground">
          -
        </span>
      </EntityCardField>
      <EntityCardField
        :label="$t('pages.ai.agent.cardUpdateLabel')"
        :text="updateText"
      >
        {{ updateText }}
      </EntityCardField>
    </template>

    <template #actions>
      <CardActions :items="actions" />
    </template>
  </EntityCard>
</template>
