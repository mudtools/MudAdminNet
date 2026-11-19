<script setup lang="ts">
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { Form, FormItem, Input, TabPane, Tabs } from 'antdv-next';

import ListenerRows from '../../property/listener-rows.vue';

defineOptions({ name: 'StartPanel' });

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
const tabsValue = ref('1');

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
    <Tabs v-model:active-key="tabsValue">
      <TabPane key="1" tab="基础设置" force-render>
        <FormItem label="节点编码" name="nodeCode">
          <Input v-model:value="form.nodeCode" />
        </FormItem>
        <FormItem label="节点名称" name="nodeName">
          <Input v-model:value="form.nodeName" />
        </FormItem>
      </TabPane>
      <TabPane key="2" tab="监听器" force-render>
        <ListenerRows
          :rows="form.listenerRows ?? []"
          :disabled="disabled"
          path-mode="input"
        />
      </TabPane>
    </Tabs>
  </Form>
</template>
