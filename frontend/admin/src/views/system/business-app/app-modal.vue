<script setup lang="ts">
import type { ID } from '@/api/common';
import type {
  BusinessApp,
  BusinessAppScope,
} from '@/api/system/business-app/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  businessAppAdd,
  businessAppInfo,
  businessAppUpdate,
  normalizeScope,
} from '@/api/system/business-app';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormTextArea as TextArea,
} from '@/components/global/form';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { cloneDeep } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { formLabelCol } from '@mud/foundation';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem, message } from 'antdv-next';

import ScopeEditor from './scope-editor.vue';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const isUpdate = ref(false);
const title = computed(() =>
  isUpdate.value ? t('pages.common.edit') : t('pages.common.add'),
);

interface FormData {
  code: string;
  description: string;
  id?: ID;
  name: string;
  ownerUserId?: string;
  version?: number;
}

function getDefaultValues(): FormData {
  return {
    code: '',
    description: '',
    id: undefined,
    name: '',
    ownerUserId: undefined,
    version: undefined,
  };
}

const formData = ref<FormData>(getDefaultValues());
const scopes = ref<BusinessAppScope[]>([]);
const formInstance = ref<FormInstance>();
const ownerSource = createUserSelectorSource();

const formRules = computed<AntdFormRules<FormData>>(() => ({
  code: [
    { required: true, message: t('ui.formRules.required') },
    {
      max: 64,
      message: t('pages.system.businessApp.codeMaxLength'),
      trigger: 'blur',
    },
  ],
  name: [
    { required: true, message: t('ui.formRules.required') },
    {
      max: 50,
      message: t('pages.system.businessApp.nameMaxLength'),
      trigger: 'blur',
    },
  ],
}));

function customFormValueGetter() {
  return JSON.stringify({ form: formData.value, scopes: scopes.value });
}

const { markInitialized, onBeforeClose, resetInitialized } = useBeforeCloseDiff(
  {
    currentGetter: customFormValueGetter,
    initializedGetter: customFormValueGetter,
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
        const record = await businessAppInfo(id);
        formData.value = {
          code: record.code ?? '',
          description: record.description ?? '',
          id: record.id,
          name: record.name ?? '',
          ownerUserId: record.ownerUserId
            ? String(record.ownerUserId)
            : undefined,
          version: record.version,
        };
        scopes.value = cloneDeep(record.scopes ?? []);
      } else {
        formData.value = getDefaultValues();
        scopes.value = [];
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
    // 选择器的回显与选中都在组件内部，不进入 antd Form 的字段存储，
    // 因此这里显式校验负责人（必填）后再走 Form 校验。
    if (!formData.value.ownerUserId) {
      message.warning(t('ui.formRules.selectRequired'));
      return;
    }
    await formInstance.value?.validate();
    const data: Partial<BusinessApp> = {
      ...formData.value,
      scopes: normalizeScope(scopes.value),
    };
    await (isUpdate.value ? businessAppUpdate(data) : businessAppAdd(data));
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
  scopes.value = [];
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" :width="760">
    <Form
      ref="formInstance"
      :label-col="formLabelCol(140)"
      :model="formData"
      class="grid grid-cols-1 gap-x-4 lg:grid-cols-2"
    >
      <FormItem
        :label="$t('pages.system.businessApp.code')"
        name="code"
        :rules="formRules.code"
        :tooltip="$t('pages.system.businessApp.codeTooltip')"
      >
        <Input
          allow-clear
          class="w-full"
          :disabled="isUpdate"
          :placeholder="$t('pages.system.businessApp.codePlaceholder')"
          v-model:value="formData.code"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.businessApp.name')"
        name="name"
        :rules="formRules.name"
      >
        <Input allow-clear class="w-full" v-model:value="formData.name" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.businessApp.owner')"
        :tooltip="$t('pages.system.businessApp.ownerTooltip')"
      >
        <SelectorField
          v-model="formData.ownerUserId"
          :columns="userSelectorColumns(t)"
          :labels="userSelectorLabels(t)"
          :placeholder="$t('pages.system.businessApp.ownerPlaceholder')"
          :source="ownerSource"
          :status-options="userStatusOptions(t)"
          :title="$t('pages.system.businessApp.owner')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.businessApp.description')"
        name="description"
        class="lg:col-span-2"
      >
        <TextArea
          allow-clear
          class="w-full"
          :maxlength="500"
          :rows="3"
          show-count
          v-model:value="formData.description"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.businessApp.scopes')"
        class="lg:col-span-2"
      >
        <ScopeEditor v-model="scopes" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
