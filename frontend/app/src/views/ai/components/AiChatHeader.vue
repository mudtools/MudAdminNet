<script setup lang="ts">
import type { ID } from '@mud/contracts';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

defineProps<{
  activeAgentId: ID | null;
  activeModelLabel: string;
  agentName: string;
  agents: { agentId: ID; name: string }[];
  canSwitchModel: boolean;
  currentModelName: string;
  degradedVisible: boolean;
  hasUsage: boolean;
  inKnowledgeScope: boolean;
  scopeTitle: string;
  usagePercent: number;
  usageTone: string;
}>();

defineEmits<{
  dismissDegraded: [];
  history: [];
  newSession: [];
  openModels: [];
  openUsage: [];
  selectAgent: [agentId: ID];
}>();
</script>

<template>
  <div class="ai-toolbar">
    <button class="ai-toolbar__btn" type="button" @click="$emit('history')">
      <Icon name="bars" size="16" />
      {{ t('pages.app.ai.header.history') }}
    </button>
    <span class="ai-toolbar__title">{{
      inKnowledgeScope
        ? scopeTitle
        : agentName || t('pages.app.ai.header.fallbackTitle')
    }}</span>
    <div class="ai-toolbar__right">
      <button
        v-if="canSwitchModel"
        class="ai-toolbar__btn"
        type="button"
        :aria-label="t('pages.app.ai.header.switchModelAria')"
        @click="$emit('openModels')"
      >
        <Icon name="exchange" size="16" />
        <span class="ai-toolbar__model">{{
          currentModelName || t('pages.app.ai.header.modelFallback')
        }}</span>
      </button>
      <button
        class="ai-toolbar__btn"
        type="button"
        @click="$emit('newSession')"
      >
        <Icon name="plus" size="16" />
        {{ t('pages.app.ai.header.newSession') }}
      </button>
    </div>
  </div>

  <div v-if="agents.length > 1 && !inKnowledgeScope" class="ai-agents">
    <button
      v-for="agent in agents"
      :key="String(agent.agentId)"
      class="ai-agent-chip"
      :class="{
        'ai-agent-chip--active':
          String(agent.agentId) === String(activeAgentId),
      }"
      type="button"
      @click="$emit('selectAgent', agent.agentId)"
    >
      {{ agent.name }}
    </button>
  </div>

  <div v-if="hasUsage || degradedVisible" class="ai-status">
    <button
      v-if="hasUsage"
      class="ai-usage"
      :class="usageTone"
      type="button"
      @click="$emit('openUsage')"
    >
      {{ t('pages.app.ai.header.contextUsage', { percent: usagePercent }) }}
    </button>
    <p v-if="degradedVisible" class="ai-status__degraded">
      {{ t('pages.app.ai.header.degraded', { model: activeModelLabel }) }}
      <button
        class="ai-status__close"
        type="button"
        :aria-label="t('pages.app.ai.header.dismissDegradedAria')"
        @click="$emit('dismissDegraded')"
      >
        ×
      </button>
    </p>
  </div>
</template>
