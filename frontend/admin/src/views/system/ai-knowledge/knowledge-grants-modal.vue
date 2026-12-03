<script setup lang="ts">
import type { AiKnowledge } from '@/api/ai/knowledge/model';
import type {
  ResourceGrantActionOption,
  ResourceGrantConfig,
} from '@/api/security/resource-grant';

import { computed, ref } from 'vue';

import {
  aiKnowledgeGrants,
  aiKnowledgeSaveGrants,
} from '@/api/ai/knowledge';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { message } from 'antdv-next';

interface GrantsPayload {
  record?: AiKnowledge | null;
}

const emit = defineEmits<{ reload: [] }>();

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['ai:knowledge:permission:set']);
const record = ref<AiKnowledge | null>(null);
const config = ref<null | ResourceGrantConfig>(null);
const loading = ref(false);
const error = ref('');
const editor = ref<InstanceType<typeof ResourceGrantEditor>>();
let openToken = 0;

const actions: ResourceGrantActionOption[] = [
  { bit: '1', code: 'query', label: '可见' },
  { bit: '2', code: 'read', label: '读取原文' },
  { bit: '4', code: 'edit', label: '维护文档' },
  { bit: '8', code: 'manage', label: '管理知识库' },
];

const title = computed(() =>
  record.value ? `设置授权 · ${record.value.name}` : '设置授权',
);

const [BasicModal, modalApi] = useVbenModal({
  confirmDisabled: !canSet,
  onOpenChange(isOpen) {
    if (!isOpen) {
      openToken += 1;
      record.value = null;
      config.value = null;
      error.value = '';
      return;
    }
    record.value = modalApi.getData<GrantsPayload>().record ?? null;
    void load();
  },
  onConfirm: handleConfirm,
});

async function load() {
  if (!record.value) return;
  const token = ++openToken;
  loading.value = true;
  error.value = '';
  config.value = null;
  try {
    const result = await aiKnowledgeGrants(record.value.id);
    if (token === openToken) {
      config.value = result;
    }
  } catch (caught) {
    if (token === openToken) {
      error.value = caught instanceof Error ? caught.message : '授权加载失败';
    }
  } finally {
    if (token === openToken) {
      loading.value = false;
    }
  }
}

async function handleConfirm() {
  const current = config.value;
  if (!record.value || !current || !canSet) return;
  const invalid = editor.value?.validate();
  if (invalid) {
    message.error(invalid);
    return;
  }
  const token = openToken;
  modalApi.lock(true);
  try {
    await aiKnowledgeSaveGrants(record.value.id, {
      items: editor.value?.getItems() ?? [],
      version: current.version,
    });
    message.success('授权已保存');
    emit('reload');
    if (token === openToken) {
      modalApi.close();
    }
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '授权保存失败');
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title" :width="920">
    <ResourceGrantEditor
      ref="editor"
      :actions="actions"
      :allowed-subjects="[2, 3, 4]"
      :config="config"
      :error="error"
      :loading="loading"
      :readonly="!canSet"
    />
  </BasicModal>
</template>
