<script setup lang="ts">
import type { AiToolGrantDeltaResult } from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

import { computed, nextTick, ref, useTemplateRef, watch } from 'vue';

import { applyAiToolGrantDeltas } from '@/api/ai/tool';
import { useI18n } from '@mud/ui/locales';
import { Modal } from 'antdv-next';

import ToolRoleMultiSelect from './role-multi-select.vue';

defineOptions({ name: 'ToolBatchGrantModal' });

const props = defineProps<{
  action: 'add' | 'remove';
  open: boolean;
  toolKeys: string[];
}>();

const emit = defineEmits<{
  submitted: [result: AiToolGrantDeltaResult];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const selectedRoleIds = ref<ID[]>([]);
const submitting = ref(false);
const roleSelectRef =
  useTemplateRef<InstanceType<typeof ToolRoleMultiSelect>>('roleSelectRef');

const title = computed(() =>
  props.action === 'add'
    ? t('pages.ai.tool.batch.addTitle')
    : t('pages.ai.tool.batch.removeTitle'),
);

const hint = computed(() => {
  const count = props.toolKeys.length;
  return props.action === 'add'
    ? t('pages.ai.tool.batch.addHint', { count })
    : t('pages.ai.tool.batch.removeHint', { count });
});

watch(
  () => props.open,
  async (open) => {
    if (!open) {
      return;
    }
    selectedRoleIds.value = [];
    await nextTick();
    void roleSelectRef.value?.reload();
  },
);

function handleSelectedChange(value: ID[]) {
  selectedRoleIds.value = value ?? [];
}

function errorText(caught: unknown, fallback: string) {
  return caught instanceof Error && caught.message ? caught.message : fallback;
}

async function submitDeltas(): Promise<void> {
  if (submitting.value || selectedRoleIds.value.length === 0) {
    return;
  }
  submitting.value = true;
  try {
    const roles = [...selectedRoleIds.value];
    const items = props.toolKeys.map((toolKey) =>
      props.action === 'add'
        ? { addRoleIds: roles, toolKey }
        : { removeRoleIds: roles, toolKey },
    );
    const result = await applyAiToolGrantDeltas(items);
    const summary: AiToolGrantDeltaResult = {
      addedCount: result?.addedCount ?? 0,
      changedToolCount: result?.changedToolCount ?? 0,
      removedCount: result?.removedCount ?? 0,
    };
    window.message.success(
      t('pages.ai.tool.batch.submitted', {
        added: summary.addedCount,
        removed: summary.removedCount,
      }),
    );
    emit('submitted', summary);
    emit('update:open', false);
  } catch (caught) {
    window.message.error(
      errorText(caught, t('pages.ai.tool.batch.saveFailed')),
    );
  } finally {
    submitting.value = false;
  }
}

function handleSubmit() {
  if (submitting.value) {
    return;
  }
  if (selectedRoleIds.value.length === 0) {
    window.message.warning(t('pages.ai.tool.batch.roleRequired'));
    return;
  }
  const roleCount = selectedRoleIds.value.length;
  const toolCount = props.toolKeys.length;
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content:
      props.action === 'add'
        ? t('pages.ai.tool.batch.confirmAdd', { roleCount, toolCount })
        : t('pages.ai.tool.batch.confirmRemove', { roleCount, toolCount }),
    okText: t('pages.common.confirm'),
    onOk: () => submitDeltas(),
    title: t('pages.ai.tool.batch.confirmTitle'),
  });
}

function handleCancel() {
  if (submitting.value) {
    return;
  }
  emit('update:open', false);
}
</script>

<template>
  <Modal
    :cancel-text="$t('pages.common.cancel')"
    :closable="!submitting"
    :confirm-loading="submitting"
    :mask-closable="!submitting"
    :ok-text="$t('pages.common.confirm')"
    :open="open"
    :title="title"
    :width="560"
    @cancel="handleCancel"
    @ok="handleSubmit"
  >
    <div class="flex flex-col gap-3 py-2 text-sm">
      <div class="text-muted-foreground text-xs leading-5">
        {{ hint }}
      </div>
      <div class="flex flex-col gap-1.5">
        <div class="text-xs font-medium">
          {{ $t('pages.ai.tool.drawer.roleLabel') }}
        </div>
        <ToolRoleMultiSelect
          ref="roleSelectRef"
          :model-value="selectedRoleIds"
          @update:model-value="handleSelectedChange"
        />
      </div>
    </div>
  </Modal>
</template>
