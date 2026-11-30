<script setup lang="ts">
import { useRouter } from 'vue-router';

import { Fallback } from '@mud/shell/fallback';
import { Button } from 'antdv-next';

defineOptions({ name: 'BizForbidden' });

const router = useRouter();
</script>

<template>
  <Fallback
    description="当前账号没有此页面或业务应用的访问权限。"
    home-path="/dashboard"
    status="403"
    title="无权访问"
  >
    <template #action>
      <Button type="primary" @click="router.push('/dashboard')">
        返回工作台
      </Button>
    </template>
  </Fallback>
</template>
