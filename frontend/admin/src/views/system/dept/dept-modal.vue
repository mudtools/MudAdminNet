<script setup lang="ts">
import type { ID } from '@/api/common';
import type { Dept } from '@/api/system/dept/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, nextTick, ref } from 'vue';

import {
  deptAdd,
  deptInfo,
  deptList,
  deptNodeList,
  deptUpdate,
} from '@/api/system/dept';
import { DeptTreeSelect, useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
} from '@/components/global/form';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { $t } from '@/locales';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import {
  CHINESE_MOBILE_PATTERN,
  DictEnum,
  FORM_LABEL_COL,
} from '@mud/foundation';
import { SelectorField } from '@mud/ui/business/selector';
import { Form, FormItem, RadioGroup } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

interface ModalProps {
  id?: ID;
  update: boolean;
}

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

type FormData = Partial<Dept> & {
  deptCategory?: string;
};

function getDefaultValues(): FormData {
  return {
    deptCategory: '',
    deptId: undefined,
    deptName: '',
    email: '',
    leader: undefined,
    orderNum: 1,
    parentId: 0,
    phone: '',
    status: '0',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const deptTreeSelectRef = ref<InstanceType<typeof DeptTreeSelect>>();
/** 上级部门候选的查询条件：新增取全量，编辑由后端排除自身及下级 */
const parentDeptQuery = ref<{ deptId?: ID; exclude: boolean }>({
  exclude: false,
});
/** 负责人走通用选人器：部门成员与非成员都能选，新建部门时也能先指定负责人 */
const userSource = createUserSelectorSource();

const formRules = ref<AntdFormRules<FormData>>({
  deptName: [{ required: true, message: $t('ui.formRules.required') }],
  email: [{ message: $t('pages.system.dept.emailInvalid'), type: 'email' }],
  orderNum: [{ required: true, message: $t('ui.formRules.required') }],
  phone: [
    {
      message: $t('pages.system.dept.phoneInvalid'),
      pattern: CHINESE_MOBILE_PATTERN,
    },
  ],
});

/**
 * 上级部门候选数据源（仅正常部门）
 * - 顶级部门（新增根 / 编辑清空上级）：正常部门全量
 * - 编辑子部门：后端 /system/dept/list/exclude/{id} 已排除自身及后代，并固定只返回正常部门
 */
function loadParentDeptTree() {
  const { deptId, exclude } = parentDeptQuery.value;
  return !deptId || exclude ? deptList({ status: '0' }) : deptNodeList(deptId);
}

async function initDeptSelect() {
  const parentId = formData.value.parentId;
  // 顶级部门不按当前节点排除，直接给全量正常候选，保证顶层 ⇄ 子级可双向切换
  parentDeptQuery.value =
    !parentId || parentId === 0
      ? { exclude: false }
      : { deptId: formData.value.deptId, exclude: !isUpdate.value };
  // 候选树由 DeptTreeSelect 加载：已挂载则按新条件重新拉取，未挂载则挂载时自动加载
  await nextTick();
  await deptTreeSelectRef.value?.reload();
}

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

    const { id, update } = modalApi.getData() as ModalProps;
    isUpdate.value = update;

    if (id) {
      formData.value.parentId = id;
      if (update) {
        const record = await deptInfo(id);
        formData.value = {
          ...getDefaultValues(),
          ...record,
          email: record.email ?? '',
          leader: record.leader || undefined,
          phone: record.phone ?? '',
        };
      }
    }

    /** 部门选择 下拉框 */
    await initDeptSelect();
    await markInitialized();

    modalApi.modalLoading(false);
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    // 清空上级即顶级部门：归一化为 0 再提交
    data.parentId =
      data.parentId == null || data.parentId === '' ? 0 : data.parentId;
    await (isUpdate.value ? deptUpdate(data) : deptAdd(data));
    resetInitialized();
    emit('reload');
    await modalApi.close();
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
      <FormItem :label="$t('pages.system.dept.parentDept')" name="parentId">
        <DeptTreeSelect
          ref="deptTreeSelectRef"
          allow-clear
          :api="loadParentDeptTree"
          :field-names="{ label: 'deptName', value: 'deptId' }"
          :placeholder="$t('pages.system.dept.parentDeptPlaceholder')"
          pid-field="parentId"
          v-model:value="formData.parentId"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dept.name')"
        name="deptName"
        :rules="formRules.deptName"
      >
        <Input allow-clear class="w-full" v-model:value="formData.deptName" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dept.orderNum')"
        name="orderNum"
        :rules="formRules.orderNum"
      >
        <InputNumber
          class="w-full"
          v-model:value="formData.orderNum"
          :style="{ width: '100%' }"
        />
      </FormItem>
      <FormItem :label="$t('pages.system.dept.category')" name="deptCategory">
        <Input
          allow-clear
          class="w-full"
          v-model:value="formData.deptCategory"
        />
      </FormItem>
      <FormItem :label="$t('pages.system.dept.leader')" name="leader">
        <SelectorField
          :columns="userSelectorColumns($t)"
          :labels="userSelectorLabels($t)"
          :model-value="formData.leader"
          :placeholder="$t('pages.system.dept.leaderPlaceholderSelect')"
          :source="userSource"
          :status-options="userStatusOptions($t)"
          :title="$t('pages.system.dept.leader')"
          @update:model-value="
            (value) =>
              (formData.leader = Array.isArray(value) ? value[0] : value)
          "
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dept.phone')"
        name="phone"
        :rules="formRules.phone"
      >
        <Input allow-clear class="w-full" v-model:value="formData.phone" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dept.email')"
        name="email"
        :rules="formRules.email"
      >
        <Input allow-clear class="w-full" v-model:value="formData.email" />
      </FormItem>
      <FormItem :label="$t('pages.system.dept.status')" name="status">
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_NORMAL_DISABLE)"
          v-model:value="formData.status"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
