<script setup lang="ts">
import type { ResourceGrantConfig } from '@/api/security/resource-grant';

import { computed, ref, watch } from 'vue';

import { aiKnowledgeGrants } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { useResourceGrantSchema } from '@/hooks/use-resource-grant-schema';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, Empty } from 'antdv-next';

defineOptions({ name: 'AiKnowledgeGrantsPanel' });

const props = defineProps<{ canManage: boolean; knowledgeId: string }>();

const emit = defineEmits<{ manage: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();

const canSetPermission = computed(
  () => hasAccessByCodes(['ai:knowledge:permission:set']) && props.canManage,
);

const config = ref<null | ResourceGrantConfig>(null);
const loading = ref(false);
const error = ref('');
const {
  error: schemaError,
  load: loadSchema,
  schema,
} = useResourceGrantSchema('ai:knowledge');

async function load() {
  if (!canSetPermission.value) {
    config.value = null;
    return;
  }
  loading.value = true;
  error.value = '';
  try {
    config.value = await aiKnowledgeGrants(props.knowledgeId);
  } catch (caught) {
    config.value = null;
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.detailGrantsLoadFailed');
  } finally {
    loading.value = false;
  }
}

watch(
  () => [props.knowledgeId, canSetPermission.value],
  () => {
    void load();
    void loadSchema();
  },
  { immediate: true },
);

// 授权弹窗保存后由父级调用，保证只读摘要与最新授权一致
defineExpose({ reload: () => void load() });
</script>

<template>
  <Empty
    v-if="!canSetPermission"
    :description="$t('pages.system.aiKnowledge.grantsNoPermission')"
  />
  <div v-else class="flex h-full min-h-0 flex-col gap-3">
    <div class="flex items-center justify-between">
      <div class="text-base font-medium">
        {{ $t('pages.system.aiKnowledge.grantsSummary') }}
      </div>
      <Button size="small" @click="emit('manage')">
        {{ $t('pages.system.aiKnowledge.manageGrantsAction') }}
      </Button>
    </div>
    <Alert
      v-if="error || schemaError"
      :message="error || schemaError"
      show-icon
      type="error"
    />
    <ResourceGrantEditor
      :config="config"
      :descriptor="schema"
      :loading="loading"
      readonly
    />
  </div>
</template>
