<script setup lang="ts">
import type { ID } from '@mud/contracts';

import { Icon } from '@/adapters/mobile-ui';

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
      历史
    </button>
    <span class="ai-toolbar__title">{{
      inKnowledgeScope ? scopeTitle : agentName || 'AI 对话'
    }}</span>
    <div class="ai-toolbar__right">
      <button
        v-if="canSwitchModel"
        class="ai-toolbar__btn"
        type="button"
        aria-label="切换模型"
        @click="$emit('openModels')"
      >
        <Icon name="exchange" size="16" />
        <span class="ai-toolbar__model">{{ currentModelName || '模型' }}</span>
      </button>
      <button
        class="ai-toolbar__btn"
        type="button"
        @click="$emit('newSession')"
      >
        <Icon name="plus" size="16" />
        新会话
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
      上下文 {{ usagePercent }}%
    </button>
    <p v-if="degradedVisible" class="ai-status__degraded">
      模型调用失败，已降级到 {{ activeModelLabel }}
      <button
        class="ai-status__close"
        type="button"
        aria-label="关闭降级提示"
        @click="$emit('dismissDegraded')"
      >
        ×
      </button>
    </p>
  </div>
</template>
