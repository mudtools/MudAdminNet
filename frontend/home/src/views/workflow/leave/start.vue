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
    description="填写请假信息并提交，提交后继续完成申请人节点"
    icon="icon-[lucide--calendar-plus]"
    title="请假申请"
  >
    <LeaveStartView
      :definition-id="definitionId"
      :show-heading="false"
      title="请假申请"
    />
  </Page>
</template>
