<script lang="ts" setup>
import { Fallback } from '@mud/shell/fallback';

defineOptions({ name: 'BizInternalError' });
</script>

<template>
  <!-- 加载失败兜底：不清会话，页面自带「刷新」按钮用原令牌重试 -->
  <Fallback status="500" />
</template>
