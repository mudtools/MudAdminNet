<script lang="ts" setup>
import { computed } from 'vue';

import {
  FormInput,
  FormSelect,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { Col, FormItem, Row, Switch } from 'antdv-next';

import { useAgentDraftContext } from '../../composables/agent-draft-context';

defineOptions({ name: 'AgentInteractionTab' });

const { draft, form, options, t } = useAgentDraftContext();
const { formRules } = draft;
const { schemaLimit } = options;

/** 背景图只接受可访问地址，避免把随机文本存进发布快照 */
const backgroundPreview = computed(() => {
  const value = form.backgroundImg.trim();
  return /^(https?:\/\/|\/)/i.test(value) ? value : '';
});

/** 会话工作模式：与后端 AiChatModes 对齐，ask 会硬过滤写类工具 */
const chatModeOptions = [
  { label: t('pages.ai.agent.chatModeDefault'), value: 'default' },
  { label: t('pages.ai.agent.chatModePlan'), value: 'plan' },
  { label: t('pages.ai.agent.chatModeAsk'), value: 'ask' },
];
</script>

<template>
  <div>
    <div class="agent-section-title">
      {{ t('pages.ai.agent.groupInteraction') }}
    </div>
    <FormItem :label="t('pages.ai.agent.openScript')" name="openScript">
      <TextArea
        v-model:value="form.openScript"
        :maxlength="schemaLimit(['basic'], 'openScript', 'maxLength', 2000)"
        :rows="2"
        allow-clear
      />
    </FormItem>
    <Row :gutter="16">
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.backgroundImg')"
          name="backgroundImg"
          :rules="formRules.backgroundImg"
          :tooltip="t('pages.ai.agent.backgroundImgExtra')"
        >
          <div class="flex items-start gap-2">
            <FormInput
              v-model:value="form.backgroundImg"
              class="flex-1"
              allow-clear
              :maxlength="
                schemaLimit(['basic'], 'backgroundImg', 'maxLength', 500)
              "
              :placeholder="t('pages.ai.agent.backgroundImgPlaceholder')"
            />
            <div
              class="border-border bg-muted flex h-8 w-14 shrink-0 items-center justify-center overflow-hidden rounded border"
            >
              <img
                v-if="backgroundPreview"
                :src="backgroundPreview"
                alt=""
                class="h-full w-full object-cover"
              />
              <span v-else class="text-muted-foreground text-xs">
                {{ t('pages.ai.agent.backgroundImgPreview') }}
              </span>
            </div>
          </div>
        </FormItem>
      </Col>
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.questionRecommendEnabled')"
          name="questionRecommendEnabled"
        >
          <Switch v-model:checked="form.questionRecommendEnabled" />
        </FormItem>
      </Col>
    </Row>
    <FormItem
      :label="t('pages.ai.agent.openQuestions')"
      name="openQuestions"
      :rules="formRules.openQuestions"
    >
      <FormSelect
        v-model:value="form.openQuestions"
        mode="tags"
        :max-count="schemaLimit(['basic'], 'openQuestions', 'maxItems', 20)"
        :options="[]"
        :placeholder="t('pages.ai.agent.tagPlaceholder')"
      />
    </FormItem>
    <FormItem
      :label="t('pages.ai.agent.commands')"
      name="commands"
      :rules="formRules.commands"
    >
      <FormSelect
        v-model:value="form.commands"
        mode="tags"
        :max-count="schemaLimit(['basic'], 'commands', 'maxItems', 20)"
        :options="[]"
        :placeholder="t('pages.ai.agent.tagPlaceholder')"
      />
    </FormItem>
    <FormItem
      :label="t('pages.ai.agent.questionRecommendPrompt')"
      name="questionRecommendPrompt"
      :tooltip="t('pages.ai.agent.questionRecommendPromptExtra')"
    >
      <TextArea
        v-model:value="form.questionRecommendPrompt"
        :disabled="!form.questionRecommendEnabled"
        :maxlength="
          schemaLimit(
            ['basic', 'questionRecommend'],
            'prompt',
            'maxLength',
            2000,
          )
        "
        :rows="2"
        allow-clear
      />
    </FormItem>
    <div class="mt-4 border-t pt-4">
      <div class="agent-section-title">
        {{ t('pages.ai.agent.groupGovernance') }}
      </div>
      <FormItem
        :label="t('pages.ai.agent.chatModeLabel')"
        name="chatMode"
        :tooltip="t('pages.ai.agent.chatModeExtra')"
      >
        <FormSelect v-model:value="form.chatMode" :options="chatModeOptions" />
      </FormItem>
      <FormItem
        :label="t('pages.ai.agent.memoryLabel')"
        name="memoryEnabled"
        :tooltip="t('pages.ai.agent.memoryExtra')"
      >
        <Switch v-model:checked="form.memoryEnabled" />
      </FormItem>
      <FormItem
        :label="t('pages.ai.agent.allowModelOverrideLabel')"
        name="allowModelOverride"
        :tooltip="t('pages.ai.agent.allowModelOverrideExtra')"
      >
        <Switch v-model:checked="form.allowModelOverride" />
      </FormItem>
    </div>
  </div>
</template>
