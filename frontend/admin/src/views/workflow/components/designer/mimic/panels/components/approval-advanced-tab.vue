<script setup lang="ts">
import { onBeforeUnmount, ref } from 'vue';

import { formBindingSummary } from '@mud/workflow/core';
import { Button, Input, Select } from 'antdv-next';

import ListenerRows from '../../../property/listener-rows.vue';
import NodeExtList from '../../../property/node-ext-list.vue';
import { useApprovalNodeContext } from '../../composables/approval-node-context';
import FieldPermissionEditor from '../FieldPermissionEditor.vue';

const ctx = useApprovalNodeContext();
const extListComponent = ref<null | { validate?: () => Promise<boolean> }>(
  null,
);

ctx.extValidator.fn = async () =>
  (await extListComponent.value?.validate?.()) ?? true;
onBeforeUnmount(() => {
  ctx.extValidator.fn = null;
});
</script>

<template>
  <div class="flex flex-col gap-4 pt-1">
    <FieldPermissionEditor
      v-model="ctx.fieldPermissions"
      :field-descriptors="ctx.fieldDescriptors"
      :disabled="ctx.disabled"
    />
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.nodeCode')
      }}</span>
      <Input
        v-model:value="ctx.codeDraft"
        :disabled="ctx.disabled"
        :status="ctx.codeError ? 'error' : undefined"
        @blur="ctx.handleCodeBlur"
      />
      <span v-if="ctx.codeError" class="text-xs text-red-500">
        {{ ctx.codeError }}
      </span>
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.nodeForm')
      }}</span>
      <Select
        :value="ctx.formMode"
        :options="ctx.formModeOptions"
        :disabled="ctx.disabled"
        @update:value="ctx.changeFormMode"
      />
      <Input
        v-if="ctx.formMode === 'business'"
        v-model:value="ctx.businessRoute"
        :disabled="ctx.disabled"
        :status="ctx.formBindingError ? 'error' : undefined"
        :placeholder="
          $t('pages.workflow.mimic.approvalPanel.businessRoutePlaceholder')
        "
      />
      <span
        v-if="ctx.formMode === 'online' && ctx.defaultOnlineBinding"
        class="text-muted-foreground text-xs"
      >
        {{ formBindingSummary(ctx.defaultOnlineBinding) }}
      </span>
      <span
        v-if="ctx.formMode === 'follow'"
        class="text-muted-foreground text-xs"
      >
        {{ $t('pages.workflow.mimic.approvalPanel.followHint') }}
      </span>
      <span
        v-if="ctx.formMode === 'none'"
        class="text-muted-foreground text-xs"
      >
        {{ $t('pages.workflow.mimic.approvalPanel.noneHint') }}
      </span>
      <span v-if="ctx.formBindingError" class="text-xs text-red-500">
        {{ ctx.formBindingError }}
      </span>
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.customPermission')
      }}</span>
      <div class="flex gap-2">
        <Input
          v-model:value="ctx.flagInput"
          size="small"
          :disabled="ctx.disabled"
          :placeholder="
            $t('pages.workflow.mimic.approvalPanel.customPermissionPlaceholder')
          "
          @press-enter="ctx.addFlag"
        />
        <Button size="small" :disabled="ctx.disabled" @click="ctx.addFlag">
          {{ $t('pages.workflow.mimic.approvalPanel.add') }}
        </Button>
      </div>
      <span class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.approvalPanel.customPermissionHint') }}
      </span>
    </div>

    <div
      v-if="ctx.nodeEventLabel"
      class="rounded border border-dashed px-2 py-1 text-xs opacity-70"
    >
      {{
        $t('pages.workflow.mimic.approvalPanel.eventHint', {
          label: ctx.nodeEventLabel,
        })
      }}
    </div>

    <div class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.listener')
      }}</span>
      <ListenerRows
        :rows="ctx.rows"
        :disabled="ctx.disabled"
        :listeners="ctx.listeners"
      />
    </div>

    <div v-if="ctx.unknownExtList.length > 0" class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.otherExt')
      }}</span>
      <NodeExtList
        ref="extListComponent"
        v-model="ctx.ext"
        :form-list="ctx.unknownExtList"
        :disabled="ctx.disabled"
      />
    </div>
  </div>
</template>
