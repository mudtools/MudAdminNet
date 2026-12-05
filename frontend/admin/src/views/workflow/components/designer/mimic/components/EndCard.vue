<script setup lang="ts">
import { CheckOutlined } from '@antdv-next/icons';

defineOptions({ name: 'EndCard' });
</script>

<template>
  <div
    class="bg-muted/40 text-muted-foreground flex min-h-[48px] items-center justify-center gap-2 rounded-lg border border-dashed text-sm"
  >
    <span
      class="flex size-6 items-center justify-center rounded-full bg-slate-400/20"
    >
      <CheckOutlined class="text-xs" />
    </span>
    {{ $t('pages.workflow.mimic.endCard.text') }}
  </div>
</template>
