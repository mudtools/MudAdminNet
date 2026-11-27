<script setup lang="ts">
import { useRouter } from 'vue-router';

import { Button, Result } from 'antdv-next';

const router = useRouter();
</script>

<template>
  <Result
    status="404"
    title="页面不存在或已下线"
    sub-title="请从工作台重新进入，或联系应用管理员。"
  >
    <template #extra>
      <Button type="primary" @click="router.push('/dashboard')">
        返回工作台
      </Button>
    </template>
  </Result>
</template>
