<script setup lang="ts">
import { computed } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

/** 空会话欢迎语 + 快捷提问（顶部） */
const props = defineProps<{
  inKnowledgeScope: boolean;
  knowledgeScopeName: string;
  welcomeQuestions: string[];
  welcomeScript: string;
}>();

const emit = defineEmits<{ quickSend: [question: string] }>();

const hasWelcomeQuestions = computed(() => props.welcomeQuestions.length > 0);
</script>

<template>
  <div class="ai-welcome">
    <Icon name="chat-o" size="40" />
    <p class="ai-welcome__title">
      {{ welcomeScript || t('pages.app.ai.message.welcomeFallback') }}
    </p>
    <p v-if="inKnowledgeScope" class="ai-welcome__hint">
      {{
        t('pages.app.ai.message.knowledgeScopeHint', {
          scope: knowledgeScopeName
            ? t('pages.app.ai.message.knowledgeScopeName', {
                name: knowledgeScopeName,
              })
            : t('pages.app.ai.message.currentKnowledge'),
        })
      }}
    </p>
    <div v-if="hasWelcomeQuestions" class="ai-quick">
      <button
        v-for="question in welcomeQuestions.slice(0, 4)"
        :key="question"
        class="ai-quick__item"
        type="button"
        @click="emit('quickSend', question)"
      >
        {{ question }}
      </button>
    </div>
  </div>
</template>
