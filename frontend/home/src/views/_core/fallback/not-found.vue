<script setup lang="ts">
import { useRouter } from 'vue-router';

import { Fallback } from '@mud/shell/fallback';
import { Button } from 'antdv-next';

defineOptions({ name: 'BizNotFound' });

const router = useRouter();
</script>

<template>
  <Fallback
    description="请从工作台重新进入，或联系应用管理员。"
    home-path="/dashboard"
    status="404"
    title="页面不存在或已下线"
  >
    <template #action>
      <Button type="primary" @click="router.push('/dashboard')">
        返回工作台
      </Button>
    </template>
  </Fallback>
</template>
