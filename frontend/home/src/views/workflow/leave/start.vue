<script setup lang="ts">
import { computed, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { BIZ_TASK_PATHS } from '@/constants/workflow-paths';
import { Page } from '@mud/ui/business';
import { LeaveStartView, StartActionsFooter } from '@mud/workflow/views';

const route = useRoute();
const router = useRouter();

const definitionId = computed(() =>
  typeof route.query.definitionId === 'string'
    ? route.query.definitionId
    : undefined,
);
const viewRef = ref<InstanceType<typeof LeaveStartView>>();

function onCancel() {
  void router.push(BIZ_TASK_PATHS.start).catch(() => undefined);
}
</script>

<template>
  <Page
    auto-content-height
    footer-fixed
    :description="$t('pages.home.extra.workflow.leave.description')"
    icon="icon-[lucide--calendar-plus]"
    :title="$t('pages.home.extra.workflow.leave.title')"
  >
    <LeaveStartView
      ref="viewRef"
      :definition-id="definitionId"
      :external-footer="true"
      :show-heading="false"
      :title="$t('pages.home.extra.workflow.leave.title')"
      @cancel="onCancel"
    />
    <template v-if="viewRef?.actionsVisible" #footer>
      <StartActionsFooter
        mode="leave"
        :submitting="viewRef?.submitting"
        @cancel="viewRef?.cancel()"
        @draft="viewRef?.saveDraft()"
        @submit="viewRef?.submit()"
      />
    </template>
  </Page>
</template>
