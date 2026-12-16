<script setup lang="ts">
import { useApprovalNodeContext } from '../../composables/approval-node-context';
import FormPermissionPanel from '../FormPermissionPanel.vue';

const ctx = useApprovalNodeContext();
</script>

<template>
  <div class="pt-1">
    <FormPermissionPanel
      :items="ctx.knownExtList"
      :model-value="ctx.ext"
      :disabled="ctx.disabled"
      @update:model-value="(value: Record<string, any>) => (ctx.ext = value)"
    />
  </div>
</template>
