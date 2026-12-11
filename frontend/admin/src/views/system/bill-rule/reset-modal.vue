<!--
  重置流水弹窗：先展示当前计数器，再要求填写原因（落操作日志）。
  仅对含流水段且不要求唯一的规则可用；重置后已发出的编号可能重复，界面需明确提示。
-->
<script setup lang="ts">
import type { ID } from '@/api/common';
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
import { FORM_LABEL_COL, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

type Target = {
  id?: ID;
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
    { required: true, message: t('ui.formRules.required') },
    {
      max: 500,
      message: t('pages.system.billRule.reset.reasonMax'),
    },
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
  <BasicModal :title="$t('pages.system.billRule.resetSerial')" :width="560">
    <div class="flex flex-col gap-3">
      <Alert
        show-icon
        type="warning"
        :message="$t('pages.system.billRule.reset.warning')"
      />
      <div class="text-sm">
        {{
          $t('pages.system.billRule.reset.ruleInfo', {
            name: target.ruleName ?? '',
            code: target.ruleCode ?? '',
          })
        }}
      </div>
      <div
        v-if="sequence"
        class="text-secondary flex flex-wrap gap-x-6 gap-y-1 text-sm"
      >
        <span>
          {{
            $t('pages.system.billRule.reset.currentValue', {
              value: sequence.currentValue,
            })
          }}
        </span>
        <span>
          {{
            $t('pages.system.billRule.reset.serialWidth', {
              value: sequence.serialWidth,
            })
          }}
        </span>
        <span>
          {{
            $t('pages.system.billRule.reset.currentPeriod', {
              value: sequence.currentPeriod || '—',
            })
          }}
        </span>
        <span>
          {{
            $t('pages.system.billRule.reset.lastIssuedTime', {
              value: sequence.lastIssuedTime
                ? formatDateTime(sequence.lastIssuedTime)
                : '—',
            })
          }}
        </span>
      </div>
      <div v-else-if="!sequenceLoading" class="text-secondary text-sm">
        {{ $t('pages.system.billRule.reset.empty') }}
      </div>
      <Form ref="formInstance" :model="{ reason }" :label-col="FORM_LABEL_COL">
        <FormItem
          :label="$t('pages.system.billRule.reset.reason')"
          name="reason"
          :rules="formRules.reason"
        >
          <TextArea
            allow-clear
            :maxlength="500"
            :rows="3"
            :placeholder="$t('pages.system.billRule.reset.reasonPlaceholder')"
            v-model:value="reason"
          />
        </FormItem>
      </Form>
    </div>
  </BasicModal>
</template>
