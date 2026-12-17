<script lang="ts" setup>
import { FormInputNumber, FormSelect } from '@/components/global/form';
import { ModelSelect } from '@/components/model-select';
import { Col, Collapse, CollapsePanel, FormItem, Row } from 'antdv-next';

import { useAgentDraftContext } from '../../composables/agent-draft-context';

defineOptions({ name: 'AgentRuntimeTab' });

const { createPrompt, draft, form, options, t } = useAgentDraftContext();
const { formRules, numericRules, runtimeAdvancedOpen, resetPromptVersion } =
  draft;
const { modelOptions, promptOptions, schemaLimit, topPMin } = options;

/** 推理档位与思考输出：空值表示不配置（沿用模型默认）。 */
const reasoningEffortOptions = [
  { label: t('pages.ai.agent.reasoningEffortNone'), value: 'none' },
  { label: t('pages.ai.agent.reasoningEffortLow'), value: 'low' },
  { label: t('pages.ai.agent.reasoningEffortMedium'), value: 'medium' },
  { label: t('pages.ai.agent.reasoningEffortHigh'), value: 'high' },
  { label: t('pages.ai.agent.reasoningEffortExtraHigh'), value: 'extra_high' },
];

const reasoningOutputOptions = [
  { label: t('pages.ai.agent.reasoningOutputNone'), value: 'none' },
  { label: t('pages.ai.agent.reasoningOutputSummary'), value: 'summary' },
  { label: t('pages.ai.agent.reasoningOutputFull'), value: 'full' },
];
</script>

<template>
  <div>
    <Row :gutter="16">
      <Col :span="24">
        <FormItem
          :label="t('pages.ai.agent.model')"
          name="modelKey"
          :rules="formRules.modelKey"
          :tooltip="t('pages.ai.agent.modelExtra')"
        >
          <ModelSelect
            v-model:value="form.modelKey"
            purpose="Chat"
            source="system"
            :options="modelOptions"
            allow-clear
            :placeholder="t('pages.ai.agent.modelPlaceholder')"
          />
        </FormItem>
      </Col>
    </Row>
    <Row :gutter="16">
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.prompt')"
          name="promptKey"
          :rules="formRules.promptKey"
          :tooltip="t('pages.ai.agent.promptExtra')"
        >
          <div class="flex w-full items-center gap-2">
            <FormSelect
              v-model:value="form.promptKey"
              class="min-w-0 flex-1"
              :options="promptOptions"
              allow-clear
              :placeholder="t('pages.ai.agent.promptPlaceholder')"
              show-search
              @change="resetPromptVersion"
            />
            <a-button size="small" @click="createPrompt">
              {{ t('pages.ai.agent.newPrompt') }}
            </a-button>
          </div>
        </FormItem>
      </Col>
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.promptVersion')"
          name="promptVersion"
          :rules="numericRules.promptVersion"
          :tooltip="t('pages.ai.agent.promptVersionExtra')"
        >
          <FormInputNumber
            v-model:value="form.promptVersion"
            style="width: 100%"
            :max="schemaLimit(['prompt'], 'version', 'maximum', 2_147_483_647)"
            :min="schemaLimit(['prompt'], 'version', 'minimum', 1)"
            :placeholder="t('pages.ai.agent.promptVersionPlaceholder')"
          />
        </FormItem>
      </Col>
    </Row>
    <Collapse v-model:active-key="runtimeAdvancedOpen" ghost size="small">
      <CollapsePanel
        key="sampling"
        :header="t('pages.ai.agent.advancedParams')"
      >
        <div
          class="bg-muted/40 text-muted-foreground mb-3 rounded-md px-3 py-2 text-xs"
        >
          {{ t('pages.ai.agent.samplingHint') }}
        </div>
        <Row :gutter="16">
          <Col :span="12">
            <FormItem
              :label="t('pages.ai.agent.temperature')"
              name="temperature"
              :rules="numericRules.temperature"
            >
              <FormInputNumber
                v-model:value="form.temperature"
                style="width: 100%"
                :max="schemaLimit(['parameters'], 'temperature', 'maximum', 2)"
                :min="schemaLimit(['parameters'], 'temperature', 'minimum', 0)"
                :step="0.1"
              />
            </FormItem>
          </Col>
          <Col :span="12">
            <FormItem
              :label="t('pages.ai.agent.topP')"
              name="topP"
              :rules="numericRules.topP"
            >
              <FormInputNumber
                v-model:value="form.topP"
                style="width: 100%"
                :max="schemaLimit(['parameters'], 'topP', 'maximum', 1)"
                :min="topPMin"
                :step="0.05"
              />
            </FormItem>
          </Col>
        </Row>
        <Row :gutter="16">
          <Col :span="12">
            <FormItem
              :label="t('pages.ai.agent.maxOutputTokens')"
              name="maxOutputTokens"
              :rules="numericRules.maxOutputTokens"
            >
              <FormInputNumber
                v-model:value="form.maxOutputTokens"
                style="width: 100%"
                :max="
                  schemaLimit(
                    ['parameters'],
                    'maxOutputTokens',
                    'maximum',
                    1_000_000,
                  )
                "
                :min="
                  schemaLimit(['parameters'], 'maxOutputTokens', 'minimum', 1)
                "
              />
            </FormItem>
          </Col>
          <Col :span="12">
            <FormItem
              :label="t('pages.ai.agent.reasoningEffortLabel')"
              name="reasoningEffort"
              :tooltip="t('pages.ai.agent.reasoningEffortExtra')"
            >
              <FormSelect
                v-model:value="form.reasoningEffort"
                :options="reasoningEffortOptions"
                allow-clear
                :placeholder="t('pages.ai.agent.reasoningEffortPlaceholder')"
              />
            </FormItem>
          </Col>
        </Row>
        <Row :gutter="16">
          <Col :span="12">
            <FormItem
              :label="t('pages.ai.agent.reasoningOutputLabel')"
              name="reasoningOutput"
              :tooltip="t('pages.ai.agent.reasoningOutputExtra')"
            >
              <FormSelect
                v-model:value="form.reasoningOutput"
                :options="reasoningOutputOptions"
                allow-clear
                :placeholder="t('pages.ai.agent.reasoningOutputPlaceholder')"
              />
            </FormItem>
          </Col>
        </Row>
      </CollapsePanel>
    </Collapse>
  </div>
</template>
