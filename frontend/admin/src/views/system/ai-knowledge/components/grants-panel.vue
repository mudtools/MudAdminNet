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
  <div v-if="!canSetPermission" class="flex h-full items-center justify-center">
    <Empty :description="$t('pages.system.aiKnowledge.grantsNoPermission')" />
  </div>
  <div v-else class="flex h-full min-h-0 flex-col gap-3">
    <!-- 摘要只读：编辑入口统一收敛到授权弹窗，避免两个地方改同一份数据 -->
    <div
      class="bg-card flex flex-wrap items-center gap-x-4 gap-y-2 rounded-lg border px-4 py-2.5"
    >
      <div class="min-w-0">
        <div class="text-sm font-medium">
          {{ $t('pages.system.aiKnowledge.grantsSummary') }}
        </div>
        <div class="text-muted-foreground mt-0.5 text-xs">
          {{ $t('pages.system.aiKnowledge.grantsReadonlyHint') }}
        </div>
      </div>
      <Button class="ml-auto" size="small" @click="emit('manage')">
        {{ $t('pages.system.aiKnowledge.manageGrantsAction') }}
      </Button>
    </div>
    <Alert
      v-if="error || schemaError"
      :message="error || schemaError"
      show-icon
      type="error"
    />
    <div class="bg-card min-h-0 flex-1 overflow-auto rounded-lg border p-3">
      <ResourceGrantEditor
        :config="config"
        :descriptor="schema"
        :loading="loading"
        readonly
      />
    </div>
  </div>
</template>
