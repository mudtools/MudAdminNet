<script setup lang="ts">
import type { AntdFormRules } from '@/types/form';
import type { AiQuotaEffectiveVo } from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiModelList } from '@/api/ai/model';
import { aiQuotaEffective } from '@/api/ai/quota';
import { useVbenModal } from '@/components';
import { FormSelect as Select } from '@/components/global/form';
import { getPopupContainer } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { formLabelCol } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem, Table, Tag } from 'antdv-next';

import QuotaSubjectField from './quota-subject-field.vue';

/**
 * 额度试算：指定用户与模型，展示最终生效上限、命中档位与全部候选链路，
 * 用于解释「为什么这个人是这个额度」（含被取严淘汰的更宽/更严候选）。
 */
const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface FormData {
  modelKey?: string;
  userId?: string;
}

const formInstance = ref<FormInstance>();
const formData = ref<FormData>({});
const modelOptions = ref<{ label: string; value: string }[]>([]);
const result = ref<AiQuotaEffectiveVo>();

const formRules = computed<AntdFormRules<FormData>>(() => ({
  modelKey: [{ message: t('pages.ai-quota.modelRequired'), required: true }],
  userId: [{ message: t('pages.ai-quota.subjectRequired'), required: true }],
}));

const columns = computed(() => [
  {
    dataIndex: 'source',
    key: 'source',
    title: t('pages.ai-quota.effectiveSource'),
    width: 190,
  },
  {
    dataIndex: 'subjectName',
    key: 'subjectName',
    title: t('pages.ai-quota.subjectLabel'),
  },
  {
    dataIndex: 'callLimit',
    key: 'callLimit',
    title: t('pages.ai-quota.columnCallLimit'),
    width: 120,
  },
  {
    dataIndex: 'tokenLimit',
    key: 'tokenLimit',
    title: t('pages.ai-quota.columnTokenLimit'),
    width: 140,
  },
  { key: 'applied', title: t('pages.ai-quota.effectiveApplied'), width: 140 },
]);

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { markInitialized, resetInitialized } = useBeforeCloseDiff({
  initializedGetter: customFormValueGetter,
  currentGetter: customFormValueGetter,
});

const [BasicModal, modalApi] = useVbenModal({
  onClosed: handleClosed,
  onConfirm: handleTrial,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    try {
      result.value = undefined;
      formData.value = {};
      await loadModelOptions();
      await markInitialized();
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function loadModelOptions() {
  try {
    const list = await aiModelList({
      modelType: 'Chat',
      pageNum: 1,
      pageSize: 200,
    });
    modelOptions.value = (list.rows ?? []).map((item) => ({
      label: `${item.displayName}（${item.modelKey}）`,
      value: item.modelKey,
    }));
  } catch (error) {
    console.error(error);
  }
}

async function handleTrial() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    result.value = await aiQuotaEffective(
      formData.value.userId as string,
      formData.value.modelKey as string,
    );
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

function limitText(value: number) {
  return value > 0 ? String(value) : t('pages.ai-quota.unlimited');
}

function handleClosed() {
  formData.value = {};
  result.value = undefined;
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="t('pages.ai-quota.effectiveTitle')" :width="880">
    <Form
      ref="formInstance"
      :label-col="formLabelCol(120)"
      :model="formData"
      class="grid grid-cols-1 gap-x-4 lg:grid-cols-2"
    >
      <FormItem
        :label="t('pages.ai-quota.userTargetLabel')"
        :rules="formRules.userId"
        name="userId"
      >
        <QuotaSubjectField v-model="formData.userId" subject-type="User" />
      </FormItem>
      <FormItem
        :label="t('pages.ai-quota.modelLabel')"
        :rules="formRules.modelKey"
        name="modelKey"
      >
        <Select
          v-model:value="formData.modelKey"
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="modelOptions"
          :placeholder="t('pages.ai-quota.modelPlaceholder')"
        />
      </FormItem>
    </Form>

    <template v-if="result">
      <Alert class="mb-3" type="info">
        <template #message>
          {{
            t('pages.ai-quota.effectiveSummary', {
              call: limitText(result.callLimit),
              source: result.sourceName,
              token: limitText(result.tokenLimit),
            })
          }}
        </template>
      </Alert>
      <Table
        :columns="columns"
        :data-source="result.contributors"
        :pagination="false"
        :row-key="
          (record: { source: string; subjectId: string | number }) =>
            `${record.source}-${record.subjectId}`
        "
        size="small"
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'source'">
            <span>{{ record.sourceName }}</span>
          </template>
          <template v-else-if="column.key === 'applied'">
            <Tag v-if="record.appliedCall" color="green">
              {{ t('pages.ai-quota.effectiveAppliedCall') }}
            </Tag>
            <Tag v-if="record.appliedToken" color="blue">
              {{ t('pages.ai-quota.effectiveAppliedToken') }}
            </Tag>
            <span
              v-if="!record.appliedCall && !record.appliedToken"
              class="text-muted-foreground"
            >
              {{ t('pages.ai-quota.effectiveNotApplied') }}
            </span>
          </template>
          <template v-else-if="column.key === 'subjectName'">
            <span>
              {{
                record.subjectName ||
                (record.subjectType === 'Global'
                  ? t('pages.ai-quota.globalDefault')
                  : '-')
              }}
            </span>
          </template>
        </template>
      </Table>
    </template>
  </BasicModal>
</template>
