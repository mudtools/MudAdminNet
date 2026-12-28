<script setup lang="ts">
import type { AiModel } from '@/api/ai/model/model';
import type { ID } from '@/api/common';
import type {
  AiEvalBatchRunRequestPayload,
  AiEvalReplayMode,
  AiEvalRunView,
} from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiEvalBatchRun } from '@/api/ai/eval';
import { aiModelList } from '@/api/ai/model';
import { useVbenModal } from '@/components';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Checkbox,
  Empty,
  Form,
  FormItem,
  Input,
  Select,
  Space,
  Spin,
} from 'antdv-next';

const emit = defineEmits<{ created: [run: AiEvalRunView] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface ModalData {
  casesCount?: number;
  setId?: ID;
  setName?: string;
}

interface StrategyRow {
  label: string;
  modelKey?: string;
  replayMode: AiEvalReplayMode;
  citationFocused: boolean;
}

const formInstance = ref<FormInstance>();
const setId = ref<ID>();
const setName = ref('');
const casesCount = ref(0);
const strategies = ref<StrategyRow[]>([]);
const models = ref<AiModel[]>([]);

const modelOptions = computed(() =>
  models.value.map((model) => ({
    label: `${model.displayName}（${model.modelKey}）`,
    value: model.modelKey,
  })),
);

const replayModeItems = computed(() => [
  { label: t('pages.ai.eval.replayModeLive'), value: 'live' as const },
  {
    label: t('pages.ai.eval.replayModeRecorded'),
    value: 'recorded' as const,
  },
]);

const canSubmit = computed(
  () =>
    setId.value != null &&
    strategies.value.length > 0 &&
    strategies.value.every(
      (strategy) => strategy.label.trim() && strategy.modelKey,
    ),
);

function addStrategy() {
  strategies.value.push({
    label: '',
    modelKey: undefined,
    replayMode: 'live',
    citationFocused: false,
  });
}

function removeStrategy(index: number) {
  strategies.value.splice(index, 1);
}

async function loadModels() {
  try {
    const result = await aiModelList({
      pageNum: 1,
      pageSize: 100,
      status: '0',
    });
    models.value = result?.rows ?? [];
  } catch (error) {
    console.error(error);
    models.value = [];
  }
}

const [BasicModal, modalApi] = useVbenModal({
  onClosed: reset,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    reset();
    const data = modalApi.getData() as ModalData;
    setId.value = data?.setId;
    setName.value = data?.setName ?? '';
    casesCount.value = data?.casesCount ?? 0;
    addStrategy();
    await loadModels();
    return null;
  },
});

function reset() {
  setId.value = undefined;
  setName.value = '';
  casesCount.value = 0;
  strategies.value = [];
}

async function handleConfirm() {
  if (!canSubmit.value) {
    window.message.warning(t('pages.ai.eval.noStrategies'));
    return;
  }
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const payload: AiEvalBatchRunRequestPayload = {
      strategies: strategies.value.map((strategy) => ({
        label: strategy.label.trim(),
        modelKey: strategy.modelKey!,
        replayMode: strategy.replayMode,
        citationFocused: strategy.citationFocused,
      })),
    };
    const run = await aiEvalBatchRun(setId.value!, payload);
    window.message.success(t('pages.ai.eval.batchRunStarted'));
    modalApi.close();
    emit('created', run);
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="$t('pages.ai.eval.runSet')" :width="760">
    <Spin size="large">
      <div class="text-muted-foreground mb-3 text-sm">
        {{ setName }} · {{ $t('pages.ai.eval.columnCases') }}:
        {{ casesCount }}
      </div>
      <Form ref="formInstance" :label-col="FORM_LABEL_COL">
        <div class="flex flex-col gap-4">
          <div
            v-for="(strategy, index) in strategies"
            :key="index"
            class="flex flex-col gap-2 rounded-lg border p-3"
          >
            <FormItem :label="$t('pages.ai.eval.strategyLabel')" required>
              <Input v-model:value="strategy.label" />
            </FormItem>
            <FormItem :label="$t('pages.ai.eval.modelKey')" required>
              <Select
                v-model:value="strategy.modelKey"
                :options="modelOptions"
                show-search
              />
            </FormItem>
            <FormItem :label="$t('pages.ai.eval.replayMode')">
              <div class="flex flex-col gap-1">
                <Select
                  v-model:value="strategy.replayMode"
                  :options="replayModeItems"
                />
                <span class="text-muted-foreground text-xs">
                  {{ $t('pages.ai.eval.replayModeHint') }}
                </span>
              </div>
            </FormItem>
            <FormItem :label="$t('pages.ai.eval.citationFocused')">
              <div class="flex flex-col gap-1">
                <Checkbox v-model:checked="strategy.citationFocused">
                  {{ $t('pages.ai.eval.citationFocusedHint') }}
                </Checkbox>
              </div>
            </FormItem>
            <Space>
              <Button danger size="small" @click="removeStrategy(index)">
                {{ $t('pages.ai.eval.removeStrategy') }}
              </Button>
            </Space>
          </div>
          <Empty
            v-if="strategies.length === 0"
            :description="$t('pages.ai.eval.noStrategies')"
          />
        </div>
      </Form>
      <Button class="mt-3" @click="addStrategy">
        {{ $t('pages.ai.eval.addStrategy') }}
      </Button>
    </Spin>
  </BasicModal>
</template>
