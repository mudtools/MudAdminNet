<script setup lang="ts">
import type { AiPrompt } from '@/api/ai/prompt/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiPromptAdd, aiPromptInfo, aiPromptUpdate } from '@/api/ai/prompt';
import { useVbenModal } from '@/components';
import { FormInput, FormTextArea as TextArea } from '@/components/global/form';
import { cloneDeep } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

type FormData = {
  content: string;
  id?: ID;
  name: string;
  promptKey: string;
  remark: string;
  version?: number;
};

function getDefaultValues(): FormData {
  return {
    content: '',
    id: undefined,
    name: '',
    promptKey: '',
    remark: '',
    version: undefined,
  };
}

const isUpdate = ref(false);
const title = computed(() => (isUpdate.value ? '修改提示词' : '新增提示词'));
const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

const formRules: AntdFormRules<FormData> = {
  promptKey: [
    { required: true, message: '请输入提示词标识' },
    { max: 100, message: '提示词标识不能超过 100 个字符' },
    {
      pattern: /^[a-z][a-z0-9._-]*$/,
      message: '必须以小写字母开头，仅允许小写字母、数字、点、连字符与下划线',
    },
  ],
  name: [
    { required: true, message: '请输入提示词名称' },
    { max: 100, message: '提示词名称不能超过 100 个字符' },
  ],
  content: [
    { required: true, message: '请输入提示词正文' },
    { max: 100_000, message: '提示词正文不能超过 100000 个字符' },
    {
      validator: async (_rule, value: string) => {
        if (!value?.trim()) {
          throw new Error('提示词正文不能只包含空白字符');
        }
      },
    },
  ],
  remark: [{ max: 500, message: '备注不能超过 500 个字符' }],
};

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

const [BasicModal, modalApi] = useVbenModal({
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    try {
      const { id } = modalApi.getData() as { id?: ID };
      isUpdate.value = !!id;
      if (isUpdate.value && id) {
        const record = (await aiPromptInfo(id)) as AiPrompt;
        formData.value = {
          content: record.content,
          id: record.id,
          name: record.name,
          promptKey: record.promptKey,
          remark: record.remark ?? '',
          version: record.version ?? undefined,
        };
      } else {
        formData.value = getDefaultValues();
      }
      await markInitialized();
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    const payload = {
      ...data,
      name: data.name.trim(),
      promptKey: data.promptKey.trim(),
      remark: data.remark.trim() || null,
    };
    await (isUpdate.value ? aiPromptUpdate(payload) : aiPromptAdd(payload));
    resetInitialized();
    emit('reload');
    modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" :width="720">
    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <FormItem
        label="提示词标识"
        name="promptKey"
        :rules="formRules.promptKey"
        extra="创建后不可修改；已发布智能体使用标识与版本定位快照"
      >
        <FormInput
          v-model:value="formData.promptKey"
          allow-clear
          :disabled="isUpdate"
          :maxlength="100"
          class="w-full"
          placeholder="如 system.assistant"
        />
      </FormItem>
      <FormItem label="名称" name="name" :rules="formRules.name">
        <FormInput
          v-model:value="formData.name"
          allow-clear
          :maxlength="100"
          class="w-full"
          placeholder="请输入展示名称"
        />
      </FormItem>
      <FormItem label="正文" name="content" :rules="formRules.content">
        <TextArea
          v-model:value="formData.content"
          :maxlength="100_000"
          :rows="12"
          allow-clear
          class="w-full"
          placeholder="输入提示词正文；换行与空白会原样保存"
        />
      </FormItem>
      <FormItem label="备注" name="remark" :rules="formRules.remark">
        <TextArea
          v-model:value="formData.remark"
          :maxlength="500"
          :rows="3"
          allow-clear
          class="w-full"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
