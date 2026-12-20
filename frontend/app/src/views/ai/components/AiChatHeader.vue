<script setup lang="ts">
import type { ID } from '@mud/contracts';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

defineProps<{
  activeModelLabel: string;
  agentName: string;
  agents: {
    agentId: ID;
    icon?: null | string;
    isBuiltIn?: boolean;
    name: string;
  }[];
  /** 可清空当前会话（有内容且非生成中） */
  canClear: boolean;
  canSwitchModel: boolean;
  currentModelName: string;
  degradedVisible: boolean;
  inKnowledgeScope: boolean;
  /** 智能体治理锁定：锁定时不允许切换模型 */
  modelLocked: boolean;
  /** 已覆盖智能体绑定模型：展示「恢复默认」入口 */
  modelOverridden: boolean;
  scopeTitle: string;
}>();

defineEmits<{
  clear: [];
  dismissDegraded: [];
  history: [];
  newSession: [];
  openAgents: [];
  openModels: [];
  restoreModel: [];
}>();
</script>

<template>
  <div class="ai-toolbar">
    <button class="ai-toolbar__btn" type="button" @click="$emit('history')">
      <Icon name="bars" size="16" />
      {{ t('pages.app.ai.header.history') }}
    </button>
    <button
      v-if="!inKnowledgeScope && agents.length > 1"
      class="ai-toolbar__agent"
      type="button"
      :aria-label="t('pages.app.ai.runtime.switchAgentTitle')"
      @click="$emit('openAgents')"
    >
      <span class="ai-toolbar__title">
        {{ agentName || t('pages.app.ai.header.fallbackTitle') }}
      </span>
      <Icon name="arrow-down" size="14" />
    </button>
    <span v-else class="ai-toolbar__title">{{
      inKnowledgeScope
        ? scopeTitle
        : agentName || t('pages.app.ai.header.fallbackTitle')
    }}</span>
    <div class="ai-toolbar__right">
      <button
        v-if="modelLocked || canSwitchModel"
        class="ai-toolbar__btn"
        type="button"
        :aria-label="
          modelLocked
            ? t('pages.app.ai.header.modelLockedAria')
            : t('pages.app.ai.header.switchModelAria')
        "
        :disabled="modelLocked"
        @click="$emit('openModels')"
      >
        <Icon :name="modelLocked ? 'lock' : 'exchange'" size="16" />
        <span class="ai-toolbar__model">{{
          modelLocked
            ? t('pages.app.ai.header.modelLocked')
            : currentModelName || t('pages.app.ai.header.modelFallback')
        }}</span>
      </button>
      <button
        v-if="canClear"
        class="ai-toolbar__btn"
        type="button"
        :aria-label="t('pages.app.ai.header.clearAria')"
        @click="$emit('clear')"
      >
        <Icon name="clear" size="16" />
        {{ t('pages.app.ai.header.clear') }}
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

  <div v-if="degradedVisible || modelOverridden" class="ai-status">
    <button
      v-if="modelOverridden"
      class="ai-status__restore"
      type="button"
      @click="$emit('restoreModel')"
    >
      {{ t('pages.app.ai.header.modelOverridden') }} ·
      {{ t('pages.app.ai.header.restoreDefault') }}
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
