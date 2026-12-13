<script setup lang="ts">
import type { ResourceGrantConfig } from '@/api/security/resource-grant';
import type { FlowStartScopeTarget } from '@/api/workflow/start-scope';

import { computed, ref } from 'vue';

import {
  getFlowStartScope,
  saveFlowStartScope,
} from '@/api/workflow/start-scope';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { useResourceGrantSchema } from '@/hooks/use-resource-grant-schema';
import { $t } from '@/locales';
import { useI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

interface OpenTarget {
  id: string;
  name?: string;
  target: FlowStartScopeTarget;
}

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['workflow:definition:scope']);
const target = ref<FlowStartScopeTarget>('definition');
const targetName = ref('');
const activeTarget = ref<OpenTarget>();
const config = ref<null | ResourceGrantConfig>(null);
const loading = ref(false);
const error = ref('');
const editor = ref<InstanceType<typeof ResourceGrantEditor>>();
let openToken = 0;

const {
  error: schemaError,
  load: loadSchema,
  schema,
} = useResourceGrantSchema('workflow:definition');

const title = computed(() => {
  const base = $t('pages.workflow.startScope.title');
  return targetName.value ? `${base} - ${targetName.value}` : base;
});

const [BasicModal, modalApi] = useVbenModal({
  onClosed() {
    openToken += 1;
    activeTarget.value = undefined;
    config.value = null;
    error.value = '';
    targetName.value = '';
  },
  async onOpenChange(isOpen) {
    const token = ++openToken;
    if (!isOpen) {
      activeTarget.value = undefined;
      return;
    }
    void loadSchema();
    const snapshot = modalApi.getData<OpenTarget>();
    activeTarget.value = snapshot;
    target.value = snapshot.target;
    targetName.value = snapshot.name ?? '';
    config.value = null;
    error.value = '';
    loading.value = true;
    try {
      const scope = await getFlowStartScope(snapshot.target, snapshot.id);
      if (token === openToken) {
        config.value = scope;
      }
    } catch (caught) {
      if (token === openToken) {
        error.value =
          caught instanceof Error
            ? caught.message
            : t('pages.workflow.components.startScope.loadFailed');
      }
    } finally {
      if (token === openToken) {
        loading.value = false;
      }
    }
  },
  onConfirm: handleConfirm,
});

async function handleConfirm() {
  const snapshot = activeTarget.value;
  const current = config.value;
  if (!snapshot || !current || !canSet) return;
  const invalid = editor.value?.validate();
  if (invalid) {
    message.error(invalid);
    return;
  }
  const token = openToken;
  modalApi.lock(true);
  try {
    await saveFlowStartScope(snapshot.target, snapshot.id, {
      items: editor.value?.getItems() ?? [],
      version: current.version,
    });
    emit('reload');
    if (token === openToken) {
      modalApi.close();
    }
  } catch (caught) {
    const text =
      caught instanceof Error
        ? caught.message
        : t('pages.workflow.components.startScope.saveFailed');
    error.value = text;
    message.error(text);
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :fullscreen-button="false" :title="title" :width="600">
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
