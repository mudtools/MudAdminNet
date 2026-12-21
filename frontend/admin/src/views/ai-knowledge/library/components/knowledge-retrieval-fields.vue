<script setup lang="ts">
import type { KnowledgeOption } from '../knowledge-form/types';

import { FormInputNumber } from '@/components/global/form';
import { Button, FormItem, Select, Switch } from 'antdv-next';

defineProps<{
  claimFilterOptions: KnowledgeOption<string>[];
  /** 分组内已自定义条数，为 0 时禁用「恢复沿用全局」 */
  customized: number;
  vectorOnlyOptions: KnowledgeOption<string>[];
}>();

const emit = defineEmits<{ restore: [] }>();

const vectorSimilarityWeight = defineModel<null | number>(
  'vectorSimilarityWeight',
);
/** 纯向量三态：inherit/on/off */
const vectorOnly = defineModel<string>('vectorOnly');
/** Claim Filter 三态：inherit/on/off（null=沿用全局总开关） */
const claimFilterEnabled = defineModel<string>('claimFilterEnabled');
const rankFeatureEnabled = defineModel<boolean>('rankFeatureEnabled');
</script>

<template>
  <div class="contents">
    <div class="mb-2 flex items-center justify-between gap-2">
      <span class="text-muted-foreground text-xs">
        {{ $t('pages.ai.knowledge.retrievalSectionHint') }}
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
        :label="$t('pages.ai.knowledge.vectorWeightLabel')"
        name="vectorSimilarityWeight"
        :tooltip="$t('pages.ai.knowledge.vectorWeightExtra')"
      >
        <FormInputNumber
          v-model:value="vectorSimilarityWeight"
          class="w-full"
          :max="1"
          :min="0"
          :step="0.05"
          :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.knowledge.vectorOnlyLabel')"
        name="vectorOnly"
        :tooltip="$t('pages.ai.knowledge.vectorOnlyExtra')"
      >
        <Select v-model:value="vectorOnly" :options="vectorOnlyOptions" />
      </FormItem>
    </div>
    <FormItem
      :label="$t('pages.ai.knowledge.rankFeatureLabel')"
      name="rankFeatureEnabled"
      :tooltip="$t('pages.ai.knowledge.rankFeatureExtra')"
    >
      <Switch v-model:checked="rankFeatureEnabled" />
    </FormItem>
    <FormItem
      :label="$t('pages.ai.knowledge.claimFilterLabel')"
      name="claimFilterEnabled"
      :tooltip="$t('pages.ai.knowledge.claimFilterExtra')"
    >
      <Select
        v-model:value="claimFilterEnabled"
        :options="claimFilterOptions"
      />
    </FormItem>
  </div>
</template>
