<script setup lang="ts">
import type { AiSkillPackage } from '@/api/ai/skill-package/model';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { EntityCard, EntityCardField } from '@mud/ui/business/entity-card';
import { Popconfirm, Tag } from 'antdv-next';

defineOptions({ name: 'AiSkillPackageCard' });

const props = defineProps<{
  record: AiSkillPackage;
}>();

const emit = defineEmits<{
  detail: [record: AiSkillPackage];
  remove: [record: AiSkillPackage];
  toggleStatus: [record: AiSkillPackage];
}>();

const enabled = computed(() => props.record.status === '0');
/** 启用态绿、停用态灰：卡片光晕据此着色 */
const tone = computed(() => (enabled.value ? 'emerald' : 'zinc'));
const versionText = computed(() => `v${props.record.version}`);
const resourceCount = computed(() => props.record.resources?.length ?? 0);
const updateText = computed(
  () => formatDateTime(props.record.updateTime ?? undefined) || '-',
);
</script>

<template>
  <EntityCard
    :description="record.description ?? ''"
    icon="lucide:package"
    :subtitle="versionText"
    :title="record.name"
    :tone="tone"
  >
    <template #tags>
      <Tag :color="enabled ? 'green' : 'default'">
        {{
          enabled
            ? $t('pages.ai.skillPackage.statusEnabled')
            : $t('pages.ai.skillPackage.statusDisabled')
        }}
      </Tag>
    </template>

    <template #subtitle>
      <span class="font-mono">{{ versionText }}</span>
    </template>

    <template #meta>
      <EntityCardField
        :label="$t('pages.ai.skillPackage.cardResourcesLabel')"
        :text="String(resourceCount)"
      >
        {{ resourceCount }}
      </EntityCardField>
      <EntityCardField
        :label="$t('pages.ai.skillPackage.cardUpdateLabel')"
        :text="updateText"
      >
        {{ updateText }}
      </EntityCardField>
    </template>

    <template #actions>
      <action-button @click="emit('detail', record)">
        {{ $t('pages.common.info') }}
      </action-button>
      <action-button
        v-access:code="['ai:skill:manage']"
        @click="emit('toggleStatus', record)"
      >
        {{ enabled ? $t('pages.common.disable') : $t('pages.common.enable') }}
      </action-button>
      <span class="ml-auto shrink-0">
        <Popconfirm
          placement="left"
          :title="$t('pages.ai.skillPackage.deleteContent')"
          @confirm="emit('remove', record)"
        >
          <action-button
            v-access:code="['ai:skill:manage']"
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
