<script setup lang="ts">
import type { AiSkill } from '@/api/ai/skill/model';

import { computed } from 'vue';

import { EntityCard, EntityCardField } from '@mud/ui/business/entity-card';
import { Tag } from 'antdv-next';

import { displayTime } from './helpers';

defineOptions({ name: 'AiSkillCard' });

const props = defineProps<{
  /** 该行正在执行启停/删除：禁用操作区，避免重复提交 */
  busy?: boolean;
  record: AiSkill;
}>();

const emit = defineEmits<{
  detail: [record: AiSkill];
  edit: [record: AiSkill];
  remove: [record: AiSkill];
  toggleStatus: [record: AiSkill];
}>();

const enabled = computed(() => props.record.status === '0');
const tone = computed(() => (enabled.value ? 'emerald' : 'zinc'));
const versionText = computed(() => `v${props.record.latestVersionNo}`);
const resourceCount = computed(() => props.record.resourceCount ?? 0);
const versionCount = computed(() => props.record.versionCount ?? 0);
const updateText = computed(() =>
  displayTime(props.record.updateTime, props.record.createTime),
);
</script>

<template>
  <EntityCard
    :description="record.description ?? ''"
    icon="lucide:sparkles"
    :subtitle="versionText"
    :title="record.name"
    :tone="tone"
  >
    <template #tags>
      <Tag :color="enabled ? 'green' : 'default'">
        {{
          enabled
            ? $t('pages.ai.skill.statusEnabled')
            : $t('pages.ai.skill.statusDisabled')
        }}
      </Tag>
    </template>

    <template #subtitle>
      <span class="font-mono">{{ versionText }}</span>
    </template>

    <template #meta>
      <EntityCardField
        :label="$t('pages.ai.skill.cardResourcesLabel')"
        :text="String(resourceCount)"
      >
        {{ resourceCount }}
      </EntityCardField>
      <EntityCardField
        :label="$t('pages.ai.skill.cardVersionCountLabel')"
        :text="String(versionCount)"
      >
        {{ versionCount }}
      </EntityCardField>
      <EntityCardField
        :label="$t('pages.ai.skill.cardReferencesLabel')"
        :text="String(record.activeReferenceCount ?? 0)"
      >
        {{ record.activeReferenceCount ?? 0 }}
      </EntityCardField>
      <EntityCardField
        :label="$t('pages.ai.skill.cardUpdateLabel')"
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
        :disabled="busy"
        @click="emit('edit', record)"
      >
        {{ $t('pages.ai.skill.actionEdit') }}
      </action-button>
      <action-button
        v-access:code="['ai:skill:manage']"
        :disabled="busy"
        :loading="busy"
        @click="emit('toggleStatus', record)"
      >
        {{ enabled ? $t('pages.common.disable') : $t('pages.common.enable') }}
      </action-button>
      <span class="ml-auto shrink-0">
        <action-button
          v-access:code="['ai:skill:manage']"
          danger
          :disabled="busy"
          @click="emit('remove', record)"
        >
          {{ $t('pages.common.delete') }}
        </action-button>
      </span>
    </template>
  </EntityCard>
</template>
