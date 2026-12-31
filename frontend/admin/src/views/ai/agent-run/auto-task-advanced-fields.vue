<script setup lang="ts">
import type { AiAutoTaskLimits, AiAutoTaskToolOption } from '@mud/contracts/ai';

import type { AutoTaskFormField } from './auto-task-validation';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import {
  Collapse,
  CollapsePanel,
  FormItem,
  InputNumber,
  Select,
  Switch,
  TextArea,
} from 'antdv-next';

import { AUTO_TASK_MESSAGE_NS as NS } from './auto-task';

const props = defineProps<{
  errors: Partial<Record<AutoTaskFormField, string>>;
  limits: AiAutoTaskLimits | null;
  writeTools: AiAutoTaskToolOption[];
}>();

const maxTurns = defineModel<null | number>('maxTurns', { required: true });
const budgetTokens = defineModel<null | number>('budgetTokens', {
  required: true,
});
const timeoutSeconds = defineModel<null | number>('timeoutSeconds', {
  required: true,
});
const runIdentity = defineModel<'creator' | 'system'>('runIdentity', {
  required: true,
});
const writeToolWhitelist = defineModel<string[]>('writeToolWhitelist', {
  required: true,
});
const retryOnFailure = defineModel<boolean>('retryOnFailure', {
  required: true,
});
const description = defineModel<string>('description', { required: true });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const identityChoices = computed(() => [
  { label: t(`${NS}.form.identityCreator`), value: 'creator' },
  { label: t(`${NS}.form.identitySystem`), value: 'system' },
]);

const writeToolChoices = computed(() => {
  const choices = (props.writeTools ?? []).map((tool) => ({
    label: tool.displayName || tool.name || tool.toolKey,
    value: tool.toolKey,
  }));
  for (const key of writeToolWhitelist.value) {
    if (!choices.some((item) => item.value === key)) {
      choices.push({ label: key, value: key });
    }
  }
  return choices;
});

const maxTurnsPlaceholder = computed(() =>
  props.limits
    ? t(`${NS}.form.maxTurnsPlaceholder`, {
        default: props.limits.maxTurnsDefault,
        min: props.limits.maxTurnsMin,
        max: props.limits.maxTurnsMax,
      })
    : '',
);

const timeoutPlaceholder = computed(() =>
  props.limits
    ? t(`${NS}.form.timeoutPlaceholder`, {
        default: props.limits.timeoutSecondsDefault,
        min: props.limits.timeoutSecondsMin,
        max: props.limits.timeoutSecondsMax,
      })
    : '',
);
</script>

<template>
  <Collapse ghost size="small">
    <CollapsePanel
      key="advanced"
      :header="$t('pages.ai.agentRun.autoTask.form.advanced')"
    >
      <p class="text-muted-foreground mb-3 text-xs">
        {{ $t('pages.ai.agentRun.autoTask.form.advancedHint') }}
      </p>
      <div class="grid grid-cols-1 gap-x-4 sm:grid-cols-2">
        <FormItem
          :help="errors.maxTurns"
          :label="$t('pages.ai.agentRun.autoTask.form.maxTurns')"
          :validate-status="errors.maxTurns ? 'error' : ''"
        >
          <InputNumber
            v-model:value="maxTurns"
            class="w-full"
            :max="limits?.maxTurnsMax"
            :min="limits?.maxTurnsMin"
            :placeholder="maxTurnsPlaceholder"
            :precision="0"
          />
        </FormItem>
        <FormItem
          :help="errors.timeoutSeconds"
          :label="$t('pages.ai.agentRun.autoTask.form.timeoutSeconds')"
          :validate-status="errors.timeoutSeconds ? 'error' : ''"
        >
          <InputNumber
            v-model:value="timeoutSeconds"
            class="w-full"
            :max="limits?.timeoutSecondsMax"
            :min="limits?.timeoutSecondsMin"
            :placeholder="timeoutPlaceholder"
            :precision="0"
          />
        </FormItem>
        <FormItem
          :help="errors.budgetTokens"
          :label="$t('pages.ai.agentRun.autoTask.form.budgetTokens')"
          :validate-status="errors.budgetTokens ? 'error' : ''"
        >
          <InputNumber
            v-model:value="budgetTokens"
            class="w-full"
            :min="0"
            :placeholder="
              $t('pages.ai.agentRun.autoTask.form.budgetPlaceholder')
            "
            :precision="0"
          />
        </FormItem>
        <FormItem
          :help="$t('pages.ai.agentRun.autoTask.form.identityHelp')"
          :label="$t('pages.ai.agentRun.autoTask.form.runIdentity')"
        >
          <Select
            v-model:value="runIdentity"
            class="w-full"
            :options="identityChoices"
          />
        </FormItem>
      </div>
      <FormItem
        v-if="runIdentity !== 'system'"
        :help="errors.writeToolWhitelist"
        :label="$t('pages.ai.agentRun.autoTask.form.writeTools')"
        :validate-status="errors.writeToolWhitelist ? 'error' : ''"
      >
        <Select
          v-model:value="writeToolWhitelist"
          allow-clear
          class="w-full"
          mode="multiple"
          :options="writeToolChoices"
          option-filter-prop="label"
          :placeholder="
            $t('pages.ai.agentRun.autoTask.form.writeToolsPlaceholder')
          "
        />
      </FormItem>
      <p v-else class="text-muted-foreground mb-4 text-xs">
        {{ $t('pages.ai.agentRun.autoTask.form.writeToolsSystemHint') }}
      </p>
      <FormItem :label="$t('pages.ai.agentRun.autoTask.form.retryOnFailure')">
        <Switch v-model:checked="retryOnFailure" />
      </FormItem>
      <FormItem
        :help="errors.description"
        :label="$t('pages.ai.agentRun.autoTask.form.description')"
        :validate-status="errors.description ? 'error' : ''"
      >
        <TextArea
          v-model:value="description"
          allow-clear
          :maxlength="limits?.descriptionMaxChars"
          :placeholder="
            $t('pages.ai.agentRun.autoTask.form.descriptionPlaceholder')
          "
          :rows="2"
        />
      </FormItem>
    </CollapsePanel>
  </Collapse>
</template>
