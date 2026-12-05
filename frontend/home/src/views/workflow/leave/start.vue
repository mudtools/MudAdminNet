<script setup lang="ts">
import { computed } from 'vue';
import { useRoute } from 'vue-router';

import { Page } from '@mud/ui/business';
import { LeaveStartView } from '@mud/workflow/views';

const route = useRoute();
const definitionId = computed(() =>
  typeof route.query.definitionId === 'string'
    ? route.query.definitionId
    : undefined,
);
</script>

<template>
  <Page
    :description="$t('pages.home.extra.workflow.leave.description')"
    icon="icon-[lucide--calendar-plus]"
    :title="$t('pages.home.extra.workflow.leave.title')"
  >
    <LeaveStartView
      :definition-id="definitionId"
      :show-heading="false"
      :title="$t('pages.home.extra.workflow.leave.title')"
    />
  </Page>
</template>
