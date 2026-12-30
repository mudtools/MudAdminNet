<script setup lang="ts">
import type { ID } from '@/api/common';
import type { CategoryTree } from '@/api/workflow/category/model';
import type { ProcessDefinition } from '@/api/workflow/definition/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type { ProcessDefinitionForm } from './definition-payload';

import { computed, ref } from 'vue';

import { categoryTree } from '@/api/workflow/category';
import {
  workflowDefinitionAdd,
  workflowDefinitionInfo,
  workflowDefinitionUpdate,
} from '@/api/workflow/definition';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormTreeSelect as TreeSelect,
} from '@/components/global/form';
import { $t } from '@/locales';
import { addFullName, getBodyPopupContainer } from '@/utils';
import { findDictOption, getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, message } from 'antdv-next';

import { formatDefinitionVersion, PublishStatusEnum } from './constant';
import { toSavePayload } from './definition-payload';

const emit = defineEmits<{ reload: [type: 'add' | 'update', id?: string] }>();

const isUpdate = ref(false);
/** 详情快照：只读展示版本/发布状态/表单绑定，不参与提交 */
const currentRecord = ref<ProcessDefinition>();
/** 并发修订号：编辑必带，保持字符串避免大数精度丢失 */
const expectedRevision = ref('');

const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

const description = computed(() => {
  const record = currentRecord.value;
  if (!isUpdate.value || !record) {
    return '';
  }
  // 发布状态展示统一取字典；字典未就绪时留空，避免把码值当文案展示
  const status = findDictOption(
    getDictOptions(DictEnum.WF_FORM_PUBLISH_STATUS, true),
    record.isPublish,
  );
  return `${formatDefinitionVersion(record.version)} · ${status?.label ?? ''}`;
});

const formBindingSummary = computed(() => {
  const binding = currentRecord.value?.formBinding;
  if (!binding || binding.kind === 'NONE') {
    return $t('pages.workflow.processDefinition.formBindingNone');
  }
  if (binding.kind === 'ONLINE') {
    return $t('pages.workflow.processDefinition.formBindingOnline', {
      id: binding.formId,
    });
  }
  return $t('pages.workflow.processDefinition.formBindingBusiness', {
    route: binding.route,
  });
});

function getDefaultValues(): ProcessDefinitionForm {
  return {
    category: undefined,
    flowCode: '',
    flowName: '',
    id: undefined,
  };
}

const formData = ref<ProcessDefinitionForm>(getDefaultValues());
const formInstance = ref<FormInstance>();
const categoryTreeData = ref<CategoryTree[]>([]);

const formRules = ref<AntdFormRules<ProcessDefinitionForm>>({
  category: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  flowCode: [{ required: true, message: $t('ui.formRules.required') }],
  flowName: [{ required: true, message: $t('ui.formRules.required') }],
});

function formValueGetter() {
  return JSON.stringify(formData.value);
}

async function setupCategorySelect() {
  // menu
  categoryTreeData.value = await categoryTree();
  addFullName(categoryTreeData.value, 'label', ' / ');
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: formValueGetter,
    currentGetter: formValueGetter,
  },
);

/** 打开序号：快速重复打开时丢弃过期结果，与 trigger-modal 保持一致 */
let openRequestSeq = 0;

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
    try {
      const { id, category } = (modalApi.getData() ?? {}) as {
        category?: string;
        id?: ID;
      };
      isUpdate.value = !!id;
      expectedRevision.value = '';
      currentRecord.value = undefined;

      // 加载分类树选择
      await setupCategorySelect();
      if (currentOpen !== openRequestSeq) {
        return;
      }

      if (isUpdate.value && id) {
        const record = await workflowDefinitionInfo(id);
        if (currentOpen !== openRequestSeq) {
          return;
        }
        // 已发布(1)/已失效(9)禁止原地修改：拦截直链或旧入口
        if (record.isPublish !== PublishStatusEnum.Unpublished) {
          message.warning(
            $t('pages.workflow.processDefinition.publishedReadonly'),
          );
          modalApi.close();
          return;
        }
        currentRecord.value = record;
        expectedRevision.value = String(record.designRevision);
        formData.value = {
          ...getDefaultValues(),
          category: record.category,
          flowCode: record.flowCode,
          flowName: record.flowName,
          id: record.id,
        };
      } else {
        formData.value = {
          ...getDefaultValues(),
          category,
        };
      }

      await markInitialized();
    } catch {
      // 加载失败不额外 toast（HTTP 层已统一提示）：这里只保证 loading 复位、弹窗可关闭可重试
    } finally {
      if (currentOpen === openRequestSeq) {
        modalApi.modalLoading(false);
      }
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
    const payload = toSavePayload(formData.value);
    if (isUpdate.value) {
      const id = formData.value.id;
      // 详情未加载成功时禁止提交，避免把编辑误当新增
      if (id === undefined) {
        message.warning($t('pages.workflow.processDefinition.loadFailed'));
        return;
      }
      await workflowDefinitionUpdate({
        ...payload,
        expectedRevision: expectedRevision.value,
        id,
      });
      emit('reload', 'update');
    } else {
      const id = await workflowDefinitionAdd(payload);
      emit('reload', 'add', id ? String(id) : undefined);
    }
    resetInitialized();
    modalApi.close();
  } catch (error) {
    if (error instanceof Error) {
      message.error(
        error.message || $t('pages.workflow.processDefinition.saveFailed'),
      );
    }
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
  expectedRevision.value = '';
  currentRecord.value = undefined;
}
</script>

<template>
  <BasicModal
    :description="description"
    :fullscreen-button="false"
    :title="title"
    :width="550"
  >
    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <FormItem
        :label="$t('pages.workflow.category.title')"
        name="category"
        :rules="formRules.category"
      >
        <TreeSelect
          v-model:value="formData.category"
          class="w-full"
          :field-names="{ label: 'label', value: 'id' }"
          :get-popup-container="getBodyPopupContainer"
          :list-height="300"
          show-search
          :tree-data="categoryTreeData"
          tree-default-expand-all
          :tree-line="{ showLeafIcon: false }"
          tree-node-filter-prop="label"
          tree-node-label-prop="fullName"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.processDefinition.flowCode')"
        name="flowCode"
        :rules="formRules.flowCode"
      >
        <Input
          v-model:value="formData.flowCode"
          allow-clear
          class="w-full"
          :disabled="isUpdate"
          :maxlength="40"
          :placeholder="
            $t('pages.workflow.processDefinition.flowCodePlaceholder')
          "
        />
        <div class="text-muted-foreground mt-1 text-xs">
          {{
            isUpdate
              ? $t('pages.workflow.processDefinition.flowCodeImmutable')
              : $t('pages.workflow.processDefinition.flowCodeHint')
          }}
        </div>
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.processDefinition.flowName')"
        name="flowName"
        :rules="formRules.flowName"
      >
        <Input
          v-model:value="formData.flowName"
          allow-clear
          class="w-full"
          :maxlength="100"
          :placeholder="
            $t('pages.workflow.processDefinition.flowNamePlaceholder')
          "
        />
      </FormItem>
      <FormItem
        v-if="isUpdate"
        :label="$t('pages.workflow.processDefinition.formBindingLabel')"
      >
        <div class="flex flex-wrap items-center gap-x-2 gap-y-1">
          <span class="text-sm">{{ formBindingSummary }}</span>
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.workflow.processDefinition.formBindingDesignerHint') }}
          </span>
        </div>
      </FormItem>
    </Form>
  </BasicModal>
</template>
