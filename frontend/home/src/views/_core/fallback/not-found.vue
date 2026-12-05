<script setup lang="ts">
import { useRouter } from 'vue-router';

import { Fallback } from '@mud/shell/fallback';
import { Button } from 'antdv-next';

defineOptions({ name: 'BizNotFound' });

const router = useRouter();
</script>

<template>
  <Fallback
    :description="$t('pages.home.misc.notFound.description')"
    home-path="/dashboard"
    status="404"
    :title="$t('pages.home.misc.notFound.title')"
  >
    <template #action>
      <Button type="primary" @click="router.push('/dashboard')">
        {{ $t('pages.home.misc.backToWorkbench') }}
      </Button>
    </template>
  </Fallback>
</template>
