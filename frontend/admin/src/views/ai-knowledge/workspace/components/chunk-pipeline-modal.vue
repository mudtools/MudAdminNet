<script setup lang="ts">
import type {
  AiKnowledgeChunkPipelineKind,
  AiKnowledgeChunkPipelinePayload,
} from '@/api/ai/knowledge/model';

import type { ID } from '@/api/common';

import { computed, reactive, ref, watch } from 'vue';

import { aiKnowledgeCreatePipeline } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { CHUNK_TARGET_MAX, CHUNK_TARGET_MIN } from '../../library/knowledge-form/fields';
import {
  PIPELINE_DSL_PRESETS,
  normalizePipelinePayload,
} from '../utils/pipeline-utils';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  Modal,
  RadioGroup,
  Select,
  TextArea,
} from 'antdv-next';

const props = defineProps<{
  knowledgeId: ID;
  open: boolean;
}>();

const emit = defineEmits<{
  created: [];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();
const canManage = hasAccessByCodes(['ai:knowledge:edit']);

type ParentChildMode = 'inherit' | 'off' | 'on';

interface PipelineFormState {
  chunkOverlapChars: null | number;
  chunkOverlapPercent: null | number;
  chunkTargetChars: null | number;
  chunkingPreset: null | string;
  dslJson: string;
  kind: AiKnowledgeChunkPipelineKind;
  name: string;
  parentChild: ParentChildMode;
  tableRowsPerChunk: null | number;
}

function defaultState(): PipelineFormState {
  return {
    chunkOverlapChars: null,
    chunkOverlapPercent: null,
    chunkTargetChars: null,
    chunkingPreset: null,
    dslJson: '',
    kind: 'template',
    name: '',
    parentChild: 'inherit',
    tableRowsPerChunk: null,
  };
}

const formRef = ref();
const submitting = ref(false);
const state = reactive<PipelineFormState>(defaultState());

const presetOptions = [
  { label: t('pages.ai.knowledge.presetPaper'), value: 'paper' },
  { label: t('pages.ai.knowledge.presetLaws'), value: 'laws' },
  { label: t('pages.ai.knowledge.presetTable'), value: 'table' },
  { label: t('pages.ai.knowledge.presetPresentation'), value: 'presentation' },
  { label: t('pages.ai.knowledge.presetOne'), value: 'one' },
  { label: t('pages.ai.knowledge.presetQa'), value: 'qa' },
];

const dslPresetOptions = computed(() =>
  Object.entries(PIPELINE_DSL_PRESETS).map(([value, json]) => ({
    json,
    label: t(`pages.ai.knowledge.pipelineDslPreset_${value}`),
    value,
  })),
);

watch(
  () => props.open,
  (open) => {
    if (!open) {
      return;
    }
    Object.assign(state, defaultState());
    formRef.value?.clearValidate?.();
  },
);

function fillDsl(json: string) {
  state.dslJson = json;
}

function validateLocally(): string {
  if (!state.name.trim()) {
    return t('pages.ai.knowledge.pipelineNameRequired');
  }
  if (state.name.trim().length > 100) {
    return t('pages.ai.knowledge.pipelineNameMaxLength');
  }
  if (state.kind === 'dsl') {
    if (!state.dslJson.trim()) {
      return t('pages.ai.knowledge.pipelineDslRequired');
    }
    try {
      JSON.parse(state.dslJson);
    } catch (caught) {
      return caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.pipelineDslInvalid');
    }
    return '';
  }

  if (
    state.chunkTargetChars !== null &&
    (state.chunkTargetChars < CHUNK_TARGET_MIN ||
      state.chunkTargetChars > CHUNK_TARGET_MAX)
  ) {
    return t('pages.ai.knowledge.chunkTargetExtra');
  }
  if (
    state.chunkOverlapChars !== null &&
    state.chunkOverlapChars < 0
  ) {
    return t('pages.ai.knowledge.chunkOverlapExtra');
  }
  if (
    state.chunkOverlapPercent !== null &&
    (state.chunkOverlapPercent < 0 || state.chunkOverlapPercent > 50)
  ) {
    return t('pages.ai.knowledge.chunkOverlapPercentExtra');
  }
  if (
    state.tableRowsPerChunk !== null &&
    (state.tableRowsPerChunk < 1 || state.tableRowsPerChunk > 1000)
  ) {
    return t('pages.ai.knowledge.pipelineTableRowsInvalid');
  }
  return '';
}

function toPayload(): AiKnowledgeChunkPipelinePayload {
  const normalized = normalizePipelinePayload({
    chunkOverlapChars: state.chunkOverlapChars,
    chunkOverlapPercent: state.chunkOverlapPercent,
    chunkTargetChars: state.chunkTargetChars,
    chunkingPreset: state.chunkingPreset,
    dslJson: state.dslJson,
    kind: state.kind,
    name: state.name,
    parentChild:
      state.parentChild === 'inherit'
        ? null
        : state.parentChild === 'on',
    tableRowsPerChunk: state.tableRowsPerChunk,
  });
  return normalized;
}

async function handleOk() {
  if (!canManage) {
    return;
  }
  const invalid = validateLocally();
  if (invalid) {
    return;
  }
  submitting.value = true;
  try {
    await aiKnowledgeCreatePipeline(props.knowledgeId, toPayload());
    messageSuccess();
    emit('created');
    emit('update:open', false);
  } catch (caught) {
    // 服务端领域异常已带可读原因（如未知预设、非法 DSL），直接透传
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.pipelineCreateFailed'),
    );
  } finally {
    submitting.value = false;
  }
}

function messageSuccess() {
  message.success(t('pages.ai.knowledge.pipelineCreated'));
}
</script>

<template>
  <Modal
    :open="open"
    :title="$t('pages.ai.knowledge.pipelineCreateTitle')"
    :width="640"
    @update:open="emit('update:open', $event)"
  >
    <Form
      ref="formRef"
      :model="state"
      class="pt-2"
      layout="vertical"
    >
      <Alert
        class="mb-3"
        :message="$t('pages.ai.knowledge.pipelineCreateHint')"
        show-icon
        type="info"
      />
      <FormItem
        :label="$t('pages.ai.knowledge.pipelineNameLabel')"
        name="name"
        required
      >
        <Input
          v-model:value="state.name"
          :maxlength="100"
          :placeholder="$t('pages.ai.knowledge.pipelineNamePlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.knowledge.pipelineKindLabel')"
        name="kind"
        required
      >
        <RadioGroup
          v-model:value="state.kind"
          :options="[
            {
              label: t('pages.ai.knowledge.pipelineKindTemplate'),
              value: 'template',
            },
            { label: t('pages.ai.knowledge.pipelineKindDsl'), value: 'dsl' },
          ]"
        />
      </FormItem>

      <template v-if="state.kind === 'template'">
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.knowledge.chunkingPresetLabel')"
            name="chunkingPreset"
          >
            <Select
              v-model:value="state.chunkingPreset"
              allow-clear
              :options="presetOptions"
              :placeholder="$t('pages.ai.knowledge.chunkingPresetInherit')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.knowledge.parentChildLabel')"
            name="parentChild"
          >
            <Select v-model:value="state.parentChild">
              <a-select-option value="inherit">
                {{ $t('pages.ai.knowledge.parentChildInherit') }}
              </a-select-option>
              <a-select-option value="on">
                {{ $t('pages.ai.knowledge.parentChildOn') }}
              </a-select-option>
              <a-select-option value="off">
                {{ $t('pages.ai.knowledge.parentChildOff') }}
              </a-select-option>
            </Select>
          </FormItem>
        </div>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.knowledge.chunkTargetLabel')"
            name="chunkTargetChars"
          >
            <InputNumber
              v-model:value="state.chunkTargetChars"
              class="w-full"
              :max="CHUNK_TARGET_MAX"
              :min="CHUNK_TARGET_MIN"
              :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.knowledge.chunkOverlapLabel')"
            name="chunkOverlapChars"
          >
            <InputNumber
              v-model:value="state.chunkOverlapChars"
              class="w-full"
              :min="0"
              :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
            />
          </FormItem>
        </div>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.knowledge.chunkOverlapPercentLabel')"
            name="chunkOverlapPercent"
          >
            <InputNumber
              v-model:value="state.chunkOverlapPercent"
              class="w-full"
              :max="50"
              :min="0"
              :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.knowledge.pipelineTableRowsLabel')"
            name="tableRowsPerChunk"
          >
            <InputNumber
              v-model:value="state.tableRowsPerChunk"
              class="w-full"
              :max="1000"
              :min="1"
              :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
            />
          </FormItem>
        </div>
      </template>

      <template v-else>
        <FormItem
          :label="$t('pages.ai.knowledge.pipelineDslLabel')"
          name="dslJson"
          required
        >
          <TextArea
            v-model:value="state.dslJson"
            :rows="7"
            :placeholder="$t('pages.ai.knowledge.pipelineDslPlaceholder')"
          />
        </FormItem>
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.ai.knowledge.pipelineDslPresetLabel') }}
          </span>
          <Button
            v-for="item in dslPresetOptions"
            :key="item.value"
            size="small"
            type="link"
            @click="fillDsl(item.json)"
          >
            {{ item.label }}
          </Button>
        </div>
      </template>
    </Form>

    <template #footer>
      <Button @click="emit('update:open', false)">
        {{ $t('pages.common.cancel') }}
      </Button>
      <Button
        :disabled="!canManage"
        :loading="submitting"
        type="primary"
        @click="handleOk"
      >
        {{ $t('pages.common.confirm') }}
      </Button>
    </template>
  </Modal>
</template>
