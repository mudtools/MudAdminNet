<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type { CategoryTree } from '@/api/workflow/category/model';
import type { FlowDelegateForm } from '@/api/workflow/delegate/model';
import type { AntdFormRules } from '@/types/form';
import type { SelectorItem } from '@mud/selectors';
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
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { $t } from '@/locales';
import { addFullName, getPopupContainer } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { toIsoString } from '@mud/foundation';
import { SelectorDialog } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { DateRangePicker, Form, FormItem, RadioGroup } from 'antdv-next';
import dayjs, { Dayjs } from 'dayjs';

import { enabledOptions, scopeOptions } from './data';

const emit = defineEmits<{ reload: [] }>();
const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};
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

const scopeRadioOptions = computed(() =>
  scopeOptions.map((item) => ({ ...item, label: t(item.label) })),
);
const enabledRadioOptions = computed(() =>
  enabledOptions.map((item) => ({ ...item, label: t(item.label) })),
);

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
          return Promise.reject(
            new Error(t('pages.workflow.delegate.selfDelegationError')),
          );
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
        return Promise.reject(
          new Error(t('pages.workflow.delegate.scopeRequired')),
        );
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
          : Promise.reject(
              new Error(t('pages.workflow.delegate.endAfterStart')),
            );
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

const userSource = createUserSelectorSource();
const userPick = ref<null | { apply: (user: User) => void; title: string }>(
  null,
);
const userPickOpen = ref(false);

function openUserPick(apply: (user: User) => void, title: string) {
  userPick.value = { apply, title };
  userPickOpen.value = true;
}

function handleUserPicked(items: SelectorItem[]) {
  const user = items[0]?.raw as undefined | User;
  if (user) {
    userPick.value?.apply(user);
  }
  userPickOpen.value = false;
}

function applyDelegator(picked: User) {
  formData.value.delegatorId = picked.userId;
  formData.value.delegatorName = picked.nickName;
}

function applyDelegate(picked: User) {
  formData.value.delegateId = picked.userId;
  formData.value.delegateName = picked.nickName;
}

function openDelegatorPicker() {
  openUserPick(applyDelegator, t('pages.workflow.delegate.delegator'));
}

function openDelegatePicker() {
  openUserPick(applyDelegate, t('pages.workflow.delegate.delegate'));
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
    try {
      await formInstance.value?.validate();
    } catch {
      return;
    }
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
    if (error instanceof Error) {
      window.message.error(
        error.message || $t('pages.workflow.delegate.submitFailed'),
      );
    }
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
          :label="$t('pages.workflow.delegate.delegator')"
          name="delegatorId"
          :rules="formRules.delegatorId"
        >
          <Input
            class="w-full cursor-pointer"
            :placeholder="$t('pages.workflow.delegate.delegatorPlaceholder')"
            read-only
            :value="formData.delegatorName"
            @click="openDelegatorPicker"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.workflow.delegate.delegate')"
          name="delegateId"
          :rules="formRules.delegateId"
        >
          <Input
            class="w-full cursor-pointer"
            :placeholder="$t('pages.workflow.delegate.delegatePlaceholder')"
            read-only
            :value="formData.delegateName"
            @click="openDelegatePicker"
          />
        </FormItem>
      </div>
      <FormItem :label="$t('pages.workflow.delegate.scope')" name="scopeType">
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="scopeRadioOptions"
          v-model:value="formData.scopeType"
          @change="handleScopeTypeChange"
        />
      </FormItem>
      <FormItem
        v-if="formData.scopeType === 'CATEGORY'"
        :label="$t('pages.workflow.delegate.flowCategory')"
        name="scopeId"
        :rules="formRules.scopeId"
      >
        <TreeSelect
          class="w-full"
          :field-names="{ label: 'label', value: 'id' }"
          :get-popup-container="getPopupContainer"
          :list-height="300"
          :placeholder="$t('pages.workflow.delegate.flowCategoryPlaceholder')"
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
        :label="$t('pages.workflow.delegate.flowDefinition')"
        name="scopeId"
        :rules="formRules.scopeId"
      >
        <Select
          class="w-full"
          :get-popup-container="getPopupContainer"
          :placeholder="$t('pages.workflow.delegate.flowDefinitionPlaceholder')"
          :options="definitionOptions"
          show-search
          option-filter-prop="label"
          v-model:value="formData.scopeId"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.delegate.effectiveTime')"
        name="dateRange"
        :rules="formRules.dateRange"
      >
        <DateRangePicker
          class="w-full"
          format="YYYY-MM-DD HH:mm:ss"
          show-time
          v-model:value="formData.dateRange"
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
        :label="$t('pages.workflow.delegate.remark')"
        name="remark"
        class="items-start"
      >
        <Textarea
          allow-clear
          class="w-full"
          :placeholder="$t('pages.workflow.delegate.remarkPlaceholder')"
          v-model:value="formData.remark"
        />
      </FormItem>
    </Form>
    <SelectorDialog
      v-model:open="userPickOpen"
      :columns="userSelectorColumns(t)"
      :labels="userSelectorLabels(t)"
      mode="single"
      :source="userSource"
      :status-options="userStatusOptions(t)"
      :title="userPick?.title ?? ''"
      @finish="handleUserPicked"
    />
  </BasicModal>
</template>
