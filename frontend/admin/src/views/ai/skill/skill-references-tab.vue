<script setup lang="ts">
import type { aiSkillReferences } from '@/api/ai/skill';

import { Button, Empty, Spin, Tag } from 'antdv-next';

import { agentVersionStatusColor, agentVersionStatusKey } from './helpers';

type SkillReference = Awaited<ReturnType<typeof aiSkillReferences>>[number];

const props = defineProps<{
  references: Awaited<ReturnType<typeof aiSkillReferences>>;
  referencesLoading: boolean;
}>();

const emit = defineEmits<{ jump: [reference: SkillReference] }>();
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="text-muted-foreground text-xs">
      {{ $t('pages.ai.skill.referenceArchivedHint') }}
    </div>
    <Spin :spinning="props.referencesLoading">
      <div v-if="props.references.length" class="flex flex-col gap-2">
        <div
          v-for="reference in props.references"
          :key="`${reference.agentVersionId}-${reference.skillVersionId}`"
          class="reference-row flex flex-wrap items-center gap-2 rounded border p-2"
        >
          <span class="font-medium">{{ reference.agentName }}</span>
          <span
            v-if="reference.agentKey"
            class="text-muted-foreground font-mono text-xs"
          >
            {{ reference.agentKey }}
          </span>
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.ai.skill.referenceAgentVersion') }} v{{
              reference.agentVersionNo
            }}
          </span>
          <Tag :color="agentVersionStatusColor(reference.agentVersionStatus)">
            {{ $t(agentVersionStatusKey(reference.agentVersionStatus)) }}
          </Tag>
          <Tag color="purple">
            {{ $t('pages.ai.skill.referenceSkillVersion') }} v{{
              reference.skillVersionNo
            }}
          </Tag>
          <span class="flex-1" />
          <Button
            v-access:code="['ai:skill:list']"
            size="small"
            @click="emit('jump', reference)"
          >
            {{ $t('pages.ai.skill.referenceJump') }}
          </Button>
        </div>
      </div>
      <Empty v-else :description="$t('pages.ai.skill.referencesEmpty')" />
    </Spin>
  </div>
</template>
