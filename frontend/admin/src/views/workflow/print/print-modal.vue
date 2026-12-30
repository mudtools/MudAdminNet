<script setup lang="ts">
import type { FlowFormVersionVo, FlowFormVo } from '@/api/workflow/form/model';
import type {
  FlowPrintTemplateBo,
  PrintTemplateEngine,
} from '@/api/workflow/print/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { flowFormList, flowFormVersions } from '@/api/workflow/form';
import {
  flowPrintTemplateAdd,
  flowPrintTemplateInfo,
  flowPrintTemplateUpdate,
} from '@/api/workflow/print';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormSelect as Select,
  FormTextArea as Textarea,
} from '@/components/global/form';
import { FileUpload } from '@/components/upload';
import { $t } from '@/locales';
import { useBeforeCloseDiff } from '@/utils/popup';
import { useI18n } from '@mud/ui/locales';
import { useDebounceFn } from '@vueuse/core';
import { Alert, Button, Form, FormItem, RadioGroup } from 'antdv-next';

import { enabledOptions, engineAcceptMap, engineOptions } from './data';

const emit = defineEmits<{ reload: [] }>();
const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};
const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

interface FormData {
  enabled?: number;
  engine?: PrintTemplateEngine;
  fieldMapping?: string;
  formId?: string;
  formVersionId?: string;
  id?: string;
  name?: string;
  remark?: string;
  templateOssId?: string;
}

function getDefaultValues(): FormData {
  return {
    enabled: 1,
    engine: 'WORD',
    fieldMapping: '{}',
    formId: undefined,
    formVersionId: undefined,
    id: undefined,
    name: '',
    remark: '',
    templateOssId: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const forms = ref<FlowFormVo[]>([]);
const formsLoading = ref(false);
const formsError = ref('');
const versions = ref<FlowFormVersionVo[]>([]);
const versionsLoading = ref(false);
const versionsError = ref('');
const openError = ref('');
let formsRequestSeq = 0;
let versionsRequestSeq = 0;
let openRequestSeq = 0;

const formOptions = computed(() =>
  forms.value.map((item) => ({
    label: item.formName
      ? `${item.formName}${item.formCode ? ` (${item.formCode})` : ''}`
      : String(item.id),
    value: String(item.id),
  })),
);

const versionOptions = computed(() =>
  versions.value.map((item) => ({
    label: `v${item.version} ${publishText(item.isPublish)}`,
    value: String(item.id),
  })),
);

const uploadAccept = computed(
  () => engineAcceptMap[formData.value.engine ?? 'WORD']?.accept ?? '.docx',
);
const uploadMaxSize = computed(
  () => engineAcceptMap[formData.value.engine ?? 'WORD']?.maxSize ?? 20,
);

const engineSelectOptions = computed(() =>
  engineOptions.map((item) => ({ ...item, label: t(item.label) })),
);
const enabledRadioOptions = computed(() =>
  enabledOptions.map((item) => ({ ...item, label: t(item.label) })),
);

const formRules = ref<AntdFormRules<FormData>>({
  name: [
    { required: true, message: $t('ui.formRules.required') },
    { max: 100, message: t('pages.workflow.print.nameMax') },
  ],
  formId: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  formVersionId: [
    { required: true, message: $t('ui.formRules.selectRequired') },
  ],
  engine: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  templateOssId: [
    { required: true, message: t('pages.workflow.print.templateFileRequired') },
  ],
});

function publishText(isPublish: number) {
  if (isPublish === 1) {
    return t('pages.workflow.print.publishPublished');
  }
  return isPublish === 9
    ? t('pages.workflow.print.publishInvalid')
    : t('pages.workflow.print.publishUnpublished');
}

/** 字段映射：占位符 → 数据路径（与后端 FlowPrintTemplateRules 同口径） */
const MAPPING_KEY_PATTERN = /^[A-Za-z0-9_.\[\]]{1,128}$/;

function normalizeMapping(): null | string {
  const text = (formData.value.fieldMapping ?? '').trim();
  if (!text) {
    return '{}';
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch {
    return null;
  }
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    return null;
  }
  for (const [key, value] of Object.entries(parsed)) {
    if (
      !MAPPING_KEY_PATTERN.test(key) ||
      typeof value !== 'string' ||
      !MAPPING_KEY_PATTERN.test(value)
    ) {
      return null;
    }
  }
  return JSON.stringify(parsed);
}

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
    modalApi.modalLoading(true);
    openError.value = '';
    formData.value = getDefaultValues();
    versions.value = [];
    try {
      await loadForms();
      if (currentOpen !== openRequestSeq) {
        return;
      }
      const { id } = modalApi.getData() as { id?: string };
      isUpdate.value = !!id;
      if (isUpdate.value && id) {
        const record = await flowPrintTemplateInfo(id);
        if (currentOpen !== openRequestSeq) {
          return;
        }
        formData.value = {
          ...getDefaultValues(),
          id: String(record.id),
          name: record.name,
          formId: String(record.formId),
          formVersionId: String(record.formVersionId),
          engine: record.engine,
          templateOssId: String(record.templateOssId),
          fieldMapping: record.fieldMapping || '{}',
          enabled: record.enabled,
          remark: record.remark ?? '',
        };
        await loadVersions(formData.value.formId);
      }
    } catch (error) {
      if (currentOpen === openRequestSeq) {
        openError.value =
          error instanceof Error
            ? error.message
            : t('pages.workflow.print.templateInfoLoadFailed');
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

async function loadForms(keyword?: string) {
  const current = ++formsRequestSeq;
  formsLoading.value = true;
  formsError.value = '';
  try {
    const result = await flowFormList({
      pageNum: 1,
      pageSize: 500,
      formName: keyword?.trim() || undefined,
    });
    if (current === formsRequestSeq) {
      forms.value = result.rows ?? [];
    }
  } catch (error) {
    if (current === formsRequestSeq) {
      formsError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.print.formListLoadFailed');
    }
  } finally {
    if (current === formsRequestSeq) {
      formsLoading.value = false;
    }
  }
}

async function loadVersions(formId?: string) {
  const current = ++versionsRequestSeq;
  versions.value = [];
  versionsError.value = '';
  if (!formId) {
    versionsLoading.value = false;
    return;
  }
  versionsLoading.value = true;
  try {
    const result = await flowFormVersions(formId);
    if (current === versionsRequestSeq) {
      versions.value = result;
    }
  } catch (error) {
    if (current === versionsRequestSeq) {
      versionsError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.print.formVersionLoadFailed');
    }
  } finally {
    if (current === versionsRequestSeq) {
      versionsLoading.value = false;
    }
  }
}

const searchForms = useDebounceFn((keyword: string) => {
  void loadForms(keyword);
}, 300);

// 切换表头后版本过期，清空并拉取新版本列表
watch(
  () => formData.value.formId,
  async (formId, prev) => {
    if (!prev || formId === prev) {
      return;
    }
    formData.value.formVersionId = undefined;
    await loadVersions(formId);
  },
);

function handleEngineChange(engine: unknown) {
  if (engine !== 'HTML' && engine !== 'WORD') {
    return;
  }
  formData.value.engine = engine;
  formData.value.templateOssId = '';
}

async function handleConfirm() {
  try {
    modalApi.lock(true);
    try {
      await formInstance.value?.validate();
    } catch {
      return;
    }
    const mapping = normalizeMapping();
    if (mapping === null) {
      window.message.error(t('pages.workflow.print.mappingInvalid'));
      return;
    }
    const source = formData.value;
    const payload: FlowPrintTemplateBo = {
      id: isUpdate.value ? source.id : undefined,
      name: source.name?.trim(),
      formId: source.formId,
      formVersionId: source.formVersionId,
      engine: source.engine,
      templateOssId: source.templateOssId,
      fieldMapping: mapping,
      enabled: source.enabled,
      remark: source.remark?.trim(),
    };
    await (isUpdate.value
      ? flowPrintTemplateUpdate(payload)
      : flowPrintTemplateAdd(payload));
    resetInitialized();
    emit('reload');
    await modalApi.close();
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.print.saveFailed'),
    );
  } finally {
    modalApi.lock(false);
  }
}

function handleClosed() {
  ++openRequestSeq;
  ++formsRequestSeq;
  ++versionsRequestSeq;
  formsLoading.value = false;
  versionsLoading.value = false;
  formData.value = getDefaultValues();
  versions.value = [];
  formsError.value = '';
  versionsError.value = '';
  openError.value = '';
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" width="880">
    <Form
      ref="formInstance"
      :label-col="{ style: { width: '120px' } }"
      :model="formData"
    >
      <Alert
        v-if="openError"
        type="error"
        show-icon
        :message="openError"
        class="mb-4"
      />
      <Alert
        v-if="formsError"
        type="error"
        show-icon
        :message="formsError"
        class="mb-4"
      >
        <template #action>
          <Button size="small" @click="loadForms()">
            {{ $t('pages.workflow.print.retry') }}
          </Button>
        </template>
      </Alert>
      <Alert
        v-if="versionsError"
        type="error"
        show-icon
        :message="versionsError"
        class="mb-4"
      >
        <template #action>
          <Button
            v-if="formData.formId"
            size="small"
            @click="loadVersions(formData.formId)"
          >
            {{ $t('pages.workflow.print.retry') }}
          </Button>
        </template>
      </Alert>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :label="$t('pages.workflow.print.templateName')"
          name="name"
          :rules="formRules.name"
        >
          <Input
            allow-clear
            class="w-full"
            :placeholder="$t('pages.workflow.print.namePlaceholder')"
            v-model:value="formData.name"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.print.templateEngine')"
          name="engine"
          :rules="formRules.engine"
        >
          <Select
            class="w-full"
            :options="engineSelectOptions"
            v-model:value="formData.engine"
            @change="handleEngineChange"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.print.boundForm')"
          name="formId"
          :rules="formRules.formId"
        >
          <Select
            allow-clear
            show-search
            class="w-full"
            option-filter-prop="label"
            :filter-option="false"
            :loading="formsLoading"
            :options="formOptions"
            :placeholder="$t('pages.workflow.print.formSearchPlaceholder')"
            @search="searchForms"
            v-model:value="formData.formId"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.print.formVersion')"
          name="formVersionId"
          :rules="formRules.formVersionId"
        >
          <Select
            allow-clear
            class="w-full"
            :disabled="!formData.formId"
            :loading="versionsLoading"
            :options="versionOptions"
            :placeholder="$t('pages.workflow.print.versionPlaceholder')"
            v-model:value="formData.formVersionId"
          />
        </FormItem>
      </div>
      <FormItem
        :label="$t('pages.workflow.print.templateFile')"
        name="templateOssId"
        :rules="formRules.templateOssId"
      >
        <FileUpload
          v-model:value="formData.templateOssId"
          :accept="uploadAccept"
          :max-count="1"
          :max-size="uploadMaxSize"
          :show-success-msg="true"
        />
        <div class="text-muted-foreground mt-1 text-xs">
          {{
            formData.engine === 'HTML'
              ? $t('pages.workflow.print.htmlHint')
              : $t('pages.workflow.print.wordHint')
          }}
        </div>
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.print.fieldMapping')"
        name="fieldMapping"
      >
        <Textarea
          :rows="5"
          class="w-full font-mono"
          :placeholder="$t('pages.workflow.print.fieldMappingPlaceholder')"
          v-model:value="formData.fieldMapping"
        />
        <div class="text-muted-foreground mt-1 text-xs">
          {{ $t('pages.workflow.print.fieldMappingHint') }}
        </div>
      </FormItem>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem :label="$t('pages.common.status')" name="enabled">
          <RadioGroup
            button-style="solid"
            option-type="button"
            :options="enabledRadioOptions"
            v-model:value="formData.enabled"
          />
        </FormItem>
      </div>
      <FormItem
        :label="$t('pages.workflow.print.remark')"
        name="remark"
        class="items-start"
      >
        <Textarea allow-clear class="w-full" v-model:value="formData.remark" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
