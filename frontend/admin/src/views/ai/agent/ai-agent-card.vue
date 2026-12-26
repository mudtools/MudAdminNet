<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { EntityCard, EntityCardField } from '@mud/ui/business/entity-card';
import { useI18n } from '@mud/ui/locales';
import { Tag } from 'antdv-next';

import { domainLabels } from './data';

defineOptions({ name: 'AiAgentCard' });

const props = defineProps<{
  record: AiAgent;
}>();

const emit = defineEmits<{
  delete: [record: AiAgent];
  edit: [record: AiAgent];
  orchestrate: [record: AiAgent];
  publish: [record: AiAgent];
  toggleStatus: [record: AiAgent];
  versions: [record: AiAgent];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const statusEnabled = computed(() => props.record.status === '0');
/** 删除预检：与列表页同口径，内置/已有版本记录不可删（后端同样拒绝） */
const canDelete = computed(
  () =>
    !props.record.isBuiltIn &&
    !props.record.draftVersionId &&
    !props.record.publishedVersionId,
);
const deleteBlockReason = computed(() => {
  if (props.record.isBuiltIn) {
    return t('pages.ai.agent.deleteBlockedBuiltIn');
  }
  if (props.record.draftVersionId || props.record.publishedVersionId) {
    return t('pages.ai.agent.deleteBlockedVersions');
  }
  return undefined;
});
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
    :tone="statusEnabled ? 'emerald' : 'zinc'"
  >
    <!-- 启用态绿色、停用态中性灰：卡片光晕据此着色 -->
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
      <action-button
        v-access:code="['ai:agent:edit']"
        @click="emit('edit', record)"
      >
        {{ $t('pages.ai.agent.editConfig') }}
      </action-button>
      <action-button
        v-access:code="['ai:agent:edit']"
        @click="emit('orchestrate', record)"
      >
        {{ $t('pages.ai.agent.orchestrationAction') }}
      </action-button>
      <action-button
        v-access:code="['ai:agent:query']"
        @click="emit('versions', record)"
      >
        {{ $t('pages.ai.agent.versionHistory') }}
      </action-button>
      <action-button
        v-access:code="['ai:agent:publish']"
        :disabled="!record.draftVersionId"
        @click="emit('publish', record)"
      >
        {{ $t('pages.ai.agent.publish') }}
      </action-button>
      <span class="ml-auto shrink-0">
        <action-button
          v-access:code="['ai:agent:edit']"
          @click="emit('toggleStatus', record)"
        >
          {{
            statusEnabled
              ? $t('pages.ai.agent.disableAction')
              : $t('pages.ai.agent.enableAction')
          }}
        </action-button>
        <action-button
          v-access:code="['ai:agent:remove']"
          :disabled="!canDelete"
          :title="deleteBlockReason"
          @click="emit('delete', record)"
        >
          {{ $t('pages.ai.agent.removeAction') }}
        </action-button>
      </span>
    </template>
  </EntityCard>
</template>
