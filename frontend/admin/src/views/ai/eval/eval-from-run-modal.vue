<script setup lang="ts">
import type { AiEvalFromRunRequestPayload } from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { aiEvalCreateFromRun } from '@/api/ai/eval';
import { useVbenModal } from '@/components';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem, Input, Spin } from 'antdv-next';

const emit = defineEmits<{ created: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface FormData {
  expectation?: string;
  name?: string;
}

interface ModalData {
  runId?: number | string;
  runKey?: string;
}

const formInstance = ref<FormInstance>();
const formData = ref<FormData>({});
const runId = ref<string>();
const sourceLabel = ref('');

const [BasicModal, modalApi] = useVbenModal({
  onClosed: reset,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    reset();
    const data = modalApi.getData() as ModalData;
    runId.value = data?.runId != null ? String(data.runId) : undefined;
    sourceLabel.value = data?.runKey ?? '';
    return null;
  },
});

function reset() {
  formData.value = {};
  runId.value = undefined;
  sourceLabel.value = '';
}

async function handleConfirm() {
  if (!runId.value) {
    return;
  }
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const payload: AiEvalFromRunRequestPayload = {
      runId: runId.value,
      label: formData.value.name!.trim(),
      expectation: formData.value.expectation?.trim() || null,
    };
    await aiEvalCreateFromRun(payload);
    window.message.success(t('pages.ai.eval.fromRunSuccess'));
    emit('created');
    modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="$t('pages.ai.eval.fromRunTitle')" :width="560">
    <Spin size="large">
      <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
        <FormItem :label="$t('pages.ai.eval.fromRunSourceRun')">
          <Input
            :value="sourceLabel || runId"
            disabled
            :placeholder="$t('pages.ai.eval.fromRunSourceRun')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.eval.fromRunName')"
          :rules="[
            { message: $t('pages.ai.eval.fromRunName'), required: true },
          ]"
          name="name"
        >
          <Input
            v-model:value="formData.name"
            :placeholder="$t('pages.ai.eval.setNamePlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.eval.fromRunExpectation')"
          name="expectation"
        >
          <Input
            v-model:value="formData.expectation"
            :placeholder="$t('pages.ai.eval.fromRunExpectationPlaceholder')"
          />
          <div class="text-muted-foreground mt-1 text-xs">
            {{ $t('pages.ai.eval.fromRunExpectationHint') }}
          </div>
        </FormItem>
      </Form>
    </Spin>
  </BasicModal>
</template>
