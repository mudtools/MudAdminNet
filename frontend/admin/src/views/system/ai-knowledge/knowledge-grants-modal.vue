<script setup lang="ts">
import type { AiKnowledge } from '@/api/ai/knowledge/model';
import type { ResourceGrantConfig } from '@/api/security/resource-grant';

import { computed, ref } from 'vue';

import { aiKnowledgeGrants, aiKnowledgeSaveGrants } from '@/api/ai/knowledge';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { useResourceGrantSchema } from '@/hooks/use-resource-grant-schema';
import { useI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

interface GrantsPayload {
  record?: AiKnowledge | null;
}

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['ai:knowledge:permission:set']);
const record = ref<AiKnowledge | null>(null);
const config = ref<null | ResourceGrantConfig>(null);
const loading = ref(false);
const error = ref('');
const editor = ref<InstanceType<typeof ResourceGrantEditor>>();
let openToken = 0;

const {
  error: schemaError,
  load: loadSchema,
  schema,
} = useResourceGrantSchema('ai:knowledge');

const title = computed(() =>
  record.value
    ? t('pages.system.aiKnowledge.grantsTitleWithName', {
        name: record.value.name,
      })
    : t('pages.system.aiKnowledge.grantsTitle'),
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
    void loadSchema();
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
      error.value =
        caught instanceof Error
          ? caught.message
          : t('pages.system.aiKnowledge.grantsLoadFailed');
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
    message.success(t('pages.system.aiKnowledge.grantsSaved'));
    emit('reload');
    if (token === openToken) {
      modalApi.close();
    }
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.grantsSaveFailed'),
    );
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title" :width="920">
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
