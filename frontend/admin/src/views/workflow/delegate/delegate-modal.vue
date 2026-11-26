<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type { CategoryTree } from '@/api/workflow/category/model';
import type { FlowDelegateForm } from '@/api/workflow/delegate/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { categoryTree } from '@/api/workflow/category';
import { workflowDefinitionList } from '@/api/workflow/definition';
import {
  flowDelegateAdd,
  flowDelegateInfo,
  flowDelegateUpdate,
} from '@/api/workflow/delegate';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormSelect as Select,
  FormTextArea as Textarea,
  FormTreeSelect as TreeSelect,
} from '@/components/global/form';
import { $t } from '@/locales';
import { addFullName, getPopupContainer } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { userSelectModal } from '@/views/workflow/components';
import { toIsoString } from '@mud/foundation';
import { DateRangePicker, Form, FormItem, RadioGroup } from 'antdv-next';
import dayjs, { Dayjs } from 'dayjs';

import { enabledOptions, scopeOptions } from './data';

const emit = defineEmits<{ reload: [] }>();
const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

interface FormData {
  id?: string;
  delegatorId?: string;
  delegatorName?: string;
  delegateId?: string;
  delegateName?: string;
  scopeType?: string;
  scopeId?: string;
  dateRange?: [Dayjs, Dayjs];
  enabled?: number;
  remark?: string;
}

function getDefaultValues(): FormData {
  return {
    id: undefined,
    delegatorId: undefined,
    delegatorName: '',
    delegateId: undefined,
    delegateName: '',
    scopeType: 'ALL',
    scopeId: undefined,
    dateRange: undefined,
    enabled: 1,
    remark: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const categoryTreeData = ref<CategoryTree[]>([]);
const definitionOptions = ref<{ label: string; value: string }[]>([]);

const formRules = ref<AntdFormRules<FormData>>({
  delegatorId: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  delegateId: [
    { required: true, message: $t('ui.formRules.selectRequired') },
    {
      validator: () => {
        if (
          formData.value.delegatorId &&
          formData.value.delegatorId === formData.value.delegateId
        ) {
          return Promise.reject(new Error('委托人不能委托给自己'));
        }
        return Promise.resolve();
      },
    },
  ],
  scopeId: [
    {
      validator: () => {
        if (formData.value.scopeType === 'ALL' || formData.value.scopeId) {
          return Promise.resolve();
        }
        return Promise.reject(new Error('请选择委托范围'));
      },
    },
  ],
  dateRange: [
    { required: true, message: $t('ui.formRules.selectRequired') },
    {
      validator: () => {
        const range = formData.value.dateRange;
        return range?.[0] && range[1] && range[1].isAfter(range[0])
          ? Promise.resolve()
          : Promise.reject(new Error('结束时间必须晚于开始时间'));
      },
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

const [DelegatorPicker, delegatorPickerApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
const [DelegatePicker, delegatePickerApi] = useVbenModal({
  connectedComponent: userSelectModal,
});

function openDelegatorPicker() {
  delegatorPickerApi.setData({ userList: [] });
  delegatorPickerApi.open();
}

function openDelegatePicker() {
  delegatePickerApi.setData({ userList: [] });
  delegatePickerApi.open();
}

function handleDelegatorPicked(users: User[]) {
  const picked = users[0];
  if (!picked) {
    return;
  }
  formData.value.delegatorId = picked.userId;
  formData.value.delegatorName = picked.nickName;
}

function handleDelegatePicked(users: User[]) {
  const picked = users[0];
  if (!picked) {
    return;
  }
  formData.value.delegateId = picked.userId;
  formData.value.delegateName = picked.nickName;
}

async function loadScopeOptions() {
  const [tree, definitions] = await Promise.all([
    categoryTree(),
    workflowDefinitionList({ pageNum: 1, pageSize: 200 }),
  ]);
  categoryTreeData.value = tree;
  addFullName(categoryTreeData.value, 'label', ' / ');
  definitionOptions.value = definitions.rows.map((item) => ({
    label: `${item.flowName}（${item.flowCode} v${item.version}）`,
    value: item.id,
  }));
}

function handleScopeTypeChange() {
  formData.value.scopeId = undefined;
}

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
      const { id } = modalApi.getData() as { id?: string };
      isUpdate.value = !!id;
      await loadScopeOptions();
      if (isUpdate.value && id) {
        const record = await flowDelegateInfo(id);
        formData.value = {
          ...getDefaultValues(),
          id: record.id,
          delegatorId: record.delegatorId,
          delegatorName: record.delegatorName ?? record.delegatorId,
          delegateId: record.delegateId,
          delegateName: record.delegateName ?? record.delegateId,
          scopeType: record.scopeType,
          scopeId: record.scopeId ?? undefined,
          dateRange: [dayjs(record.startAt), dayjs(record.endAt)],
          enabled: record.enabled,
          remark: record.remark ?? '',
        };
      }
    } finally {
      await markInitialized();
      modalApi.modalLoading(false);
    }
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const source = formData.value;
    const payload: FlowDelegateForm = {
      id: isUpdate.value ? source.id : undefined,
      delegatorId: source.delegatorId,
      delegateId: source.delegateId,
      scopeType: source.scopeType,
      scopeId:
        source.scopeType === 'ALL' ? undefined : String(source.scopeId ?? ''),
      startAt: toIsoString(source.dateRange?.[0]),
      endAt: toIsoString(source.dateRange?.[1]),
      enabled: source.enabled,
      remark: source.remark?.trim(),
    };
    await (isUpdate.value
      ? flowDelegateUpdate(payload)
      : flowDelegateAdd(payload));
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
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" width="760">
    <Form
      ref="formInstance"
      :label-col="{ style: { width: '110px' } }"
      :model="formData"
    >
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          label="委托人"
          name="delegatorId"
          :rules="formRules.delegatorId"
        >
          <Input
            class="w-full cursor-pointer"
            placeholder="点击选择委托人"
            read-only
            :value="formData.delegatorName"
            @click="openDelegatorPicker"
          />
        </FormItem>
        <FormItem
          label="代理人"
          name="delegateId"
          :rules="formRules.delegateId"
        >
          <Input
            class="w-full cursor-pointer"
            placeholder="点击选择代理人"
            read-only
            :value="formData.delegateName"
            @click="openDelegatePicker"
          />
        </FormItem>
      </div>
      <FormItem label="委托范围" name="scopeType">
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="scopeOptions"
          v-model:value="formData.scopeType"
          @change="handleScopeTypeChange"
        />
      </FormItem>
      <FormItem
        v-if="formData.scopeType === 'CATEGORY'"
        label="流程分类"
        name="scopeId"
        :rules="formRules.scopeId"
      >
        <TreeSelect
          class="w-full"
          :field-names="{ label: 'label', value: 'id' }"
          :get-popup-container="getPopupContainer"
          :list-height="300"
          placeholder="请选择流程分类"
          show-search
          :tree-data="categoryTreeData"
          tree-default-expand-all
          :tree-line="{ showLeafIcon: false }"
          tree-node-filter-prop="label"
          tree-node-label-prop="fullName"
          v-model:value="formData.scopeId"
        />
      </FormItem>
      <FormItem
        v-if="formData.scopeType === 'DEFINITION'"
        label="流程定义"
        name="scopeId"
        :rules="formRules.scopeId"
      >
        <Select
          class="w-full"
          :get-popup-container="getPopupContainer"
          placeholder="请选择流程定义"
          :options="definitionOptions"
          show-search
          option-filter-prop="label"
          v-model:value="formData.scopeId"
        />
      </FormItem>
      <FormItem label="生效时间" name="dateRange" :rules="formRules.dateRange">
        <DateRangePicker
          class="w-full"
          format="YYYY-MM-DD HH:mm:ss"
          show-time
          v-model:value="formData.dateRange"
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
        <Textarea
          allow-clear
          class="w-full"
          placeholder="委托事由（可选，搜索时按备注关键字匹配）"
          v-model:value="formData.remark"
        />
      </FormItem>
    </Form>
    <DelegatorPicker mode="single" @finish="handleDelegatorPicked" />
    <DelegatePicker mode="single" @finish="handleDelegatePicked" />
  </BasicModal>
</template>
