<script setup lang="ts">
import type { PersonRule, WorkflowFieldDescriptor } from '@mud/workflow/core';

import { computed } from 'vue';

import { formFieldRuleFlag, PERSON_RULES } from '@mud/workflow/core';
import { Button, Popover, Tooltip } from 'antdv-next';

defineOptions({ name: 'PersonRuleMenu' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    fieldDescriptors?: readonly WorkflowFieldDescriptor[];
    selected?: string[];
  }>(),
  { disabled: false, fieldDescriptors: () => [], selected: () => [] },
);

const emit = defineEmits<{
  add: [flag: string];
  level: [];
  pick: [tab: string];
}>();

const GROUPS: { kinds: PersonRule['kind'][]; labelKey: string }[] = [
  {
    labelKey: 'pages.workflow.mimic.personRule.common',
    kinds: ['user', 'initiator'],
  },
  {
    labelKey: 'pages.workflow.mimic.personRule.manager',
    kinds: ['manager', 'dept-leader', 'level'],
  },
  {
    labelKey: 'pages.workflow.mimic.personRule.formField',
    kinds: ['form-user', 'form-dept'],
  },
  {
    labelKey: 'pages.workflow.mimic.personRule.other',
    kinds: ['role', 'dept', 'post', 'spel'],
  },
];

const selectedSet = computed(() => new Set(props.selected.filter(Boolean)));

function rulesOf(kinds: PersonRule['kind'][]): PersonRule[] {
  return kinds
    .map((kind) => PERSON_RULES.find((rule) => rule.kind === kind))
    .filter((rule): rule is PersonRule => Boolean(rule));
}

function fieldOptions(rule: PersonRule): WorkflowFieldDescriptor[] {
  if (!rule.needsField) return [];
  return props.fieldDescriptors.filter(
    (field) => field.valueType === rule.needsField,
  );
}

function fieldRuleFlag(
  rule: PersonRule,
  field: WorkflowFieldDescriptor,
): string {
  return formFieldRuleFlag(rule.needsField ?? 'user', field.path);
}

function isPicked(rule: PersonRule, flag?: string): boolean {
  if (flag) return selectedSet.value.has(flag);
  return Boolean(rule.flag && selectedSet.value.has(rule.flag));
}

function handlePick(rule: PersonRule) {
  if (props.disabled) return;
  if (rule.needsLevel) {
    emit('level');
    return;
  }
  if (rule.flag) {
    if (isPicked(rule)) return;
    emit('add', rule.flag);
    return;
  }
  if (rule.tab) emit('pick', rule.tab);
}

function handleFieldPick(rule: PersonRule, field: WorkflowFieldDescriptor) {
  const flag = fieldRuleFlag(rule, field);
  if (props.disabled || isPicked(rule, flag)) return;
  emit('add', flag);
}
</script>

<template>
  <div class="flex flex-col gap-2">
    <div
      v-for="group in GROUPS"
      :key="group.labelKey"
      class="flex flex-wrap items-center gap-1"
    >
      <span class="text-muted-foreground w-16 shrink-0 text-xs">
        {{ $t(group.labelKey) }}
      </span>
      <template v-for="rule in rulesOf(group.kinds)" :key="rule.kind">
        <Popover
          v-if="rule.needsField"
          trigger="click"
          placement="bottomLeft"
          :disabled="disabled || fieldOptions(rule).length === 0"
        >
          <Tooltip
            :title="
              fieldOptions(rule).length === 0
                ? $t('pages.workflow.mimic.personRule.noField')
                : rule.hint
            "
          >
            <Button
              size="small"
              :disabled="disabled || fieldOptions(rule).length === 0"
            >
              {{ rule.label }}
            </Button>
          </Tooltip>
          <template #content>
            <div class="flex max-h-64 w-56 flex-col gap-1 overflow-auto">
              <Button
                v-for="field in fieldOptions(rule)"
                :key="field.path"
                type="text"
                size="small"
                :disabled="isPicked(rule, fieldRuleFlag(rule, field))"
                class="justify-start"
                @click="handleFieldPick(rule, field)"
              >
                {{ field.title }}
                <span class="text-muted-foreground ml-1 text-xs">
                  {{ field.path }}
                </span>
              </Button>
            </div>
          </template>
        </Popover>
        <Tooltip v-else :title="rule.hint">
          <Button
            size="small"
            :disabled="disabled || isPicked(rule)"
            @click="handlePick(rule)"
          >
            {{ rule.label }}
          </Button>
        </Tooltip>
      </template>
    </div>
  </div>
</template>
