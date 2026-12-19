<script setup lang="ts">
import type { AiPendingAction } from '@mud/contracts/ai';
import type { AiPendingActionRow } from '@mud/core/ai';

import { $t as t } from '@/locales';

defineProps<{
  action: AiPendingAction;
  busy: boolean;
  confirmLabel: string;
  rows: AiPendingActionRow[];
}>();

defineEmits<{ cancel: []; confirm: [] }>();
</script>

<template>
  <div class="ai-pending">
    <p class="ai-pending__title">{{ action.title }}</p>
    <p class="ai-pending__summary">{{ action.summary }}</p>
    <ul v-if="rows.length" class="ai-pending__rows">
      <li v-for="row in rows" :key="row.field">
        <span class="ai-pending__field">{{ row.field }}</span>
        <span class="ai-pending__value">
          <template v-if="row.quote">“{{ row.quote }}”→</template
          >{{ row.value }}
        </span>
      </li>
    </ul>
    <div class="ai-pending__actions">
      <button
        class="ai-pending__btn is-primary"
        :disabled="busy"
        type="button"
        @click="$emit('confirm')"
      >
        {{ confirmLabel }}
      </button>
      <button
        class="ai-pending__btn"
        :disabled="busy"
        type="button"
        @click="$emit('cancel')"
      >
        {{ t('pages.app.common.cancel') }}
      </button>
    </div>
  </div>
</template>
