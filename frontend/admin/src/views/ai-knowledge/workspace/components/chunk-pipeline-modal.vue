<script setup lang="ts">
import type {
  AiKnowledgeChunkPipeline,
  AiKnowledgeChunkPipelineKind,
  AiKnowledgeChunkPipelinePayload,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, reactive, ref } from 'vue';

import { aiKnowledgeCreatePipeline } from '@/api/ai/knowledge';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  RadioGroup,
  Select,
  TextArea,
} from 'antdv-next';

import {
  CHUNK_TARGET_MAX,
  CHUNK_TARGET_MIN,
  CHUNKING_PRESET_ITEMS,
} from '../../library/knowledge-form/fields';
import {
  normalizePipelinePayload,
  PIPELINE_DSL_PRESETS,
} from '../utils/pipeline-utils';

const emit = defineEmits<{
  created: [];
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

const formInstance = ref<FormInstance>();
const state = reactive<PipelineFormState>(defaultState());

const presetOptions = computed(() =>
  // manual 是管线种类而非可固化模板，后端会拒绝；dsl 同理且不得加入 CHUNKING_PRESET_ITEMS
  CHUNKING_PRESET_ITEMS.filter((item) => item.value !== 'manual').map(
    (item) => ({ label: t(item.labelKey), value: item.value }),
  ),
);

const dslPresetOptions = computed(() =>
  Object.entries(PIPELINE_DSL_PRESETS).map(([value, json]) => ({
    json,
    label: t(`pages.ai.knowledge.pipelineDslPreset_${value}`),
    value,
  })),
);

const formRules: AntdFormRules<PipelineFormState> = {
  name: [
    { required: true, message: t('pages.ai.knowledge.pipelineNameRequired') },
    { max: 100, message: t('pages.ai.knowledge.pipelineNameMaxLength') },
  ],
  dslJson: [
    { required: true, message: t('pages.ai.knowledge.pipelineDslRequired') },
    {
      validator: async (_rule, value: string) => {
        try {
          JSON.parse(value ?? '');
        } catch (caught) {
          throw new Error(
            caught instanceof Error
              ? caught.message
              : t('pages.ai.knowledge.pipelineDslInvalid'),
            { cause: caught },
          );
        }
      },
    },
  ],
  chunkTargetChars: [
    {
      validator: async (_rule, value: null | number) => {
        if (value === null || value === undefined) {
          return;
        }
        if (value < CHUNK_TARGET_MIN || value > CHUNK_TARGET_MAX) {
          throw new Error(t('pages.ai.knowledge.chunkTargetExtra'));
        }
      },
    },
  ],
  chunkOverlapChars: [
    {
      validator: async (_rule, value: null | number) => {
        if (value === null || value === undefined) {
          return;
        }
        // 与后端 AiKnowledgeChunkSizing 同口径：重叠 < 目标且不超过目标一半
        if (value < 0) {
          throw new Error(t('pages.ai.knowledge.chunkOverlapExtra'));
        }
        const target = state.chunkTargetChars;
        if (target === null || target === undefined) {
          return;
        }
        if (value >= target) {
          throw new Error(t('pages.ai.knowledge.chunkOverlapExtra'));
        }
        if (value * 2 > target) {
          throw new Error(t('pages.ai.knowledge.chunkOverlapHalfExtra'));
        }
      },
    },
  ],
  chunkOverlapPercent: [
    {
      validator: async (_rule, value: null | number) => {
        if (value === null || value === undefined) {
          return;
        }
        if (value < 0 || value > 50) {
          throw new Error(t('pages.ai.knowledge.chunkOverlapPercentExtra'));
        }
      },
    },
  ],
  tableRowsPerChunk: [
    {
      validator: async (_rule, value: null | number) => {
        if (value === null || value === undefined) {
          return;
        }
        if (value < 1 || value > 1000) {
          throw new Error(t('pages.ai.knowledge.pipelineTableRowsInvalid'));
        }
      },
    },
  ],
};

const [BasicModal, modalApi] = useVbenModal({
  confirmDisabled: !canManage,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return;
    }
    Object.assign(state, defaultState());
    formInstance.value?.clearValidate();
    // 详情抽屉「复制为新版本」：以旧版本为底稿预填，提交后仍是新版本（版本不可变语义）
    const { source } = modalApi.getData<{
      knowledgeId: ID;
      source?: AiKnowledgeChunkPipeline;
    }>();
    if (source) {
      applySource(source);
    }
  },
  onConfirm: handleConfirm,
});

/** 模板快照（固定键序 JSON）→ 表单字段的反解；坏快照保持默认值，创建期服务端会再校验 */
function parseTemplateSnapshot(json: null | string | undefined) {
  if (!json) {
    return null;
  }
  try {
    return JSON.parse(json) as {
      overlap_chars?: number;
      overlap_percent?: number;
      parent_child?: boolean;
      preset?: string;
      table_rows_per_chunk?: number;
      target_chars?: number;
    };
  } catch {
    return null;
  }
}

function prettyJson(raw: null | string | undefined): string {
  if (!raw) {
    return '';
  }
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}

function applySource(source: AiKnowledgeChunkPipeline) {
  state.name = source.name;
  if (source.kind === 'dsl') {
    state.kind = 'dsl';
    state.dslJson = prettyJson(source.dslJson);
    return;
  }
  state.kind = 'template';
  const snapshot = parseTemplateSnapshot(source.templateSnapshotJson);
  if (!snapshot) {
    return;
  }
  state.chunkingPreset = snapshot.preset ?? null;
  state.chunkTargetChars = snapshot.target_chars ?? null;
  state.chunkOverlapChars = snapshot.overlap_chars ?? null;
  state.chunkOverlapPercent = snapshot.overlap_percent ?? null;
  state.parentChild =
    snapshot.parent_child === undefined
      ? 'inherit'
      : snapshot.parent_child
        ? 'on'
        : 'off';
  state.tableRowsPerChunk = snapshot.table_rows_per_chunk ?? null;
}

function fillDsl(json: string) {
  state.dslJson = json;
}

function toPayload(): AiKnowledgeChunkPipelinePayload {
  return normalizePipelinePayload({
    chunkOverlapChars: state.chunkOverlapChars,
    chunkOverlapPercent: state.chunkOverlapPercent,
    chunkTargetChars: state.chunkTargetChars,
    chunkingPreset: state.chunkingPreset,
    dslJson: state.dslJson,
    kind: state.kind,
    name: state.name,
    parentChild:
      state.parentChild === 'inherit' ? null : state.parentChild === 'on',
    tableRowsPerChunk: state.tableRowsPerChunk,
  });
}

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const { knowledgeId } = modalApi.getData<{ knowledgeId: ID }>();
    await aiKnowledgeCreatePipeline(knowledgeId, toPayload());
    message.success(t('pages.ai.knowledge.pipelineCreated'));
    emit('created');
    modalApi.close();
  } catch (caught) {
    // 表单校验失败已内联展示；服务端错误由请求层统一透出，这里只留排查日志
    console.error(caught);
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal
    :title="$t('pages.ai.knowledge.pipelineCreateTitle')"
    :width="640"
  >
    <Form ref="formInstance" :model="state" class="pt-2" layout="vertical">
      <Alert
        class="mb-3"
        :message="$t('pages.ai.knowledge.pipelineCreateHint')"
        show-icon
        type="info"
      />
      <FormItem
        :label="$t('pages.ai.knowledge.pipelineNameLabel')"
        name="name"
        :rules="formRules.name"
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
            :rules="formRules.chunkTargetChars"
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
            :rules="formRules.chunkOverlapChars"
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
            :rules="formRules.chunkOverlapPercent"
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
            :rules="formRules.tableRowsPerChunk"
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
          :rules="formRules.dslJson"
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
  </BasicModal>
</template>
