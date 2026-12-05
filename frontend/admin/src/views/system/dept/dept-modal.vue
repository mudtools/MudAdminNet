<script setup lang="ts">
import type { Dept } from '@/api/system/dept/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance, SelectProps } from 'antdv-next';

import { computed, nextTick, ref } from 'vue';

import {
  deptAdd,
  deptInfo,
  deptList,
  deptNodeList,
  deptUpdate,
} from '@/api/system/dept';
import { listUserByDeptId } from '@/api/system/user';
import { DeptTreeSelect, useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormSelect as Select,
} from '@/components/global/form';
import { $t } from '@/locales';
import { cloneDeep, getPopupContainer } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, RadioGroup } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

interface ModalProps {
  id?: number | string;
  update: boolean;
}

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

type FormData = Partial<Dept> & {
  deptCategory?: string;
};
type SelectOptions = NonNullable<SelectProps['options']>;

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
const parentDeptQuery = ref<{ deptId?: number | string; exclude: boolean }>({
  exclude: false,
});
const leaderOptions = ref<SelectOptions>([]);
const leaderDisabled = ref(true);
const leaderPlaceholderKey = ref('pages.system.dept.leaderPlaceholderUpdate');

const formRules = ref<AntdFormRules<FormData>>({
  deptName: [{ required: true, message: $t('ui.formRules.required') }],
  email: [{ message: $t('pages.system.dept.emailInvalid'), type: 'email' }],
  orderNum: [{ required: true, message: $t('ui.formRules.required') }],
  parentId: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  phone: [
    {
      message: $t('pages.system.dept.phoneInvalid'),
      pattern: /^1[3,4578]\d{9}$/,
    },
  ],
});

/**
 * 上级部门候选数据源
 * - 新增子部门：取全量（当前部门仍可作为上级）
 * - 编辑：后端 /system/dept/list/exclude/{id} 已排除自身及下级
 */
function loadParentDeptTree() {
  const { deptId, exclude } = parentDeptQuery.value;
  return !deptId || exclude ? deptList({}) : deptNodeList(deptId);
}

async function initDeptSelect(deptId?: number | string) {
  parentDeptQuery.value = { deptId, exclude: !isUpdate.value };
  // 候选树由 DeptTreeSelect 加载：已挂载则按新条件重新拉取，未挂载则挂载时自动加载
  await nextTick();
  await deptTreeSelectRef.value?.reload();
}

/**
 * 部门管理员下拉框 更新时才会enable
 * @param deptId
 */
async function initDeptUsers(deptId: number | string) {
  const ret = await listUserByDeptId(deptId);
  leaderOptions.value = ret.map((user) => ({
    label: `${user.userName} | ${user.nickName}`,
    value: user.userId,
  }));
  leaderDisabled.value = ret.length === 0;
  leaderPlaceholderKey.value =
    ret.length === 0
      ? 'pages.system.dept.leaderPlaceholderEmpty'
      : 'pages.system.dept.leaderPlaceholderSelect';
}

async function setLeaderOptions() {
  leaderDisabled.value = true;
  leaderOptions.value = [];
  leaderPlaceholderKey.value = 'pages.system.dept.leaderPlaceholderUpdate';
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

    await (update && id ? initDeptUsers(id) : setLeaderOptions());
    /** 部门选择 下拉框 */
    await initDeptSelect(id);
    await markInitialized();

    modalApi.modalLoading(false);
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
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
  leaderOptions.value = [];
  leaderDisabled.value = true;
  leaderPlaceholderKey.value = 'pages.system.dept.leaderPlaceholderUpdate';
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" :width="600">
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem
        v-if="formData.parentId !== 0"
        label="$t('pages.system.dept.parentDept')"
        name="parentId"
        :rules="formRules.parentId"
      >
        <DeptTreeSelect
          ref="deptTreeSelectRef"
          :allow-clear="false"
          :api="loadParentDeptTree"
          :field-names="{ label: 'deptName', value: 'deptId' }"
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
        <Select
          class="w-full"
          :allow-clear="false"
          :disabled="leaderDisabled"
          :get-popup-container="getPopupContainer"
          :options="leaderOptions"
          :placeholder="$t(leaderPlaceholderKey)"
          v-model:value="formData.leader"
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
