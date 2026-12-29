<script setup lang="tsx">
import type { AntdFormRules } from '@/types/form';
import type { FormInstance, SelectProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { instanceVariable, updateFlowVariable } from '@/api/workflow/instance';
import { JsonPreview, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  FormInput as Input,
  FormSelect as Select,
} from '@/components/global/form';
import { $t } from '@/locales';
import { getPopupContainer } from '@/utils';
import { cn, FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, Form, FormItem, Spin, Tag } from 'antdv-next';

interface ModalData {
  /**
   * 变量 json字符串
   */
  record: string;
  instanceId: string;
}

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canEdit = computed(() =>
  hasAccessByCodes(['workflow:instance:variable']),
);
const data = ref({});
const loading = ref(false);
const submitLoading = ref(false);
const openError = ref('');
let loadRequestSeq = 0;
const formInstance = ref<FormInstance>();
const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.processInstance.variablesTitle'),
  fullscreenButton: false,
  footer: false,
  onOpenChange: async (visible) => {
    if (!visible) {
      ++loadRequestSeq;
      loading.value = false;
      openError.value = '';
      data.value = {};
      formData.value = getDefaultValues();
      variableOptions.value = [];
      formInstance.value?.resetFields();
      return null;
    }
    const current = ++loadRequestSeq;
    openError.value = '';
    modalApi.modalLoading(true);
    loading.value = true;
    try {
      await loadData(current);
    } catch (error) {
      if (current === loadRequestSeq) {
        openError.value =
          error instanceof Error
            ? error.message
            : t('pages.workflow.processInstance.loadFailed');
      }
    } finally {
      if (current === loadRequestSeq) {
        loading.value = false;
        modalApi.modalLoading(false);
      }
    }
    return null;
  },
});

const fieldTypeColors = {
  string: 'cyan',
  number: 'blue',
  boolean: 'orange',
  object: 'purple',
};
function getFieldTypeColor(fieldType: string) {
  return (
    fieldTypeColors[fieldType as keyof typeof fieldTypeColors] ?? 'default'
  );
}

type VariableOption = NonNullable<SelectProps['options']>[number] & {
  fieldType: string;
};

interface FormData {
  key?: string;
  value?: string;
  valueType?: string;
}

function getDefaultValues(): FormData {
  return {
    key: undefined,
    value: '',
    valueType: undefined,
  };
}

const formData = ref<FormData>(getDefaultValues());
const variableOptions = ref<VariableOption[]>([]);

const valueTypeOptions = [
  {
    label: 'string',
    value: 'string',
  },
  {
    label: t('pages.workflow.processInstance.valueTypeObject'),
    value: 'object',
  },
];

const formRules = ref<AntdFormRules<FormData>>({
  key: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  value: [{ required: true, message: $t('ui.formRules.required') }],
  valueType: [{ required: true, message: $t('ui.formRules.selectRequired') }],
});

async function loadData(requestSeq = loadRequestSeq) {
  const { instanceId } = modalApi.getData() as ModalData;
  const resp = await instanceVariable(instanceId);
  if (requestSeq !== loadRequestSeq) {
    return;
  }
  let jsonObj: Record<string, unknown> = {};
  try {
    const parsed = JSON.parse(resp.variable ?? '{}');
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      jsonObj = parsed as Record<string, unknown>;
    }
  } catch {
    jsonObj = {};
  }
  data.value = jsonObj;

  // 表单
  const objEntry = Object.entries(jsonObj);

  variableOptions.value = objEntry.map(([key, value]) => ({
    label: key,
    value: key,
    fieldType: typeof value,
  }));
}

async function handleConfirmUpdate() {
  try {
    await formInstance.value?.validate();
  } catch {
    return;
  }
  const values = { ...formData.value };
  window.modal.confirm({
    title: t('pages.workflow.processInstance.editVariableTitle'),
    content: t('pages.workflow.processInstance.editVariableConfirm'),
    centered: true,
    okButtonProps: {
      danger: true,
    },
    onOk: async () => {
      await handleSubmit(values);
    },
  });
}

async function handleSubmit(values: FormData) {
  if (!canEdit.value || submitLoading.value) {
    return;
  }
  const key = values.key ?? '';
  if (!key) return;
  let transformValue: unknown = values.value;
  if (values.valueType !== 'string') {
    try {
      transformValue = JSON.parse(values.value ?? '');
    } catch (error) {
      window.message.error(
        error instanceof Error
          ? error.message
          : t('pages.workflow.processInstance.saveFailed'),
      );
      return;
    }
  }
  try {
    modalApi.lock(true);
    submitLoading.value = true;
    const { instanceId } = modalApi.getData() as ModalData;
    await updateFlowVariable({
      instanceId,
      key,
      value: transformValue,
    });
    formData.value = getDefaultValues();
    formInstance.value?.resetFields();

    // 查询修改后的
    await loadData();
  } catch {
    // 业务错误由 runtime.http 统一提示
  } finally {
    submitLoading.value = false;
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal>
    <Alert
      v-if="openError"
      class="mb-4"
      type="error"
      show-icon
      :message="openError"
    />
    <div
      :class="cn('min-h-[400px] overflow-y-auto border', 'rounded-[4px] p-2')"
    >
      <Spin :spinning="loading">
        <JsonPreview :data="data" />
      </Spin>
    </div>
    <template v-if="canEdit">
      <Form
        ref="formInstance"
        class="mt-2"
        :model="formData"
        :label-col="FORM_LABEL_COL"
      >
        <FormItem
          :label="$t('pages.workflow.processInstance.variableName')"
          name="key"
          :rules="formRules.key"
        >
          <Select
            allow-clear
            class="w-full"
            :get-popup-container="getPopupContainer"
            :options="variableOptions"
            v-model:value="formData.key"
          >
            <template #optionRender="{ option }">
              <div>
                {{ option.label }}
                <Tag
                  class="ml-1"
                  :color="getFieldTypeColor(option.data.fieldType)"
                >
                  {{ option.data.fieldType }}
                </Tag>
              </div>
            </template>
          </Select>
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.processInstance.variableType')"
          name="valueType"
          :rules="formRules.valueType"
        >
          <Select
            allow-clear
            class="w-full"
            :get-popup-container="getPopupContainer"
            :options="valueTypeOptions"
            v-model:value="formData.valueType"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.processInstance.variableValue')"
          name="value"
          :rules="formRules.value"
        >
          <Input allow-clear class="w-full" v-model:value="formData.value" />
        </FormItem>
        <FormItem :wrapper-col="{ offset: 0 }">
          <Button
            type="primary"
            :loading="submitLoading"
            @click="handleConfirmUpdate"
          >
            {{ $t('pages.common.edit') }}
          </Button>
        </FormItem>
      </Form>
    </template>
    <div v-else class="text-muted-foreground mt-3 text-sm">
      {{ $t('pages.workflow.processInstance.variableReadonlyHint') }}
    </div>
  </BasicModal>
</template>
