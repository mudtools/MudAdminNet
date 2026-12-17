<script setup lang="ts">
import type { KnowledgeOption } from '../knowledge-form/types';

import { FormInputNumber } from '@/components/global/form';
import { Button, FormItem, Select, TextArea } from 'antdv-next';

import { CHUNK_TARGET_MAX, CHUNK_TARGET_MIN } from '../knowledge-form/fields';

defineProps<{
  autoQuestionsOptions: KnowledgeOption<string>[];
  /** 分组内已自定义条数，为 0 时禁用「恢复沿用全局」 */
  customized: number;
  parentChildOptions: KnowledgeOption<string>[];
  presetOptions: KnowledgeOption<string>[];
}>();

const emit = defineEmits<{ restore: [] }>();

const chunkTargetChars = defineModel<null | number>('chunkTargetChars');
const chunkOverlapChars = defineModel<null | number>('chunkOverlapChars');
const chunkingPreset = defineModel<null | string>('chunkingPreset');
const chunkOverlapPercent = defineModel<null | number>('chunkOverlapPercent');
/** 自动生成问题三态：inherit/on/off */
const autoQuestions = defineModel<string>('autoQuestions');
/** 父子分块三态：inherit/on/off */
const parentChild = defineModel<string>('parentChild');
const metadataSchemaJson = defineModel<null | string>('metadataSchemaJson');
</script>

<template>
  <div class="contents">
    <div class="mb-2 flex items-center justify-between gap-2">
      <span class="text-muted-foreground text-xs">
        {{ $t('pages.ai.knowledge.sizingHint') }}
      </span>
      <Button
        size="small"
        type="link"
        :disabled="customized === 0"
        @click="emit('restore')"
      >
        {{ $t('pages.ai.knowledge.restoreSectionGlobal') }}
      </Button>
    </div>
    <div class="grid grid-cols-2 gap-x-4">
      <FormItem
        :label="$t('pages.ai.knowledge.chunkTargetLabel')"
        name="chunkTargetChars"
        :tooltip="$t('pages.ai.knowledge.chunkTargetExtra')"
      >
        <FormInputNumber
          v-model:value="chunkTargetChars"
          class="w-full"
          :max="CHUNK_TARGET_MAX"
          :min="CHUNK_TARGET_MIN"
          :step="50"
          :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.knowledge.chunkOverlapLabel')"
        name="chunkOverlapChars"
        :tooltip="$t('pages.ai.knowledge.chunkOverlapExtra')"
      >
        <FormInputNumber
          v-model:value="chunkOverlapChars"
          class="w-full"
          :max="CHUNK_TARGET_MAX"
          :min="0"
          :step="10"
          :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
        />
      </FormItem>
    </div>
    <div class="grid grid-cols-2 gap-x-4">
      <FormItem
        :label="$t('pages.ai.knowledge.chunkingPresetLabel')"
        name="chunkingPreset"
      >
        <Select
          v-model:value="chunkingPreset"
          :options="presetOptions"
          allow-clear
          :placeholder="$t('pages.ai.knowledge.chunkingPresetInherit')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.knowledge.chunkOverlapPercentLabel')"
        name="chunkOverlapPercent"
        :tooltip="$t('pages.ai.knowledge.chunkOverlapPercentExtra')"
      >
        <FormInputNumber
          v-model:value="chunkOverlapPercent"
          class="w-full"
          :max="50"
          :min="0"
          :step="5"
          :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
        />
      </FormItem>
    </div>
    <FormItem
      :label="$t('pages.ai.knowledge.autoQuestionsLabel')"
      name="autoQuestions"
    >
      <Select v-model:value="autoQuestions" :options="autoQuestionsOptions" />
    </FormItem>
    <FormItem
      :label="$t('pages.ai.knowledge.parentChildLabel')"
      name="parentChild"
      :tooltip="$t('pages.ai.knowledge.parentChildExtra')"
    >
      <Select v-model:value="parentChild" :options="parentChildOptions" />
    </FormItem>
    <FormItem
      :label="$t('pages.ai.knowledge.metadataSchemaLabel')"
      name="metadataSchemaJson"
      :tooltip="$t('pages.ai.knowledge.metadataSchemaExtra')"
    >
      <TextArea
        v-model:value="metadataSchemaJson"
        :rows="3"
        allow-clear
        :placeholder="$t('pages.ai.knowledge.metadataSchemaPlaceholder')"
      />
    </FormItem>
  </div>
</template>
