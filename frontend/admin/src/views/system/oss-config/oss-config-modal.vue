<script setup lang="ts">
import type { ID } from '@/api/common';
import type { OssConfig } from '@/api/system/oss-config/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  ossConfigAdd,
  ossConfigInfo,
  ossConfigUpdate,
} from '@/api/system/oss-config';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, formLabelCol, YesNo } from '@mud/foundation';
import { useClipboard } from '@vueuse/core';
import {
  Divider,
  Form,
  FormItem,
  RadioGroup,
  SpaceAddon,
  SpaceCompact,
} from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

const accessPolicyOptions = computed(() =>
  [
    {
      color: 'orange',
      label: 'pages.system.ossConfig.accessPolicyPrivate',
      value: '0',
    },
    {
      color: 'green',
      label: 'pages.system.ossConfig.accessPolicyPublic',
      value: '1',
    },
    {
      color: 'blue',
      label: 'pages.system.ossConfig.accessPolicyCustom',
      value: '2',
    },
  ].map((item) => ({ ...item, label: $t(item.label) })),
);

type FormData = Partial<OssConfig>;

function getDefaultValues(): FormData {
  return {
    accessKey: '',
    accessPolicy: '0',
    bucketName: '',
    configKey: '',
    domainUrl: '',
    endpoint: '',
    isHttps: 'N',
    ossConfigId: undefined,
    prefix: '',
    region: '',
    remark: '',
    secretKey: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

const formRules = ref<AntdFormRules<FormData>>({
  accessKey: [{ required: true, message: $t('ui.formRules.required') }],
  bucketName: [{ required: true, message: $t('ui.formRules.required') }],
  configKey: [{ required: true, message: $t('ui.formRules.required') }],
  endpoint: [
    {
      message: $t('pages.system.ossConfig.endpointInvalid'),
      required: true,
    },
    {
      validator: async (_rule, value) => {
        if (!value || !/^https?:\/\/.*/.test(value)) {
          return;
        }
        throw new Error($t('pages.system.ossConfig.endpointInvalid'));
      },
    },
  ],
  isHttps: [{ required: true, message: $t('ui.formRules.required') }],
  secretKey: [{ required: true, message: $t('ui.formRules.required') }],
});

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

// 输入/粘贴 http(s):// 时自动去掉协议头
function handleEndpointInput(event: Event) {
  const value = (event.target as HTMLInputElement).value;
  formData.value.endpoint = value.replace(/^https?:\/\//i, '');
}

// 自定义域名失焦时, 若未带协议头则按是否https自动补全
function handleDomainUrlBlur() {
  const value = formData.value.domainUrl?.trim();
  if (!value || /^https?:\/\//i.test(value)) {
    formData.value.domainUrl = value;
    return;
  }
  const protocol =
    formData.value.isHttps === YesNo.Yes ? 'https://' : 'http://';
  formData.value.domainUrl = `${protocol}${value}`;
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

    const { id, record } = modalApi.getData() as {
      id?: ID;
      record?: Partial<OssConfig>;
    };
    isUpdate.value = !!id;
    if (isUpdate.value && id) {
      const detail = await ossConfigInfo(id);
      formData.value = {
        ...getDefaultValues(),
        ...detail,
        remark: detail.remark ?? '',
      };
    } else if (record) {
      // 导入配置: 仅取表单已知字段(白名单)预填, 清空主键并去掉协议头, 走新增流程
      const defaults = getDefaultValues();
      const picked: FormData = {};
      for (const key of Object.keys(defaults) as (keyof FormData)[]) {
        if (record[key] !== undefined) {
          (picked[key] as unknown) = record[key];
        }
      }
      formData.value = {
        ...defaults,
        ...picked,
        ossConfigId: undefined,
        endpoint: (picked.endpoint ?? '').replace(/^https?:\/\//i, ''),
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
    await (isUpdate.value ? ossConfigUpdate(data) : ossConfigAdd(data));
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

const { copy } = useClipboard({ legacy: true });
async function handleCopyConfig() {
  await formInstance.value?.validate();
  const data = cloneDeep(formData.value);
  await copy(JSON.stringify(data));
  window.message.success($t('pages.system.ossConfig.copyConfigSuccess'));
}
</script>

<template>
  <BasicModal :title="title" :width="650">
    <Form ref="formInstance" :model="formData" :label-col="formLabelCol(110)">
      <Divider>{{ $t('pages.system.ossConfig.basicInfo') }}</Divider>
      <FormItem
        :label="$t('pages.system.ossConfig.configKey')"
        name="configKey"
        :rules="formRules.configKey"
      >
        <Input allow-clear class="w-full" v-model:value="formData.configKey" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.ossConfig.serviceAddress')"
        name="endpoint"
        :rules="formRules.endpoint"
      >
        <SpaceCompact class="w-full">
          <SpaceAddon>
            {{ formData.isHttps === 'Y' ? 'https://' : 'http://' }}
          </SpaceAddon>
          <Input
            allow-clear
            class="w-full"
            :value="formData.endpoint"
            @input="handleEndpointInput"
          >
          </Input>
        </SpaceCompact>
      </FormItem>
      <FormItem
        :label="$t('pages.system.ossConfig.customDomain')"
        name="domainUrl"
      >
        <Input
          allow-clear
          class="w-full"
          v-model:value="formData.domainUrl"
          :placeholder="$t('pages.system.ossConfig.customDomainPlaceholder')"
          @blur="handleDomainUrlBlur"
        />
      </FormItem>

      <Divider>{{ $t('pages.system.ossConfig.authInfo') }}</Divider>
      <FormItem label="accessKey" name="accessKey" :rules="formRules.accessKey">
        <Input allow-clear class="w-full" v-model:value="formData.accessKey" />
      </FormItem>
      <FormItem label="secretKey" name="secretKey" :rules="formRules.secretKey">
        <Input allow-clear class="w-full" v-model:value="formData.secretKey" />
      </FormItem>

      <Divider>{{ $t('pages.system.ossConfig.extraInfo') }}</Divider>
      <FormItem
        :label="$t('pages.system.ossConfig.bucketName')"
        name="bucketName"
        :rules="formRules.bucketName"
      >
        <Input allow-clear class="w-full" v-model:value="formData.bucketName" />
      </FormItem>
      <FormItem :label="$t('pages.system.ossConfig.prefix')" name="prefix">
        <Input allow-clear class="w-full" v-model:value="formData.prefix" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.ossConfig.accessPolicy')"
        name="accessPolicy"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="accessPolicyOptions"
          v-model:value="formData.accessPolicy"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.ossConfig.isHttps')"
        name="isHttps"
        :rules="formRules.isHttps"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_YES_NO)"
          v-model:value="formData.isHttps"
        />
      </FormItem>
      <FormItem :label="$t('pages.system.ossConfig.region')" name="region">
        <Input allow-clear class="w-full" v-model:value="formData.region" />
      </FormItem>
      <FormItem :label="$t('pages.system.ossConfig.remark')" name="remark">
        <TextArea
          :rows="4"
          allow-clear
          class="w-full"
          v-model:value="formData.remark"
        />
      </FormItem>
    </Form>

    <template #prepend-footer>
      <a-button
        v-if="isUpdate"
        class="mr-auto"
        color="green"
        variant="solid"
        @click="handleCopyConfig"
      >
        {{ $t('pages.system.ossConfig.copyConfig') }}
      </a-button>
    </template>
  </BasicModal>
</template>
