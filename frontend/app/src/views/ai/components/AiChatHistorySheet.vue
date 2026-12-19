<script setup lang="ts">
import type { AiSessionSummaryItem } from '@mud/contracts/ai';

import { Icon } from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';
import { formatDate } from '@mud/foundation';

const props = defineProps<{
  emptyDescription: string;
  error?: null | string;
  hasMore: boolean;
  loading: boolean;
  modelValue: boolean;
  scopeLabel: (item: AiSessionSummaryItem) => string;
  sessions: AiSessionSummaryItem[];
  visibleSessions: AiSessionSummaryItem[];
}>();

const emit = defineEmits<{
  loadMore: [];
  remove: [item: AiSessionSummaryItem];
  retry: [];
  select: [item: AiSessionSummaryItem];
  'update:modelValue': [value: boolean];
}>();
</script>

<template>
  <MudSheet
    :model-value="props.modelValue"
    :title="t('pages.app.ai.history.title')"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div class="ai-history__list">
      <div
        v-if="props.error && !props.sessions.length"
        class="ai-history__error"
      >
        <p>{{ props.error }}</p>
        <button class="ai-history__retry" type="button" @click="emit('retry')">
          {{ t('pages.app.common.retry') }}
        </button>
      </div>
      <MudEmptyState
        v-else-if="!props.visibleSessions.length && !props.loading"
        :description="props.emptyDescription"
        icon="chat-o"
        :title="t('pages.app.ai.history.emptyTitle')"
      />
      <div
        v-for="item in props.visibleSessions"
        :key="item.sessionId"
        class="ai-history__row"
      >
        <button
          class="ai-history__item"
          type="button"
          @click="emit('select', item)"
        >
          <span class="ai-history__title">{{
            item.title || t('pages.app.ai.history.newSessionTitle')
          }}</span>
          <span class="ai-history__meta">
            {{ formatDate(item.lastMessageAt, 'MM-DD HH:mm') }} ·
            {{ t('pages.app.ai.history.turnCount', { count: item.turnCount }) }}
            <span v-if="props.scopeLabel(item)" class="ai-history__scope">
              {{ props.scopeLabel(item) }}
            </span>
          </span>
        </button>
        <button
          class="ai-history__del"
          :aria-label="
            t('pages.app.ai.history.deleteAria', {
              title: item.title || t('pages.app.ai.history.newSessionTitle'),
            })
          "
          type="button"
          @click="emit('remove', item)"
        >
          <Icon name="delete-o" size="16" />
        </button>
      </div>
      <p v-if="props.loading" class="ai-history__loading">
        <Icon name="loading" size="14" />
        {{ t('pages.app.common.loading') }}
      </p>
      <button
        v-if="props.hasMore"
        class="ai-history__more"
        type="button"
        @click="emit('loadMore')"
      >
        {{ t('pages.app.common.loadMore') }}
      </button>
    </div>
  </MudSheet>
</template>
