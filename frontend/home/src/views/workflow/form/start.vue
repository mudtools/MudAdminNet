<script setup lang="ts">
import { computed, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { BIZ_TASK_PATHS } from '@/constants/workflow-paths';
import { Page } from '@mud/ui/business';
import { OnlineStartView, StartActionsFooter } from '@mud/workflow/views';

const route = useRoute();
const router = useRouter();

const definitionId = computed(() =>
  typeof route.query.definitionId === 'string' ? route.query.definitionId : '',
);
const viewRef = ref<InstanceType<typeof OnlineStartView>>();

function onCancel() {
  void router.push(BIZ_TASK_PATHS.start).catch(() => undefined);
}
</script>

<template>
  <Page
    auto-content-height
    footer-fixed
    icon="icon-[lucide--file-pen-line]"
    :title="$t('pages.home.router.formStart')"
  >
    <OnlineStartView
      ref="viewRef"
      :definition-id="definitionId"
      :external-footer="true"
      :show-heading="false"
      @cancel="onCancel"
    />
    <template v-if="viewRef?.actionsVisible" #footer>
      <StartActionsFooter
        :submitting="viewRef?.submitting"
        @cancel="viewRef?.cancel()"
        @draft="viewRef?.saveDraftNow()"
        @submit="viewRef?.submit()"
      />
    </template>
  </Page>
</template>
