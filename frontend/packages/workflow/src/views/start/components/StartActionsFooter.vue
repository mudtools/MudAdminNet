<!--
  表单提交页底部通用操作栏：取消 / 保存草稿 / 提交，供页面 footer 复用。
  统一各提交表单页的按钮位置、间距与文案；文案按 mode 区分在线表单与请假业务表单。
-->
<script setup lang="ts">
import { computed } from 'vue';

import { FormActionBar } from '@mud/ui/business';
import { Button } from 'antdv-next';

const props = withDefaults(
  defineProps<{ mode?: 'leave' | 'online'; submitting?: boolean }>(),
  { mode: 'online', submitting: false },
);

const emit = defineEmits<{ cancel: []; draft: []; submit: [] }>();

const submitText = computed(() =>
  props.mode === 'leave' ? '提交申请' : '发起',
);
</script>

<template>
  <FormActionBar>
    <Button :disabled="submitting" @click="emit('cancel')">取消</Button>
    <Button :disabled="submitting" @click="emit('draft')">保存草稿</Button>
    <Button :loading="submitting" type="primary" @click="emit('submit')">
      {{ submitText }}
    </Button>
  </FormActionBar>
</template>
