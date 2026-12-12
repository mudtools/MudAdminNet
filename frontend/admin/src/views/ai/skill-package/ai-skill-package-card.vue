<script setup lang="ts">
import type { AiSkillPackage } from '@/api/ai/skill-package/model';

import { computed } from 'vue';

import { EntityCard, EntityCardField } from '@mud/ui/business/entity-card';
import { Popconfirm, Tag } from 'antdv-next';

import { displayTime } from './helpers';

defineOptions({ name: 'AiSkillPackageCard' });

const props = defineProps<{
  /** 该行正在执行启停/删除：禁用操作区，避免重复提交 */
  busy?: boolean;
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
const versionCount = computed(() => props.record.versionCount ?? 1);
/** 时间回退：updateTime 为空时取 createTime，避免卡片出现 "-" */
const updateText = computed(() =>
  displayTime(props.record.updateTime, props.record.createTime),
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
        :label="$t('pages.ai.skillPackage.cardVersionCountLabel')"
        :text="String(versionCount)"
      >
        {{ versionCount }}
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
        :disabled="busy"
        :loading="busy"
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
            :disabled="busy"
            @click.stop=""
          >
            {{ $t('pages.common.delete') }}
          </action-button>
        </Popconfirm>
      </span>
    </template>
  </EntityCard>
</template>
