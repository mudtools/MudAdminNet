<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';
import type {
  ResourceGrantActionOption,
  ResourceGrantConfig,
} from '@/api/security/resource-grant';

import { computed, ref } from 'vue';

import { documentGrants, documentSaveGrants } from '@/api/document';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { errorMessage } from '@/views/document/shared';
import { message } from 'antdv-next';

interface PermissionPayload {
  document?: DocumentItem | null;
}

const emit = defineEmits<{ reload: [] }>();

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['document:permission:set']);
const currentDocument = ref<DocumentItem | null>(null);
const config = ref<null | ResourceGrantConfig>(null);
const loading = ref(false);
const error = ref('');
const editor = ref<InstanceType<typeof ResourceGrantEditor>>();

const actions: ResourceGrantActionOption[] = [
  { bit: '1', code: 'view', label: '查看' },
  { bit: '2', code: 'download', label: '下载' },
  { bit: '4', code: 'edit', label: '编辑' },
  { bit: '8', code: 'delete', label: '删除' },
  { bit: '16', code: 'share', label: '分享' },
];

const title = computed(() =>
  currentDocument.value
    ? `设置权限 · ${currentDocument.value.name}`
    : '设置权限',
);

const [BasicModal, modalApi] = useVbenModal({
  width: 920,
  confirmDisabled: !canSet,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    currentDocument.value =
      modalApi.getData<PermissionPayload>().document ?? null;
    void load();
    return null;
  },
  onConfirm: handleConfirm,
});

async function load() {
  const document = currentDocument.value;
  if (!document) {
    return;
  }
  loading.value = true;
  error.value = '';
  config.value = null;
  try {
    config.value = await documentGrants(document.id);
  } catch (caught) {
    error.value = errorMessage(caught, '文档授权加载失败');
  } finally {
    loading.value = false;
  }
}

async function handleConfirm() {
  const document = currentDocument.value;
  const current = config.value;
  if (!document || !current || !canSet) {
    return;
  }
  const invalid = editor.value?.validate();
  if (invalid) {
    message.error(invalid);
    return;
  }
  modalApi.lock(true);
  try {
    await documentSaveGrants(document.id, {
      items: editor.value?.getItems() ?? [],
      version: current.version,
    });
    message.success('文档授权已保存');
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, '文档授权保存失败'));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title">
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
