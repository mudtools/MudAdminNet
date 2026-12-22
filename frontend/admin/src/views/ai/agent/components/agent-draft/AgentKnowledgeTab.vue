<script lang="ts" setup>
import { computed } from 'vue';

import {
  FormInputNumber,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { ModelSelect } from '@/components/model-select';
import {
  createKnowledgeSelectorSource,
  knowledgeSelectorColumns,
  knowledgeStatusOptions,
} from '@/components/selectors';
import { SelectorField } from '@mud/ui/business/selector';
import { Col, FormItem, Row, Segmented, Switch } from 'antdv-next';

import { useAgentDraftContext } from '../../composables/agent-draft-context';

defineOptions({ name: 'AgentKnowledgeTab' });

const { draft, form, options, t } = useAgentDraftContext();
const { handleRecallChange, numericRules, setKnowledgeIds } = draft;
const { rerankOptions, schemaLimit } = options;

/** 知识库绑定走通用选择器：名称、状态、文档数均由数据源提供 */
const knowledgeSource = createKnowledgeSelectorSource();

/** 选择器以字符串主键工作，落库字段仍是 ID[]，在边界上做一次归一 */
const knowledgeKeys = computed(() => form.knowledgeIds.map((id) => String(id)));

/** 检索模式选项与后端 AiRetrievalModes 对齐；文案走 i18n，不在组件内硬编码 */
const retrievalModeOptions = computed(() => [
  { label: t('pages.ai.agent.retrievalModePrefetch'), value: 'prefetch' },
  { label: t('pages.ai.agent.retrievalModeAgentic'), value: 'agentic' },
]);

/** 检索深度仅多步检索生效；关闭召回或预注入模式下禁用 */
const agenticDepthOptions = computed(() => [
  { label: t('pages.ai.agent.agenticDepthLow'), value: 'low' },
  { label: t('pages.ai.agent.agenticDepthMedium'), value: 'medium' },
  { label: t('pages.ai.agent.agenticDepthHigh'), value: 'high' },
]);
</script>

<template>
  <div>
    <FormItem
      :label="t('pages.ai.agent.knowledgeIds')"
      name="knowledgeIds"
      :tooltip="t('pages.ai.agent.knowledgeExtra')"
    >
      <SelectorField
        :columns="knowledgeSelectorColumns(t)"
        default-status="0"
        mode="multiple"
        :max-select="schemaLimit(['knowledge'], 'ids', 'maxItems', 100)"
        :model-value="knowledgeKeys"
        :placeholder="t('pages.ai.agent.knowledgePlaceholder')"
        :source="knowledgeSource"
        :status-options="knowledgeStatusOptions(t)"
        :title="t('pages.ai.agent.knowledgeIds')"
        @update:model-value="setKnowledgeIds"
      />
    </FormItem>
    <Row :gutter="16">
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.recallEnabled')"
          name="recallEnabled"
          :tooltip="t('pages.ai.agent.recallEnabledExtra')"
        >
          <Switch
            v-model:checked="form.recallEnabled"
            @change="handleRecallChange"
          />
        </FormItem>
      </Col>
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.strictNoHit')"
          name="strictNoHit"
          :tooltip="t('pages.ai.agent.strictNoHitExtra')"
        >
          <Switch
            v-model:checked="form.strictNoHit"
            :disabled="!form.recallEnabled"
          />
        </FormItem>
      </Col>
    </Row>
    <Row :gutter="16">
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.retrievalMode')"
          name="retrievalMode"
          :tooltip="t('pages.ai.agent.retrievalModeExtra')"
        >
          <Segmented
            v-model:value="form.retrievalMode"
            block
            :options="retrievalModeOptions"
            :disabled="!form.recallEnabled"
          />
        </FormItem>
      </Col>
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.agenticDepth')"
          name="agenticDepth"
          :tooltip="t('pages.ai.agent.agenticDepthExtra')"
        >
          <Segmented
            v-model:value="form.agenticDepth"
            block
            :options="agenticDepthOptions"
            :disabled="!form.recallEnabled || form.retrievalMode !== 'agentic'"
          />
        </FormItem>
      </Col>
    </Row>
    <Row :gutter="16">
      <Col :span="24">
        <FormItem
          :label="t('pages.ai.agent.rerankModel')"
          name="rerankModelKey"
          :tooltip="t('pages.ai.agent.rerankModelExtra')"
        >
          <ModelSelect
            v-model:value="form.rerankModelKey"
            purpose="Rerank"
            source="system"
            :options="rerankOptions"
            :disabled="!form.recallEnabled"
            allow-clear
            :placeholder="t('pages.ai.agent.rerankPlaceholder')"
          />
        </FormItem>
      </Col>
    </Row>
    <Row :gutter="16">
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.topK')"
          name="topK"
          :rules="numericRules.topK"
        >
          <FormInputNumber
            v-model:value="form.topK"
            style="width: 100%"
            :disabled="!form.recallEnabled"
            :max="schemaLimit(['knowledge'], 'topK', 'maximum', 50)"
            :min="schemaLimit(['knowledge'], 'topK', 'minimum', 1)"
          />
        </FormItem>
      </Col>
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.threshold')"
          name="threshold"
          :rules="numericRules.threshold"
        >
          <FormInputNumber
            v-model:value="form.threshold"
            style="width: 100%"
            :disabled="!form.recallEnabled"
            :max="schemaLimit(['knowledge'], 'threshold', 'maximum', 1)"
            :min="schemaLimit(['knowledge'], 'threshold', 'minimum', 0)"
            :step="0.05"
          />
        </FormItem>
      </Col>
    </Row>
    <FormItem :label="t('pages.ai.agent.noHitReply')" name="noHitReply">
      <TextArea
        v-model:value="form.noHitReply"
        :disabled="!form.recallEnabled"
        :maxlength="schemaLimit(['knowledge'], 'noHitReply', 'maxLength', 2000)"
        :rows="2"
        allow-clear
      />
    </FormItem>
  </div>
</template>
