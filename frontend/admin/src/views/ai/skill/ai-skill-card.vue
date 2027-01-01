<script setup lang="ts">
import type { AiSkill } from '@/api/ai/skill/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import { computed } from 'vue';

import {
  CardActions,
  EntityCard,
  EntityCardField,
} from '@mud/ui/business/entity-card';
import { Tag } from 'antdv-next';

import { displayTime } from './helpers';

defineOptions({ name: 'AiSkillCard' });

const props = defineProps<{
  /** 卡片与表格共用的动作集合（由 createSkillActions 生成） */
  actions: CardActionItem[];
  record: AiSkill;
  /** 与表格勾选态共享的选中高亮 */
  selected?: boolean;
}>();

const enabled = computed(() => props.record.status === '0');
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
    :selected="selected"
    :subtitle="versionText"
    :title="record.name"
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
      <CardActions :items="actions" />
    </template>
  </EntityCard>
</template>
