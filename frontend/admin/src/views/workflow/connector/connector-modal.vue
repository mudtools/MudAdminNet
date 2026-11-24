<script setup lang="ts">
import type { FlowConnector } from '@/api/workflow/connector/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  flowConnectorAdd,
  flowConnectorInfo,
  flowConnectorUpdate,
} from '@/api/workflow/connector';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormInputPassword as InputPassword,
  FormSelect as Select,
  FormTextArea as Textarea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { useBeforeCloseDiff } from '@/utils/popup';
import { Form, FormItem, RadioGroup } from 'antdv-next';

import { credentialOptions, enabledOptions, methodOptions } from './data';

const emit = defineEmits<{ reload: [] }>();
const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

interface FormData {
  baseUrl?: string;
  code?: string;
  credentialSecret?: string;
  credentialType?: string;
  enabled?: number;
  headers?: string;
  id?: string;
  method?: string;
  name?: string;
  remark?: string;
  retryCount?: number;
  signature?: string;
  timeoutMs?: number;
}

function getDefaultValues(): FormData {
  return {
    baseUrl: '',
    code: '',
    credentialSecret: '',
    credentialType: 'NONE',
    enabled: 1,
    headers: '',
    id: undefined,
    method: 'POST',
    name: '',
    remark: '',
    retryCount: 0,
    signature: '',
    timeoutMs: 10000,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const hasSecret = ref(false);

const formRules = ref<AntdFormRules<FormData>>({
  baseUrl: [
    { required: true, message: $t('ui.formRules.required') },
    {
      pattern: /^https:\/\//i,
      message: '必须是 https 地址',
    },
  ],
  code: [
    { required: true, message: $t('ui.formRules.required') },
    {
      pattern: /^[\w.-]{2,64}$/,
      message: '只允许字母、数字、下划线、点与中划线，长度 2~64',
    },
  ],
  name: [{ required: true, message: $t('ui.formRules.required') }],
});

function formValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: formValueGetter,
    currentGetter: formValueGetter,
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
      const { id } = modalApi.getData() as { id?: string };
      isUpdate.value = !!id;
      if (isUpdate.value && id) {
        const record = await flowConnectorInfo(id);
        formData.value = {
          ...getDefaultValues(),
          ...record,
          credentialSecret: '',
        };
        hasSecret.value = !!record.hasCredentialSecret;
      }
    } finally {
      await markInitialized();
      modalApi.modalLoading(false);
    }
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const source = formData.value;
    const payload: Partial<FlowConnector> = {
      baseUrl: source.baseUrl?.trim(),
      code: source.code?.trim(),
      credentialSecret: source.credentialSecret?.trim(),
      credentialType: source.credentialType,
      enabled: source.enabled,
      headers: source.headers?.trim(),
      id: isUpdate.value ? source.id : undefined,
      method: source.method,
      name: source.name?.trim(),
      remark: source.remark?.trim(),
      retryCount: source.retryCount,
      signature:
        source.credentialType === 'HMAC' ? source.signature?.trim() : undefined,
      timeoutMs: source.timeoutMs,
    };
    await (isUpdate.value
      ? flowConnectorUpdate(payload)
      : flowConnectorAdd(payload));
    resetInitialized();
    emit('reload');
    await modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

function handleClosed() {
  formData.value = getDefaultValues();
  hasSecret.value = false;
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" width="860">
    <Form
      ref="formInstance"
      :label-col="{ style: { width: '130px' } }"
      :model="formData"
    >
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem label="连接器编码" name="code" :rules="formRules.code">
          <Input allow-clear class="w-full" v-model:value="formData.code" />
        </FormItem>
        <FormItem label="连接器名称" name="name" :rules="formRules.name">
          <Input allow-clear class="w-full" v-model:value="formData.name" />
        </FormItem>
      </div>
      <FormItem label="基础地址" name="baseUrl" :rules="formRules.baseUrl">
        <Input
          allow-clear
          class="w-full"
          placeholder="https://api.example.com（仅 https，禁内网/回环）"
          v-model:value="formData.baseUrl"
        />
      </FormItem>
      <div class="grid grid-cols-3 gap-x-4">
        <FormItem label="HTTP 方法" name="method">
          <Select
            class="w-full"
            :options="methodOptions"
            v-model:value="formData.method"
          />
        </FormItem>
        <FormItem label="超时(ms)" name="timeoutMs">
          <InputNumber
            class="w-full"
            :max="60000"
            :min="1000"
            :step="1000"
            v-model:value="formData.timeoutMs"
          />
        </FormItem>
        <FormItem label="重试次数" name="retryCount">
          <InputNumber
            class="w-full"
            :max="5"
            :min="0"
            v-model:value="formData.retryCount"
          />
        </FormItem>
      </div>
      <FormItem label="自定义 Header" name="headers">
        <Textarea
          :rows="3"
          class="w-full"
          placeholder='JSON 数组：[{"name":"X-Tenant","value":"{{tenantId}}"}]'
          v-model:value="formData.headers"
        />
      </FormItem>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem label="凭据类型" name="credentialType">
          <Select
            class="w-full"
            :options="credentialOptions"
            v-model:value="formData.credentialType"
          />
        </FormItem>
        <FormItem
          v-if="formData.credentialType !== 'NONE'"
          label="凭据密钥"
          name="credentialSecret"
        >
          <InputPassword
            allow-clear
            class="w-full"
            :placeholder="
              hasSecret
                ? '已配置，留空保持原值'
                : formData.credentialType === 'BASIC'
                  ? 'user:password'
                  : '密钥 / Token'
            "
            v-model:value="formData.credentialSecret"
          />
        </FormItem>
      </div>
      <FormItem
        v-if="formData.credentialType === 'HMAC'"
        label="签名参数"
        name="signature"
      >
        <Textarea
          :rows="2"
          class="w-full"
          placeholder='JSON：{"algorithm":"HMAC-SHA256","header":"X-Signature","timestampHeader":"X-Timestamp","nonceHeader":"X-Nonce"}'
          v-model:value="formData.signature"
        />
      </FormItem>
      <FormItem label="状态" name="enabled">
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="enabledOptions"
          v-model:value="formData.enabled"
        />
      </FormItem>
      <FormItem label="备注" name="remark" class="items-start">
        <Textarea allow-clear class="w-full" v-model:value="formData.remark" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
