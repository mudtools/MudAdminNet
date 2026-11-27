<script setup lang="ts">
import { useRouter } from 'vue-router';

import { Button, Result } from 'antdv-next';

const router = useRouter();
</script>

<template>
  <Result
    status="403"
    title="无权访问"
    sub-title="当前账号没有此页面或业务应用的访问权限。"
  >
    <template #extra>
      <Button type="primary" @click="router.push('/dashboard')">
        返回工作台
      </Button>
    </template>
  </Result>
</template>
