<script setup lang="ts">
import type { ResourceGrantConfig } from '@/api/security/resource-grant';

import { computed, h, ref, watch } from 'vue';

import { aiKnowledgeGrants } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { useResourceGrantSchema } from '@/hooks/use-resource-grant-schema';
import { SafetyCertificateOutlined } from '@antdv-next/icons';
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

/** 既没有直接授权、也没有继承授权：给一个居中的引导空态，而不是一片留白的大框 */
const isEmpty = computed(
  () =>
    !loading.value &&
    !error.value &&
    !schemaError.value &&
    (config.value?.items?.length ?? 0) === 0 &&
    (config.value?.inherited?.length ?? 0) === 0,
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
    <div class="flex flex-wrap items-start gap-x-4 gap-y-2 border-b pb-3">
      <div class="min-w-0">
        <div class="text-sm font-medium">
          {{ $t('pages.system.aiKnowledge.grantsSummary') }}
        </div>
        <div class="text-muted-foreground mt-0.5 text-xs">
          {{ $t('pages.system.aiKnowledge.grantsReadonlyHint') }}
        </div>
      </div>
      <Button
        class="ml-auto"
        :icon="h(SafetyCertificateOutlined)"
        size="small"
        @click="emit('manage')"
      >
        {{ $t('pages.system.aiKnowledge.manageGrantsAction') }}
      </Button>
    </div>
    <Alert
      v-if="error || schemaError"
      :message="error || schemaError"
      show-icon
      type="error"
    />
    <div v-if="isEmpty" class="flex flex-1 items-center justify-center">
      <Empty :description="$t('pages.system.aiKnowledge.grantsEmptyDesc')">
        <Button
          :icon="h(SafetyCertificateOutlined)"
          type="primary"
          @click="emit('manage')"
        >
          {{ $t('pages.system.aiKnowledge.configureGrantsAction') }}
        </Button>
      </Empty>
    </div>
    <div v-else class="min-h-0 flex-1 overflow-auto">
      <ResourceGrantEditor
        :config="config"
        :descriptor="schema"
        :loading="loading"
        readonly
      />
    </div>
  </div>
</template>
