<script setup lang="ts">
import type {
  ResourceAccessSchema,
  ResourceGrantConfig,
} from '@/api/security/resource-grant';

import {
  GrantSubject,
  hasAction,
  toggleActionValue,
} from '@/api/security/resource-grant';
import { SelectorField } from '@mud/ui/business/selector';
import { Alert, Button, Checkbox, Empty, Select, Spin, Tag } from 'antdv-next';

import { useResourceGrantEditor } from './use-resource-grant-editor';

const props = withDefaults(
  defineProps<{
    config?: null | ResourceGrantConfig;
    /** 资源访问描述符（useResourceGrantSchema 拉取），决定主体类型与动作列渲染 */
    descriptor?: null | ResourceAccessSchema;
    error?: string;
    loading?: boolean;
    readonly?: boolean;
  }>(),
  {
    config: null,
    descriptor: null,
    error: '',
    loading: false,
    readonly: false,
  },
);

const {
  actions,
  addRow,
  appendUsers,
  batchUserIds,
  canGrantUser,
  getItems,
  handleSubjectChange,
  handleTypeChange,
  handleUserChange,
  hasAll,
  inherited,
  inheritedActions,
  inheritedSubjects,
  optionsFor,
  removeRow,
  rows,
  subjectOptions,
  t,
  toggleAll,
  userSelectorColumns,
  userSelectorLabels,
  userSource,
  userStatusOptions,
  validate,
} = useResourceGrantEditor(props);

defineExpose({ getItems, validate });
</script>

<template>
  <Spin :spinning="loading">
    <Alert v-if="error" class="mb-3" :message="error" type="error" show-icon />
    <div class="text-muted-foreground mb-3 text-xs">
      {{
        descriptor?.grantMode === 'Restrictive'
          ? t('component.resourceGrant.restrictiveHint')
          : t('component.resourceGrant.additiveHint')
      }}
    </div>
    <div v-if="!loading && rows.length === 0" class="py-6">
      <Empty :description="t('component.resourceGrant.empty')" />
    </div>
    <div class="flex flex-col gap-3">
      <div v-for="row in rows" :key="row.key" class="rounded-lg border p-3">
        <div class="flex flex-wrap items-end gap-2">
          <div class="w-28">
            <div class="text-muted-foreground mb-1 text-xs">
              {{ t('component.resourceGrant.subjectType') }}
            </div>
            <Select
              :disabled="readonly"
              :options="subjectOptions"
              :value="row.subjectType"
              class="w-full"
              @update:value="handleTypeChange(row, $event)"
            />
          </div>
          <div class="min-w-52 flex-1">
            <div class="text-muted-foreground mb-1 text-xs">
              {{ t('component.resourceGrant.subject') }}
            </div>
            <SelectorField
              v-if="row.subjectType === GrantSubject.User"
              :columns="userSelectorColumns(t)"
              :disabled="readonly"
              :labels="userSelectorLabels(t)"
              :model-value="row.subjectId || undefined"
              :placeholder="t('component.resourceGrant.subjectPlaceholder')"
              :source="userSource"
              :status-options="userStatusOptions(t)"
              :title="t('component.resourceGrant.selectUserTitle')"
              @update:model-value="handleUserChange(row, $event)"
            />
            <Select
              v-else
              :disabled="readonly || row.subjectType === GrantSubject.Everyone"
              :options="optionsFor(row)"
              :value="row.subjectId || undefined"
              allow-clear
              class="w-full"
              option-filter-prop="label"
              :placeholder="t('component.resourceGrant.subjectPlaceholder')"
              show-search
              @update:value="handleSubjectChange(row, $event)"
            />
          </div>
          <Button v-if="!readonly" danger type="text" @click="removeRow(row)">
            {{ t('component.resourceGrant.remove') }}
          </Button>
        </div>
        <div class="mt-3 flex flex-wrap items-center gap-4 border-t pt-3">
          <Checkbox
            :checked="hasAll(row)"
            :disabled="readonly"
            @update:checked="toggleAll(row)"
          >
            {{ t('component.resourceGrant.selectAll') }}
          </Checkbox>
          <Checkbox
            v-for="action in actions"
            :key="action.bit"
            :checked="hasAction(row.actions, action.bit)"
            :disabled="readonly"
            @update:checked="
              row.actions = toggleActionValue(
                row.actions,
                action.bit,
                $event === true,
              )
            "
          >
            {{ action.label }}
          </Checkbox>
        </div>
      </div>
    </div>
    <div v-if="!readonly && descriptor && canGrantUser" class="mt-3">
      <SelectorField
        :columns="userSelectorColumns(t)"
        :labels="userSelectorLabels(t)"
        :model-value="batchUserIds"
        mode="multiple"
        :placeholder="t('component.resourceGrant.batchPlaceholder')"
        :source="userSource"
        :status-options="userStatusOptions(t)"
        :title="t('component.resourceGrant.batchTitle')"
        @update:model-value="appendUsers"
      />
    </div>
    <Button
      v-if="!readonly && descriptor"
      class="mt-3 w-full"
      dashed
      @click="addRow"
    >
      {{ t('component.resourceGrant.add') }}
    </Button>

    <div v-if="inherited.length > 0" class="mt-5">
      <div class="mb-2 text-sm font-medium">
        {{ t('component.resourceGrant.inheritedTitle') }}
      </div>
      <div class="flex flex-col gap-3">
        <div
          v-for="group in inherited"
          :key="group.groupId"
          class="rounded-lg border p-3"
        >
          <div class="mb-2 font-medium">
            {{ group.groupName || group.groupId }}
          </div>
          <div class="flex flex-wrap gap-1">
            <Tag v-for="label in inheritedActions(group)" :key="label">
              {{ label }}
            </Tag>
            <Tag
              v-for="label in inheritedSubjects(group)"
              :key="`s-${label}`"
              color="blue"
            >
              {{ label }}
            </Tag>
          </div>
        </div>
      </div>
      <div class="text-muted-foreground mt-2 text-xs">
        {{ t('component.resourceGrant.inheritedHint') }}
      </div>
    </div>
  </Spin>
</template>
