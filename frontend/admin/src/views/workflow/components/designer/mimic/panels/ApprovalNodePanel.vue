<script setup lang="ts">
import type { ApprovalNodeContext } from '../composables/approval-node-context';

import { computed, provide, reactive } from 'vue';

import { permissionFlagLabel } from '@mud/workflow/core';
import {
  Button,
  Checkbox,
  Input,
  InputNumber,
  Modal,
  RadioGroup,
  TabPane,
  Tabs,
  Tag,
} from 'antdv-next';

import { APPROVAL_NODE_KEY } from '../composables/approval-node-context';
import { useApprovalNode } from '../composables/use-approval-node';
import { useFlowEditor } from '../composables/use-flow-editor';
import ApprovalAdvancedTab from './components/approval-advanced-tab.vue';
import ApprovalApproverTab from './components/approval-approver-tab.vue';
import ApprovalPermissionTab from './components/approval-permission-tab.vue';

defineOptions({ name: 'ApprovalNodePanel' });

const emit = defineEmits<{ done: [] }>();

const editor = useFlowEditor();
const api = useApprovalNode(editor);
const { SelectModal, ...rest } = api;

/** 壳负责把组合式状态铺平后注入给三个页签，避免逐层透传 */
const state = reactive({
  ...rest,
  disabled: editor.disabled,
  nameMap: editor.nameMap.value,
  permissionLabel: (flag: string) =>
    permissionFlagLabel(flag, editor.nameMap.value),
});
provide(APPROVAL_NODE_KEY, state as unknown as ApprovalNodeContext);

const step = computed(() => api.step.value);

defineExpose({ validate: () => api.validate() });
</script>

<template>
  <div v-if="step" class="flex h-full min-h-0 flex-col">
    <div class="flex shrink-0 items-center gap-2">
      <Input
        v-model:value="state.name"
        size="small"
        class="!font-medium"
        :disabled="state.disabled"
        :status="state.nameError ? 'error' : undefined"
        :placeholder="$t('pages.workflow.mimic.approvalPanel.nodeName')"
      />
      <Tag v-if="state.errorCount > 0" color="red" class="!m-0 shrink-0">
        {{
          $t('pages.workflow.mimic.approvalPanel.issueCount', {
            count: state.errorCount,
          })
        }}
      </Tag>
    </div>
    <span v-if="state.nameError" class="text-xs text-red-500">{{
      state.nameError
    }}</span>

    <Tabs
      v-model:active-key="state.activeTab"
      size="small"
      class="mt-2 min-h-0 flex-1 overflow-y-auto"
    >
      <TabPane
        key="approver"
        :tab="$t('pages.workflow.mimic.approvalPanel.tabApprover')"
      >
        <ApprovalApproverTab />
      </TabPane>
      <TabPane
        key="permission"
        :tab="$t('pages.workflow.mimic.approvalPanel.tabPermission')"
      >
        <ApprovalPermissionTab />
      </TabPane>
      <TabPane
        key="advanced"
        :tab="$t('pages.workflow.mimic.approvalPanel.tabAdvanced')"
      >
        <ApprovalAdvancedTab />
      </TabPane>
    </Tabs>

    <div
      class="bg-card sticky bottom-0 mt-auto flex shrink-0 items-center justify-between gap-2 border-t pt-3"
    >
      <Button v-if="!state.disabled" danger @click="state.handleRemove">
        {{ $t('pages.workflow.mimic.approvalPanel.deleteNode') }}
      </Button>
      <span v-else />
      <Button type="primary" @click="emit('done')">{{
        $t('pages.workflow.mimic.approvalPanel.done')
      }}</Button>
    </div>

    <component :is="SelectModal" @finish="state.handleUserSelect" />

    <Modal
      v-model:open="state.levelOpen"
      :title="$t('pages.workflow.mimic.approvalPanel.levelTitle')"
      :ok-text="$t('pages.workflow.mimic.approvalPanel.add')"
      :cancel-text="$t('pages.common.cancel')"
      @ok="state.confirmLevel"
    >
      <div class="flex flex-col gap-3">
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.approvalPanel.levelSource')
          }}</span>
          <RadioGroup
            v-model:value="state.levelSource"
            option-type="button"
            button-style="solid"
            :options="[
              {
                label: $t('pages.workflow.mimic.approvalPanel.levelDept'),
                value: 'dept',
              },
              {
                label: $t('pages.workflow.mimic.approvalPanel.levelManager'),
                value: 'manager',
              },
            ]"
          />
        </div>
        <div class="flex items-center gap-2">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.approvalPanel.levelStart')
          }}</span>
          <InputNumber v-model:value="state.levelStart" :min="1" :max="99" />
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.approvalPanel.levelEnd')
          }}</span>
          <InputNumber
            v-model:value="state.levelEnd"
            :disabled="state.levelUnbounded"
            :min="state.levelStart"
            :max="99"
          />
          <Checkbox v-model:checked="state.levelUnbounded">{{
            $t('pages.workflow.mimic.approvalPanel.levelUnbounded')
          }}</Checkbox>
        </div>
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.mimic.approvalPanel.levelHint') }}
        </span>
      </div>
    </Modal>
  </div>
</template>
