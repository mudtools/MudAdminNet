<script setup lang="ts">
import type { ID } from '@mud/contracts';
import type { AiAgentOption } from '@mud/contracts/ai';

import { computed } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';

const props = defineProps<{
  activeAgentId: ID | null;
  agents: AiAgentOption[];
}>();
const emit = defineEmits<{ select: [agentId: ID] }>();
/**
 * 智能体选择弹层：横排 chips 在智能体变多后拥挤，收敛为底部列表。
 * 资产图标是 Iconify 命名（如 lucide:bot），APP 只有 Vant 图标，故做一层兜底映射。
 */

const AGENT_ICON_FALLBACK = 'service-o';
const AGENT_ICON_MAP: Record<string, string> = {
  'lucide:bot': 'service-o',
  'lucide:brain': 'bulb-o',
  'lucide:cpu': 'setting-o',
  'lucide:sparkles': 'fire-o',
  'lucide:zap': 'fire-o',
};

function agentIcon(agent: AiAgentOption) {
  const raw = agent.icon;
  if (!raw) {
    return AGENT_ICON_FALLBACK;
  }
  return AGENT_ICON_MAP[raw] ?? AGENT_ICON_FALLBACK;
}

const model = defineModel<boolean>({ required: true });

const isActive = computed(
  () => (agent: AiAgentOption) =>
    String(agent.agentId) === String(props.activeAgentId),
);
</script>

<template>
  <MudSheet v-model="model" :title="t('pages.app.ai.runtime.switchAgentTitle')">
    <button
      v-for="agent in agents"
      :key="String(agent.agentId)"
      class="ai-agent-option"
      :class="{ 'is-active': isActive(agent) }"
      type="button"
      @click="emit('select', agent.agentId)"
    >
      <span class="ai-agent-option__icon">
        <Icon :name="agentIcon(agent)" size="18" />
      </span>
      <span class="ai-agent-option__main">
        <span class="ai-agent-option__name">{{ agent.name }}</span>
        <span v-if="agent.isBuiltIn" class="ai-agent-option__badge">
          {{ t('pages.app.ai.runtime.builtIn') }}
        </span>
      </span>
      <Icon
        v-if="isActive(agent)"
        class="ai-agent-option__check"
        name="success"
        size="16"
      />
    </button>
  </MudSheet>
</template>

<style scoped>
.ai-agent-option {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  width: 100%;
  padding: var(--mud-space-3);
  text-align: left;
  background: transparent;
  border: 0;
  border-radius: var(--mud-radius-lg);
}

.ai-agent-option.is-active {
  background: var(--mud-color-primary-soft);
}

.ai-agent-option__icon {
  display: inline-flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  color: var(--mud-color-primary);
  background: var(--mud-color-surface);
  border-radius: var(--mud-radius-md);
}

.ai-agent-option__main {
  display: flex;
  flex: 1 1 auto;
  gap: var(--mud-space-2);
  align-items: baseline;
  min-width: 0;
}

.ai-agent-option__name {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  white-space: nowrap;
}

.ai-agent-option__badge {
  flex: 0 0 auto;
  padding: 0 var(--mud-space-1);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-sm);
}

.ai-agent-option__check {
  flex: 0 0 auto;
  color: var(--mud-color-primary);
}
</style>
