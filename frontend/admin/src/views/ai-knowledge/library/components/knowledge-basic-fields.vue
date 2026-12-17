<script setup lang="ts">
import type { KnowledgeOption } from '../knowledge-form/types';

import { ModelSelect } from '@/components/model-select';
import { Divider, Empty, FormItem, Input, Select, TextArea } from 'antdv-next';

defineProps<{
  /** Embedding 下拉是否已加载完成、是否有可选模型（用于空态引导） */
  embeddingHasOptions: boolean;
  embeddingLoaded: boolean;
  loading: boolean;
  ocrModeOptions: KnowledgeOption<string>[];
}>();

const emit = defineEmits<{
  embeddingError: [error: unknown];
  embeddingLoaded: [options: unknown[]];
  rerankError: [error: unknown];
  visionError: [error: unknown];
}>();

const name = defineModel<string>('name');
const description = defineModel<null | string>('description');
const embeddingModelKey = defineModel<string>('embeddingModelKey');
const rerankModelKey = defineModel<null | string>('rerankModelKey');
const visualModelKey = defineModel<null | string>('visualModelKey');
const defaultOcrMode = defineModel<null | string>('defaultOcrMode');

function handleLoaded(options: unknown[]) {
  emit('embeddingLoaded', options);
}
</script>

<template>
  <div class="contents">
    <Divider>{{ $t('pages.ai.knowledge.sectionBasic') }}</Divider>
    <FormItem :label="$t('pages.ai.knowledge.nameLabel')" name="name">
      <Input
        v-model:value="name"
        :maxlength="100"
        allow-clear
        :placeholder="$t('pages.ai.knowledge.namePlaceholder')"
      />
    </FormItem>
    <FormItem
      :label="$t('pages.ai.knowledge.descriptionLabel')"
      name="description"
    >
      <TextArea
        v-model:value="description"
        :maxlength="500"
        :rows="2"
        allow-clear
        :placeholder="$t('pages.ai.knowledge.descriptionPlaceholder')"
      />
    </FormItem>

    <Divider>{{ $t('pages.ai.knowledge.sectionModel') }}</Divider>
    <FormItem
      :label="$t('pages.ai.knowledge.embeddingModel')"
      name="embeddingModelKey"
      :tooltip="$t('pages.ai.knowledge.embeddingExtra')"
    >
      <ModelSelect
        v-model:value="embeddingModelKey"
        purpose="Embedding"
        source="knowledge"
        :loading="loading"
        allow-clear
        :placeholder="$t('pages.ai.knowledge.selectModelPlaceholder')"
        @error="(error) => emit('embeddingError', error)"
        @loaded="handleLoaded"
      />
      <Empty
        v-if="embeddingLoaded && !embeddingHasOptions"
        :description="false"
        class="py-2"
      >
        <span class="text-muted-foreground text-sm">
          {{ $t('pages.ai.common.addModelHint') }}
        </span>
      </Empty>
    </FormItem>
    <FormItem
      :label="$t('pages.ai.knowledge.rerankFieldLabel')"
      name="rerankModelKey"
      :tooltip="$t('pages.ai.knowledge.rerankFieldExtra')"
    >
      <ModelSelect
        v-model:value="rerankModelKey"
        purpose="Rerank"
        source="knowledge"
        :loading="loading"
        allow-clear
        :placeholder="$t('pages.ai.knowledge.rerankFieldPlaceholder')"
        @error="(error) => emit('rerankError', error)"
      />
    </FormItem>
    <FormItem
      :label="$t('pages.ai.knowledge.visualModelLabel')"
      name="visualModelKey"
      :tooltip="$t('pages.ai.knowledge.visualModelExtra')"
    >
      <ModelSelect
        v-model:value="visualModelKey"
        purpose="Vision"
        source="knowledge"
        :loading="loading"
        allow-clear
        :placeholder="$t('pages.ai.knowledge.visualModelPlaceholder')"
        @error="(error) => emit('visionError', error)"
      />
    </FormItem>
    <FormItem
      :label="$t('pages.ai.knowledge.defaultOcrModeLabel')"
      name="defaultOcrMode"
      :tooltip="$t('pages.ai.knowledge.defaultOcrModeExtra')"
    >
      <Select
        v-model:value="defaultOcrMode"
        :options="ocrModeOptions"
        allow-clear
        :placeholder="$t('pages.ai.knowledge.defaultOcrModeInherit')"
      />
    </FormItem>
  </div>
</template>
