<!-- 发起流程：仅列出已发布且绑定在线表单的定义，填写后直接发起 -->
<script setup lang="ts">
import type {
  FlowFormVo,
  StartableDefinitionVo,
} from '@/api/workflow/form/model';

import { computed, onMounted, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import {
  flowFormInfo,
  flowFormStart,
  flowFormStartable,
} from '@/api/workflow/form';
import { Button, Card, Empty, Input, message, Spin } from 'antdv-next';

import FormRender from '../components/form-render.vue';

const router = useRouter();
const loading = ref(false);
const submitting = ref(false);
const items = ref<StartableDefinitionVo[]>([]);
const selected = ref<StartableDefinitionVo>();
const form = ref<FlowFormVo>();
const title = ref('');
const renderRef = useTemplateRef<InstanceType<typeof FormRender>>('renderRef');

const currentFormName = computed(
  () => form.value?.formName ?? selected.value?.formName,
);

async function load() {
  loading.value = true;
  try {
    items.value = await flowFormStartable();
    if (items.value.length > 0) {
      await choose(items.value[0]!);
    }
  } finally {
    loading.value = false;
  }
}

async function choose(item: StartableDefinitionVo) {
  selected.value = item;
  form.value = await flowFormInfo(item.formId);
  title.value = `${item.flowName ?? '流程'} - ${new Date().toLocaleDateString()}`;
}

async function submit() {
  if (!selected.value) {
    return;
  }
  if (!(await renderRef.value?.validate())) {
    message.warning('请完善表单必填项');
    return;
  }
  submitting.value = true;
  try {
    const result = await flowFormStart({
      definitionId: selected.value.definitionId,
      businessTitle: title.value,
      formData: renderRef.value?.getData() ?? {},
    });
    message.success('发起成功');
    router.push({
      path: '/workflow/task/taskWaiting',
      query: { processInstanceId: String(result.processInstanceId) },
    });
  } finally {
    submitting.value = false;
  }
}

onMounted(load);
</script>

<template>
  <div class="p-4">
    <Spin :spinning="loading">
      <Empty
        v-if="!loading && items.length === 0"
        description="当前没有绑定在线表单且已发布的流程"
      />
      <div v-else class="flex gap-4">
        <Card class="w-80 shrink-0" size="small" title="可发起流程">
          <div class="flex flex-col gap-2">
            <button
              v-for="item in items"
              :key="item.definitionId"
              type="button"
              class="cursor-pointer rounded-md border px-3 py-2 text-left"
              :class="
                selected?.definitionId === item.definitionId
                  ? 'border-primary text-primary'
                  : 'border-transparent hover:bg-gray-50'
              "
              @click="choose(item)"
            >
              <div class="font-medium">{{ item.flowName }}</div>
              <div class="text-xs text-gray-500">
                {{ item.formName }} · {{ item.version }}
              </div>
            </button>
          </div>
        </Card>

        <Card
          class="min-w-0 flex-1"
          size="small"
          :title="currentFormName || '填写表单'"
        >
          <template v-if="form">
            <div class="mb-4">
              <div class="mb-1 text-sm text-gray-500">流程标题</div>
              <Input
                v-model:value="title"
                allow-clear
                placeholder="请输入流程标题"
              />
            </div>
            <FormRender
              ref="renderRef"
              :content="form.formContent"
              :model-value="{}"
            />
            <div class="mt-4">
              <Button type="primary" :loading="submitting" @click="submit">
                发起
              </Button>
            </div>
          </template>
        </Card>
      </div>
    </Spin>
  </div>
</template>
