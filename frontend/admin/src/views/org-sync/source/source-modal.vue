<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  orgSyncSourceAdd,
  orgSyncSourceInfo,
  orgSyncSourceUpdate,
} from '@/api/org-sync';
import { useVbenModal } from '@/components';
import { FormInput, FormSelect } from '@/components/global/form';
import { $t } from '@/locales';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, Switch } from 'antdv-next';
import { cloneDeep, pick } from 'lodash-es';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

interface FormData {
  // 主键是雪花 ID，后端按字符串下发，禁止声明为 number（> 2^53 会丢精度）
  id?: ID;
  source: string;
  keyName: string;
  displayName: string;
  appId: string;
  appSecret?: string;
  enabled: boolean;
  syncDepts: boolean;
  syncUsers: boolean;
}

const providerOptions = computed(() => [
  { label: $t('pages.system.orgSync.providerFeishu'), value: 'feishu' },
  { label: $t('pages.system.orgSync.providerWeCom'), value: 'wecom' },
  { label: $t('pages.system.orgSync.providerDingTalk'), value: 'dingtalk' },
]);

const defaultValues: FormData = {
  id: undefined,
  source: 'feishu',
  keyName: '',
  displayName: '',
  appId: '',
  appSecret: '',
  enabled: true,
  syncDepts: true,
  syncUsers: true,
};

const formData = ref({ ...defaultValues });

// 编辑态凭据留空表示不修改；新增时必填
const formRules = computed<AntdFormRules<FormData>>(() => ({
  source: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  keyName: [
    { required: true, message: $t('ui.formRules.required') },
    {
      pattern: /^[a-z0-9:_]+$/,
      message: $t('pages.system.orgSync.keyNameRule'),
    },
  ],
  displayName: [{ required: true, message: $t('ui.formRules.required') }],
  appId: [
    {
      required: !isUpdate.value,
      message: $t('ui.formRules.required'),
    },
  ],
  appSecret: [
    {
      required: !isUpdate.value,
      message: $t('ui.formRules.required'),
    },
  ],
}));

const formInstance = ref<FormInstance>();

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
  width: 720,
  fullscreenButton: true,
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  onOpenChange: async (isOpen) => {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);

    const { id } = modalApi.getData() as { id?: ID };
    isUpdate.value = !!id;
    if (isUpdate.value && id) {
      const record = await orgSyncSourceInfo(id);
      formData.value = {
        ...cloneDeep(defaultValues),
        ...pick(record, Object.keys(defaultValues)),
        // 详情不下发凭据：置空占位，提交时不携带即不改
        appSecret: '',
      };
    }
    await markInitialized();

    modalApi.modalLoading(false);
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    if (isUpdate.value) {
      // 留空 = 不修改原凭据，避免前端回写覆盖
      if (!data.appSecret) {
        delete data.appSecret;
      }
      await orgSyncSourceUpdate(data);
    } else {
      await orgSyncSourceAdd(data);
    }
    resetInitialized();
    emit('reload');
    await modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = { ...defaultValues };
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title">
    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <FormItem
        :label="$t('pages.system.orgSync.source')"
        name="source"
        :rules="formRules.source"
      >
        <FormSelect
          v-model:value="formData.source"
          :options="providerOptions"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.orgSync.keyName')"
        name="keyName"
        :rules="formRules.keyName"
      >
        <FormInput
          v-model:value="formData.keyName"
          :placeholder="$t('pages.system.orgSync.keyNamePlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.orgSync.displayName')"
        name="displayName"
        :rules="formRules.displayName"
      >
        <FormInput
          v-model:value="formData.displayName"
          :placeholder="$t('ui.formRules.required')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.orgSync.appId')"
        name="appId"
        :rules="formRules.appId"
      >
        <FormInput
          v-model:value="formData.appId"
          :placeholder="$t('pages.system.orgSync.appIdPlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.orgSync.appSecret')"
        name="appSecret"
        :rules="formRules.appSecret"
      >
        <FormInput
          v-model:value="formData.appSecret"
          :placeholder="
            isUpdate
              ? $t('pages.system.orgSync.appSecretKeepPlaceholder')
              : $t('ui.formRules.required')
          "
        />
      </FormItem>
      <FormItem :label="$t('pages.system.orgSync.scope')" name="syncDepts">
        <div class="flex gap-6">
          <span class="flex items-center gap-1">
            <Switch v-model:checked="formData.syncDepts" />
            {{ $t('pages.system.orgSync.syncDepts') }}
          </span>
          <span class="flex items-center gap-1">
            <Switch v-model:checked="formData.syncUsers" />
            {{ $t('pages.system.orgSync.syncUsers') }}
          </span>
        </div>
      </FormItem>
      <FormItem :label="$t('pages.system.orgSync.enabled')" name="enabled">
        <Switch v-model:checked="formData.enabled" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
