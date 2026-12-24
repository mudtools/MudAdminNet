<script setup lang="ts">
import type { AiAgent, AiAgentVersion } from '@/api/ai/agent/model';
import type { ID, PageQuery } from '@/api/common';
import type {
  AiEvalSetCreateRequestPayload,
  AiWorkflowRunSummary,
} from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiAgentList, aiAgentVersions } from '@/api/ai/agent';
import {
  AI_EVAL_SET_LIMIT,
  aiEvalCreateFromRuns,
  aiEvalSourceRuns,
} from '@/api/ai/eval';
import { useVbenModal } from '@/components';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Empty,
  Form,
  FormItem,
  Input,
  InputNumber,
  Select,
  Spin,
} from 'antdv-next';

const emit = defineEmits<{ created: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface FormData {
  agentId?: string;
  agentVersionId?: string;
  description?: string;
  name?: string;
  sourceRunIds: string[];
  threshold: number;
}

const formInstance = ref<FormInstance>();
const formData = ref<FormData>({ sourceRunIds: [], threshold: 0.6 });

const agents = ref<AiAgent[]>([]);
const versions = ref<AiAgentVersion[]>([]);
const sourceRuns = ref<AiWorkflowRunSummary[]>([]);
const loadingAgents = ref(false);
const loadingVersions = ref(false);
const loadingRuns = ref(false);

const agentOptions = computed(() =>
  agents.value.map((agent) => ({
    label: agent.name,
    value: String(agent.id),
  })),
);

const versionOptions = computed(() =>
  versions.value.map((version) => ({
    label: `v${version.versionNo}${version.publishedAt ? '' : ''}`,
    value: String(version.id),
  })),
);

const runOptions = computed(() =>
  sourceRuns.value.map((run) => ({
    label: `${run.runKey} · ${run.status}`,
    value: String(run.runId),
  })),
);

async function loadAgents(presetAgentId?: ID) {
  loadingAgents.value = true;
  try {
    const query: PageQuery = { pageNum: 1, pageSize: 200 };
    const result = await aiAgentList(query);
    agents.value = result?.rows ?? [];
    if (presetAgentId != null) {
      formData.value.agentId = String(presetAgentId);
      await onAgentChange(formData.value.agentId);
    }
  } catch (error) {
    console.error(error);
  } finally {
    loadingAgents.value = false;
  }
}

async function onAgentChange(agentId: string) {
  formData.value.agentVersionId = undefined;
  formData.value.sourceRunIds = [];
  versions.value = [];
  sourceRuns.value = [];

  loadingVersions.value = true;
  try {
    const list = await aiAgentVersions(agentId as ID);
    // 只允许选已发布版本：草稿与归档快照不参与离线回归
    versions.value = (list ?? []).filter(
      (version) => version.status === 'Published',
    );
    const first = versions.value[0];
    if (first) {
      formData.value.agentVersionId = String(first.id);
    }
  } catch (error) {
    console.error(error);
  } finally {
    loadingVersions.value = false;
  }

  loadingRuns.value = true;
  try {
    const runs = await aiEvalSourceRuns({
      agentId,
      limit: AI_EVAL_SET_LIMIT,
    });
    sourceRuns.value = (runs ?? []).filter(
      (run) => run.orchestrationMode === 'graph',
    );
  } catch (error) {
    console.error(error);
  } finally {
    loadingRuns.value = false;
  }
}

const [BasicModal, modalApi] = useVbenModal({
  onClosed: resetForm,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    resetForm();
    const data = modalApi.getData() as { agentId?: ID };
    await loadAgents(data?.agentId);
    return null;
  },
});

function resetForm() {
  formData.value = { sourceRunIds: [], threshold: 0.6 };
  versions.value = [];
  sourceRuns.value = [];
}

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const payload: AiEvalSetCreateRequestPayload = {
      agentId: formData.value.agentId!,
      agentVersionId: formData.value.agentVersionId!,
      description: formData.value.description?.trim() || null,
      name: formData.value.name!.trim(),
      sourceRunIds: formData.value.sourceRunIds,
      threshold: formData.value.threshold,
    };
    await aiEvalCreateFromRuns(payload);
    window.message.success(t('pages.ai.eval.createSuccess'));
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
  <BasicModal :title="$t('pages.ai.eval.createSet')" :width="720">
    <Spin :spinning="loadingAgents" size="large">
      <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
        <FormItem
          :label="$t('pages.ai.eval.setName')"
          :rules="[{ message: $t('pages.ai.eval.setName'), required: true }]"
          name="name"
        >
          <Input
            v-model:value="formData.name"
            :placeholder="$t('pages.ai.eval.setNamePlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.eval.setDescription')"
          name="description"
        >
          <Input v-model:value="formData.description" />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.eval.selectAgent')"
          :rules="[
            { message: $t('pages.ai.eval.selectAgent'), required: true },
          ]"
          name="agentId"
        >
          <Select
            v-model:value="formData.agentId"
            :options="agentOptions"
            :placeholder="$t('pages.ai.eval.selectAgentPlaceholder')"
            show-search
            @change="onAgentChange"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.eval.selectVersion')"
          :rules="[
            { message: $t('pages.ai.eval.selectVersion'), required: true },
          ]"
          name="agentVersionId"
        >
          <Select
            v-model:value="formData.agentVersionId"
            :options="versionOptions"
            :placeholder="$t('pages.ai.eval.selectVersion')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.eval.selectSourceRuns')"
          :rules="[
            {
              message: $t('pages.ai.eval.selectSourceRuns'),
              required: true,
              type: 'array',
            },
          ]"
          name="sourceRunIds"
        >
          <Select
            v-model:value="formData.sourceRunIds"
            :disabled="!formData.agentId"
            :loading="loadingRuns"
            :options="runOptions"
            :placeholder="
              sourceRuns.length === 0 && !loadingRuns
                ? $t('pages.ai.eval.sourceRunsEmpty')
                : $t('pages.ai.eval.selectSourceRuns')
            "
            max-tag-count="responsive"
            mode="multiple"
            show-search
          />
        </FormItem>
        <FormItem :label="$t('pages.ai.eval.threshold')" name="threshold">
          <div class="flex items-center gap-3">
            <InputNumber
              v-model:value="formData.threshold"
              :max="1"
              :min="0"
              :step="0.05"
              class="w-40"
            />
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.ai.eval.thresholdHint') }}
            </span>
          </div>
        </FormItem>
      </Form>
      <Empty
        v-if="!loadingRuns && formData.agentId && sourceRuns.length === 0"
        class="py-6"
        :description="$t('pages.ai.eval.sourceRunsEmpty')"
      />
    </Spin>
  </BasicModal>
</template>
