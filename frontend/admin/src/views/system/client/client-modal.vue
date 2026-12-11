<script setup lang="ts">
import type { ID } from '@/api/common';
import type { Client } from '@/api/system/client/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { clientAdd, clientInfo, clientUpdate } from '@/api/system/client';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormSelect as Select,
} from '@/components/global/form';
import { $t } from '@/locales';
import { cloneDeep, getPopupContainer } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DEFAULT_CLIENT_ID, DictEnum, formLabelCol } from '@mud/foundation';
import { Form, FormItem, RadioGroup, theme } from 'antdv-next';

import SecretInput from './secret-input.vue';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

type FormData = Omit<Partial<Client>, 'accessPath' | 'ipWhitelist'> & {
  accessPath?: string[];
  ipWhitelist?: string[];
};

function getDefaultValues(): FormData {
  return {
    activeTimeout: 1800,
    accessPath: [],
    clientId: '',
    clientKey: '',
    clientSecret: '',
    deviceType: undefined,
    domain: 'admin',
    grantTypeList: [],
    id: undefined,
    ipWhitelist: [],
    status: '0',
    timeout: 604_800,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const statusDisabled = ref(false);

const tokenSeparators = [',', ';', ' ', '\n'];

const formTooltips = {
  accessPath: $t('pages.system.client.accessPathTip'),
  activeTimeout: $t('pages.system.client.activeTimeoutTip'),
  ipWhitelist: $t('pages.system.client.ipWhitelistTip'),
  timeout: $t('pages.system.client.timeoutTip'),
};

const formRules = ref<AntdFormRules<FormData>>({
  activeTimeout: [{ required: true, message: $t('ui.formRules.required') }],
  clientKey: [{ required: true, message: $t('ui.formRules.required') }],
  clientSecret: [{ required: true, message: $t('ui.formRules.required') }],
  deviceType: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  domain: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  grantTypeList: [
    {
      message: $t('ui.formRules.selectRequired'),
      required: true,
      type: 'array',
    },
  ],
  timeout: [{ required: true, message: $t('ui.formRules.required') }],
});

const domainOptions = [
  { label: $t('pages.common.adminDomain'), value: 'admin' },
  { label: $t('pages.common.bizDomain'), value: 'biz' },
];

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

    const { id } = modalApi.getData() as { id?: ID };
    isUpdate.value = !!id;
    statusDisabled.value = false;

    if (isUpdate.value && id) {
      const record = await clientInfo(id);
      statusDisabled.value = record.clientId === DEFAULT_CLIENT_ID;
      formData.value = {
        ...getDefaultValues(),
        ...record,
        accessPath: record.accessPathList ?? [],
        ipWhitelist: record.ipWhitelistList ?? [],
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
    const data = cloneDeep(formData.value) as Partial<Client> & {
      accessPath?: string | string[];
      ipWhitelist?: string | string[];
    };
    if (Array.isArray(data.accessPath)) {
      data.accessPath = data.accessPath.join('\n');
    }
    if (Array.isArray(data.ipWhitelist)) {
      data.ipWhitelist = data.ipWhitelist.join('\n');
    }
    await (isUpdate.value ? clientUpdate(data) : clientAdd(data));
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
  statusDisabled.value = false;
  formInstance.value?.resetFields();
  resetInitialized();
}

const antdToken = theme.useToken();
const radius = computed(() => antdToken.token.value.borderRadius);
</script>

<template>
  <BasicModal :title="title" :width="720">
    <Form
      ref="formInstance"
      :model="formData"
      :label-col="formLabelCol(140)"
      class="grid grid-cols-1 gap-x-4 lg:grid-cols-2"
    >
      <FormItem
        v-if="isUpdate"
        :label="$t('pages.system.client.clientId')"
        name="clientId"
        class="col-span-1 lg:col-span-2"
      >
        <Input disabled class="w-full" v-model:value="formData.clientId" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.clientKey')"
        name="clientKey"
        :rules="formRules.clientKey"
        class="col-span-1 lg:col-span-2"
      >
        <Input
          allow-clear
          class="w-full"
          :disabled="isUpdate"
          v-model:value="formData.clientKey"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.clientSecret')"
        name="clientSecret"
        :rules="formRules.clientSecret"
        class="col-span-1 lg:col-span-2"
      >
        <SecretInput
          class="w-full"
          :disabled="isUpdate"
          v-model:value="formData.clientSecret"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.grantType')"
        name="grantTypeList"
        :rules="formRules.grantTypeList"
        class="col-span-1 lg:col-span-2"
      >
        <Select
          class="w-full"
          mode="multiple"
          option-filter-prop="label"
          :get-popup-container="getPopupContainer"
          :options="getDictOptions(DictEnum.SYS_GRANT_TYPE)"
          v-model:value="formData.grantTypeList"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.deviceType')"
        name="deviceType"
        :rules="formRules.deviceType"
        class="col-span-1 lg:col-span-2"
      >
        <Select
          :allow-clear="false"
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="getDictOptions(DictEnum.SYS_DEVICE_TYPE)"
          v-model:value="formData.deviceType"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.domain')"
        name="domain"
        :rules="formRules.domain"
        :tooltip="$t('pages.system.client.domainTip')"
        class="col-span-1 lg:col-span-2"
      >
        <Select
          :allow-clear="false"
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="domainOptions"
          v-model:value="formData.domain"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.minClientVersionLabel')"
        name="minClientVersion"
        :tooltip="$t('pages.system.client.minClientVersionTip')"
        class="col-span-1 lg:col-span-2"
      >
        <Input
          allow-clear
          class="w-full"
          :placeholder="$t('pages.system.client.minClientVersionPlaceholder')"
          v-model:value="formData.minClientVersion"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.accessPath')"
        name="accessPath"
        :tooltip="formTooltips.accessPath"
        class="col-span-1 lg:col-span-2"
      >
        <Select
          class="w-full"
          mode="tags"
          :open="false"
          placeholder="/app/**"
          :get-popup-container="getPopupContainer"
          :token-separators="tokenSeparators"
          v-model:value="formData.accessPath"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.ipWhitelist')"
        name="ipWhitelist"
        :tooltip="formTooltips.ipWhitelist"
        class="col-span-1 lg:col-span-2"
      >
        <Select
          class="w-full"
          mode="tags"
          :open="false"
          placeholder="127.0.0.1"
          :get-popup-container="getPopupContainer"
          :token-separators="tokenSeparators"
          v-model:value="formData.ipWhitelist"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.activeTimeoutLabel')"
        name="activeTimeout"
        :rules="formRules.activeTimeout"
        :tooltip="formTooltips.activeTimeout"
        class="col-span-1"
      >
        <InputNumber
          :addon-after="$t('pages.system.client.secondsUnit')"
          class="w-full"
          :placeholder="$t('ui.placeholder.input')"
          :style="{ '--ant-border-radius': `${radius}px 0 0 ${radius}px` }"
          v-model:value="formData.activeTimeout"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.client.timeoutLabel')"
        name="timeout"
        :rules="formRules.timeout"
        :tooltip="formTooltips.timeout"
        class="col-span-1"
      >
        <InputNumber
          :addon-after="$t('pages.system.client.secondsUnit')"
          class="w-full"
          :style="{ '--ant-border-radius': `${radius}px 0 0 ${radius}px` }"
          v-model:value="formData.timeout"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.common.status')"
        name="status"
        class="col-span-1 lg:col-span-2"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :disabled="statusDisabled"
          :options="getDictOptions(DictEnum.SYS_NORMAL_DISABLE)"
          v-model:value="formData.status"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
