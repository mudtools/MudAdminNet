<script setup lang="ts">
import type { ProcessDefinition } from '@/api/workflow/definition/model';
import type { FlowTrigger } from '@/api/workflow/trigger/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { workflowDefinitionList } from '@/api/workflow/definition';
import {
  flowTriggerAdd,
  flowTriggerInfo,
  flowTriggerUpdate,
} from '@/api/workflow/trigger';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormInputPassword as InputPassword,
  FormSelect as Select,
  FormTextArea as Textarea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { useBeforeCloseDiff } from '@/utils/popup';
import { Form, FormItem, RadioGroup } from 'antdv-next';

import {
  enabledOptions,
  sourceTypeOptions,
  versionPolicyOptions,
} from './data';

const emit = defineEmits<{ reload: [] }>();
const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

interface FormData {
  code?: string;
  definitionId?: string;
  definitionVersion?: string;
  dedupeKey?: string;
  enabled?: number;
  eventKey?: string;
  filter?: string;
  id?: string;
  inputMapping?: string;
  name?: string;
  remark?: string;
  sourceType?: string;
  timerCron?: string;
  timerTimezone?: string;
  versionPolicy?: string;
  webhookSecret?: string;
}

function getDefaultValues(): FormData {
  return {
    code: '',
    definitionId: undefined,
    definitionVersion: '',
    dedupeKey: '',
    enabled: 1,
    eventKey: '',
    filter: '',
    id: undefined,
    inputMapping: '',
    name: '',
    remark: '',
    sourceType: 'WEBHOOK',
    timerCron: '',
    timerTimezone: '',
    versionPolicy: 'latest',
    webhookSecret: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const hasWebhookSecret = ref(false);
const definitions = ref<ProcessDefinition[]>([]);

const definitionOptions = computed(() =>
  definitions.value.map((item) => ({
    label: `${item.flowName} (${item.flowCode}) v${item.version}`,
    value: String(item.id),
  })),
);

const formRules = ref<AntdFormRules<FormData>>({
  code: [
    { required: true, message: $t('ui.formRules.required') },
    {
      pattern: /^[\w.-]{2,64}$/,
      message: '只允许字母、数字、下划线、点与中划线，长度 2~64',
    },
  ],
  name: [{ required: true, message: $t('ui.formRules.required') }],
  sourceType: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  definitionId: [
    { required: true, message: $t('ui.formRules.selectRequired') },
  ],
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
      await loadDefinitions();
      const { id } = modalApi.getData() as { id?: string };
      isUpdate.value = !!id;
      if (isUpdate.value && id) {
        const record = await flowTriggerInfo(id);
        formData.value = {
          ...getDefaultValues(),
          ...record,
          webhookSecret: '',
        };
        hasWebhookSecret.value = !!record.hasWebhookSecret;
      }
    } finally {
      await markInitialized();
      modalApi.modalLoading(false);
    }
  },
});

async function loadDefinitions() {
  if (definitions.value.length > 0) {
    return;
  }
  const result = await workflowDefinitionList({ pageNum: 1, pageSize: 200 });
  definitions.value = result.rows ?? [];
}

// 固定版本时，默认填入所选定义当前版本号，避免用户手动抄版本
watch(
  () => formData.value.definitionId,
  (id) => {
    if (!id || formData.value.versionPolicy !== 'fixed') {
      return;
    }
    const definition = definitions.value.find(
      (item) => String(item.id) === String(id),
    );
    if (definition) {
      formData.value.definitionVersion = definition.version;
    }
  },
);

watch(
  () => formData.value.versionPolicy,
  (policy) => {
    if (policy === 'fixed' && !formData.value.definitionVersion) {
      const definition = definitions.value.find(
        (item) => String(item.id) === String(formData.value.definitionId),
      );
      if (definition) {
        formData.value.definitionVersion = definition.version;
      }
    }
  },
);

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const source = formData.value;
    const payload: Partial<FlowTrigger> = {
      code: source.code?.trim(),
      definitionId: source.definitionId,
      definitionVersion:
        source.versionPolicy === 'fixed' ? source.definitionVersion : undefined,
      dedupeKey: source.dedupeKey?.trim(),
      enabled: source.enabled,
      eventKey:
        source.sourceType === 'EVENT' ? source.eventKey?.trim() : undefined,
      filter: source.filter?.trim(),
      id: isUpdate.value ? source.id : undefined,
      inputMapping: source.inputMapping?.trim(),
      name: source.name?.trim(),
      remark: source.remark?.trim(),
      sourceType: source.sourceType,
      timerCron:
        source.sourceType === 'TIMER' ? source.timerCron?.trim() : undefined,
      timerTimezone:
        source.sourceType === 'TIMER'
          ? source.timerTimezone?.trim()
          : undefined,
      versionPolicy: source.versionPolicy,
      webhookSecret:
        source.sourceType === 'WEBHOOK'
          ? source.webhookSecret?.trim()
          : undefined,
    };
    await (isUpdate.value
      ? flowTriggerUpdate(payload)
      : flowTriggerAdd(payload));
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
  hasWebhookSecret.value = false;
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" width="860">
    <Form
      ref="formInstance"
      :label-col="{ style: { width: '120px' } }"
      :model="formData"
    >
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem label="触发器编码" name="code" :rules="formRules.code">
          <Input
            allow-clear
            class="w-full"
            placeholder="Webhook 场景同时作为回调路径"
            v-model:value="formData.code"
          />
        </FormItem>
        <FormItem label="触发器名称" name="name" :rules="formRules.name">
          <Input allow-clear class="w-full" v-model:value="formData.name" />
        </FormItem>
        <FormItem
          label="来源类型"
          name="sourceType"
          :rules="formRules.sourceType"
        >
          <Select
            class="w-full"
            :options="sourceTypeOptions"
            v-model:value="formData.sourceType"
          />
        </FormItem>
        <FormItem
          label="绑定流程"
          name="definitionId"
          :rules="formRules.definitionId"
        >
          <Select
            allow-clear
            show-search
            class="w-full"
            option-filter-prop="label"
            :options="definitionOptions"
            v-model:value="formData.definitionId"
          />
        </FormItem>
        <FormItem label="版本策略" name="versionPolicy">
          <RadioGroup
            button-style="solid"
            option-type="button"
            :options="versionPolicyOptions"
            v-model:value="formData.versionPolicy"
          />
        </FormItem>
        <FormItem
          v-if="formData.versionPolicy === 'fixed'"
          label="固定版本"
          name="definitionVersion"
        >
          <Input
            allow-clear
            class="w-full"
            placeholder="与所选定义版本一致"
            v-model:value="formData.definitionVersion"
          />
        </FormItem>
      </div>

      <template v-if="formData.sourceType === 'EVENT'">
        <FormItem label="订阅事件名" name="eventKey">
          <Input
            allow-clear
            class="w-full"
            placeholder="发件箱事件名，如 workflow.task.created"
            v-model:value="formData.eventKey"
          />
        </FormItem>
      </template>

      <template v-else-if="formData.sourceType === 'TIMER'">
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem label="cron 表达式" name="timerCron">
            <Input
              allow-clear
              class="w-full"
              placeholder="秒 分 时 日 月 周，如 0 0 9 * * ?"
              v-model:value="formData.timerCron"
            />
          </FormItem>
          <FormItem label="时区" name="timerTimezone">
            <Input
              allow-clear
              class="w-full"
              placeholder="空取 UTC，如 Asia/Shanghai"
              v-model:value="formData.timerTimezone"
            />
          </FormItem>
        </div>
      </template>

      <template v-else>
        <FormItem label="签名密钥" name="webhookSecret">
          <InputPassword
            allow-clear
            class="w-full"
            :placeholder="
              hasWebhookSecret
                ? '已配置，留空保持原值'
                : '至少 16 位；请求头参与 HMAC-SHA256 签名'
            "
            v-model:value="formData.webhookSecret"
          />
        </FormItem>
      </template>

      <FormItem label="过滤表达式" name="filter">
        <Input
          allow-clear
          class="w-full"
          placeholder="对负载求值，如 #amount > 100；留空表示不过滤"
          v-model:value="formData.filter"
        />
      </FormItem>
      <FormItem label="入参映射" name="inputMapping">
        <Textarea
          :rows="4"
          class="w-full"
          placeholder='JSON：{"leaveDays":"{{payload.days}}","businessId":"{{payload.orderNo}}"}'
          v-model:value="formData.inputMapping"
        />
      </FormItem>
      <FormItem label="幂等键模板" name="dedupeKey">
        <Input
          allow-clear
          class="w-full"
          placeholder="如 {{payload.orderNo}}；留空时 Webhook 用 nonce、事件用发件箱 id"
          v-model:value="formData.dedupeKey"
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
