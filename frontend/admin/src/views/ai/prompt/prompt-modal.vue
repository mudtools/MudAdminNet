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
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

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
const title = computed(() =>
  isUpdate.value
    ? t('pages.ai.prompt.editTitle')
    : t('pages.ai.prompt.addTitle'),
);
const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

const formRules: AntdFormRules<FormData> = {
  promptKey: [
    { required: true, message: t('pages.ai.prompt.promptKeyRequired') },
    { max: 100, message: t('pages.ai.prompt.promptKeyMaxLength') },
    {
      pattern: /^[a-z][a-z0-9._-]*$/,
      message: t('pages.ai.prompt.promptKeyPattern'),
    },
  ],
  name: [
    { required: true, message: t('pages.ai.prompt.nameRequired') },
    { max: 100, message: t('pages.ai.prompt.nameMaxLength') },
  ],
  content: [
    { required: true, message: t('pages.ai.prompt.contentRequired') },
    { max: 100_000, message: t('pages.ai.prompt.contentMaxLength') },
    {
      validator: async (_rule, value: string) => {
        if (!value?.trim()) {
          throw new Error(t('pages.ai.prompt.contentWhitespace'));
        }
      },
    },
  ],
  remark: [{ max: 500, message: t('pages.ai.prompt.remarkMaxLength') }],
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
        :label="$t('pages.ai.prompt.promptKey')"
        name="promptKey"
        :rules="formRules.promptKey"
        :tooltip="$t('pages.ai.prompt.promptKeyExtra')"
      >
        <FormInput
          v-model:value="formData.promptKey"
          allow-clear
          :disabled="isUpdate"
          :maxlength="100"
          class="w-full"
          :placeholder="$t('pages.ai.prompt.promptKeyPlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.prompt.name')"
        name="name"
        :rules="formRules.name"
      >
        <FormInput
          v-model:value="formData.name"
          allow-clear
          :maxlength="100"
          class="w-full"
          :placeholder="$t('pages.ai.prompt.namePlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.prompt.content')"
        name="content"
        :rules="formRules.content"
      >
        <TextArea
          v-model:value="formData.content"
          :maxlength="100_000"
          :rows="12"
          allow-clear
          class="w-full"
          :placeholder="$t('pages.ai.prompt.contentPlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.prompt.remark')"
        name="remark"
        :rules="formRules.remark"
      >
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
