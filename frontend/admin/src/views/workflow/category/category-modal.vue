<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  categoryAdd,
  categoryInfo,
  categoryList,
  categoryUpdate,
} from '@/api/workflow/category';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormTreeSelect as TreeSelect,
} from '@/components/global/form';
import { useModalOpenTask } from '@/hooks/use-modal-open-task';
import { $t } from '@/locales';
import { addFullName, cloneDeep, getPopupContainer, listToTree } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Alert, Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

interface FormData {
  categoryId?: ID;
  categoryName?: string;
  orderNum?: number;
  parentId?: ID;
}

function getDefaultValues(): FormData {
  return {
    categoryId: undefined,
    categoryName: '',
    orderNum: undefined,
    parentId: 100,
  };
}

interface CategoryOption {
  categoryId: ID;
  categoryName: string;
  children?: CategoryOption[];
  fullName?: string;
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const treeData = ref<CategoryOption[]>([]);
const openError = ref('');

const formRules = ref<AntdFormRules<FormData>>({
  categoryName: [{ required: true, message: $t('ui.formRules.required') }],
  parentId: [{ required: true, message: $t('ui.formRules.selectRequired') }],
});

function formValueGetter() {
  return JSON.stringify(formData.value);
}

async function setupCategorySelect(isCurrent?: () => boolean) {
  const listData = await categoryList();
  if (isCurrent && !isCurrent()) return;
  treeData.value = listToTree<CategoryOption>(listData, {
    id: 'categoryId',
    pid: 'parentId',
  });
  addFullName(treeData.value, 'categoryName', ' / ');
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: formValueGetter,
    currentGetter: formValueGetter,
  },
);

const openTask = useModalOpenTask({
  setLoading: (loading) => modalApi.modalLoading(loading),
  onError: (error) => {
    openError.value =
      error instanceof Error
        ? error.message
        : $t('pages.workflow.category.loadFailed');
  },
});

const [BasicModal, modalApi] = useVbenModal({
  fullscreenButton: false,
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  onOpenChange(isOpen) {
    openError.value = '';
    return openTask.run(isOpen, async (isCurrent) => {
      const { id, parentId } = modalApi.getData() as {
        id?: ID;
        parentId?: ID;
      };
      isUpdate.value = !!id;

      if (isUpdate.value && id) {
        const record = await categoryInfo(id);
        if (!isCurrent()) return;
        formData.value = {
          ...getDefaultValues(),
          ...record,
        };
      }
      if (parentId) {
        formData.value.parentId = parentId;
      }
      await setupCategorySelect(isCurrent);
      if (!isCurrent()) return;
      await markInitialized();
    });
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
    const data = cloneDeep(formData.value);
    await (isUpdate.value ? categoryUpdate(data) : categoryAdd(data));
    resetInitialized();
    emit('reload');
    modalApi.close();
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message || $t('pages.workflow.category.submitFailed')
        : $t('pages.workflow.category.submitFailed'),
    );
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" class="min-h-[500px]">
    <Alert
      v-if="openError"
      class="mb-4"
      type="error"
      show-icon
      :message="openError"
    />
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem
        :label="$t('pages.workflow.category.parent')"
        name="parentId"
        :rules="formRules.parentId"
      >
        <TreeSelect
          class="w-full"
          :field-names="{ label: 'categoryName', value: 'categoryId' }"
          :get-popup-container="getPopupContainer"
          :tree-data="treeData"
          tree-default-expand-all
          :tree-line="{ showLeafIcon: false }"
          tree-node-label-prop="fullName"
          v-model:value="formData.parentId"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.category.name')"
        name="categoryName"
        :rules="formRules.categoryName"
      >
        <Input
          allow-clear
          class="w-full"
          v-model:value="formData.categoryName"
        />
      </FormItem>
      <FormItem :label="$t('pages.common.order')" name="orderNum">
        <InputNumber class="w-full" v-model:value="formData.orderNum" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
