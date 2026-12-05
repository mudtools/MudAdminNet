<script setup lang="ts">
import { useRouter } from 'vue-router';

import { Fallback } from '@mud/shell/fallback';
import { Button } from 'antdv-next';

defineOptions({ name: 'BizForbidden' });

const router = useRouter();
</script>

<template>
  <Fallback
    :description="$t('pages.home.misc.forbidden.description')"
    home-path="/dashboard"
    status="403"
    :title="$t('pages.home.misc.forbidden.title')"
  >
    <template #action>
      <Button type="primary" @click="router.push('/dashboard')">
        {{ $t('pages.home.misc.backToWorkbench') }}
      </Button>
    </template>
  </Fallback>
</template>
