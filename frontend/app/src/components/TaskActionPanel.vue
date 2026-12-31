<script setup lang="ts">
import type { MobileTaskActionResult, MobileTaskDetail } from '@/types/mobile';

import { Button, Field } from '@/adapters/mobile-ui';
import MudActionBar from '@/components/MudActionBar.vue';
import TaskTargetSheet from '@/components/TaskTargetSheet.vue';
import {
  ACTION_TONES,
  SOLID_ACTIONS,
  useTaskActions,
} from '@/composables/use-task-actions';
import { $t as t } from '@/locales';

const props = defineProps<{ task: MobileTaskDetail }>();
const emit = defineEmits<{
  claimed: [result: MobileTaskActionResult];
  stale: [];
  success: [result: MobileTaskActionResult];
}>();

const {
  error,
  needsOpinion,
  opinion,
  orderedActions,
  pending,
  processing,
  selectedTargets,
  sheetOpen,
  sheetTitleId,
  submit,
  submittingType,
  toggleTarget,
  trigger,
} = useTaskActions(props, {
  onClaimed: (result) => emit('claimed', result),
  onStale: () => emit('stale'),
  onSuccess: (result) => emit('success', result),
});
</script>

<template>
  <section
    v-if="!task.readOnly && !task.invalidReason && orderedActions.length"
    class="action-panel"
    :aria-label="t('pages.app.tasks.actionPanel.panelAria')"
  >
    <div v-if="needsOpinion" class="action-panel__opinion">
      <Field
        v-model="opinion"
        :disabled="processing"
        autosize
        :label="t('pages.app.tasks.actionPanel.opinionLabel')"
        maxlength="500"
        :placeholder="t('pages.app.tasks.actionPanel.opinionPlaceholder')"
        rows="2"
        show-word-limit
        type="textarea"
      />
    </div>
    <p v-if="error && !sheetOpen" class="action-error" role="alert">
      {{ error }}
    </p>

    <div class="action-panel__bar">
      <MudActionBar>
        <Button
          v-for="action in orderedActions"
          :key="action.type"
          :class="`${action.type}-trigger`"
          :disabled="processing"
          :loading="submittingType === action.type"
          :plain="!SOLID_ACTIONS.has(action.type)"
          :type="ACTION_TONES[action.type]"
          @click="trigger(action.type)"
        >
          {{ action.label }}
        </Button>
      </MudActionBar>
    </div>

    <TaskTargetSheet
      v-model="sheetOpen"
      :error="error"
      :pending="pending ?? null"
      :processing="processing"
      :selected-targets="selectedTargets"
      :title-id="sheetTitleId"
      @confirm="pending && submit(pending.type)"
      @toggle="toggleTarget"
    />
  </section>
</template>

<style scoped>
.action-panel {
  margin-top: var(--mud-space-4);
}

.action-panel__opinion {
  padding: 0 var(--mud-mobile-page-gutter);
}

.action-panel__bar {
  position: sticky;
  bottom: 0;
  z-index: var(--mud-z-header);
  margin-top: var(--mud-space-3);
}

.action-error {
  padding: 0 var(--mud-mobile-page-gutter);
  margin: var(--mud-space-2) 0 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger);
}
</style>
