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
import { useDebounceFn } from '@vueuse/core';
import { Alert, Button, Form, FormItem, RadioGroup } from 'antdv-next';

import { enabledOptions, engineAcceptMap, engineOptions } from './data';

const emit = defineEmits<{ reload: [] }>();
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

const formRules = ref<AntdFormRules<FormData>>({
  name: [
    { required: true, message: $t('ui.formRules.required') },
    { max: 100, message: '模板名称不能超过 100 字' },
  ],
  formId: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  formVersionId: [
    { required: true, message: $t('ui.formRules.selectRequired') },
  ],
  engine: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  templateOssId: [{ required: true, message: '请上传模板文件' }],
});

function publishText(isPublish: number) {
  if (isPublish === 1) {
    return '已发布';
  }
  return isPublish === 9 ? '已失效' : '未发布';
}

/** 字段映射：占位符 → 数据路径（与后端 FlowPrintTemplateRules 同口径） */
const MAPPING_KEY_PATTERN = /^[A-Za-z0-9_.\[\]]{1,128}$/;

function normalizeMapping(): null | string {
  const text = (formData.value.fieldMapping ?? '').trim();
  if (!text) {
    return '{}';
  }
  let parsed: any;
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
          error instanceof Error ? error.message : '打印模板信息加载失败';
      }
    } finally {
      await markInitialized();
      modalApi.modalLoading(false);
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
        error instanceof Error ? error.message : '表单列表加载失败';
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
        error instanceof Error ? error.message : '表单版本加载失败';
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
    await formInstance.value?.validate();
    const mapping = normalizeMapping();
    if (mapping === null) {
      window.message.error(
        '字段映射必须是 JSON 对象：键和值都须为 1~128 位字母/数字/下划线/点/方括号',
      );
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
      error instanceof Error ? error.message : '打印模板保存失败，请稍后重试',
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
          <Button size="small" @click="loadForms()">重试</Button>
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
            重试
          </Button>
        </template>
      </Alert>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem label="模板名称" name="name" :rules="formRules.name">
          <Input
            allow-clear
            class="w-full"
            placeholder="同一表单版本内唯一"
            v-model:value="formData.name"
          />
        </FormItem>
        <FormItem label="模板引擎" name="engine" :rules="formRules.engine">
          <Select
            class="w-full"
            :options="engineOptions"
            v-model:value="formData.engine"
            @change="handleEngineChange"
          />
        </FormItem>
        <FormItem label="绑定表单" name="formId" :rules="formRules.formId">
          <Select
            allow-clear
            show-search
            class="w-full"
            option-filter-prop="label"
            :filter-option="false"
            :loading="formsLoading"
            :options="formOptions"
            placeholder="输入表单名称搜索"
            @search="searchForms"
            v-model:value="formData.formId"
          />
        </FormItem>
        <FormItem
          label="表单版本"
          name="formVersionId"
          :rules="formRules.formVersionId"
        >
          <Select
            allow-clear
            class="w-full"
            :disabled="!formData.formId"
            :loading="versionsLoading"
            :options="versionOptions"
            placeholder="先选择表单"
            v-model:value="formData.formVersionId"
          />
        </FormItem>
      </div>
      <FormItem
        label="模板文件"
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
              ? 'HTML 模板：占位符写作 ${field}，支持标题/段落/表格/列表等受控子集'
              : 'Word 模板：.docx 文件内用 ${field} 占位，渲染时按字段映射取值'
          }}
        </div>
      </FormItem>
      <FormItem label="字段映射" name="fieldMapping">
        <Textarea
          :rows="5"
          class="w-full font-mono"
          placeholder='JSON：{"applicant":"applicant","days":"leaveDays","dept":"deptName"}'
          v-model:value="formData.fieldMapping"
        />
        <div class="text-muted-foreground mt-1 text-xs">
          键为模板占位符，值为单据数据路径（支持 a.b[0].c
          形式）；内置字段可直接引用 businessId / businessTitle / instanceId /
          formId / formVersionId
        </div>
      </FormItem>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem label="状态" name="enabled">
          <RadioGroup
            button-style="solid"
            option-type="button"
            :options="enabledOptions"
            v-model:value="formData.enabled"
          />
        </FormItem>
      </div>
      <FormItem label="备注" name="remark" class="items-start">
        <Textarea allow-clear class="w-full" v-model:value="formData.remark" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
