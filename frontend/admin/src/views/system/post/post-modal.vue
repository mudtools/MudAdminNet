<script setup lang="ts">
import type { ID } from '@/api/common';
import type { Post } from '@/api/system/post/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { postAdd, postInfo, postUpdate } from '@/api/system/post';
import { getDeptTree } from '@/api/system/user';
import { DeptTreeSelect, useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, RadioGroup } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

type FormData = Partial<Post> & {
  deptId?: ID;
  postCategory?: string;
};

function getDefaultValues(): FormData {
  return {
    deptId: undefined,
    postCategory: '',
    postCode: '',
    postId: undefined,
    postName: '',
    postSort: 1,
    remark: '',
    status: '0',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const deptTreeSelectRef = ref<InstanceType<typeof DeptTreeSelect>>();

const formRules = ref<AntdFormRules<FormData>>({
  deptId: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  postCode: [{ required: true, message: $t('ui.formRules.required') }],
  postName: [{ required: true, message: $t('ui.formRules.required') }],
  postSort: [{ required: true, message: $t('ui.formRules.required') }],
  status: [{ required: true, message: $t('ui.formRules.required') }],
});

function customFormValueGetter() {
  return JSON.stringify(formData.value);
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
    const { id } = modalApi.getData() as { id?: ID };
    isUpdate.value = !!id;
    // 部门可能在其它页面被增删：模态框常驻时每次打开重新拉取（未挂载则由组件首选加载）
    await deptTreeSelectRef.value?.reload();
    // 更新 && 赋值
    if (isUpdate.value && id) {
      const record = await postInfo(id);
      formData.value = {
        ...getDefaultValues(),
        ...record,
        remark: record.remark ?? '',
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
    await (isUpdate.value ? postUpdate(data) : postAdd(data));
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
</script>

<template>
  <BasicModal :title="title" :width="600">
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem
        :label="$t('pages.system.post.dept')"
        name="deptId"
        :rules="formRules.deptId"
      >
        <DeptTreeSelect
          ref="deptTreeSelectRef"
          :api="getDeptTree"
          v-model:value="formData.deptId"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.post.name')"
        name="postName"
        :rules="formRules.postName"
      >
        <Input allow-clear class="w-full" v-model:value="formData.postName" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.post.code')"
        name="postCode"
        :rules="formRules.postCode"
      >
        <Input allow-clear class="w-full" v-model:value="formData.postCode" />
      </FormItem>
      <FormItem :label="$t('pages.system.post.category')" name="postCategory">
        <Input
          allow-clear
          class="w-full"
          v-model:value="formData.postCategory"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.post.sort')"
        name="postSort"
        :rules="formRules.postSort"
      >
        <InputNumber
          :style="{ width: '100%' }"
          v-model:value="formData.postSort"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.post.status')"
        name="status"
        :rules="formRules.status"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_NORMAL_DISABLE)"
          v-model:value="formData.status"
        />
      </FormItem>
      <FormItem :label="$t('pages.system.post.remark')" name="remark">
        <TextArea
          :rows="4"
          allow-clear
          class="w-full"
          v-model:value="formData.remark"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
