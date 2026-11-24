<!--
  重置流水弹窗：先展示当前计数器，再要求填写原因（落操作日志）。
  仅对含流水段且不要求唯一的规则可用；重置后已发出的编号可能重复，界面需明确提示。
-->
<script setup lang="ts">
import type { SysBillRuleSequence } from '@/api/system/bill-rule/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import {
  billRuleResetSequence,
  billRuleSequence,
} from '@/api/system/bill-rule';
import { useVbenModal } from '@/components';
import { FormTextArea as TextArea } from '@/components/global/form';
import { FORM_LABEL_COL } from '@/constants';
import { $t } from '@/locales';
import { formatDateTime } from '@/utils';
import { Alert, Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

type Target = {
  id?: number;
  ruleCode?: string;
  ruleName?: string;
};

const target = ref<Target>({});
const sequence = ref<null | SysBillRuleSequence>(null);
const sequenceLoading = ref(false);
const reason = ref('');
const formInstance = ref<FormInstance>();

const formRules = ref<AntdFormRules<{ reason: string }>>({
  reason: [
    { required: true, message: $t('ui.formRules.required') },
    { max: 500, message: '重置原因不能超过 500 个字符' },
  ],
});

const [BasicModal, modalApi] = useVbenModal({
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    target.value = (modalApi.getData() as Target | undefined) ?? {};
    void loadSequence();
  },
});

async function loadSequence() {
  if (!target.value.id) {
    sequence.value = null;
    return;
  }
  sequenceLoading.value = true;
  try {
    sequence.value = await billRuleSequence(target.value.id);
  } finally {
    sequenceLoading.value = false;
  }
}

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    if (!target.value.id) {
      return;
    }
    await billRuleResetSequence({
      id: target.value.id,
      reason: reason.value,
    });
    emit('reload');
    await modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  target.value = {};
  sequence.value = null;
  reason.value = '';
  formInstance.value?.resetFields();
}
</script>

<template>
  <BasicModal title="重置流水" :width="560">
    <div class="flex flex-col gap-3">
      <Alert
        show-icon
        type="warning"
        message="重置后流水将从起始值重新取号，已发出的编号可能重复，请确认后再操作。"
      />
      <div class="text-sm">
        规则：{{ target.ruleName }}（{{ target.ruleCode }}）
      </div>
      <div
        v-if="sequence"
        class="text-secondary flex flex-wrap gap-x-6 gap-y-1 text-sm"
      >
        <span>当前流水：{{ sequence.currentValue }}</span>
        <span>流水位数：{{ sequence.serialWidth }}</span>
        <span>当前周期：{{ sequence.currentPeriod || '—' }}</span>
        <span>
          最后发号：{{
            sequence.lastIssuedTime
              ? formatDateTime(sequence.lastIssuedTime)
              : '—'
          }}
        </span>
      </div>
      <div v-else-if="!sequenceLoading" class="text-secondary text-sm">
        该规则暂无计数器记录，重置后按起始值取号。
      </div>
      <Form ref="formInstance" :model="{ reason }" :label-col="FORM_LABEL_COL">
        <FormItem label="重置原因" name="reason" :rules="formRules.reason">
          <TextArea
            allow-clear
            :maxlength="500"
            :rows="3"
            placeholder="例如：测试环境数据清理"
            v-model:value="reason"
          />
        </FormItem>
      </Form>
    </div>
  </BasicModal>
</template>
