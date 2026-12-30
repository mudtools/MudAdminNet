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
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem, RadioGroup } from 'antdv-next';

import { credentialOptions, enabledOptions, methodOptions } from './data';

const emit = defineEmits<{ reload: [] }>();
const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};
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

const credentialSelectOptions = computed(() =>
  credentialOptions.map((item) => ({ ...item, label: t(item.label) })),
);
const enabledRadioOptions = computed(() =>
  enabledOptions.map((item) => ({ ...item, label: t(item.label) })),
);

const formRules = ref<AntdFormRules<FormData>>({
  baseUrl: [
    { required: true, message: $t('ui.formRules.required') },
    {
      pattern: /^https:\/\//i,
      message: t('pages.workflow.connector.httpsOnly'),
    },
  ],
  code: [
    { required: true, message: $t('ui.formRules.required') },
    {
      pattern: /^[\w.-]{2,64}$/,
      message: t('pages.workflow.connector.codePattern'),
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
    try {
      await formInstance.value?.validate();
    } catch {
      return;
    }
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
    if (error instanceof Error) {
      window.message.error(
        error.message || $t('pages.workflow.connector.submitFailed'),
      );
    }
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
        <FormItem
          :label="$t('pages.workflow.connector.connectorCode')"
          name="code"
          :rules="formRules.code"
        >
          <Input allow-clear class="w-full" v-model:value="formData.code" />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.connector.connectorName')"
          name="name"
          :rules="formRules.name"
        >
          <Input allow-clear class="w-full" v-model:value="formData.name" />
        </FormItem>
      </div>
      <FormItem
        :label="$t('pages.workflow.connector.baseUrlLabel')"
        name="baseUrl"
        :rules="formRules.baseUrl"
      >
        <Input
          allow-clear
          class="w-full"
          :placeholder="$t('pages.workflow.connector.baseUrlPlaceholder')"
          v-model:value="formData.baseUrl"
        />
      </FormItem>
      <div class="grid grid-cols-3 gap-x-4">
        <FormItem
          :label="$t('pages.workflow.connector.httpMethod')"
          name="method"
        >
          <Select
            class="w-full"
            :options="methodOptions"
            v-model:value="formData.method"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.connector.timeoutMs')"
          name="timeoutMs"
        >
          <InputNumber
            class="w-full"
            :max="60000"
            :min="1000"
            :step="1000"
            v-model:value="formData.timeoutMs"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.connector.retryCount')"
          name="retryCount"
        >
          <InputNumber
            class="w-full"
            :max="5"
            :min="0"
            v-model:value="formData.retryCount"
          />
        </FormItem>
      </div>
      <FormItem
        :label="$t('pages.workflow.connector.customHeaders')"
        name="headers"
      >
        <Textarea
          :rows="3"
          class="w-full"
          :placeholder="$t('pages.workflow.connector.headersPlaceholder')"
          v-model:value="formData.headers"
        />
      </FormItem>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :label="$t('pages.workflow.connector.credentialType')"
          name="credentialType"
        >
          <Select
            class="w-full"
            :options="credentialSelectOptions"
            v-model:value="formData.credentialType"
          />
        </FormItem>
        <FormItem
          v-if="formData.credentialType !== 'NONE'"
          :label="$t('pages.workflow.connector.credentialSecret')"
          name="credentialSecret"
        >
          <InputPassword
            allow-clear
            class="w-full"
            :placeholder="
              hasSecret
                ? $t('pages.workflow.connector.secretConfiguredPlaceholder')
                : formData.credentialType === 'BASIC'
                  ? 'user:password'
                  : $t('pages.workflow.connector.secretPlaceholder')
            "
            v-model:value="formData.credentialSecret"
          />
        </FormItem>
      </div>
      <FormItem
        v-if="formData.credentialType === 'HMAC'"
        :label="$t('pages.workflow.connector.signature')"
        name="signature"
      >
        <Textarea
          :rows="2"
          class="w-full"
          :placeholder="$t('pages.workflow.connector.signaturePlaceholder')"
          v-model:value="formData.signature"
        />
      </FormItem>
      <FormItem :label="$t('pages.common.status')" name="enabled">
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="enabledRadioOptions"
          v-model:value="formData.enabled"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.connector.remark')"
        name="remark"
        class="items-start"
      >
        <Textarea allow-clear class="w-full" v-model:value="formData.remark" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
