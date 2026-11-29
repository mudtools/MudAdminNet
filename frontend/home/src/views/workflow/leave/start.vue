<script setup lang="ts">
import { computed } from 'vue';
import { useRoute } from 'vue-router';

import { LeaveStartView } from '@mud/workflow/views';

const route = useRoute();
const definitionId = computed(() =>
  typeof route.query.definitionId === 'string'
    ? route.query.definitionId
    : undefined,
);
</script>

<template>
  <LeaveStartView :definition-id="definitionId" title="请假申请" />
</template>
