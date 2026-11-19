<script setup lang="ts">
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { Form, FormItem, Input } from 'antdv-next';

defineOptions({ name: 'EndPanel' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 节点表单（与容器共享引用） */
    modelValue?: Record<string, any>;
  }>(),
  { disabled: false, modelValue: () => ({}) },
);

const formRef = ref<FormInstance>();
const form = props.modelValue;

async function validate(): Promise<boolean> {
  try {
    await formRef.value?.validate();
    return true;
  } catch {
    return false;
  }
}

defineExpose({ validate });
</script>

<template>
  <Form ref="formRef" :model="form" :disabled="disabled">
    <FormItem label="节点编码" name="nodeCode">
      <Input v-model:value="form.nodeCode" />
    </FormItem>
    <FormItem label="节点名称" name="nodeName">
      <Input v-model:value="form.nodeName" />
    </FormItem>
  </Form>
</template>
