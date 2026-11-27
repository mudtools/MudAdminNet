<script setup lang="ts">
import type { PersonRule } from '@mud/workflow/core';

import { computed } from 'vue';

import { PERSON_RULES } from '@mud/workflow/core';
import { Button, Tooltip } from 'antdv-next';

defineOptions({ name: 'PersonRuleMenu' });

const props = withDefaults(
  defineProps<{ disabled?: boolean; selected?: string[] }>(),
  { disabled: false, selected: () => [] },
);

const emit = defineEmits<{
  add: [flag: string];
  level: [];
  pick: [tab: string];
}>();

const GROUPS: { kinds: PersonRule['kind'][]; label: string }[] = [
  { label: '常用审批人', kinds: ['user', 'initiator'] },
  { label: '主管', kinds: ['manager', 'dept-leader', 'level'] },
  { label: '其他', kinds: ['role', 'dept', 'post', 'spel'] },
];

const selectedSet = computed(() => new Set(props.selected.filter(Boolean)));

function rulesOf(kinds: PersonRule['kind'][]): PersonRule[] {
  return kinds
    .map((kind) => PERSON_RULES.find((rule) => rule.kind === kind))
    .filter((rule): rule is PersonRule => Boolean(rule));
}

function isPicked(rule: PersonRule): boolean {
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
</script>

<template>
  <div class="flex flex-col gap-2">
    <div
      v-for="group in GROUPS"
      :key="group.label"
      class="flex flex-wrap items-center gap-1"
    >
      <span class="text-muted-foreground w-16 shrink-0 text-xs">
        {{ group.label }}
      </span>
      <Tooltip
        v-for="rule in rulesOf(group.kinds)"
        :key="rule.kind"
        :title="rule.hint"
      >
        <Button
          size="small"
          :disabled="disabled || isPicked(rule)"
          @click="handlePick(rule)"
        >
          {{ rule.label }}
        </Button>
      </Tooltip>
    </div>
  </div>
</template>
