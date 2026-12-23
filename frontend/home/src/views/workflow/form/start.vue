<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { BIZ_TASK_PATHS } from '@/constants/workflow-paths';
import { Page } from '@mud/ui/business';
import { OnlineStartView } from '@mud/workflow/views';

const route = useRoute();
const router = useRouter();

const definitionId = computed(() =>
  typeof route.query.definitionId === 'string' ? route.query.definitionId : '',
);

function onCancel() {
  void router.push(BIZ_TASK_PATHS.start).catch(() => undefined);
}
</script>

<template>
  <Page
    icon="icon-[lucide--file-pen-line]"
    :title="$t('pages.home.router.formStart')"
  >
    <OnlineStartView
      :definition-id="definitionId"
      :show-heading="false"
      @cancel="onCancel"
    />
  </Page>
</template>
