<script setup lang="ts">
import { computed, watch } from 'vue';

import { FormTextArea as TextArea } from '@/components/global/form';
import { Divider, FormItem, InputNumber, RadioGroup, Select } from 'antdv-next';

import { useModelDrawerContext } from '../composables/model-drawer-context';

// 仅渲染运行参数区字段：是否展示由 form.modelType 派生，恢复默认走上下文动作
const ctx = useModelDrawerContext();

/**
 * 推理启用（档位非 none，或思考输出非 none）时温度与 TopP 不生效，
 * 与后端 AiReasoningOptionsMapper.Build 的返回口径一致。
 */
const reasoningActive = computed(() => {
  const effort = ctx.form.reasoningEffort;
  const output = ctx.form.reasoningOutput;
  return (!!effort && effort !== 'none') || (!!output && output !== 'none');
});

/** 启用推理时清空温度/TopP，避免保存后卡片显示与实际生效不一致 */
watch(reasoningActive, (active) => {
  if (active) {
    ctx.form.temperature = null;
    ctx.form.topP = null;
  }
});
</script>

<template>
  <div class="contents">
    <Divider>{{ $t('pages.ai.model.sectionRuntime') }}</Divider>
    <div v-if="ctx.hasRuntimeOverrides" class="-mt-2 mb-3 flex justify-end">
      <a-button size="small" type="link" @click="ctx.resetRuntimeDefaults">
        {{ $t('pages.ai.model.resetRuntimeDefaults') }}
      </a-button>
    </div>
    <div class="grid grid-cols-2 gap-x-4">
      <FormItem
        :class="{ 'col-span-2': !ctx.isChat }"
        :label="$t('pages.ai.model.timeoutLabel')"
        name="timeoutSeconds"
      >
        <InputNumber
          v-model:value="ctx.form.timeoutSeconds"
          class="w-full"
          :max="600"
          :min="5"
        />
      </FormItem>
      <FormItem
        v-if="ctx.isChat"
        :label="$t('pages.ai.model.temperatureLabel')"
        name="temperature"
        :rules="ctx.formRules.temperature"
      >
        <InputNumber
          v-model:value="ctx.form.temperature"
          class="w-full"
          :disabled="reasoningActive"
          :max="2"
          :min="0"
          :precision="2"
          :placeholder="$t('pages.ai.model.useProviderDefault')"
        />
      </FormItem>
      <FormItem
        v-if="ctx.isChat"
        :label="$t('pages.ai.model.topPLabel')"
        name="topP"
        :rules="ctx.formRules.topP"
      >
        <InputNumber
          v-model:value="ctx.form.topP"
          class="w-full"
          :disabled="reasoningActive"
          :max="1"
          :min="0.01"
          :precision="2"
          :placeholder="$t('pages.ai.model.topPPlaceholder')"
        />
      </FormItem>
      <FormItem
        v-if="ctx.isChat"
        :label="$t('pages.ai.model.maxOutputTokensLabel')"
        name="maxOutputTokens"
        :rules="ctx.formRules.maxOutputTokens"
      >
        <InputNumber
          v-model:value="ctx.form.maxOutputTokens"
          class="w-full"
          :min="1"
          :precision="0"
          :placeholder="$t('pages.ai.model.useProviderDefault')"
        />
      </FormItem>
      <FormItem
        v-if="ctx.isChat"
        :tooltip="$t('pages.ai.model.contextMessagesHint')"
        :label="$t('pages.ai.model.contextMessagesLabel')"
        name="maxContextMessages"
      >
        <InputNumber
          v-model:value="ctx.form.maxContextMessages"
          class="w-full"
          :max="200"
          :min="0"
        />
      </FormItem>
      <FormItem
        v-if="ctx.isChat"
        :tooltip="$t('pages.ai.model.contextWindowTokensHint')"
        :label="$t('pages.ai.model.contextWindowTokensLabel')"
        name="contextWindowTokens"
      >
        <InputNumber
          v-model:value="ctx.form.contextWindowTokens"
          class="w-full"
          :max="10000000"
          :min="0"
        />
      </FormItem>
      <!-- 推理参数单独占满一行两列：嵌在单列里会把 Select 压到只剩箭头、说明文字竖排 -->
      <div v-if="ctx.isChat" class="col-span-2 grid grid-cols-2 gap-x-4">
        <FormItem
          :label="$t('pages.ai.model.reasoningEffortLabel')"
          name="reasoningEffort"
          :tooltip="$t('pages.ai.model.reasoningEffortExtra')"
        >
          <Select
            v-model:value="ctx.form.reasoningEffort"
            allow-clear
            class="w-full"
            :options="ctx.reasoningEffortOptions"
            :placeholder="$t('pages.ai.model.reasoningEffortPlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.model.reasoningOutputLabel')"
          name="reasoningOutput"
          :tooltip="$t('pages.ai.model.reasoningOutputExtra')"
        >
          <Select
            v-model:value="ctx.form.reasoningOutput"
            allow-clear
            class="w-full"
            :options="ctx.reasoningOutputOptions"
            :placeholder="$t('pages.ai.model.reasoningOutputPlaceholder')"
          />
        </FormItem>
      </div>
    </div>
    <div
      v-if="reasoningActive"
      class="text-muted-foreground mb-4 pl-[110px] text-xs"
    >
      {{ $t('pages.ai.model.reasoningIgnoresSamplingHint') }}
    </div>
    <template v-if="ctx.isChat">
      <FormItem
        :label="$t('pages.ai.model.systemPromptLabel')"
        name="systemPrompt"
        :rules="ctx.formRules.systemPrompt"
      >
        <TextArea
          v-model:value="ctx.form.systemPrompt"
          allow-clear
          class="w-full"
          :maxlength="2000"
          :rows="3"
          :placeholder="$t('pages.ai.model.systemPromptPlaceholder')"
        />
      </FormItem>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :label="$t('pages.ai.model.supportsToolsLabel')"
          name="supportsTools"
        >
          <RadioGroup
            v-model:value="ctx.form.supportsTools"
            button-style="solid"
            :options="ctx.yesNoOptions"
            option-type="button"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.model.supportsVisionLabel')"
          name="supportsVision"
        >
          <RadioGroup
            v-model:value="ctx.form.supportsVision"
            button-style="solid"
            :options="ctx.yesNoOptions"
            option-type="button"
          />
        </FormItem>
      </div>
    </template>
    <FormItem
      v-else-if="ctx.form.modelType === 'Embedding'"
      :label="$t('pages.ai.model.dimensionLabel')"
      name="dimension"
      :rules="ctx.formRules.dimension"
    >
      <InputNumber
        v-model:value="ctx.form.dimension"
        class="w-full"
        :min="1"
        :precision="0"
        :placeholder="$t('pages.ai.model.dimensionPlaceholder')"
      />
    </FormItem>
    <div v-else class="text-muted-foreground mb-4 pl-[110px] text-xs">
      {{ $t('pages.ai.model.rerankHint') }}
    </div>
  </div>
</template>
