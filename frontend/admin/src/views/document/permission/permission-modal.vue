<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';
import type { ResourceGrantConfig } from '@/api/security/resource-grant';

import { computed, ref } from 'vue';

import { documentGrants, documentSaveGrants } from '@/api/document';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { useResourceGrantSchema } from '@/hooks/use-resource-grant-schema';
import { errorMessage } from '@/views/document/shared';
import { useI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

interface PermissionPayload {
  document?: DocumentItem | null;
}

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['document:permission:set']);
const currentDocument = ref<DocumentItem | null>(null);
const config = ref<null | ResourceGrantConfig>(null);
const loading = ref(false);
const error = ref('');
const editor = ref<InstanceType<typeof ResourceGrantEditor>>();

const {
  error: schemaError,
  load: loadSchema,
  schema,
} = useResourceGrantSchema('document');

const title = computed(() =>
  currentDocument.value
    ? t('pages.document.permission.setTitleWithName', {
        name: currentDocument.value.name,
      })
    : t('pages.document.permission.setTitle'),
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
    void loadSchema();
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
    error.value = errorMessage(
      caught,
      t('pages.document.permission.grantLoadFailed'),
    );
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
    const version = await documentSaveGrants(document.id, {
      items: editor.value?.getItems() ?? [],
      version: current.version,
    });
    // 后端保存授权会递增文档版本；同步回显，避免再次保存时提交旧版本。
    config.value = { ...current, version };
    message.success(t('pages.document.permission.grantSaveSuccess'));
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.permission.grantSaveFailed')),
    );
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title">
    <ResourceGrantEditor
      ref="editor"
      :config="config"
      :descriptor="schema"
      :error="error || schemaError"
      :loading="loading"
      :readonly="!canSet"
    />
  </BasicModal>
</template>
