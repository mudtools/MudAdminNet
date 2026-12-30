<script setup lang="ts">
import type { ProcessDefinition } from '@/api/workflow/definition/model';
import type { FlowTrigger } from '@/api/workflow/trigger/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import {
  workflowDefinitionInfo,
  workflowDefinitionList,
} from '@/api/workflow/definition';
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
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem, RadioGroup } from 'antdv-next';

import {
  enabledOptions,
  sourceTypeOptions,
  versionPolicyOptions,
} from './data';
import {
  isValidEventKey,
  isValidQuartzCron,
  normalizeInputMapping,
} from './validation';

const emit = defineEmits<{ reload: [] }>();
const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};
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
const definitionsLoading = ref(false);
const openError = ref('');
let definitionsRequestSeq = 0;
let openRequestSeq = 0;

const definitionOptions = computed(() =>
  definitions.value.map((item) => ({
    label: `${item.flowName} (${item.flowCode}) v${item.version}`,
    value: String(item.id),
  })),
);

const sourceTypeSelectOptions = computed(() =>
  sourceTypeOptions.map((item) => ({ ...item, label: t(item.label) })),
);
const versionPolicyRadioOptions = computed(() =>
  versionPolicyOptions.map((item) => ({ ...item, label: t(item.label) })),
);
const enabledRadioOptions = computed(() =>
  enabledOptions.map((item) => ({ ...item, label: t(item.label) })),
);

const formRules = ref<AntdFormRules<FormData>>({
  code: [
    { required: true, message: $t('ui.formRules.required') },
    {
      pattern: /^[\w.-]{2,64}$/,
      message: t('pages.workflow.trigger.codePattern'),
    },
  ],
  name: [{ required: true, message: $t('ui.formRules.required') }],
  sourceType: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  definitionId: [
    { required: true, message: $t('ui.formRules.selectRequired') },
  ],
  definitionVersion: [
    {
      validator: () => {
        if (formData.value.versionPolicy !== 'fixed') {
          return Promise.resolve();
        }
        const definition = definitions.value.find(
          (item) => String(item.id) === String(formData.value.definitionId),
        );
        return definition &&
          formData.value.definitionVersion?.trim() === definition.version
          ? Promise.resolve()
          : Promise.reject(
              new Error(t('pages.workflow.trigger.versionMismatch')),
            );
      },
    },
  ],
  eventKey: [
    { required: true, message: $t('ui.formRules.required') },
    {
      validator: () =>
        isValidEventKey(formData.value.eventKey)
          ? Promise.resolve()
          : Promise.reject(
              new Error(t('pages.workflow.trigger.eventKeyPattern')),
            ),
    },
  ],
  timerCron: [
    { required: true, message: $t('ui.formRules.required') },
    {
      validator: () =>
        isValidQuartzCron(formData.value.timerCron)
          ? Promise.resolve()
          : Promise.reject(new Error(t('pages.workflow.trigger.cronInvalid'))),
    },
  ],
  inputMapping: [
    {
      validator: () =>
        normalizeInputMapping(formData.value.inputMapping) !== null
          ? Promise.resolve()
          : Promise.reject(
              new Error(t('pages.workflow.trigger.inputMappingInvalid')),
            ),
    },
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
      ++openRequestSeq;
      modalApi.modalLoading(false);
      return null;
    }
    const currentOpen = ++openRequestSeq;
    openError.value = '';
    modalApi.modalLoading(true);
    try {
      await loadDefinitions();
      if (currentOpen !== openRequestSeq) {
        return;
      }
      const { id } = modalApi.getData() as { id?: string };
      isUpdate.value = !!id;
      if (isUpdate.value && id) {
        const record = await flowTriggerInfo(id);
        if (currentOpen !== openRequestSeq) {
          return;
        }
        formData.value = {
          ...getDefaultValues(),
          ...record,
          webhookSecret: '',
        };
        await ensureDefinitionVisible(formData.value.definitionId);
        if (currentOpen !== openRequestSeq) {
          return;
        }
        hasWebhookSecret.value = !!record.hasWebhookSecret;
      }
    } catch (error) {
      if (currentOpen === openRequestSeq) {
        openError.value =
          error instanceof Error
            ? error.message
            : t('pages.workflow.trigger.loadFailed');
      }
    } finally {
      if (currentOpen === openRequestSeq) {
        await markInitialized();
        if (currentOpen === openRequestSeq) {
          modalApi.modalLoading(false);
        }
      }
    }
  },
});

async function loadDefinitions() {
  const current = ++definitionsRequestSeq;
  definitionsLoading.value = true;
  try {
    const all: ProcessDefinition[] = [];
    let pageNum = 1;
    while (true) {
      const result = await workflowDefinitionList({ pageNum, pageSize: 200 });
      all.push(...(result.rows ?? []));
      if (all.length >= result.total || (result.rows?.length ?? 0) === 0) break;
      pageNum += 1;
    }
    if (current === definitionsRequestSeq) {
      definitions.value = all;
    }
  } finally {
    if (current === definitionsRequestSeq) {
      definitionsLoading.value = false;
    }
  }
}

async function ensureDefinitionVisible(id?: string) {
  if (!id || definitions.value.some((item) => String(item.id) === String(id))) {
    return;
  }
  const definition = await workflowDefinitionInfo(id);
  if (definition) {
    definitions.value = [...definitions.value, definition];
  }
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
    try {
      await formInstance.value?.validate();
    } catch {
      return;
    }
    const source = formData.value;
    if (source.sourceType === 'WEBHOOK') {
      const secret = source.webhookSecret?.trim() ?? '';
      if (!secret && !hasWebhookSecret.value) {
        window.message.warning(
          t('pages.workflow.trigger.webhookSecretRequired'),
        );
        return;
      }
      if (secret && secret.length < 16) {
        window.message.warning(
          t('pages.workflow.trigger.webhookSecretTooShort'),
        );
        return;
      }
    }
    const mapping = normalizeInputMapping(source.inputMapping);
    if (mapping === null) {
      window.message.error(t('pages.workflow.trigger.inputMappingInvalid'));
      return;
    }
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
      inputMapping: mapping || undefined,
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
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.trigger.saveFailed'),
    );
  } finally {
    modalApi.lock(false);
  }
}

function handleClosed() {
  ++openRequestSeq;
  ++definitionsRequestSeq;
  definitionsLoading.value = false;
  openError.value = '';
  formData.value = getDefaultValues();
  hasWebhookSecret.value = false;
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" width="860">
    <Alert
      v-if="openError"
      class="mb-4"
      type="error"
      show-icon
      :message="openError"
    />
    <Form
      ref="formInstance"
      :label-col="{ style: { width: '120px' } }"
      :model="formData"
    >
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :label="$t('pages.workflow.trigger.triggerCode')"
          name="code"
          :rules="formRules.code"
        >
          <Input
            allow-clear
            class="w-full"
            :placeholder="$t('pages.workflow.trigger.codePlaceholder')"
            v-model:value="formData.code"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.trigger.triggerName')"
          name="name"
          :rules="formRules.name"
        >
          <Input allow-clear class="w-full" v-model:value="formData.name" />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.trigger.sourceType')"
          name="sourceType"
          :rules="formRules.sourceType"
        >
          <Select
            class="w-full"
            :options="sourceTypeSelectOptions"
            v-model:value="formData.sourceType"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.trigger.boundFlow')"
          name="definitionId"
          :rules="formRules.definitionId"
        >
          <Select
            allow-clear
            show-search
            class="w-full"
            option-filter-prop="label"
            :loading="definitionsLoading"
            :options="definitionOptions"
            v-model:value="formData.definitionId"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.trigger.versionPolicy')"
          name="versionPolicy"
        >
          <RadioGroup
            button-style="solid"
            option-type="button"
            :options="versionPolicyRadioOptions"
            v-model:value="formData.versionPolicy"
          />
        </FormItem>
        <FormItem
          v-if="formData.versionPolicy === 'fixed'"
          :label="$t('pages.workflow.trigger.fixedVersion')"
          name="definitionVersion"
          :rules="formRules.definitionVersion"
        >
          <Input
            allow-clear
            class="w-full"
            :placeholder="$t('pages.workflow.trigger.fixedVersionPlaceholder')"
            v-model:value="formData.definitionVersion"
          />
        </FormItem>
      </div>

      <template v-if="formData.sourceType === 'EVENT'">
        <FormItem
          :label="$t('pages.workflow.trigger.eventKey')"
          name="eventKey"
          :rules="formRules.eventKey"
        >
          <Input
            allow-clear
            class="w-full"
            :placeholder="$t('pages.workflow.trigger.eventKeyPlaceholder')"
            v-model:value="formData.eventKey"
          />
        </FormItem>
      </template>

      <template v-else-if="formData.sourceType === 'TIMER'">
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.workflow.trigger.cron')"
            name="timerCron"
            :rules="formRules.timerCron"
          >
            <Input
              allow-clear
              class="w-full"
              :placeholder="$t('pages.workflow.trigger.cronPlaceholder')"
              v-model:value="formData.timerCron"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.workflow.trigger.timezone')"
            name="timerTimezone"
          >
            <Input
              allow-clear
              class="w-full"
              :placeholder="$t('pages.workflow.trigger.timezonePlaceholder')"
              v-model:value="formData.timerTimezone"
            />
          </FormItem>
        </div>
      </template>

      <template v-else>
        <FormItem
          :label="$t('pages.workflow.trigger.webhookSecret')"
          name="webhookSecret"
        >
          <InputPassword
            allow-clear
            class="w-full"
            :placeholder="
              hasWebhookSecret
                ? $t(
                    'pages.workflow.trigger.webhookSecretConfiguredPlaceholder',
                  )
                : $t('pages.workflow.trigger.webhookSecretPlaceholder')
            "
            v-model:value="formData.webhookSecret"
          />
        </FormItem>
      </template>

      <FormItem :label="$t('pages.workflow.trigger.filter')" name="filter">
        <Input
          allow-clear
          class="w-full"
          :placeholder="$t('pages.workflow.trigger.filterPlaceholder')"
          v-model:value="formData.filter"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.trigger.inputMapping')"
        name="inputMapping"
        :rules="formRules.inputMapping"
      >
        <Textarea
          :rows="4"
          class="w-full"
          :placeholder="$t('pages.workflow.trigger.inputMappingPlaceholder')"
          v-model:value="formData.inputMapping"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.trigger.dedupeKey')"
        name="dedupeKey"
      >
        <Input
          allow-clear
          class="w-full"
          :placeholder="$t('pages.workflow.trigger.dedupeKeyPlaceholder')"
          v-model:value="formData.dedupeKey"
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
        :label="$t('pages.workflow.trigger.remark')"
        name="remark"
        class="items-start"
      >
        <Textarea allow-clear class="w-full" v-model:value="formData.remark" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
